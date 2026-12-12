# Physics

3D physics is Box3D and 2D physics is Box2D, each behind Crucible's own
API. Both come as official plugins, **Physics** and **Physics2D**, ticked
when you make a project. Physics steps at a fixed 60 ticks a second and is
drawn smoothly between ticks. It runs only while the game plays, not while
you edit ([Fixed-step physics](../learning/fixed-step-physics.md)).

## Bodies and colliders

An entity takes part in physics with a `RigidBody` and a collider:

| `RigidBody.kind` | Moves by |
|---|---|
| `Static` | Never moves: the level |
| `Kinematic` | Your code, through its transform. Pushes others and isn't pushed. |
| `Dynamic` | The simulation: mass, velocity, gravity (`gravityScale`) |

| Collider | Shape |
|---|---|
| `BoxCollider`, `SphereCollider`, `CapsuleCollider` | The simple shapes |
| `MeshCollider` | A model's triangles. Static bodies only. |
| `ConvexCollider` | A model's convex hull, for anything that moves |

- **A collider brings a `RigidBody`** when you add it, so one Add Component
  is enough.
- **Mesh and hull colliders** need the model's **Generate Collision** import
  setting, or they can be built at run time from your own geometry
  ([Collision meshes](../learning/collision-meshes.md)).
- **Colliders have** `friction`, `restitution` (bounciness) and `isTrigger`.
  A trigger reports contacts but doesn't collide.
- **Layers:** a body's `layers` are what it is, and its `mask` is what it
  collides with.
- **View > Colliders** draws every collider in the viewport.

Write a dynamic body's transform and it's teleported, keeping its
velocity. Write a kinematic body's and it moves there over the tick,
pushing what it meets. Push a body with `Physics.ApplyImpulse`.

## Asking the world

```csharp
RayHit hit = Physics.Raycast(world, from, direction, 20);
if (hit.Hit) { /* hit.Entity, hit.Point, hit.Normal, hit.Distance */ }
```

| Call | Does |
|---|---|
| `Raycast` | The first hit along a ray |
| `ShapeCast`, `ShapeCastAll` | A box, sphere or capsule swept along a ray |
| `Overlap` | Everything touching a shape |

Each takes an optional `QueryFilter`:
- layers;
- an entity to ignore;
- whether triggers count (they don't by default).

Queries see the world as of the last tick
([Physics queries](../learning/physics-queries.md)).
**View > Queries** draws them.

**Contacts:** in 2D, `Physics2D.Contacts` lists the pairs that started or
stopped touching during the frame's ticks, so a once-a-frame system misses
none. 3D has the same list in its generated bindings (`Api.Contacts`), but
no `Physics` call wraps it yet.

## Characters

The **CharacterController** plugin moves a kinematic capsule that:
- slides along walls;
- steps over anything lower than its `stepHeight`;
- treats slopes steeper than its `slopeLimit` as walls;
- follows the ground down.

```csharp
CharacterMove move = CharacterController.Move(world, hero, velocity * seconds, seconds);
CharacterController.Launch(world, hero, jumpSpeed); // jump
```

Gravity is applied for you. An `Animator` with root motion moves its
character through the controller
([Character controllers](../learning/character-controllers.md)).

## Joints

A `Joint` joins its entity's body to another body, or to the world when
`other` is empty:

| Kind | Allows |
|---|---|
| `Fixed` | No movement |
| `Hinge` | Turning about an axis, between `lowerLimit` and `upperLimit` |
| `BallSocket` | Turning any way about the anchor |
| `SwingTwist` | A ragdoll joint: a swing cone plus a twist range |
| `Distance` | Keeping the anchors between two distances |

Limits are off unless set. Motors, springs and breaking aren't built yet
([Joints](../learning/joints.md)). 2D has fixed, hinge, distance and slider
joints, and **chains**: a line of points you edit in the viewport with
Edit Points (P).

## Hitboxes

For melee, use these instead of the simulation:
- **`BoneAttachment`** puts an entity on a bone, such as a collider on a fist.
- **`Hitbox`** (`Hitbox2D` in 2D) is active while its Animator has its
  window open.

Hitboxes are swept from last frame's position to this one's, so a fast
swing can't pass through a target between frames. `Physics.HitboxHits`
lists what they struck ([Swept hitboxes](../learning/swept-hitboxes.md)).

## 2D

2D bodies, colliders (box, circle, capsule, polygon, chain), tilemap
colliders and queries mirror 3D's, with `2D` names: `RigidBody2D`,
`Physics2D.Raycast` and so on ([2D physics](../learning/physics-2d.md)).
See also the [2D](2d.md) page.
