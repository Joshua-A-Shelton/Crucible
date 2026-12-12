# Animation

A character's model brings its skeleton and its clips. An `Animator` on
the character's entity blends them into a pose each frame, and the GPU
skins the mesh with it.

## Clips

Importing a model makes each of its animations a **clip**, a sub-asset of
the model with its own ID. Clips find bones by name, so a clip plays on
any skeleton whose bones share the names, including a clip from another
file ([Skinning and clips](../learning/skinning-and-clips.md)).

**Events** (a footstep at an exact time) and **windows** (a span of time,
such as a parry window) are set per clip in the model's import settings.

## Playing something

Give the character's root an `Animator` (**Add Component…**) and set its
**Skeleton** to the model. Skinned meshes on that entity or below it use
its pose. What it plays comes from a source component beside it; with
neither source, it holds the bind pose:

| Component | Plays |
|---|---|
| `ClipAnimationSource` | One clip, looping or not |
| `StateMachineAnimationSource` | A state machine (below) |

From code:
- **`Animator.Play(world, entity, clip, fadeSeconds)`** switches clips with
  a crossfade.
- **`Animator.SetLayer`** adds up to eight layers over the base:
  overriding, masked to part of the skeleton, or additive. Use a layer to
  wave while walking, for instance
  ([Poses and blending](../learning/poses-and-blending.md)).

Clips advance only while the game plays. Selecting a character in the
editor shows a preview strip in the Inspector that plays it in the scene
without Play ([Previewing animation](../learning/previewing-animation.md)).

## State machines

A state machine (`.cranimstates`) is a character's animation rules as
data:
- **States** say what to play: a clip, or a 1D blend of clips by a
  parameter, such as walk to run by `Speed`.
- **Transitions** say when to move from one state to another, and how long
  to blend.
- **Parameters** are the only inputs:
  - **Float:** compared with `>` or `<`;
  - **Bool:** a lasting fact;
  - **Trigger:** a one-off that stays set until a transition uses it.

Gameplay only sets parameters:

```csharp
Animator.SetFloat(world, hero, "Speed", speed);
Animator.SetBool(world, hero, "Grounded", grounded);
Animator.Trigger(world, hero, "Jump");
```

Then the machine decides what plays
([State machines and events](../learning/state-machines-and-events.md)).

### The graph editor

Create one with **Create > Animation State Machine** in the Assets panel,
or double-click an existing one. Either way it opens in a tab:

- **States are boxes.** Right-click empty space for **Add State**. Right-click
  a state for **Set as Start**, **Add Transition** (then click the target),
  **Rename** and **Delete**.
- **Any State** holds transitions that can be taken from every state, such
  as "die" or "hit".
- **Details** on the right edits the selection: a state's clip or blend, or
  a transition's blend time, exit time and conditions. All of a
  transition's conditions must hold for it to be taken.
- **Parameters** on the left adds and edits parameters and their defaults.
- **Ctrl+S** saves, and the tab has its own undo. Anything that won't import
  is named in the toolbar before you save.

**Watching it play:** select a character that uses the machine, then press
**Preview** in the tab or Play in the editor:
- the playing state fills in, with a bar showing how far through it is;
- a blending transition lights up, with a dot moving along it;
- the **Live** section shows the character's parameters as they are, and
  lets you set them to try the transitions.

Setting a parameter there changes only the running character, never the
file ([Editing state machines as
graphs](../learning/state-machine-graphs.md)).

## Events and windows in code

```csharp
Span<AnimationEvent> events = stackalloc AnimationEvent[16];
int count = Animator.Events(world, events);           // what fired this frame
Span<OpenWindow> open = stackalloc OpenWindow[8];
int windows = Animator.OpenWindows(world, hero, open); // what's open now
```

The Walker sample's `Footsteps.cs` plays a sound on each footstep event,
timed to the sample.

## Root motion and IK

- **Root motion** (the Animator's `rootMotion`) moves the character by its root bone's travel, through
  the physics character controller, so walls stop it.
  `Animator.LastRootMotion` reports each frame's move.
- **IK** is set each frame from gameplay: `SetTwoBoneIk` for a foot on a
  step or a hand on a ledge, and `SetLookAt` for a head following
  something. `ClearIk` fades it out
  ([Root motion and IK](../learning/root-motion-and-ik.md)).
- **`BoneAttachment`** makes an entity ride a bone, such as a sword in a hand.

## 2D

Sprite animation (frame by frame, with its own state machines) is on the
[2D](2d.md) page.
