using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Editor;

/// <summary>
/// Keeps everything on its own sorting layer once the project's list
/// changes order (ADR 0186): scenes and prefabs hold a layer as its place in
/// the list. In files only the numbers change, so nothing else in them does;
/// a component saved by an older version of its code is written as it is now.
/// One going back (<see cref="Back"/>) knows what was on a deleted layer.
/// </summary>
internal sealed class SortingLayerRewrite
{
    private const string UnknownName = "SortingLayer"; // what a component whose code is missing calls one

    private readonly int[] _to;
    private readonly int _gone;                                  // the layer deleted (or brought back); -1 for none
    private readonly HashSet<(object, string)> _wereOnGone;      // where, by what they're in
    private readonly bool _isBack;
    private readonly int _heir = -1;                             // where the deleted one's went, going back
    private World? _scratch;                                     // where components are read as their code reads them

    private SortingLayerRewrite(int[] to, int gone, HashSet<(object, string)> wereOnGone, bool isBack, int heir)
    {
        _to = to;
        _gone = gone;
        _wereOnGone = wereOnGone;
        _isBack = isBack;
        _heir = heir;
    }

    /// <summary>A layer moved from one place to another, of <paramref name="count"/>.</summary>
    public static SortingLayerRewrite Move(int count, int from, int to)
    {
        List<int> order = [.. Enumerable.Range(0, count)];
        order.RemoveAt(from);
        order.Insert(to, from);
        return new SortingLayerRewrite([.. Enumerable.Range(0, count).Select(layer => order.IndexOf(layer))], -1, [], false, -1);
    }

    /// <summary>A layer deleted; what's on it goes to <paramref name="heir"/>, a place in the list without it.</summary>
    public static SortingLayerRewrite Delete(int count, int gone, int heir) =>
        new([.. Enumerable.Range(0, count).Select(layer => layer == gone ? heir : layer > gone ? layer - 1 : layer)], gone, [], false, heir);

    /// <summary>The layer a deleted one's went to, by name.</summary>
    public string HeirName { get; set; } = "";

    /// <summary>The deleted layer back at a place, and all that was on it, now on <paramref name="heir"/>.</summary>
    public SortingLayerRewrite Back(int count, int at, int heir) =>
        new([.. Enumerable.Range(0, count).Select(layer => layer >= at ? layer + 1 : layer)], at, _wereOnGone, true, heir);

    private uint Map(object scope, string at, uint layer)
    {
        if (_isBack)
        {
            if (layer == _heir && _wereOnGone.Contains((scope, at)))
            {
                return (uint)_gone;
            }
        }
        else if (layer == _gone)
        {
            _wereOnGone.Add((scope, at));
        }
        return layer < _to.Length ? (uint)_to[layer] : layer;
    }

    // -----------------------------------------------------------------------
    // Scene and prefab files
    // -----------------------------------------------------------------------

    // A layer's number in a component's JSON: which, and its bytes.
    private readonly record struct Found(string Path, uint Layer, int Start, int Length);

    /// <summary>
    /// A scene or prefab file's contents with its layers changed; the same
    /// array if there's nothing to. <paramref name="scope"/> is what they're
    /// remembered under. Adds the entities on the deleted layer to
    /// <paramref name="onGone"/>. Throws <see cref="JsonException"/> for a
    /// damaged one.
    /// </summary>
    public byte[] InFile(object scope, byte[] file, HashSet<string>? onGone = null)
    {
        SceneFile.Parse(file); // whole and readable, or it's left alone
        List<(int Start, int Length, byte[] With)> edits = [];
        Utf8JsonReader reader = new(file);
        reader.Read();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            bool entities = reader.ValueTextEquals("Entities"u8);
            reader.Read();
            if (entities)
            {
                ReadEntities(ref reader);
            }
            else
            {
                reader.Skip();
            }
        }
        return Splice(file, edits);

        void ReadEntities(ref Utf8JsonReader reader)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                ReadEntity(ref reader);
            }
        }

        void ReadEntity(ref Utf8JsonReader reader)
        {
            string id = IdOf(reader);
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.ValueTextEquals("Components"u8))
                {
                    reader.Read();
                    ReadComponents(ref reader, id, isOverride: false);
                }
                else if (reader.ValueTextEquals("Children"u8))
                {
                    reader.Read();
                    ReadEntities(ref reader);
                }
                else if (reader.ValueTextEquals("Overrides"u8))
                {
                    reader.Read();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        string target = id + ":" + reader.GetString();
                        reader.Read();
                        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                        {
                            bool components = reader.ValueTextEquals("Components"u8);
                            reader.Read();
                            if (components)
                            {
                                ReadComponents(ref reader, target, isOverride: true);
                            }
                            else
                            {
                                reader.Skip();
                            }
                        }
                    }
                }
                else if (reader.ValueTextEquals("AddedChildren"u8))
                {
                    reader.Read();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        reader.Read();
                        ReadEntities(ref reader);
                    }
                }
                else
                {
                    reader.Read();
                    reader.Skip();
                }
            }
        }

        void ReadComponents(ref Utf8JsonReader reader, string entity, bool isOverride)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string name = reader.GetString()!;
                reader.Read();
                int start = (int)reader.TokenStartIndex;
                reader.Skip();
                Component(scope, entity, name, file, start, (int)reader.BytesConsumed - start, isOverride, edits, onGone);
            }
        }
    }

    private void Component(object scope, string entity, string name, byte[] file, int start, int length, bool isOverride,
        List<(int, int, byte[])> edits, HashSet<string>? onGone)
    {
        ReadOnlySpan<byte> json = file.AsSpan(start, length);
        SavedComponent? saved = SavedComponents.Find(name);
        if (saved is not null && !Holds(saved.Fields))
        {
            return;
        }
        List<Found> found = Find(json, saved?.Fields);
        if (saved is not null && !isOverride)
        {
            // As its code reads it: a field left out, one it renamed since,
            // or an older version's.
            byte[] now = AsRead(saved, json, indented: false);
            List<Found> read = Find(now, saved.Fields);
            if (!read.Select(one => (one.Path, one.Layer)).SequenceEqual(found.Select(one => (one.Path, one.Layer))))
            {
                List<(int, int, byte[])> inside = [];
                Change(read, 0, inside);
                byte[] changed = Splice(now, inside);
                if (changed != now)
                {
                    edits.Add((start, length, Indented(AsRead(saved, changed, indented: true), file, start)));
                }
                return;
            }
        }
        else if (saved is not null)
        {
            found = [.. found, .. FormerlyNamed(saved, json)];
            found.Sort((a, b) => a.Start.CompareTo(b.Start));
        }
        Change(found, start, edits);

        void Change(List<Found> layers, int offset, List<(int, int, byte[])> into)
        {
            foreach (Found one in layers)
            {
                uint to = Map(scope, $"{entity}|{name}|{one.Path}", one.Layer);
                if (!_isBack && one.Layer == _gone)
                {
                    onGone?.Add(entity);
                }
                if (to != one.Layer)
                {
                    into.Add((offset + one.Start, one.Length, Encoding.UTF8.GetBytes(to.ToString(CultureInfo.InvariantCulture))));
                }
            }
        }
    }

    // An override's fields its component has renamed since: read over one
    // whose layer is another, they're a layer's if they change it.
    private List<Found> FormerlyNamed(SavedComponent saved, ReadOnlySpan<byte> json)
    {
        List<Found> found = [];
        JsonNode? version = (JsonNode.Parse(json) as JsonObject)?[JsonValues.VersionProperty];
        Utf8JsonReader reader = new(json);
        reader.Read();
        while (reader.TokenType != JsonTokenType.Null && reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString()!;
            reader.Read();
            if (reader.TokenType == JsonTokenType.Number && name != JsonValues.VersionProperty && saved.Fields.All(field => field.Name != name) && reader.TryGetUInt32(out uint layer))
            {
                (int start, int length) = ((int)reader.TokenStartIndex, (int)(reader.BytesConsumed - reader.TokenStartIndex));
                List<Found> with = Read(layer), without = Read(layer == 0 ? 1u : 0);
                for (int i = 0; i < Math.Min(with.Count, without.Count); ++i)
                {
                    if (with[i].Path == without[i].Path && with[i].Layer != without[i].Layer)
                    {
                        found.Add(new Found(with[i].Path, layer, start, length));
                    }
                }
            }
            reader.Skip();

            List<Found> Read(uint value)
            {
                JsonObject alone = new() { [name] = value };
                if (version is not null)
                {
                    alone.Insert(0, JsonValues.VersionProperty, version.DeepClone());
                }
                return Find(AsRead(saved, ComponentDiff.ToBytes(alone), indented: false), saved.Fields);
            }
        }
        return found;
    }

    // -----------------------------------------------------------------------
    // Open scenes and prefabs, and undo steps
    // -----------------------------------------------------------------------

    /// <summary>An open scene's or prefab's entities, with what's unsaved.</summary>
    public void InWorld(object scope, World world)
    {
        SavedComponent[] known = [.. SavedComponents.All().Where(saved => Holds(saved.Fields))];
        SceneIds ids = SceneIds.Of(world);
        using EntityReferences.Scope references = EntityReferences.Use(ids);
        foreach (Entity entity in ids.Entities.ToArray())
        {
            ids.TryToScene(entity, out ulong id);
            string at = id.ToString("x16", CultureInfo.InvariantCulture);
            foreach (SavedComponent saved in known.Where(saved => world.Has(entity, saved.Id)))
            {
                JsonNode? value = ComponentDiff.ToNode(saved, world, entity);
                JsonNode? changed = InComponent(scope, at, saved.Name, value);
                if (changed != value)
                {
                    Utf8JsonReader reader = new(ComponentDiff.ToBytes(changed));
                    reader.Read();
                    saved.Read(ref reader, world, entity);
                }
            }
            foreach ((string name, JsonNode? value) in (KeyValuePair<string, JsonNode?>[])[.. UnregisteredComponents.Of(world, entity) ?? []])
            {
                JsonNode? changed = InComponent(scope, at, name, value);
                if (changed != value)
                {
                    UnregisteredComponents.Set(world, entity, name, changed);
                }
            }
        }
    }

    /// <summary>A component's whole value as an undo step keeps it; the same one if nothing in it changes.</summary>
    public JsonNode? InComponent(object scope, string entity, string name, JsonNode? value)
    {
        SavedComponent? saved = SavedComponents.Find(name);
        return saved is not null && !Holds(saved.Fields) ? value : InValue(scope, $"{entity}|{name}|", value, saved?.Fields);
    }

    /// <summary>A section of Project Settings' values, by its fields if its code is there; the same ones if nothing in them changes.</summary>
    public JsonNode? InSettings(string section, JsonObject values, IReadOnlyList<SerializedField>? fields) =>
        InValue("settings", $"{section}|", values, fields);

    private JsonNode? InValue(object scope, string at, JsonNode? value, IReadOnlyList<SerializedField>? fields)
    {
        if (value is null)
        {
            return value;
        }
        byte[] json = ComponentDiff.ToBytes(value);
        List<(int, int, byte[])> edits = [];
        foreach (Found one in Find(json, fields))
        {
            uint to = Map(scope, at + one.Path, one.Layer);
            if (to != one.Layer)
            {
                edits.Add((one.Start, one.Length, Encoding.UTF8.GetBytes(to.ToString(CultureInfo.InvariantCulture))));
            }
        }
        return edits.Count > 0 ? JsonNode.Parse(Splice(json, edits)) : value;
    }

    /// <summary>As <see cref="InFile"/>, of what an undo step or the clipboard keeps: one that can't be read stays as it is.</summary>
    public byte[]? InKept(object scope, byte[]? file)
    {
        try
        {
            return file is null ? null : InFile(scope, file);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return file;
        }
    }

    // -----------------------------------------------------------------------
    // A component's JSON
    // -----------------------------------------------------------------------

    // Whether a type has a sorting layer anywhere in it.
    private static bool Holds(IReadOnlyList<SerializedField> fields, List<IReadOnlyList<SerializedField>>? within = null)
    {
        within ??= [];
        if (within.Contains(fields))
        {
            return false; // it holds itself
        }
        within.Add(fields);
        return fields.Any(field =>
        {
            for (SerializedField? at = field; at is not null; at = at.Element)
            {
                if (at.IsSortingLayer || (at.Kind == FieldKind.Serialized && Holds(at.Fields, within)))
                {
                    return true;
                }
            }
            return false;
        });
    }

    // Every layer in a component's JSON, in order: by its fields' hint, or
    // by name with no fields to go by.
    private static List<Found> Find(ReadOnlySpan<byte> json, IReadOnlyList<SerializedField>? fields)
    {
        List<Found> found = [];
        Utf8JsonReader reader = new(json);
        reader.Read();
        Object(ref reader, fields, "", found);
        return found;
    }

    private static void Object(ref Utf8JsonReader reader, IReadOnlyList<SerializedField>? fields, string path, List<Found> found)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return;
        }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString()!;
            reader.Read();
            SerializedField? field = fields?.FirstOrDefault(each => each.Name == name);
            if (fields is not null && field is null)
            {
                reader.Skip();
                continue;
            }
            Value(ref reader, field, field?.IsSortingLayer ?? name == UnknownName, $"{path}/{name}", found);
        }
    }

    private static void Value(ref Utf8JsonReader reader, SerializedField? field, bool isLayer, string path, List<Found> found)
    {
        while (field?.Kind == FieldKind.Nullable)
        {
            field = field.Element;
        }
        switch (reader.TokenType)
        {
            case JsonTokenType.Number when isLayer && reader.TryGetUInt32(out uint layer):
                found.Add(new Found(path, layer, (int)reader.TokenStartIndex, (int)(reader.BytesConsumed - reader.TokenStartIndex)));
                break;
            case JsonTokenType.StartArray:
                for (int i = 0; reader.Read() && reader.TokenType != JsonTokenType.EndArray; ++i)
                {
                    Value(ref reader, field?.Element, isLayer, $"{path}/{i}", found);
                }
                break;
            case JsonTokenType.StartObject when field?.Kind == FieldKind.Dictionary:
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    string key = reader.GetString()!;
                    reader.Read();
                    Value(ref reader, field.Element, isLayer || field.Element?.IsSortingLayer == true, $"{path}/{key}", found);
                }
                break;
            case JsonTokenType.StartObject:
                Object(ref reader, field?.Fields, path, found);
                break;
        }
    }

    // A component read by its code and written again, its references left as they are.
    private byte[] AsRead(SavedComponent saved, ReadOnlySpan<byte> json, bool indented)
    {
        _scratch ??= new World();
        Entity entity = _scratch.CreateEntity();
        Utf8JsonReader reader = new(json);
        reader.Read();
        ArrayBufferWriter<byte> buffer = new();
        using (EntityReferences.Use(SameReferences.Instance))
        {
            saved.Read(ref reader, _scratch, entity);
            using Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = indented, IndentSize = 2, NewLine = "\n" });
            saved.Write(writer, _scratch, entity);
        }
        _scratch.Destroy(entity);
        return buffer.WrittenSpan.ToArray();
    }

    private sealed class SameReferences : IEntityMap
    {
        public static readonly SameReferences Instance = new();

        public bool TryToScene(Entity entity, out ulong sceneId)
        {
            sceneId = entity.Value;
            return true;
        }

        public Entity ToWorld(ulong sceneId) => new() { Value = sceneId };
    }

    // As deep as the line it goes on.
    private static byte[] Indented(byte[] json, byte[] file, int at)
    {
        int line = Array.LastIndexOf(file, (byte)'\n', Math.Max(at - 1, 0)) + 1, indent = line;
        while (indent < file.Length && file[indent] == ' ')
        {
            ++indent;
        }
        return Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(json).Replace("\n", "\n" + new string(' ', indent - line), StringComparison.Ordinal));
    }

    private static byte[] Splice(byte[] json, List<(int Start, int Length, byte[] With)> edits)
    {
        if (edits.Count == 0)
        {
            return json;
        }
        ArrayBufferWriter<byte> buffer = new(json.Length + 64);
        int from = 0;
        foreach ((int start, int length, byte[] with) in edits)
        {
            buffer.Write(json.AsSpan(from, start - from));
            buffer.Write(with);
            from = start + length;
        }
        buffer.Write(json.AsSpan(from));
        return buffer.WrittenSpan.ToArray();
    }

    private static string IdOf(Utf8JsonReader reader)
    {
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            bool id = reader.ValueTextEquals("Id"u8);
            reader.Read();
            if (id)
            {
                return reader.GetString() ?? "";
            }
            reader.Skip();
        }
        return "";
    }

    /// <summary>Lets go of what it read components with.</summary>
    public void Done()
    {
        _scratch?.Dispose();
        _scratch = null;
    }
}
