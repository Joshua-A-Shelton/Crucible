using Crucible.Editor;

namespace Crucible.Foliage.Editor;

/// <summary>
/// The official plugin Foliage's part of the editor (ADR 0183): what grows
/// and where are read again once they, or the ground's model, are
/// reimported.
/// </summary>
public sealed class FoliageExtension : EditorExtension
{
    public override void Start(EditorContext editor) => editor.Assets.Reimported += asset => Api.ReloadFoliage(asset);
}
