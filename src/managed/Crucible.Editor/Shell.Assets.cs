using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.Platform;
using Crucible.Render;
using Crucible.UI;

namespace Crucible.Editor;

// The project's assets kept current (ADR 0071): a watcher on the Assets
// folder; once changes settle (or a window regains focus, or Refresh is
// chosen), the database rescans and imports what changed; what's loaded on
// the GPU is reloaded in place (ADR 0072).
internal sealed partial class Shell
{
    private AssetWatcher? _watcher;
    // Each failing asset's last error, so a rescan repeats it only when it changes.
    private readonly Dictionary<string, string> _failures = new(StringComparer.Ordinal);

    /// <summary>The database rescanned: assets may have come, gone, or been imported again.</summary>
    public event Action? AssetsChanged;

    /// <summary>An asset imported again, its runtime data reloaded (ADR 0138): for extensions to reload theirs.</summary>
    public event Action<AssetId>? AssetReimported;

    private void RegisterAssetCommands()
    {
        Commands.Add(new Command("Assets.Refresh", "Refresh", () => RefreshImportedFirst(), () => Database is not null)
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.R),
        });
        Commands.Add(new Command("Assets.Reimport", "Reimport", ReimportSelected,
            () => _open.GetValueOrDefault("Assets") is AssetsPanel { SelectedAsset: not null }));
    }

    private void WatchAssets(Project project)
    {
        _watcher?.Dispose();
        try
        {
            _watcher = new AssetWatcher(project.AssetsFolder);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or PlatformNotSupportedException)
        {
            _watcher = null;
            Log($"Can't watch {project.AssetsFolder} for changes ({exception.Message}): use Refresh");
        }
    }

    // Each frame: changes that have settled are imported.
    internal void PollAssets()
    {
        if (_importing is null && _watcher is not null && _watcher.TakeSettled(out _, out _))
        {
            RefreshImportedFirst();
        }
    }

    /// <summary>Rescans the Assets folder and imports what changed.</summary>
    public void RefreshAssets()
    {
        if (Database is not { } database)
        {
            return;
        }
        WaitForImport();
        database.Refresh();
        int imported = 0, failed = 0;
        List<ImportResult> results = [.. WithImportedFirst(database.ImportAll())];
        foreach (ImportResult result in results)
        {
            if (result.Outcome == ImportOutcome.Imported)
            {
                ++imported;
                _failures.Remove(result.Path);
                Log($"Imported {result.Path}");
            }
            else if (result.Outcome is not (ImportOutcome.UpToDate or ImportOutcome.NoImporter))
            {
                string error = $"{result.Outcome} {result.Error}";
                if (_failures.GetValueOrDefault(result.Path) != error)
                {
                    ++failed;
                    _failures[result.Path] = error;
                    LogError($"Can't import {result.Path}: {error}");
                }
            }
            else
            {
                _failures.Remove(result.Path);
            }
        }
        ReloadOnGpu(results);
        // Prefabs are read again; already placed instances keep what they were made from.
        Prefabs = database.Prefabs();
        if (imported > 0 || failed > 0)
        {
            Status($"{imported} imported" + (failed > 0 ? $", {failed} failed" : ""));
        }
        AssetsChanged?.Invoke();
    }

    /// <summary>Imports one asset again, even if it's up to date; quietly, only a failure is logged.</summary>
    public void Reimport(AssetId id, bool quiet = false)
    {
        if (Database is not { } database || database.Find(id) is null)
        {
            return;
        }
        WaitForImport();
        ImportResult result = database.Import(id, force: true);
        if (result.Outcome != ImportOutcome.Imported)
        {
            Log($"Can't reimport {result.Path}: {result.Outcome} {result.Error}");
        }
        else if (!quiet)
        {
            Log($"Reimported {result.Path}");
        }
        ReloadOnGpu([result]);
        Prefabs = database.Prefabs();
        AssetsChanged?.Invoke();
    }

    /// <summary>
    /// An asset's import settings saved to its sidecar and imported with them
    /// (ADR 0087): the inspector's Apply, and the Collider's reimport button.
    /// Extensions are told (<see cref="AssetSettingsApplied"/>) unless
    /// <paramref name="announce"/> is false: an extension's own (a tileset's,
    /// ADR 0112, is cut by its own grid).
    /// </summary>
    public void ApplyImportSettings(AssetId id, JsonObject settings, bool announce = true)
    {
        if (Database is not { } database || database.Find(id) is not { } entry || !CanChange(entry.Path))
        {
            return;
        }
        WaitForImport();
        JsonObject? before = database.SettingsOf(id);
        try
        {
            database.SetSettings(id, settings);
        }
        catch (Exception exception) when (exception is ArgumentException or System.Text.Json.JsonException)
        {
            Log($"Can't apply {entry.Path}'s import settings: {exception.Message}");
            return;
        }
        Log($"Applied {entry.Path}'s import settings");
        RefreshImportedFirst(() =>
        {
            // Extensions follow (ADR 0139): a texture becoming a sprite opens
            // the Sprite Sheet Editor, to slice it (ADR 0107).
            if (announce && database.Find(id) is { } applied)
            {
                AssetSettingsApplied?.Invoke(applied, before);
            }
        });
    }

    /// <summary>
    /// An asset's import settings applied by the person (the Inspector, a
    /// menu, a drop), with the settings it had before (none for a new one):
    /// for extensions (ADR 0139).
    /// </summary>
    public event Action<AssetEntry, JsonObject?>? AssetSettingsApplied;

    /// <summary>Raises <see cref="AssetSettingsApplied"/> for an asset given its first settings (a dropped image, ADR 0139).</summary>
    internal void AnnounceNewSettings(AssetEntry asset) => AssetSettingsApplied?.Invoke(asset, null);

    // What was imported again, reloaded where it's loaded. Shaders first, so
    // materials reloaded after them are checked against their new types;
    // textures before the materials and models that use them.
    private void ReloadOnGpu(IEnumerable<ImportResult> results)
    {
        if (Database is not { } database)
        {
            return;
        }
        static int Order(string? importer) => importer switch
        {
            "Shader" => 0,
            "Texture" => 1,
            "Material" => 2,
            _ => 3,
        };
        foreach (ImportResult result in results.Where(result => result.Outcome == ImportOutcome.Imported)
                     .OrderBy(result => Order(database.Find(result.Id)?.Importer)))
        {
            // A model's skeleton and clips (its sub-assets), read again by
            // the poses that use them (ADR 0079).
            Crucible.Animation.Api.ReloadAnimationAsset(result.Id);
            foreach (AssetEntry clip in database.SubAssetsOf(result.Id))
            {
                Crucible.Animation.Api.ReloadAnimationAsset(clip.Id);
            }
            // A plugin reloads its own assets' runtime data (Reimported): the
            // Physics plugin a model's collision data (ADR 0086, 0156), the
            // Physics2D plugin a chain's points (ADR 0095, 0159).
            AssetReimported?.Invoke(result.Id);
            GameUI.AssetChanged(result.Id); // the game's UI theme (ADR 0167)
            UILayout.AssetChanged(result.Id); // and its layouts, built again
            UILayoutPreview.AssetReimported(); // and the layout editor's previews
            try
            {
                if (RenderAssets.Reload(result.Id))
                {
                    Log($"Reloaded {result.Path} on the GPU");
                }
            }
            catch (CrucibleException exception)
            {
                Log($"Can't reload {result.Path}: {exception.Status}; the last version stays");
            }
        }
    }

    private void ReimportSelected()
    {
        if (_open.GetValueOrDefault("Assets") is AssetsPanel { SelectedAsset: { } asset })
        {
            ReimportImportedFirst(asset.Id);
        }
    }
}
