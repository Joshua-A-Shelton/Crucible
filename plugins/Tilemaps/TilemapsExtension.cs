using System.Numerics;
using System.Runtime.InteropServices;
using Crucible.Assets;
using Crucible.Binary;
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Scenes;

namespace Crucible.Tilemaps.Editor;

/// <summary>
/// The official plugin Tilemaps (ADR 0123): map mode (ADR 0112) as a
/// workspace, the Palette on its own for a tileset's collision, Create > 2D >
/// Tilemap in the Hierarchy, Create > Tileset… in Assets, tilesets and maps
/// opening from Assets and the Inspector, and the map files following the
/// editor's own Duplicate, rename, and Delete (ADR 0122), a map shown in
/// the preview and as a thumbnail, and a map's tiles drawn again when it's
/// reimported (ADR 0138). Only the editor's public API, so a project that
/// leaves the plugin out loses nothing else.
/// </summary>
public sealed class TilemapsExtension : EditorExtension
{
    internal const string MapWorkspaceId = "Map";
    internal const string PaletteId = "Palette";

    /// <summary>The running plugin's map mode (the checks drive it); null while it isn't running.</summary>
    internal static MapMode? Current { get; private set; }

    private MapMode? _maps;

    public override void Start(EditorContext editor)
    {
        MapMode maps = new(editor);
        _maps = maps;
        Current = maps;
        editor.Workspaces.Add(MapWorkspaceId, "Map", () => new MapWorkspace(maps));
        editor.Panels.Add(PaletteId, "Palette", () => maps.Palette = new PalettePanel(maps));

        // Opening (ADR 0120): a tileset alone in the Palette, a map through
        // the entity that uses it, and map mode from a map's components.
        editor.Assets.AddOpener(PaletteId, "Palette", ["Tileset"], asset => maps.ShowTileset(asset.Id));
        editor.Assets.AddOpener(MapWorkspaceId, "Map", [TilemapImporter.FileExtension], asset => OpenTilemapFile(maps, asset));
        editor.Scene.AddOpener<TilemapLayers>(MapWorkspaceId, "Map", entity => maps.EnterMapMode(entity));
        editor.Scene.AddOpener<Tilemap>(MapWorkspaceId, "Map", entity => maps.EnterMapMode(entity));

        // Making them: a map with its entity (ADR 0108, 0112), a tileset
        // through New Tileset, with the texture clicked if it's one.
        editor.Scene.AddCreate("2D/Tilemap", parent => maps.CreateTilemapEntity(parent));
        editor.Assets.AddCreate("Tileset…", (folder, asset) =>
            maps.OpenTilesetDialog(asset is { Importer: "Texture" } texture ? texture.Id : AssetId.None, folder: folder));

        // A TilemapCollider2D is one of the entity's 2D colliders (ADR 0159):
        // counted by the Physics2D plugin's warnings, and warned of itself.
        Crucible.Physics2D.Physics2D.AddCollider<TilemapCollider2D>();
        editor.Inspector.AddWarning<TilemapCollider2D>((world, entity) =>
            Crucible.Physics2D.Physics2D.CollidersOf(world, entity) is { Count: > 1 } colliders
                ? $"This entity has more than one 2D collider; physics uses the {colliders[0].Name}"
                : null);

        // Map files kept with their entities through the editor's own edits.
        editor.Scene.Duplicated += copies =>
        {
            foreach ((Entity _, Entity copy) in copies)
            {
                maps.CopyTilemaps(copy);
            }
        };
        editor.Scene.Renamed += (entity, _, after) => maps.RenameTilemap(entity, after);
        editor.Scene.Deleting += maps.AskAboutMapFiles;
        editor.Assets.Changed += maps.RaiseAssetsChanged;

        // Its runtime's part of the editor (ADR 0138): maps in the preview and
        // thumbnails, and their tiles read again once reimported.
        editor.Assets.AddPreview("Tilemap", (world, asset) => PreviewMap(editor, world, asset));
        editor.Assets.Reimported += asset => Api.ReloadTilemap(asset);
    }

    public override void Stop()
    {
        _maps?.Map.Close();
        if (Current == _maps)
        {
            Current = null;
        }
        _maps = null;
    }

    // A map's file: map mode on the one entity of the open scene using it;
    // with several, which; with none, said.
    private static void OpenTilemapFile(MapMode maps, AssetEntry asset)
    {
        Entity[] users = maps.HasWorld
            ? [.. SceneTree.Entities(maps.World).Where(entity => maps.World.Has(entity, Components.Of<TilemapLayers>()) &&
                                                                maps.World.Read<TilemapLayers>(entity).Map == asset.Id)]
            : [];
        string name = Path.GetFileName(AssetPaths.WithinRoot(asset.Path));
        if (users.Length == 1)
        {
            maps.EnterMapMode(users[0]);
            return;
        }
        if (users.Length == 0)
        {
            // Not in the open scene: edited on its own (ADR 0135).
            maps.OpenOnItsOwn(asset);
            return;
        }
        maps.Editor.Ask($"Which map uses {name}?", [.. users.Select(maps.LabelOf), "Cancel"], choice =>
        {
            if (choice >= 0 && choice < users.Length && maps.HasLive(users[choice]))
            {
                maps.EnterMapMode(users[choice]);
            }
        });
    }

    // A map in a preview's world: an entity per layer under a root, framed
    // by its painted cells (ADR 0132).
    private static AssetPreview? PreviewMap(EditorContext editor, World world, AssetEntry asset)
    {
        if (editor.Assets.Project?.FileOf(asset.Path) is not { } file || !File.Exists(file))
        {
            return null;
        }
        TilemapData data = TilemapImporter.Read(File.ReadAllBytes(file));
        Entity root = world.CreateEntity();
        world.Set(root, Transform2D.Identity);
        world.Set(root, new TilemapLayers { Map = asset.Id });
        int order = 0;
        foreach (TileLayer layer in data.Layers)
        {
            Entity drawn = world.CreateEntity();
            world.Set(drawn, Transform2D.Identity);
            world.Set(drawn, new Tilemap { Map = asset.Id, Layer = (uint)layer.Id, OrderInLayer = order++ });
            world.SetParent(drawn, root);
        }
        (int X, int Y)[] cells = [.. data.Layers.SelectMany(layer => layer.Cells.Keys)];
        if (cells.Length == 0 || editor.Assets.Database?.ImportedFile(asset.Id) is not { } imported)
        {
            return new AssetPreview(root, Vector3.Zero, Vector3.Zero);
        }
        TilemapInfo info;
        try
        {
            using ImportedFile read = ImportedFile.Open(imported, TilemapImporter.Kind, TilemapImporter.KindVersion);
            info = MemoryMarshal.Read<TilemapInfo>(read.Read(read.Find(Tag.Of("INFO"))));
        }
        catch (Exception exception) when (exception is CrucibleException or IOException or InvalidDataException)
        {
            return new AssetPreview(root, Vector3.Zero, Vector3.Zero);
        }
        int left = cells.Min(cell => cell.X), right = cells.Max(cell => cell.X) + 1;
        int bottom = cells.Min(cell => cell.Y), top = cells.Max(cell => cell.Y) + 1;
        return new AssetPreview(root, new Vector3(left * info.CellWidth, bottom * info.CellHeight, 0),
            new Vector3(right * info.CellWidth, top * info.CellHeight, 0));
    }
}
