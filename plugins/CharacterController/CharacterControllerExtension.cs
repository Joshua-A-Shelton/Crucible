using Crucible.Editor;

namespace Crucible.Physics.Editor;

/// <summary>
/// The official plugin CharacterController's editor part (ADR 0156, 0157):
/// a controller added in the editor brings what it requires, a Kinematic
/// RigidBody and a CapsuleCollider, sized for a character, unless the entity
/// has them already. Only the editor's public API.
/// </summary>
public sealed class CharacterControllerExtension : EditorExtension
{
    // The size the controller had before its capsule was its body's: a
    // 0.4 m radius, 1 m between its caps above a 0.3 m step.
    private const float Radius = 0.4f;
    private const float Height = 2.1f;

    public override void Start(EditorContext editor) =>
        editor.Inspector.SetUpRequired<CharacterController>(entity =>
        {
            editor.Scene.Add(entity, CharacterController.Body(), "Add Component");
            editor.Scene.Add(entity, CharacterController.Capsule(Radius, Height), "Add Component");
        });
}
