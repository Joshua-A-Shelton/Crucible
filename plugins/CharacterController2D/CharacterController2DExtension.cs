using Crucible.Editor;

namespace Crucible.Physics2D.Editor;

/// <summary>
/// The official plugin CharacterController2D's editor part (ADR 0159): a
/// controller added in the editor brings what it requires, a Kinematic
/// RigidBody2D and a CapsuleCollider2D sized for a character, unless the
/// entity has them already. Only the editor's public API.
/// </summary>
public sealed class CharacterController2DExtension : EditorExtension
{
    // A character's capsule: 0.3 m round, 1.4 m from end to end, its feet
    // at the entity's origin.
    private const float Radius = 0.3f;
    private const float Height = 1.4f;

    public override void Start(EditorContext editor) =>
        editor.Inspector.SetUpRequired<CharacterController2D>(entity =>
        {
            editor.Scene.Add(entity, CharacterController2D.Body(), "Add Component");
            editor.Scene.Add(entity, CharacterController2D.Capsule(Radius, Height), "Add Component");
        });
}
