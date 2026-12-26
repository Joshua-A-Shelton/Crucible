#pragma once

// The pose runtime (ADR 0026, 0079, 0081): characters playing animation
// clips (ADR 0078) into poses, one job per character in the Animation phase.
//
//   - Animator, saved in scenes: the skeleton (a model asset), speed, and
//     root motion. It sits on the character's root; skinned meshes use the
//     pose on themselves or their nearest ancestor (ADR 0080). Beside it,
//     what plays its base (ADR 0162): a ClipAnimationSource (one clip) or a
//     StateMachineAnimationSource (a state machine choosing its clips).
//   - PoseHandle, the runtime's: which pose in the native pool is the
//     entity's. Never saved, like LoadedMesh.
//   - Two systems: "Animation.Update" advances clips and fades while the
//     game plays (a gameplay system, ADR 0075); "Animation.Pose" samples,
//     blends, and runs the hierarchy pass every frame, so while editing a
//     character holds its clip's first sample.
//
// A pose is the base (a clip, or a state machine's state) with crossfades,
// its root motion taken out if the Animator moves by it, then up to
// maxLayers layers in order, each overriding the pose below it (weighted,
// masked by bone subtrees) or adding to it (the difference from its clip's
// first sample), then up to maxIkSlots IK adjustments in model space.
// Bones are local transforms (relative to the parent bone) and model-space
// matrices (relative to the Animator's entity, for row vectors). Main
// thread, except where noted.

#include <crucible/AssetSource.h>
#include <crucible/Ecs.h>
#include <crucible/Export.h>
#include <crucible/Expose.h>
#include <crucible/Math.h>
#include <crucible/Result.h>

#include <cstdint>
#include <span>
#include <string_view>

namespace crucible::animation {

inline constexpr std::string_view updateSystemName = "Animation.Update";
inline constexpr std::string_view poseSystemName = "Animation.Pose";
inline constexpr std::string_view boneAttachmentSystemName = "Animation.BoneAttachments";

inline constexpr uint32_t maxLayers = 8;
inline constexpr uint32_t maxIkSlots = 4;

// A character's pose (ADR 0079, 0162): its skeleton, how fast it plays, and
// whether the base's root motion moves the entity. What plays its base is a
// component of its own beside it: a ClipAnimationSource or a StateMachineAnimationSource
// (with neither, it holds the bind pose; with both, the state machine
// plays, and the editor warns).
struct CRUCIBLE_EXPOSE Animator
{
    CRUCIBLE_HINT_ASSET_SKINNED assets::AssetId skeleton; // a model asset whose MESH file has the skeleton (BONE)
    CRUCIBLE_HINT_RANGE(0, 4) float speed;
    // Move the entity by the base's root motion (moveCharacter) instead of
    // letting the root bone travel.
    bool rootMotion;
};

// Plays one clip on its entity's Animator's base (ADR 0162); play() sets it.
// Aligned to 4 like MaterialOverride: C# lays an AssetId (a Guid) out on 4.
struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_REQUIRES(Animator) alignas(4) ClipAnimationSource
{
    CRUCIBLE_HINT_ASSET(".crclip") assets::AssetId clip; // none: the bind pose
    bool loop;
};

// A state machine plays its entity's Animator's base (ADR 0081, 0162).
// Aligned to 4, as ClipAnimationSource.
struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_REQUIRES(Animator) alignas(4) StateMachineAnimationSource
{
    CRUCIBLE_HINT_ASSET(".cranimmachine") assets::AssetId stateMachine;
};

// The entity's pose in the pool, set by "Animation.Pose" (index + 1; 0 is
// none yet). Never saved.
struct CRUCIBLE_EXPOSE PoseHandle
{
    uint32_t pose;
};

// An entity riding a bone (ADR 0096): a sword in a hand, a hitbox on a foot.
// "Animation.BoneAttachments" (after "Animation.Pose", every frame, while
// editing too) sets its LocalTransform's position and rotation so it sits at
// the offset from the bone of the nearest Animator above it; its own scale
// is kept. No Animator above it, no such bone, or no pose yet: left alone.
struct CRUCIBLE_EXPOSE BoneAttachment
{
    CRUCIBLE_HINT_BONE uint32_t bone; // the bone it rides (eventName of its name)
    Vector3 position;                 // from the bone, in its space
    Quaternion rotation;              // from the bone's
};

enum class CRUCIBLE_EXPOSE LayerBlend : uint32_t
{
    Override, // replaces the pose below, by weight and mask
    Additive, // adds the difference between its clip and the clip's first sample
};

struct CRUCIBLE_EXPOSE LayerDesc
{
    CRUCIBLE_HINT_ASSET(".crclip") assets::AssetId clip;
    float weight; // 0 to 1
    LayerBlend blend;
    float speed;
    bool loop;
    float fadeSeconds; // to reach the weight (or a new clip, if the layer was playing)
};

// A mask's entry: a bone (findBone) and everything below it, at a weight.
// Later entries win where subtrees overlap. A layer without one is unmasked.
struct CRUCIBLE_EXPOSE MaskEntry
{
    int32_t bone;
    float weight;
};

// Plays a clip on the entity's base, fading from the one playing over
// fadeSeconds (0 cuts), from its start; sets its ClipAnimationSource's clip to it.
// The entity needs an Animator and a ClipAnimationSource. NotFound without an
// Animator, or if the skeleton or clip can't be read; Unsupported without a
// ClipAnimationSource, or while a state machine plays the base.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> play(ecs::World& world, ecs::Entity entity, assets::AssetId clip,
                                                  float fadeSeconds);

// Sets layer `layer` (below maxLayers; NotFound past it, as for an entity
// without an Animator or a clip that can't be read): a new clip starts from its start,
// fading from the layer's last clip if it was playing; the weight fades to
// desc.weight over desc.fadeSeconds. The mask is copied.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> setLayer(ecs::World& world, ecs::Entity entity, uint32_t layer,
                                                      LayerDesc desc, std::span<const MaskEntry> mask);
// Fades the layer's weight to 0 over fadeSeconds, then clears it.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> clearLayer(ecs::World& world, ecs::Entity entity, uint32_t layer,
                                                        float fadeSeconds);

// Scrubbing (ADR 0125): a source moved to a moment, in seconds from its
// start, held there between 0 and its length; any fade on it is finished
// and no events fire for the jump. `layer` is -1 for the base (its clip, or
// the state machine's current state, by its phase) or a layer's index.
// NotFound for an entity without an Animator, a layer past maxLayers, or a
// source not playing.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> setTime(ecs::World& world, ecs::Entity entity, int32_t layer,
                                                     float seconds);
// Where a source is, in seconds from its start (as setTime takes it); 0
// for one not playing.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE float timeOf(ecs::World& world, ecs::Entity entity, int32_t layer);

// --- State machines (ADR 0081) ---------------------------------------------

// Sets a parameter of the entity's state machine by name: a Float, a Bool,
// or a Trigger (set until a transition testing it is taken). NotFound
// without a state machine or such a parameter of that type. These and the
// events below reach a render2d::SpriteAnimator's machine too (ADR 0107).
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> setFloat(ecs::World& world, ecs::Entity entity, std::string_view parameter,
                                                      float setting);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> setBool(ecs::World& world, ecs::Entity entity, std::string_view parameter,
                                                     bool setting);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> trigger(ecs::World& world, ecs::Entity entity, std::string_view parameter);
// The state the entity's state machine is in, or -1; a state by name, or -1.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE int32_t currentState(const ecs::World& world, ecs::Entity entity);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE int32_t findState(ecs::World& world, ecs::Entity entity, std::string_view name);

// What an entity's state machine is doing now, for the editor's live view
// (ADR 0165) and games' own debugging: the state it's in (-1 without a
// machine), how far through it (0 to 1), and the transition blending into
// it, by its place in the machine's file (-1 when none is), with how far
// through the blend. A SpriteAnimator's machine switches states at once, so
// it never has a transition blending.
struct CRUCIBLE_EXPOSE StateMachinePlayback
{
    int32_t state;
    float phase;
    int32_t transition;
    float transitionProgress;
};
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE StateMachinePlayback stateMachinePlayback(const ecs::World& world, ecs::Entity entity);
// A parameter of the entity's state machine as it is now, by name (a Bool's
// or a Trigger's as 0 or 1). NotFound without a state machine or such a
// parameter.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<float> parameterValue(const ecs::World& world, ecs::Entity entity,
                                                             std::string_view parameter);

// --- Events and windows (ADR 0081) ------------------------------------------

enum class CRUCIBLE_EXPOSE AnimationEventKind : uint32_t
{
    Event,                // a clip's event was passed
    AnimationWindowOpen,  // a clip's window opened
    AnimationWindowClose, // and closed
};

// Something the last "Animation.Update" passed. The timestamp is when, on
// the input clock (platform::timestampNow): the update covers the time from
// the last frame's start to this one's, and an event passed a share of the
// way through is that share of the way between them. Ones not passed by a
// clip's time (a window opened by a state change) are at this frame's start.
struct CRUCIBLE_EXPOSE AnimationEvent
{
    ecs::Entity entity;
    AnimationEventKind kind;
    uint32_t name;  // eventName of its name
    float clipTime; // where on its clip, in seconds
    uint64_t timestamp;
};

// A window open on a character: when it opened, and when it will close if
// its clip plays on at its speed (both on the input clock).
struct CRUCIBLE_EXPOSE ActiveAnimationWindow
{
    uint32_t name;
    uint64_t opened;
    uint64_t closes;
};

// The hash events and windows are known by (32-bit FNV-1a of the UTF-8).
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE uint32_t eventName(std::string_view name);
// The last update's events of the world, by timestamp, as many as fit;
// returns how many there are. Events come from the clip with the most
// weight in the base and in each layer.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE uint32_t events(const ecs::World& world, std::span<AnimationEvent> into);
// The entity's open windows, as many as fit; returns how many there are.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE uint32_t activeAnimationWindows(const ecs::World& world, ecs::Entity entity,
                                                                std::span<ActiveAnimationWindow> into);

// --- Root motion (ADR 0081) -------------------------------------------------

// How far the last update moved an entity by root motion: a translation in
// its parent's space (what moveCharacter was given) and a turn about its up
// axis. Zero without Animator.rootMotion.
struct CRUCIBLE_EXPOSE RootMotion
{
    Vector3 translation;
    Quaternion rotation;
};

CRUCIBLE_EXPORT CRUCIBLE_EXPOSE RootMotion rootMotion(const ecs::World& world, ecs::Entity entity);

// Who moves an entity by root motion (ADR 0156): a displacement in its
// parent's space over a frame's seconds. A character controller installs
// one that walks it; by default its LocalTransform just moves. Null puts
// the default back. Main thread, between frames.
using RootMotionMove = void (*)(ecs::World& world, ecs::Entity entity, Vector3 displacement, float seconds);
CRUCIBLE_EXPORT void installRootMotion(RootMotionMove move);

// --- IK (ADR 0081) ----------------------------------------------------------

// Two-bone IK: `bone` (a hand, a foot), its parent, and theirs bend so it
// reaches the target, toward the pole (or as they're bent already).
struct CRUCIBLE_EXPOSE TwoBoneIkDesc
{
    int32_t bone;   // the end of the chain (findBone)
    Vector3 target; // world space
    Vector3 pole;   // world space: the middle bone bends toward it
    bool usePole;
    float weight;      // 0 to 1
    float fadeSeconds; // to reach the weight
};

// Look-at: `bone` turns so its aim axis points at the target, at most
// maxAngle from where the pose points it.
struct CRUCIBLE_EXPOSE LookAtDesc
{
    int32_t bone;
    Vector3 target; // world space
    Vector3 aim;    // in the bone's own space
    float maxAngle; // radians
    float weight;
    float fadeSeconds;
};

// Sets IK slot `slot` (below maxIkSlots), applied after the layers, in slot
// order. Call each frame as targets move; a new weight fades in over
// fadeSeconds. NotFound past maxIkSlots, for an entity without a pose, or
// a bone without two ancestors (two-bone) or none at all (look-at).
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> setTwoBoneIk(ecs::World& world, ecs::Entity entity, uint32_t slot,
                                                          TwoBoneIkDesc desc);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> setLookAt(ecs::World& world, ecs::Entity entity, uint32_t slot,
                                                       LookAtDesc desc);
// Fades the slot's weight to 0 over fadeSeconds, then clears it.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> clearIk(ecs::World& world, ecs::Entity entity, uint32_t slot,
                                                     float fadeSeconds);

// --- Bones -----------------------------------------------------------------

// A bone of the entity's skeleton by name, or -1.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE int32_t findBone(ecs::World& world, ecs::Entity entity, std::string_view name);
// The bone's model-space matrix as last posed (relative to the entity);
// identity if it has no pose or no such bone.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Matrix4x4 boneModelTransform(const ecs::World& world, ecs::Entity entity, int32_t bone);

// The pose a PoseHandle names (its `pose`, the pool index plus one), for
// skinning (ADR 0080): its bones' model-space matrices as last posed, empty
// for none or one not posed yet; a bone of its skeleton by name, or -1; and
// its skeleton's identity, never reused, even by the same skeleton read
// again (0 for none), for caches keyed by it. Main thread, between poses.
CRUCIBLE_EXPORT std::span<const Matrix4x4> poseBones(uint32_t pose);
CRUCIBLE_EXPORT int32_t poseBoneIndex(uint32_t pose, std::string_view name);
CRUCIBLE_EXPORT uint64_t poseSkeletonKey(uint32_t pose);

// Adds debug lines (crucible/DebugLines.h) from every posed bone to its
// parent, in world space through the entity's WorldTransform.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE void drawSkeletons(const ecs::World& world, Vector4 color);

// Forgets a skeleton, clip, sprite clip, or state machine read before (the
// editor after a reimport): poses and sprite animators read it again next
// frame. True if it was loaded.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE bool reloadAnimationAsset(assets::AssetId asset);

// Frees the world's poses and sprite animators' players (before destroying
// it).
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void releasePoses(const ecs::World& world);

// How many poses the pool holds, for tests.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL uint32_t poseCount();

// The systems' bodies, for tests and schedules built by hand: advance every
// pose of the world by deltaSeconds, the frame starting at frameStartNs on
// the input clock; sample, blend, and pose them.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void advancePoses(ecs::World& world, float deltaSeconds,
                                                           uint64_t frameStartNs);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void evaluatePoses(ecs::World& world);
// "Animation.BoneAttachments"'s body: every BoneAttachment placed at its
// bone as posed.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void placeBoneAttachments(ecs::World& world);

// The editor's preview of one character (ADR 0161), an Animator or a
// render2d::SpriteAnimator, in its scene without changing it:
// - previewClip plays a clip in place of the entity's own clip and state
//   machine, its component left as it is; none plays its own again.
// - advancePreview moves only that entity on, its root motion not applied
//   (the entity stays where it is) and its events dropped.
// - setPreviewTime, previewTime, and previewLength: where the base is in
//   seconds (its clip, or the state machine's current state) and how long
//   that is; a sprite shows the moment at its next advance.
// - endPreview forgets it: its pose made again from the start (its first
//   pose) when it's next posed. A sprite's frame is written to its Sprite
//   as it advances; the editor puts back the authored one itself.
// NotFound, or 0, without either animator (or a clip playing, to scrub).
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL Result<void> previewClip(ecs::World& world, ecs::Entity entity,
                                                                  assets::AssetId clip);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL Result<void> advancePreview(ecs::World& world, ecs::Entity entity,
                                                                     float deltaSeconds, uint64_t frameStartNs);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL Result<void> setPreviewTime(ecs::World& world, ecs::Entity entity,
                                                                     float seconds);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL float previewTime(ecs::World& world, ecs::Entity entity);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL float previewLength(ecs::World& world, ecs::Entity entity);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void endPreview(ecs::World& world, ecs::Entity entity);

// Registers the components and the three systems. The engine calls it at start-up.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void registerAnimation();

} // namespace crucible::animation
