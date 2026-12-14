using System.Text;
using System.Text.Json;

namespace Crucible.UI;

/// <summary>
/// One element of a <c>.crui</c> file (ADR 0167), as written: what the
/// runtime builds from and the layout editor edits.
/// <code>
/// {
///   "Type": "AnchorPanel",
///   "Children": [
///     { "Type": "StackPanel", "Name": "Menu", "Classes": ["panel"], "Spacing": 10,
///       "Anchors": "Center", "Width": 300,
///       "Children": [ { "Type": "Button", "Name": "Play", "Text": "Play" } ] }
///   ]
/// }
/// </code>
/// <c>Type</c>, <c>Name</c>, <c>Classes</c>, and <c>Children</c> are the
/// element's own; every other key is a property, set as code sets it.
/// </summary>
internal sealed class UILayoutNode
{
    public string Type = "";
    public string Name = "";
    public List<string> Classes = [];

    /// <summary>Its properties in the file's order; values are JSON as themes write them.</summary>
    public List<KeyValuePair<string, JsonElement>> Properties = [];

    public List<UILayoutNode> Children = [];

    /// <summary>Reads a file; throws InvalidDataException saying where, if it's wrong.</summary>
    public static UILayoutNode Parse(ReadOnlySpan<byte> utf8Json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json.ToArray(), new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
            });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"the layout isn't JSON: {exception.Message}");
        }
        using (document)
        {
            return Read(document.RootElement, "the top element");
        }
    }

    private static UILayoutNode Read(JsonElement element, string where)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{where} isn't an object");
        }
        UILayoutNode node = new();
        foreach (JsonProperty property in element.EnumerateObject())
        {
            switch (property.Name)
            {
                case "Type":
                    node.Type = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : "";
                    break;
                case "Name":
                    node.Name = property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString()!
                        : throw new InvalidDataException($"{where}'s Name isn't text");
                    break;
                case "Classes":
                    if (property.Value.ValueKind != JsonValueKind.Array ||
                        property.Value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
                    {
                        throw new InvalidDataException($"{where}'s Classes isn't a list of text");
                    }
                    node.Classes = [.. property.Value.EnumerateArray().Select(item => item.GetString()!)];
                    break;
                case "Children":
                    break;
                default:
                    node.Properties.Add(new(property.Name, property.Value.Clone()));
                    break;
            }
        }
        if (node.Type.Length == 0)
        {
            throw new InvalidDataException($"{where} has no Type");
        }
        string self = node.Name.Length > 0 ? node.Name : where;
        if (element.TryGetProperty("Children", out JsonElement children))
        {
            if (children.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException($"{self}'s Children isn't a list");
            }
            int i = 0;
            foreach (JsonElement child in children.EnumerateArray())
            {
                node.Children.Add(Read(child, $"{self} > child {++i}"));
            }
        }
        return node;
    }

    /// <summary>The file's text, indented two spaces, keys in a fixed order.</summary>
    public string Write()
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true }))
        {
            Write(writer);
        }
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteString("Type", Type);
        if (Name.Length > 0)
        {
            writer.WriteString("Name", Name);
        }
        if (Classes.Count > 0)
        {
            writer.WriteStartArray("Classes");
            foreach (string name in Classes)
            {
                writer.WriteStringValue(name);
            }
            writer.WriteEndArray();
        }
        foreach ((string name, JsonElement value) in Properties)
        {
            writer.WritePropertyName(name);
            value.WriteTo(writer);
        }
        if (Children.Count > 0)
        {
            writer.WriteStartArray("Children");
            foreach (UILayoutNode child in Children)
            {
                child.Write(writer);
            }
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }

    /// <summary>A copy, all the way down (the editor's undo).</summary>
    public UILayoutNode Clone() => new()
    {
        Type = Type,
        Name = Name,
        Classes = [.. Classes],
        Properties = [.. Properties],
        Children = [.. Children.Select(child => child.Clone())],
    };

    /// <summary>A property's value, or null when it isn't set.</summary>
    public JsonElement? Get(string name)
    {
        foreach ((string key, JsonElement value) in Properties)
        {
            if (key == name)
            {
                return value;
            }
        }
        return null;
    }

    /// <summary>Sets a property (kept in place if it was set), or removes it with null.</summary>
    public void Set(string name, JsonElement? value)
    {
        int at = Properties.FindIndex(property => property.Key == name);
        if (value is not { } set)
        {
            if (at >= 0)
            {
                Properties.RemoveAt(at);
            }
            return;
        }
        if (at >= 0)
        {
            Properties[at] = new(name, set.Clone());
        }
        else
        {
            Properties.Add(new(name, set.Clone()));
        }
    }

    /// <summary>Every node in the tree, depth first, with its parent.</summary>
    public IEnumerable<(UILayoutNode Node, UILayoutNode? Parent)> Walk(UILayoutNode? parent = null)
    {
        yield return (this, parent);
        foreach (UILayoutNode child in Children)
        {
            foreach ((UILayoutNode, UILayoutNode?) each in child.Walk(this))
            {
                yield return each;
            }
        }
    }

    /// <summary>The asset IDs its properties name (textures, fonts): what cooking must pack with it.</summary>
    public IEnumerable<Assets.AssetId> References() =>
        Walk().SelectMany(each => each.Node.Properties)
            .Where(property => property.Value.ValueKind == JsonValueKind.String && property.Key is "Texture" or "Font")
            .Select(property => Assets.AssetId.TryParse(property.Value.GetString(), out Assets.AssetId id) ? id : Assets.AssetId.None)
            .Where(id => !id.IsNone);
}
