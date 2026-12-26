using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Editor;
using Crucible.Scenes;

namespace Crucible.Foliage.Editor;

/// <summary>
/// What the Foliage panel and the brush work on (ADR 0183): the ground (the
/// selected one, or the last), its layers and density map, the brush's
/// settings, and every change to the files, each an undo step. A stroke is
/// painted into the map the runtime has loaded as it goes, and written to
/// the file when it ends. On the editor's public API alone.
/// </summary>
internal sealed class FoliageEditing(EditorContext editor)
{
    public const float SmallestBrush = 0.5f, LargestBrush = 100;
    private const float TexelMeters = 0.5f; // the design's: two texels a meter
    private const int MostTexels = 4096;    // a side; past that, wider texels

    private static readonly JsonSerializerOptions _json =
        new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Dictionary<AssetId, DensityData> _maps = []; // as their files are, and the stroke's as it goes
    private readonly HashSet<AssetId> _behind = [];               // painted while the runtime hadn't them loaded
    private readonly Dictionary<AssetId, HashSet<string>> _unticked = [];
    private AssetId _saving;
    private World? _world;
    private Entity _ground;
    private AssetId _read; // the .crfoliage Layers are from
    private bool _reread = true;
    private DensityStroke? _stroke;
    private AssetId _strokeMap;

    public EditorContext Editor => editor;

    public BrushMode Mode { get; set; }

    public float Size
    {
        get;
        set => field = Math.Clamp(value, SmallestBrush, LargestBrush);
    } = 6;

    public float Strength { get; set => field = Math.Clamp(value, 0.01f, 1); } = 0.5f;

    public float Hardness { get; set => field = Math.Clamp(value, 0, 1); } = 0.5f;

    /// <summary>The ground worked on; none if the scene has none.</summary>
    public Entity Ground => _ground;

    /// <summary>A <c>.crfoliage</c> opened that no ground of the scene uses: its layers alone.</summary>
    public AssetId Alone { get; private set; }

    /// <summary>What grows: the ground's, or the one opened alone.</summary>
    public AssetId Foliage => !Alone.IsNone ? Alone : HasGround ? Cover.Foliage : AssetId.None;

    /// <summary>The ground's density map; none for everywhere.</summary>
    public AssetId Map => Alone.IsNone && HasGround ? Cover.Density : AssetId.None;

    /// <summary>What grows, as its file reads now.</summary>
    public IReadOnlyList<FoliageLayerData> Layers { get; private set; } = [];

    /// <summary>Why the file can't be read; empty if it can.</summary>
    public string Error { get; private set; } = "";

    /// <summary>Goes up when the layers were read again.</summary>
    public int Version { get; private set; }

    public bool IsStroking => _stroke is not null;

    public bool HasGround => _world is { } world && IsGround(world, _ground);

    private GroundCover Cover => _world!.Read<GroundCover>(_ground);

    private static bool IsGround(World world, Entity entity) =>
        !entity.IsNull && world.IsAlive(entity) && world.Has(entity, Components.Of<GroundCover>()) &&
        world.Has(entity, Components.Of<MeshInstance>());

    // -----------------------------------------------------------------------
    // What's worked on
    // -----------------------------------------------------------------------

    /// <summary>The scene's grounds.</summary>
    public static List<Entity> Grounds(World world)
    {
        using Query query = world.CreateQuery([Components.Of<GroundCover>(), Components.Of<MeshInstance>()]);
        Collector collector = new() { Found = [] };
        query.ForEachChunk(ref collector);
        return collector.Found;
    }

    private struct Collector : IChunkJob
    {
        public List<Entity> Found;

        public readonly void Execute(in ChunkView chunk) => Found.AddRange(chunk.Entities);
    }

    /// <summary>Follows the selection and the files: each frame the panel is open, and before the tool acts.</summary>
    public void Refresh()
    {
        if (_stroke is not null)
        {
            return;
        }
        World? world = editor.Scene.World;
        Entity selected = editor.Selection.Selected;
        if (world != _world)
        {
            _world = world;
            _ground = Entity.Null;
        }
        if (world is not null)
        {
            if (selected.Value != _ground.Value && IsGround(world, selected))
            {
                _ground = selected;
                Alone = AssetId.None;
            }
            else if (!IsGround(world, _ground))
            {
                _ground = Grounds(world).FirstOrDefault();
            }
        }
        if (_reread || _read != Foliage)
        {
            _reread = false;
            _read = Foliage;
            ReadLayers();
        }
    }

    /// <summary>A <c>.crfoliage</c> shown: through a ground using it, or alone.</summary>
    public void Open(AssetId foliage)
    {
        Alone = AssetId.None;
        Refresh();
        if (HasGround && Cover.Foliage == foliage)
        {
            return;
        }
        if (_world is { } world && Grounds(world).FirstOrDefault(ground => world.Read<GroundCover>(ground).Foliage == foliage) is { IsNull: false } user)
        {
            Choose(user);
            return;
        }
        Alone = foliage;
        Refresh();
    }

    /// <summary>A ground made the one worked on, and selected.</summary>
    public void Choose(Entity ground)
    {
        editor.Selection.Selected = ground;
        _ground = ground;
        Alone = AssetId.None;
        Refresh();
    }

    public string NameOf(Entity entity) =>
        _world is { } world && world.IsAlive(entity) && world.Has(entity, Components.Of<EntityName>()) &&
        world.GetManaged<EntityName>(entity).Value is { Length: > 0 } name
            ? name
            : "Ground";

    public string FileNameOf(AssetId asset) =>
        editor.Assets.Database?.Find(asset) is { } entry ? Path.GetFileName(AssetPaths.WithinRoot(entry.Path)) : "(missing)";

    private void ReadLayers()
    {
        Layers = [];
        Error = "";
        ++Version;
        if (_read.IsNone)
        {
            return;
        }
        try
        {
            if (FileOf(_read) is not { } file)
            {
                Error = "The foliage file is missing.";
                return;
            }
            Layers = FoliageImporter.Read(File.ReadAllBytes(file));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Error = exception.Message;
        }
    }

    private string? FileOf(AssetId asset) =>
        editor.Assets is { Database: { } database, Project: { } project } && database.Find(asset) is { } entry && File.Exists(project.FileOf(entry.Path))
            ? project.FileOf(entry.Path)
            : null;

    private bool CanWrite(AssetId asset) =>
        editor.Assets.Database?.Find(asset) is { } entry && editor.Assets.CanWrite(entry.Path);

    /// <summary>Whether the layers can be edited: not a plugin's that's read-only.</summary>
    public bool CanEditLayers => Error.Length == 0 && CanWrite(Foliage);

    // -----------------------------------------------------------------------
    // Assets changing
    // -----------------------------------------------------------------------

    /// <summary>An asset imported again: what the runtime has of it is read again, unless a stroke already put it there.</summary>
    public void Reimported(AssetId asset)
    {
        _reread |= asset == _read;
        if (asset == _saving)
        {
            return;
        }
        _maps.Remove(asset);
        _behind.Remove(asset);
        Api.ReloadFoliage(asset);
    }

    /// <summary>Assets were added, moved, or removed.</summary>
    public void AssetsChanged() => _reread = true;

    // -----------------------------------------------------------------------
    // The layers the brush changes
    // -----------------------------------------------------------------------

    public bool IsTicked(string layer) => !(_unticked.TryGetValue(Foliage, out HashSet<string>? off) && off.Contains(layer));

    public void Tick(string layer, bool on)
    {
        if (!_unticked.TryGetValue(Foliage, out HashSet<string>? off))
        {
            _unticked[Foliage] = off = new(StringComparer.Ordinal);
        }
        if (on)
        {
            off.Remove(layer);
        }
        else
        {
            off.Add(layer);
        }
    }

    // -----------------------------------------------------------------------
    // The ground under the pointer
    // -----------------------------------------------------------------------

    /// <summary>The nearest ground along a ray of the world, and where, in its model's X and Z.</summary>
    public (Entity Ground, Vector2 At)? Under(Vector3 origin, Vector3 direction, Entity only = default)
    {
        if (editor.Scene.World is not { } world)
        {
            return null;
        }
        (Entity, Vector2)? nearest = null;
        float distance = float.PositiveInfinity;
        foreach (Entity ground in only.IsNull ? Grounds(world) : [only])
        {
            if (!IsGround(world, ground) || !Matrix4x4.Invert(world.ComputeWorldTransform(ground), out Matrix4x4 inverse))
            {
                continue;
            }
            MeshInstance mesh = world.Read<MeshInstance>(ground);
            GroundHit hit = Api.GroundUnder(mesh.Model, MeshOf(mesh), Vector3.Transform(origin, inverse), Vector3.TransformNormal(direction, inverse));
            if (hit.Hit != 0 && hit.Distance < distance)
            {
                distance = hit.Distance;
                nearest = (ground, new Vector2(hit.Point.X, hit.Point.Z));
            }
        }
        return nearest;
    }

    /// <summary>The world's point on a ground over its model's X and Z; null where there's none.</summary>
    public Vector3? OnGround(Entity ground, Vector2 at)
    {
        if (editor.Scene.World is not { } world || !IsGround(world, ground))
        {
            return null;
        }
        MeshInstance mesh = world.Read<MeshInstance>(ground);
        GroundHit hit = Api.GroundAt(mesh.Model, MeshOf(mesh), at.X, at.Y);
        return hit.Hit != 0 ? Vector3.Transform(hit.Point, world.ComputeWorldTransform(ground)) : null;
    }

    /// <summary>How many meters one of a ground model's units is, along its X and Z.</summary>
    public Vector2 ScaleOf(Entity ground)
    {
        Matrix4x4 m = editor.Scene.World!.ComputeWorldTransform(ground);
        return new Vector2(MathF.Max(new Vector3(m.M11, m.M12, m.M13).Length(), 1e-6f), MathF.Max(new Vector3(m.M31, m.M32, m.M33).Length(), 1e-6f));
    }

    private static uint MeshOf(MeshInstance mesh) => (uint)Math.Max(mesh.Mesh, 0);

    // -----------------------------------------------------------------------
    // Painting
    // -----------------------------------------------------------------------

    /// <summary>A stroke begun on the ground worked on; false, saying why in the status bar, if it can't be.</summary>
    public bool Begin(BrushMode mode, Vector2 at)
    {
        if (!Start(mode))
        {
            return false;
        }
        MoveTo(at);
        return true;
    }

    private bool Start(BrushMode mode)
    {
        Refresh();
        if (!HasGround || Layers.Count == 0)
        {
            editor.Status = Error.Length > 0 ? Error : "This ground has no layers to paint";
            return false;
        }
        if (Map.IsNone)
        {
            editor.Status = "This ground has no density map: Start Full or Start Empty, in the Foliage panel, makes one";
            return false;
        }
        string[] ticked = [.. Layers.Select(layer => layer.Name).Where(IsTicked)];
        if (ticked.Length == 0)
        {
            editor.Status = "Tick a layer in the Foliage panel to paint it";
            return false;
        }
        AssetId map = Map;
        if (!CanWrite(map))
        {
            editor.Status = $"{FileNameOf(map)} can't be changed here";
            return false;
        }
        if (DataOf(map) is not { } data)
        {
            return false;
        }
        _strokeMap = map;
        _stroke = new DensityStroke(data, ticked, mode, new BrushShape(Size, Strength, Hardness), ScaleOf(_ground));
        return true;
    }

    /// <summary>The stroke moved on.</summary>
    public void MoveTo(Vector2 at)
    {
        if (_stroke is { } stroke && stroke.MoveTo(at) is { IsEmpty: false } rect)
        {
            foreach ((string name, byte[] texels, _) in stroke.Layers)
            {
                Show(_strokeMap, name, rect, texels);
            }
        }
    }

    /// <summary>The stroke let go: the file written, and one undo step.</summary>
    public void End()
    {
        if (_stroke is not { } stroke)
        {
            return;
        }
        _stroke = null;
        Record($"{stroke.Mode} Foliage", _strokeMap, stroke.Touched, stroke.Layers);
    }

    /// <summary>The ticked layers grown over the whole ground, or cleared from it.</summary>
    public bool Fill(bool clear)
    {
        if (!Start(clear ? BrushMode.Erase : BrushMode.Paint))
        {
            return false;
        }
        DensityStroke stroke = _stroke!;
        _stroke = null;
        DensityData data = DataOf(_strokeMap)!;
        TexelRect whole = new(0, 0, data.Width, data.Height);
        foreach ((string name, byte[] texels, _) in stroke.Layers)
        {
            Array.Fill(texels, clear ? (byte)0 : (byte)255);
            Show(_strokeMap, name, whole, texels);
        }
        Record(clear ? "Clear Foliage" : "Fill Foliage", _strokeMap, whole, stroke.Layers);
        return true;
    }

    // Into the map the runtime draws from; if it hasn't loaded it, it reads the file once that's written.
    private void Show(AssetId map, string layer, TexelRect rect, byte[] texels)
    {
        DensityRect into = new() { X = (uint)rect.X, Z = (uint)rect.Z, Width = (uint)rect.Width, Height = (uint)rect.Height };
        if (!Api.PaintDensity(map, layer, into, rect.Cut(texels, DataOf(map)!.Width)))
        {
            _behind.Add(map);
        }
    }

    private void Record(string title, AssetId map, TexelRect rect, IEnumerable<(string Name, byte[] Texels, byte[] Before)> layers)
    {
        if (rect.IsEmpty || DataOf(map) is not { } data)
        {
            return;
        }
        List<(string Name, byte[] Before, byte[] After)> changed = [];
        foreach ((string name, byte[] texels, byte[] before) in layers)
        {
            byte[] was = rect.Cut(before, data.Width), now = rect.Cut(texels, data.Width);
            if (!was.AsSpan().SequenceEqual(now))
            {
                changed.Add((name, was, now));
            }
        }
        if (changed.Count > 0)
        {
            Save(map);
            editor.Undo.Push(new PaintStep(this, title, map, data.Width, data.Height, rect, changed));
        }
    }

    /// <summary>A map's data as its file has it, with what's painted since.</summary>
    internal DensityData? DataOf(AssetId map)
    {
        if (_maps.TryGetValue(map, out DensityData? known))
        {
            return known;
        }
        try
        {
            if (FileOf(map) is { } file)
            {
                return _maps[map] = DensityData.Read(File.ReadAllBytes(file));
            }
            editor.Status = "The density map's file is missing";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or CrucibleException)
        {
            editor.LogError($"Can't read {FileNameOf(map)}: {exception.Message}");
        }
        return null;
    }

    // Written and imported. The runtime has it all already, so it needn't
    // read it and place the whole field again, unless it missed some.
    private void Save(AssetId map)
    {
        if (editor.Assets.Project is not { } project || FileOf(map) is not { } file || DataOf(map) is not { } data)
        {
            return;
        }
        try
        {
            File.WriteAllBytes(file, data.ToFile(project.CacheFolder));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CrucibleException)
        {
            editor.LogError($"Can't save {FileNameOf(map)}: {exception.Message}");
            return;
        }
        _saving = _behind.Remove(map) ? AssetId.None : map;
        try
        {
            editor.Assets.Reimport(map);
        }
        finally
        {
            _saving = AssetId.None;
        }
    }

    // A stroke undone or done again: only its rectangle.
    private sealed class PaintStep(FoliageEditing editing, string title, AssetId map, int width, int height, TexelRect rect,
        List<(string Name, byte[] Before, byte[] After)> layers) : UndoStep(title)
    {
        public override bool ChangesScene => false;

        public override void Undo(World world) => Put(layer => layer.Before);

        public override void Redo(World world) => Put(layer => layer.After);

        private void Put(Func<(string Name, byte[] Before, byte[] After), byte[]> which)
        {
            if (editing.DataOf(map) is not { } data || data.Width != width || data.Height != height)
            {
                editing.Editor.LogWarning($"{Title} can't be undone or redone: its density map was replaced since");
                return;
            }
            foreach ((string Name, byte[] Before, byte[] After) layer in layers)
            {
                byte[] texels = data.LayerAdded(layer.Name);
                rect.Paste(which(layer), texels, data.Width);
                editing.Show(map, layer.Name, rect, texels);
            }
            editing.Save(map);
        }
    }

    // -----------------------------------------------------------------------
    // New files
    // -----------------------------------------------------------------------

    /// <summary>A density map made for the ground, every layer everywhere or nowhere, beside the scene.</summary>
    public bool CreateMap(bool full)
    {
        Refresh();
        if (!HasGround || Layers.Count == 0 || _world is not { } world || editor.Assets.Project is not { } project)
        {
            return false;
        }
        MeshInstance mesh = world.Read<MeshInstance>(_ground);
        GroundSurface surface = Api.GroundSurface(mesh.Model, MeshOf(mesh));
        if (surface.Ready == 0)
        {
            editor.Status = "The ground's model is still loading: try again in a moment";
            return false;
        }
        Vector2 scale = ScaleOf(_ground);
        float wide = surface.Max.X - surface.Min.X, deep = surface.Max.Z - surface.Min.Z;
        float texel = MathF.Max(TexelMeters / MathF.Max(scale.X, scale.Y), MathF.Max(MathF.Max(wide, deep) / MostTexels, 1e-6f));
        DensityData map = DensityData.Filled(surface.Min.X, surface.Min.Z, wide, deep, texel, Layers.Select(layer => layer.Name), full ? (byte)255 : (byte)0);
        return Create("New Density Map", DensityImporter.FileExtension, map.ToFile(project.CacheFolder), (cover, id) => cover with { Density = id });
    }

    /// <summary>A <c>.crfoliage</c> with no layers yet made for the ground, beside the scene.</summary>
    public bool CreateFoliage()
    {
        Refresh();
        return HasGround && Create("New Foliage", FoliageImporter.FileExtension, Encoding.UTF8.GetBytes(Empty()), (cover, id) => cover with { Foliage = id });
    }

    /// <summary>The same in a folder of the Assets panel, no ground's yet.</summary>
    public void CreateFoliageIn(string folder) =>
        editor.Assets.Write(FreePath(folder, "New Foliage", FoliageImporter.FileExtension), Encoding.UTF8.GetBytes(Empty()), "Create Foliage");

    private static string Empty() => Format(new JsonObject { ["$guid"] = AssetId.New().ToString(), ["Layers"] = new JsonArray() });

    private bool Create(string title, string extension, byte[] contents, Func<GroundCover, AssetId, GroundCover> assign)
    {
        string? scene = editor.Scene.Path is { } file ? editor.Assets.Project?.AssetPathOf(file) : null;
        string folder = scene is not null ? AssetPaths.FolderOf(scene)
            : editor.Assets.Database?.Find(Foliage) is { } entry ? AssetPaths.FolderOf(entry.Path) : "";
        string path = FreePath(folder, NameOf(_ground), extension);
        editor.Undo.BeginGroup(title);
        try
        {
            if (!editor.Assets.Write(path, contents, title) || editor.Assets.Database?.Find(path) is not { } made)
            {
                return false;
            }
            return editor.Scene.Edit(_ground, assign(Cover, made.Id), title);
        }
        finally
        {
            editor.Undo.EndGroup();
            _reread = true;
        }
    }

    private string FreePath(string folder, string name, string extension)
    {
        string clean = string.Concat(name.Select(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c) ? '_' : c)).Trim(' ', '.');
        clean = clean.Length == 0 ? "Ground" : clean;
        string path = AssetPaths.Join(folder, clean + extension);
        for (int n = 2; editor.Assets.Project is { } project && File.Exists(project.FileOf(path)); ++n)
        {
            path = AssetPaths.Join(folder, $"{clean} {n}{extension}");
        }
        return path;
    }

    // -----------------------------------------------------------------------
    // The layers' file
    // -----------------------------------------------------------------------

    private static string Format(JsonObject root) => root.ToJsonString(_json).ReplaceLineEndings("\n") + "\n";

    /// <summary>
    /// A change to the <c>.crfoliage</c>'s JSON, leaving alone what it
    /// doesn't change: checked, saved, and one undo step; false, saying why,
    /// if it can't be.
    /// </summary>
    public bool Change(string title, Action<JsonArray> change)
    {
        if (!CanEditLayers || FileOf(Foliage) is not { } file || editor.Assets.Database?.Find(Foliage) is not { } entry)
        {
            return false;
        }
        try
        {
            if (JsonNode.Parse(File.ReadAllBytes(file)) is not JsonObject root || root["Layers"] is not JsonArray layers)
            {
                return false;
            }
            change(layers);
            string text = Format(root);
            FoliageImporter.Read(Encoding.UTF8.GetBytes(text));
            bool written = editor.Assets.WriteText(entry.Path, text, title);
            _reread = true;
            Refresh();
            return written;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            editor.Status = exception.Message;
            return false;
        }
    }

    /// <summary>One of a layer's values ("Density", or "Clumps/Size"); null takes it out of the file, for its default.</summary>
    public bool Set(int layer, string key, JsonNode? value) =>
        Change($"Edit {Spaced(key[(key.IndexOf('/') + 1)..])}", layers =>
        {
            JsonObject into = layers[layer]!.AsObject();
            if (key.Split('/') is [string group, string within])
            {
                if (into[group] is not JsonObject inner)
                {
                    into[group] = inner = [];
                }
                (into, key) = (inner, within);
            }
            if (value is null)
            {
                into.Remove(key);
                return;
            }
            into[key] = value;
            // The other end of the range moves along, rather than the file being refused.
            if (key is "MinScale" or "MaxScale")
            {
                float set = value.GetValue<float>();
                bool least = key == "MinScale";
                if (least ? Layers[layer].MaxScale < set : Layers[layer].MinScale > set)
                {
                    into[least ? "MaxScale" : "MinScale"] = set;
                }
            }
        });

    // "CastShadows" as "Cast Shadows".
    private static string Spaced(string key) =>
        string.Concat(key.Select((c, i) => i > 0 && char.IsUpper(c) ? $" {c}" : c.ToString()));

    /// <summary>A layer added after the others, of a model, named after its file.</summary>
    public bool AddLayer(AssetId model)
    {
        string name = FreeName(Path.GetFileNameWithoutExtension(FileNameOf(model)));
        return Change("Add Layer", layers => layers.Add((JsonNode)new JsonObject { ["Name"] = name, ["Model"] = model.ToString() }));
    }

    private string FreeName(string wanted)
    {
        string name = wanted;
        for (int n = 2; Layers.Any(layer => layer.Name == name); ++n)
        {
            name = $"{wanted} {n}";
        }
        return name;
    }

    /// <summary>
    /// A layer deleted, and what was painted of it in every density map of
    /// the grounds growing it, whatever their scene. One undo step.
    /// </summary>
    public bool DeleteLayer(int layer)
    {
        if (layer < 0 || layer >= Layers.Count)
        {
            return false;
        }
        string name = Layers[layer].Name;
        return ChangeWithMaps("Delete Layer", layers =>
        {
            // One without a name has its place's, which is about to change.
            for (int i = 0; i < layers.Count; ++i)
            {
                layers[i]!["Name"] ??= Layers[i].Name;
            }
            layers.RemoveAt(layer);
        }, name, null);
    }

    /// <summary>
    /// A layer renamed, in every density map of the grounds growing it too,
    /// whatever their scene: they know it by its name. One undo step.
    /// </summary>
    public bool RenameLayer(int layer, string name)
    {
        name = name.Trim();
        if (layer < 0 || layer >= Layers.Count || name.Length == 0 || Layers[layer].Name == name)
        {
            return false;
        }
        if (Layers.Any(other => other.Name == name))
        {
            editor.Status = $"There's a layer named {name} already";
            return false;
        }
        string before = Layers[layer].Name;
        bool ticked = IsTicked(before);
        if (!ChangeWithMaps("Rename Layer", layers => layers[layer]!["Name"] = name, before, name))
        {
            return false;
        }
        Tick(name, ticked);
        return true;
    }

    // The layers' file changed, and a layer's painting with it: renamed, or
    // gone if `after` is null.
    private bool ChangeWithMaps(string title, Action<JsonArray> change, string before, string? after)
    {
        AssetId foliage = Foliage;
        editor.Undo.BeginGroup(title);
        try
        {
            if (!Change(title, change))
            {
                return false;
            }
            foreach (AssetId map in MapsWith(foliage))
            {
                ChangeIn(map, before, after, title);
            }
            return true;
        }
        finally
        {
            editor.Undo.EndGroup();
        }
    }

    // The density maps of every ground growing it: the open scene's as they
    // are, saved or not, and the project's other scenes' and prefabs'.
    private HashSet<AssetId> MapsWith(AssetId foliage)
    {
        HashSet<AssetId> maps = [];
        void Find(World world)
        {
            foreach (Entity ground in Grounds(world))
            {
                if (world.Read<GroundCover>(ground) is { Density.IsNone: false } cover && cover.Foliage == foliage)
                {
                    maps.Add(cover.Density);
                }
            }
        }
        if (_world is { } open)
        {
            Find(open);
        }
        if (editor.Assets.Database is not { } database)
        {
            return maps;
        }
        PrefabLibrary prefabs = database.Prefabs();
        foreach ((AssetEntry entry, byte[] saved) in ScenesWith(foliage, database))
        {
            try
            {
                // Loaded, so a prefab's instances have what they change.
                using World world = new();
                Scene.Load(world, saved, prefabs: prefabs);
                Find(world);
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or CrucibleException)
            {
                editor.LogError($"{entry.Path} can't be read, so its density maps stay as they are: {exception.Message}");
            }
        }
        return maps;
    }

    // The scenes and prefabs that name an asset, or a prefab that does.
    private List<(AssetEntry Entry, byte[] Saved)> ScenesWith(AssetId asset, AssetDatabase database)
    {
        List<(AssetEntry Entry, byte[] Saved)> others = [], found = [];
        foreach (AssetEntry entry in database.Assets)
        {
            if ((entry.Path.EndsWith(Scene.Extension, StringComparison.OrdinalIgnoreCase) ||
                 entry.Path.EndsWith(Prefab.Extension, StringComparison.OrdinalIgnoreCase)) && FileOf(entry.Id) is { } file)
            {
                try
                {
                    others.Add((entry, File.ReadAllBytes(file)));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    editor.LogError($"{entry.Path} can't be read, so its density maps stay as they are: {exception.Message}");
                }
            }
        }
        Queue<AssetId> named = new([asset]);
        while (named.TryDequeue(out AssetId id))
        {
            byte[] text = Encoding.UTF8.GetBytes(id.ToString());
            for (int i = others.Count - 1; i >= 0; --i)
            {
                if (others[i].Saved.AsSpan().IndexOf(text) >= 0)
                {
                    named.Enqueue(others[i].Entry.Id);
                    found.Add(others[i]);
                    others.RemoveAt(i);
                }
            }
        }
        return found;
    }

    private void ChangeIn(AssetId map, string before, string? after, string title)
    {
        if (!CanWrite(map) || DataOf(map) is not { } data || data.Layer(before) is null || editor.Assets.Project is not { } project)
        {
            return;
        }
        // What a layer of the new name once painted gives way to it.
        List<(string, byte[])> layers = after is null
            ? [.. data.Layers.Where(layer => layer.Name != before)]
            : [.. data.Layers.Where(layer => layer.Name != after).Select(layer => (layer.Name == before ? after : layer.Name, layer.Texels))];
        DensityData changed = new()
        {
            OriginX = data.OriginX,
            OriginZ = data.OriginZ,
            TexelSize = data.TexelSize,
            Width = data.Width,
            Height = data.Height,
            Layers = layers,
        };
        editor.Assets.Write(editor.Assets.Database!.Find(map)!.Path, changed.ToFile(project.CacheFolder), title);
    }
}
