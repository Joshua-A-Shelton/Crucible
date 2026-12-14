using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Assets.Importers;

/// <summary>A UI layout has no import settings: everything is in the file.</summary>
[Serialized]
public partial class UILayoutImportSettings;

/// <summary>
/// Imports UI layouts (ADR 0167): an authored <c>.crui</c> (JSON of a tree
/// of elements; its GUID in its sidecar, as ADR 0165 keeps state machines'),
/// read as the runtime reads it so a malformed file fails the import saying
/// where, into a <c>.crlay</c>: a ULAY file whose JSON section is the file's
/// text. Element types and property names are checked when the layout is
/// built, since a game's own types are only known to the running game. The
/// textures and fonts it names are recorded, so cooking packs them.
/// </summary>
public sealed class UILayoutImporter : Importer<UILayoutImportSettings>
{
    public const string FileExtension = ".crui";

    public override string Name => "UILayout";

    public override int Version => 1;

    public override IReadOnlyList<string> Extensions => [FileExtension];

    public override string OutputExtension => ".crlay";

    public override void Import(ImportContext context, UILayoutImportSettings settings)
    {
        byte[] json = context.ReadSource();
        UILayoutNode node = UILayoutNode.Parse(json); // throws, saying where, if it's wrong
        foreach (AssetId reference in node.References().Distinct())
        {
            context.Reference(reference);
        }
        context.CreateOutput(UILayout.Kind, UILayout.KindVersion).Add(UILayout.JsonSection, 1, json);
    }
}
