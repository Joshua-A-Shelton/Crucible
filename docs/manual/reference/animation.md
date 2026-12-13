# Animation components

## Animator

<!-- reference: Crucible.Animation.Animator -->
**`Crucible.Animation.Animator`** · Animation · from `Crucible.Engine`

> Poses a skeleton's model; a ClipAnimationSource or StateMachineAnimationSource plays it.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Skeleton` | Skeleton | asset (.crmesh) | — | needs a skeleton; A model asset whose MESH file has the skeleton (BONE) |
| `Speed` | Speed | float | `1` | 0 to 4 |
| `RootMotion` | Root Motion | bool | `false` |  |
<!-- /reference -->

## ClipAnimationSource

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

<!-- reference: Crucible.Animation.StateMachineAnimationSource -->
**`Crucible.Animation.StateMachineAnimationSource`** · Animation · from `Crucible.Engine`

> A state machine chooses the clips of the entity's Animator.

Requires: `Animator` (added with it, kept while it's there).

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `StateMachine` | State Machine | asset (.cranimmachine) | — |  |
<!-- /reference -->

## BoneAttachment

<!-- reference: Crucible.Animation.BoneAttachment -->
**`Crucible.Animation.BoneAttachment`** · Animation · from `Crucible.Engine`

> Keeps the entity on a bone of an Animator above it.

| Property | Inspector | Type | Default | Notes |
|---|---|---|---|---|
| `Bone` | Bone | uint | `0` | a bone's name (picked from the skeleton); The bone it rides (eventName of its name) |
| `Position` | Position | Vector3 | `[0,0,0]` | From the bone, in its space |
| `Rotation` | Rotation | rotation (quaternion; degrees in the Inspector) | `[0,0,0,1]` | From the bone's |
<!-- /reference -->
