using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Assets.Importers;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// Authored materials made in the editor (ADR 0170): Create > Material in
/// the Assets panel, listing the project's material types, and Create
/// Material on a material shader. The new file names the shader and type
/// and nothing else, so every parameter starts at the shader's default; the
/// Inspector (<see cref="MaterialSection"/>) edits it.
/// </summary>
internal sealed partial class Shell
{
    /// <summary>Every material type the project's imported shaders declare, by the shader's path, then in the shader's order.</summary>
    internal IReadOnlyList<(AssetEntry Shader, string Type)> MaterialTypeChoices()
    {
        if (Database is not { } database)
        {
            return [];
        }
        return
        [
            .. database.Assets.Where(asset => database.KindOf(asset.Id) == ShaderImporter.FileExtension)
                .SelectMany(asset => database.MaterialTypesOf(asset.Id).Select(type => (asset, type.Name))),
        ];
    }

    /// <summary>
    /// Whether a material's type is a sprite material (ADR 0171), by its
    /// file's shader and type; false when it can't be told.
    /// </summary>
    internal bool IsSpriteMaterial(AssetId material)
    {
        if (Database is not { } database || Project is not { } project || database.Find(material) is not { } entry)
        {
            return false;
        }
        try
        {
            if (JsonNode.Parse(File.ReadAllText(project.FileOf(entry.Path))) is not JsonObject document ||
                !AssetId.TryParse(document["Shader"]?.GetValue<string>(), out AssetId shader))
            {
                return false;
            }
            string? type = document["Type"]?.GetValue<string>();
            return database.MaterialTypesOf(shader).FirstOrDefault(each => each.Name == type)?.Kind == MaterialKind.Sprite;
        }
        catch (Exception exception) when (exception is IOException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// A material of a shader's type made in <paramref name="folder"/>,
    /// "New Material.crmaterial" or the next free name, as one undo step.
    /// Its path; null if it can't be made.
    /// </summary>
    internal string? CreateMaterial(string folder, AssetId shader, string type)
    {
        if (Project is not { } project)
        {
            return null;
        }
        string path = FreePath(project, folder, "New Material" + MaterialImporter.FileExtension);
        JsonObject material = new()
        {
            ["$guid"] = AssetId.New().ToString(),
            ["Shader"] = shader.ToString(),
            ["Type"] = type,
        };
        string text = material.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
        return WriteExtensionFile(path, Encoding.UTF8.GetBytes(text), "Create Material") ? path : null;
    }

    /// <summary>
    /// Create's Material submenu: an item for each of the project's material
    /// types, "Brick (Bricks.slang)", or a note that there are none.
    /// </summary>
    internal Menu MaterialCreateMenu(Action<AssetId, string> create)
    {
        Menu menu = new();
        IReadOnlyList<(AssetEntry Shader, string Type)> choices = MaterialTypeChoices();
        foreach ((AssetEntry shader, string type) in choices)
        {
            AssetId id = shader.Id;
            menu.Add($"{type} ({Path.GetFileName(shader.Path)})", () => create(id, type));
        }
        if (choices.Count == 0)
        {
            MenuItem none = menu.Add("No material shaders", () => { });
            none.State |= UIState.Disabled;
        }
        return menu;
    }

    /// <summary>
    /// A material shader's Create Material (ADR 0170): one item for a shader
    /// with one material type, a submenu of them for more; nothing for a
    /// shader that declares none.
    /// </summary>
    internal void AddCreateMaterialItem(Menu menu, AssetEntry shader, Action<AssetId, string> create)
    {
        if (Database is not { } database || database.KindOf(shader.Id) != ShaderImporter.FileExtension)
        {
            return;
        }
        IReadOnlyList<MaterialTypes.Type> types = database.MaterialTypesOf(shader.Id);
        if (types.Count == 1)
        {
            string type = types[0].Name;
            menu.Add("Create Material", () => create(shader.Id, type));
        }
        else if (types.Count > 1)
        {
            Menu each = new();
            foreach (MaterialTypes.Type type in types)
            {
                string name = type.Name;
                each.Add(name, () => create(shader.Id, name));
            }
            menu.Add(new MenuItem("Create Material") { Submenu = each });
        }
    }
}
