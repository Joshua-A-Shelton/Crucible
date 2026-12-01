using System.Text;
using System.Text.Json;
using Crucible.Assets;
using Crucible.Loop;

namespace Crucible.Input;

/// <summary>
/// Input actions in the loop (ADR 0141), in the Input phase after the UI.
/// It loads the game's input asset (the project's <c>Input</c>) once the
/// asset source has it, with the player's own bindings over its defaults,
/// then has the frame's events update the actions. A packaged game keeps a
/// player's bindings in <c>Input.json</c> in their data folder, saved as
/// they change.
/// </summary>
public sealed class InputActionsSystem : GameSystem
{
    private AssetId _loaded;
    private uint _savedVersion;
    private bool _failed;

    public override void Run(FrameContext context)
    {
        AssetId wanted = RuntimeSettings.Current.Input;
        if (wanted != _loaded && !(wanted == _failedId && _failed))
        {
            Load(wanted);
        }
        Api.UpdateActions(context.Events);
        if (!_loaded.IsNone && Api.BindingsVersion() != _savedVersion && PlayerBindingsPath is { } path)
        {
            _savedVersion = Api.BindingsVersion();
            InputBindings.Save(path);
        }
    }

    private AssetId _failedId;

    private void Load(AssetId wanted)
    {
        if (wanted.IsNone)
        {
            Api.LoadActions([]); // none
            _loaded = wanted;
            return;
        }
        if (AssetSource.Read(wanted) is not { } bytes)
        {
            return; // not yet: the asset source isn't installed, or the asset isn't imported
        }
        try
        {
            Api.LoadActions(bytes);
        }
        catch (CrucibleException exception)
        {
            Diagnostics.Log.Error($"Crucible.Input: the input asset {wanted} can't be read ({exception.Status}): reimport it");
            (_failedId, _failed) = (wanted, true);
            return;
        }
        _loaded = wanted;
        _failed = false;
        Diagnostics.Log.Info($"Crucible.Input: {Api.ActionCount()} action{(Api.ActionCount() == 1 ? "" : "s")} loaded");
        if (PlayerBindingsPath is { } path && File.Exists(path))
        {
            InputBindings.Load(path);
        }
        _savedVersion = Api.BindingsVersion();
    }

    /// <summary>
    /// Where a packaged game keeps its player's bindings (ADR 0141): its data
    /// folder's <c>Input.json</c>, beside its log (ADR 0103). Null outside a
    /// package (the editor, a run from a project): bindings changed there
    /// last until it stops.
    /// </summary>
    public static string? PlayerBindingsPath
    {
        get
        {
            if (Hosting.ProjectStartup.OpenedArchive is null || Environment.ProcessPath is not { } process)
            {
                return null;
            }
            string? data = OperatingSystem.IsWindows()
                ? Environment.GetEnvironmentVariable("LOCALAPPDATA")
                : Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg && xdg.StartsWith('/')
                    ? xdg
                    : Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } home
                        ? Path.Combine(home, ".local", "share")
                        : null;
            return data is null ? null : Path.Combine(data, Path.GetFileNameWithoutExtension(process), "Input.json");
        }
    }
}

/// <summary>
/// A player's bindings (ADR 0141), as the actions have them now: each action
/// by name with its bindings, saved and read as JSON.
/// </summary>
public static class InputBindings
{
    /// <summary>The bindings now, as JSON: every action's.</summary>
    public static byte[] ToJson()
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("Actions");
            for (uint i = 1; i <= Api.ActionCount(); ++i)
            {
                InputAction action = new() { Value = i };
                writer.WriteStartArray(Api.ActionName(action));
                for (uint b = 0; b < Api.BindingCount(action); ++b)
                {
                    Binding binding = Api.Binding(action, b);
                    writer.WriteStartObject();
                    writer.WriteString("Source", binding.Source.ToString());
                    writer.WriteNumber("Code", binding.Code);
                    writer.WriteNumber("Modifiers", binding.Modifiers);
                    writer.WriteString("Part", binding.Part.ToString());
                    writer.WriteNumber("DeadZone", binding.DeadZone);
                    writer.WriteNumber("OuterZone", binding.OuterZone);
                    writer.WriteNumber("Threshold", binding.Threshold);
                    writer.WriteNumber("Scale", binding.Scale);
                    writer.WriteBoolean("Invert", binding.Invert);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    /// <summary>
    /// Bindings from JSON over the asset's: each action named keeps exactly
    /// the bindings given; actions the JSON doesn't name, or no longer in the
    /// asset, are left as they are. False if the JSON can't be read.
    /// </summary>
    public static bool FromJson(ReadOnlySpan<byte> json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json.ToArray());
            if (!document.RootElement.TryGetProperty("Actions", out JsonElement actions) ||
                actions.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
            foreach (JsonProperty entry in actions.EnumerateObject())
            {
                InputAction action = Api.Action(entry.Name);
                if (action.Value == 0 || entry.Value.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }
                List<Binding> bindings = [];
                foreach (JsonElement item in entry.Value.EnumerateArray())
                {
                    bindings.Add(new Binding
                    {
                        Source = Enum.Parse<BindingSource>(item.GetProperty("Source").GetString()!),
                        Code = item.GetProperty("Code").GetInt32(),
                        Modifiers = item.GetProperty("Modifiers").GetUInt32(),
                        Part = Enum.Parse<CompositePart>(item.GetProperty("Part").GetString()!),
                        DeadZone = item.GetProperty("DeadZone").GetSingle(),
                        OuterZone = item.GetProperty("OuterZone").GetSingle(),
                        Threshold = item.GetProperty("Threshold").GetSingle(),
                        Scale = item.GetProperty("Scale").GetSingle(),
                        Invert = item.GetProperty("Invert").GetBoolean(),
                    });
                }
                // Exactly those: fewer than the asset's leaves the rest bound to nothing.
                uint count = Math.Max((uint)bindings.Count, Api.BindingCount(action));
                for (uint b = 0; b < count; ++b)
                {
                    Api.SetBinding(action, b, b < bindings.Count ? bindings[(int)b] : default);
                }
            }
            return true;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or ArgumentException
                                              or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    /// <summary>Saves the bindings now to a file (its folder made if need be).</summary>
    public static void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, ToJson());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Log.Warning($"Crucible.Input: the player's bindings can't be saved to {path}: {exception.Message}");
        }
    }

    /// <summary>Reads a file's bindings over the asset's; said in the log if it can't.</summary>
    public static void Load(string path)
    {
        try
        {
            if (!FromJson(File.ReadAllBytes(path)))
            {
                Diagnostics.Log.Warning($"Crucible.Input: the player's bindings in {path} can't be read: the game's are used");
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Log.Warning($"Crucible.Input: the player's bindings in {path} can't be read: {exception.Message}");
        }
    }
}
