# Animation components

Skeletal animation: a character's skeleton and speed (`Animator`), what
plays on it (a clip or a state machine), and entities riding its bones.

## How animation runs

A model imported with a skin brings its **skeleton** (bones) and its
**clips** (each animation in the file, as a sub-asset `.crclip`). A
character is an entity with an `Animator` naming the model, and the
model's skinned meshes as entities under it; each skinned mesh is
deformed by the pose of the nearest `Animator` at or above it.

Two systems run it, one job per character:

| System | When | Does |
|---|---|---|
| `Animation.Update` | `Animation` phase, while the game plays | Advances clips, fades, and state machines; collects events, windows, and root motion |
| `Animation.Pose` | `Animation` phase, every frame, editing too | Samples and blends the pose, then computes each bone's matrix |

So while editing, a character holds its clip's first frame (a pose you
can place things against); on Play it moves.

**The pose, in order:**

1. **The base**: one clip, or a state machine's current state, with
   crossfades between them.
2. Its **root motion** taken out, if the Animator moves by it.
3. Up to **8 layers**, in order, each `Override` (replacing the pose
   below, by weight, optionally masked to bone subtrees: an upper-body
   reload over a run) or `Additive` (adding the difference between its
   clip and that clip's first frame: a breathing or flinch layer).
4. Up to **4 IK adjustments**, in model space: two-bone IK (a foot onto a
   step, a hand onto a ledge) and look-at (a head toward a target).

Bones are stored as local transforms (relative to the parent bone) and
model-space matrices (relative to the Animator's entity). Poses live in a
native pool; the `PoseHandle` component the runtime adds says which is
the entity's, and is never saved.

## Driving it from code

```csharp
using Crucible.Animation;

Animator.Play(world, hero, runClip, fadeSeconds: 0.2f);            // the base: crossfade to a clip

Animator.SetLayer(world, hero, layer: 0, new LayerDesc               // an upper-body layer
{
    Clip = reloadClip, Weight = 1, Blend = LayerBlend.Override, Speed = 1, FadeSeconds = 0.1f,
}, mask: [new MaskEntry { Bone = Animator.FindBone(world, hero, "Spine"), Weight = 1 }]);
Animator.ClearLayer(world, hero, 0, fadeSeconds: 0.2f);

// State machines: parameters by name.
Animator.SetFloat(world, hero, "Speed", velocity.Length());
Animator.SetBool(world, hero, "Grounded", move.Grounded);
Animator.Trigger(world, hero, "Jump");                               // set until a transition takes it

// IK, each frame it should apply.
Animator.SetLookAt(world, hero, slot: 0, new LookAtDesc
{
    Bone = head, Target = npcEyes, Aim = Vector3.UnitZ, MaxAngle = 1.2f, Weight = 1, FadeSeconds = 0.3f,
});

// Where a bone is now (model space; times the entity's world matrix for world space).
Matrix4x4 hand = Animator.BoneModelTransform(world, hero, Animator.FindBone(world, hero, "Hand.R"));
```

`SetTime` and `TimeOf` scrub a source (the base is layer −1), which is
what the editor's animation preview does. `Animator.DrawSkeletons` draws
every skeleton as debug lines.

## Events and animation windows

A clip can carry **events** (an instant: a footstep, a muzzle flash) and
**animation windows** (a span: "Swing" from wind-up to follow-through, "Parry",
"Invulnerable"), authored per clip in the model's import settings. Each
frame, `Animation.Update` reports what was passed:

```csharp
static readonly uint Footstep = AnimationEvent.NameOf("Footstep");   // names are hashed (FNV-1a)

Span<AnimationEvent> events = stackalloc AnimationEvent[64];
int n = Animator.Events(world, events);
for (int i = 0; i < n; ++i)
{
    if (events[i].Kind == AnimationEventKind.Event && events[i].Name == Footstep)
        PlayFootstep(events[i].Entity);
}
```

Each carries a **timestamp** on the input clock: the frame's update
covers the time since the last one, and an event part way along gets the
time part way between. So an input's timestamp can be compared with an
animation window's opening exactly ("was the parry pressed within 80 ms of the
swing's start?"), however long the frame. An animation window's opening and closing come as
events too, of the kinds `AnimationWindowOpen` and `AnimationWindowClose`.
`Animator.ActiveAnimationWindows` lists those a character has open, with when
each opened and will close. A `Hitbox` strikes, and a `Ribbon` leaves its
trail, while the one its `AnimationWindow` names is open (Physics, Particles).

Sprite clips have both as well, made in the Sprite Sheet Editor (*2D rendering
components*).

## Curves in your components

A `Curve` is a number that changes over a life from 0 to 1, and a `ColorRamp`
a color. They're any length, so a component, which is plain memory, can't hold
one. `SmallCurve` and `SmallColorRamp` are the same with up to 8 points, kept
in place:

```csharp
[Component, Serialized]
public partial struct Charge
{
    public float Seconds;
    public SmallCurve Glow;
    public SmallColorRamp Colors;
}

float glow = charge.Glow.Evaluate(age / charge.Seconds);
Vector3 color = charge.Colors.Evaluate(age / charge.Seconds); // sRGB
```

`Evaluate` goes smoothly through the points and never past them; colors blend
straight from one to the next. Before the first point and after the last it
holds theirs. Without points a curve is 1 throughout, and a ramp white.

The Inspector shows a graph for each `SmallCurve` and a color strip for each
`SmallColorRamp`: double-click to add a point, drag it, Delete to remove it.
`[Range(0, 1)]` on a `SmallCurve` keeps its points' values between the two. To
put several on one graph, give the component a drawer (*Editor extensions*,
*The Inspector*).
Make them in code with points in order:

```csharp
charge.Glow = new SmallCurve(new(0, 0), new(0.8f, 1), new(1, 0));
charge.Glow = (SmallCurve)curve; // from a Curve of up to 8 points
Curve longer = charge.Glow;      // and back
```

More than 8 points, or points out of order, is an `ArgumentException`. A scene
or prefab saves them as `[[time, value], …]` and `[[time, [red, green,
blue]], …]`, and one with more doesn't load, saying why.

## Animator

Makes its entity a character: `Skeleton` is the model whose skeleton
it animates; `Speed` scales its playback (0 freezes it; the Walker
sample's `Character.Pace` sets it). What plays the base is a component
beside it: a `ClipAnimationSource` or a `StateMachineAnimationSource`.
With neither, it holds the bind pose; with both, the state machine plays
and the Inspector warns.

**Root motion**: with `RootMotion` on, the base's movement of the root
bone is taken out of the pose and moves the entity instead, so feet
don't slide when the animation's speed and the movement disagree. It
moves the entity's `LocalTransform` directly, or, on an entity with a
`CharacterController`, through the controller (so the walk still
collides and steps). `Animator.LastRootMotion` gives the last frame's
movement, for a game that wants to apply it itself.

<!-- reference: Crucible.Animation.Animator -->
**`Crucible.Animation.Animator`** · Animation · from `Crucible.Engine`

> Poses a skeleton's model; a ClipAnimationSource or StateMachineAnimationSource plays it.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Skeleton` | Skeleton | asset (.crmesh) | — | needs a skeleton; A model asset whose MESH file has the skeleton (BONE) |
| `Speed` | Speed | float | `1` | 0 to 4 |
| `RootMotion` | Root Motion | bool | `false` | Move the entity by the base's root motion (moveCharacter) instead of letting the root bone travel. |
<!-- /reference -->

## ClipAnimationSource

Plays one clip on its Animator's base, looping or not. The simplest
source: an idle loop on a background character, a door's opening.
`Animator.Play` switches clips with a crossfade and updates `Clip`, so
the component always says what's playing (and saves it).

<!-- reference: Crucible.Animation.ClipAnimationSource -->
**`Crucible.Animation.ClipAnimationSource`** · Animation · from `Crucible.Engine`

> Plays one clip on the entity's Animator.

Requires: `Animator` (added with it, kept while it's there).

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Clip` | Clip | asset (.crclip) | — | None: the bind pose |
| `Loop` | Loop | bool | `true` |  |
<!-- /reference -->

## StateMachineAnimationSource

A state machine chooses the Animator's clips: states (Idle, Run, Jump),
each playing a clip, and transitions between them on conditions over
parameters (`Speed > 0.1`, `Grounded`, a `Jump` trigger), each with a
crossfade. The machine is an asset (`.cranimstates`, imported to
`.cranimmachine`), edited in the editor's state machine workspace and
shared by every character using it; each character keeps its own
current state and parameter values. Game code only sets parameters
(above) and reads `CurrentState`, `FindState`, and `Playback`. The same
machines drive 2D sprite animation.

<!-- reference: Crucible.Animation.StateMachineAnimationSource -->
**`Crucible.Animation.StateMachineAnimationSource`** · Animation · from `Crucible.Engine`

> A state machine chooses the clips of the entity's Animator.

Requires: `Animator` (added with it, kept while it's there).

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `StateMachine` | State Machine | asset (.cranimmachine) | — |  |
<!-- /reference -->

## BoneAttachment

Makes its entity ride a bone of the nearest `Animator` above it: a sword
in a hand, a hat on a head, a hitbox on a foot. Each frame (editing too,
so you can place things against the pose), after the pose is computed,
`Animation.BoneAttachments` sets the entity's `LocalTransform` position
and rotation to the bone's, offset by `Position` and `Rotation` in the
bone's own space. The entity's own scale is kept. If there's no Animator
above it, no such bone, or no pose yet, it's left alone.

`Bone` stores the **hash of the bone's name**, not an index, so an
attachment survives the model being re-exported with bones reordered;
the Inspector picks it from the skeleton's bone list. The offset is in
the bone's space, and bones' axes are whatever the modelling tool gave
them, which is why its rotation has no fixed meaning such as
pitch, yaw, and roll, and shows as X, Y, Z.

<!-- reference: Crucible.Animation.BoneAttachment -->
**`Crucible.Animation.BoneAttachment`** · Animation · from `Crucible.Engine`

> Keeps the entity on a bone of an Animator above it.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Bone` | Bone | uint | `0` | a bone's name (picked from the skeleton); The bone it rides (eventName of its name) |
| `Position` | Position | Vector3 | `[0,0,0]` | From the bone, in its space |
| `Rotation` | Rotation | rotation (quaternion; degrees in the Inspector) | `[0,0,0,1]` | From the bone's |
<!-- /reference -->
