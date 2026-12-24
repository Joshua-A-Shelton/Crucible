using Crucible.Editor;

namespace Crucible.Particles.Editor;

/// <summary>
/// The official plugin Particles' part of the editor (ADR 0185): effects
/// playing in the running game start over with what was changed once they're
/// reimported. Its panel is still to come.
/// </summary>
public sealed class ParticlesExtension : EditorExtension
{
    public override void Start(EditorContext editor) => editor.Assets.Reimported += asset => Api.ReloadParticles(asset);
}
