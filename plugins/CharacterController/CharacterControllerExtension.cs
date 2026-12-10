using Crucible.Editor;

namespace Crucible.Physics.Editor;

/// <summary>
/// The official plugin CharacterController's editor part (ADR 0156): a
/// controller added in the editor brings its body, a Kinematic RigidBody and
/// a capsule Collider, unless the entity has them already. Only the editor's
/// public API.
/// </summary>
public sealed class CharacterControllerExtension : EditorExtension
{
    // The size the controller had before its Collider was its body's: a
    // 0.4 m radius, 1 m between its caps above a 0.3 m step.
    private const float Radius = 0.4f;
    private const float Height = 1.3f;

    public override void Start(EditorContext editor) =>
        editor.Inspector.AddCompanions<CharacterController>(entity =>
        {
            editor.Scene.Add(entity, CharacterController.Body(), "Add Component");
            editor.Scene.Add(entity, CharacterController.Capsule(Radius, Height), "Add Component");
        });
}
