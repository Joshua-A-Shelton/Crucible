// The pose runtime (ADR 0079, 0081): skeletons, clips, and state machines
// read through the asset source and cached by ID, a pool of poses, and the
// two systems. Poses are structure of arrays (ADR 0026): blocks of
// wideLanes bones, sampled and blended with the wide types; the hierarchy
// pass, root motion, and IK are per bone, in model space.

#include "SpriteAnimation.h"
#include "StateMachine.h"
#include <crucible/TransformParts.h>

#include <crucible/Animation.h>
#include <crucible/AssetLoads.h>
#include <crucible/BinaryFile.h>
#include <crucible/ClipFile.h>
#include <crucible/DebugLines.h>
#include <crucible/HashMap.h>
#include <crucible/Jobs.h>
#include <crucible/MeshFile.h>
#include <crucible/Simd.h>
#include <crucible/SimdWide.h>
#include <crucible/Systems.h>
#include <crucible/Transform.h>
#include <crucible/Vector.h>

#include <algorithm>
#include <bit>
#include <cmath>
#include <cstring>

namespace crucible::animation {

using assets::AssetId;

namespace {

constexpr MemoryTag tag = MemoryTag::Animation;

struct AssetIdHash
{
    uint64_t operator()(const AssetId& id) const
    {
        uint64_t low, high;
        std::memcpy(&low, id.bytes, 8);
        std::memcpy(&high, id.bytes + 8, 8);
        return Hash<uint64_t>()(low ^ (high * 0x9e3779b97f4a7c15ull));
    }
};

bool isNone(const AssetId& id)
{
    for (const uint8_t byte : id.bytes)
    {
        if (byte != 0)
        {
            return false;
        }
    }
    return true;
}

Status readAsset(const AssetId& id, Vector<uint8_t>& out)
{
    auto deliver = [](void* context, const uint8_t* data, uint64_t size) {
        static_cast<Vector<uint8_t>*>(context)->assign(std::span<const uint8_t>(data, static_cast<size_t>(size)));
    };
    out.clear();
    return assets::assetSource().read(&id, &out, deliver) == 0 ? Status::Ok : Status::NotFound;
}

Matrix4x4 trsMatrix(Vector3 position, Quaternion rotation, Vector3 scale)
{
    Matrix4x4 m = Matrix4x4::rotation(rotation);
    m.rows[0] = m.rows[0] * scale.x;
    m.rows[1] = m.rows[1] * scale.y;
    m.rows[2] = m.rows[2] * scale.z;
    m.rows[3] = {position.x, position.y, position.z, 1};
    return m;
}

// ---------------------------------------------------------------------------
// Skeletons and clips
// ---------------------------------------------------------------------------

struct Skeleton
{
    uint64_t key = 0; // unique to this load, for caches (poseSkeletonKey)
    uint32_t boneCount = 0;
    uint32_t blocks = 0; // boneCount in wideLanes, rounded up
    Vector<int32_t> parents{tag};
    // The rest pose, by bone (padded to blocks).
    Vector<Quaternion> restRotations{tag};
    Vector<Vector3> restPositions{tag};
    Vector<Vector3> restScales{tag};
    // Nodes that aren't bones between a bone and its parent bone (an
    // "Armature" above the root): their rest matrices, folded into one.
    Vector<Matrix4x4> offsets{tag};
    Vector<uint8_t> hasOffset{tag};
    Vector<char> names{tag};
    Vector<uint32_t> nameOffsets{tag}; // boneCount + 1
    Vector<uint32_t> nameHashes{tag};  // eventName of each, for attachments
    std::string_view name(uint32_t bone) const
    {
        return {names.data() + nameOffsets[bone], nameOffsets[bone + 1] - nameOffsets[bone]};
    }
};

struct Clip
{
    assets::ClipInfo info{};
    Vector<assets::ClipTrack> tracks{tag};
    Vector<uint16_t> rotations{tag};
    Vector<uint16_t> translations{tag};
    Vector<uint16_t> scales{tag};
    Vector<char> names{tag};
    Vector<assets::ClipEvent> events{tag};            // by time
    Vector<assets::ClipAnimationWindow> windows{tag}; // by start
    std::string_view trackName(const assets::ClipTrack& track) const
    {
        return {names.data() + track.nameOffset, track.nameLength};
    }
};

// A clip on a skeleton: each bone's track (-1: it holds its rest pose),
// and the first sample, which additive layers subtract.
// Where a clip has the skeleton's root bone at a time, in model space:
// its position, and its facing as a turn about the up axis.
struct RootSample
{
    Vector3 position{};
    float yaw = 0;
};

struct Binding
{
    const Clip* clip = nullptr;
    Vector<int32_t> trackOf{tag};
    // The first sample, or the rest pose without a track: all there is to a
    // channel that doesn't move. Per block, a bit for each lane that does.
    static_assert(wideLanes <= 8);
    Vector<uint8_t> movingRotations{tag};
    Vector<uint8_t> movingPositions{tag};
    Vector<uint8_t> movingScales{tag};
    Vector<Quaternion> firstRotations{tag};
    Vector<Vector3> firstPositions{tag};
    Vector<Vector3> firstScales{tag};
    // Root motion (ADR 0081): the skeleton's root bone, if the clip moves
    // it (-1 if not); the row of its model matrix whose direction is its
    // facing (z, or x for a root whose z points up); and the root at the
    // clip's start and end.
    int32_t root = -1;
    int32_t facingAxis = 2;
    RootSample first{};
    RootSample last{};
};

// From a model's bytes; any thread (a load's job, ADR 0099).
Skeleton* loadSkeleton(std::span<const uint8_t> bytes)
{
    Result<binary::File*> opened = binary::parseFile(bytes, assets::meshFileKind, assets::meshFileVersion);
    if (!opened)
    {
        return nullptr;
    }
    binary::File* file = opened.value();
    Vector<assets::MeshNode> nodes(tag);
    Vector<assets::BoneEntry> bones(tag);
    Vector<char> names(tag);
    const bool read =
        readTable(*file, "NODE", nodes) && readTable(*file, "BONE", bones) && readTable(*file, "NAME", names);
    binary::closeFile(file);
    if (!read || bones.empty())
    {
        return nullptr;
    }
    Skeleton* skeleton = create<Skeleton>(tag);
    static uint64_t loads = 0;
    skeleton->key = ++loads;
    skeleton->boneCount = static_cast<uint32_t>(bones.size());
    skeleton->blocks = (skeleton->boneCount + wideLanes - 1) / wideLanes;
    const size_t padded = size_t{skeleton->blocks} * wideLanes;
    skeleton->restRotations.resize(padded);
    skeleton->restPositions.resize(padded);
    skeleton->restScales.resize(padded);
    for (size_t j = skeleton->boneCount; j < padded; ++j)
    {
        skeleton->restRotations[j] = Quaternion::identity();
        skeleton->restScales[j] = {1, 1, 1};
    }
    Vector<int32_t> boneOfNode(tag);
    boneOfNode.resize(nodes.size());
    std::fill(boneOfNode.begin(), boneOfNode.end(), -1);
    for (size_t j = 0; j < bones.size(); ++j)
    {
        if (bones[j].node >= 0 && static_cast<size_t>(bones[j].node) < nodes.size())
        {
            boneOfNode[bones[j].node] = static_cast<int32_t>(j);
        }
    }
    skeleton->nameOffsets.pushBack(0);
    for (size_t j = 0; j < bones.size(); ++j)
    {
        const assets::BoneEntry& bone = bones[j];
        const bool valid =
            bone.node >= 0 && static_cast<size_t>(bone.node) < nodes.size() && bone.parent < static_cast<int32_t>(j);
        skeleton->parents.pushBack(valid ? bone.parent : -1);
        Matrix4x4 offset = Matrix4x4::identity();
        bool hasOffset = false;
        if (valid)
        {
            const assets::MeshNode& node = nodes[bone.node];
            skeleton->restPositions[j] = {node.translation[0], node.translation[1], node.translation[2]};
            skeleton->restRotations[j] = {node.rotation[0], node.rotation[1], node.rotation[2], node.rotation[3]};
            skeleton->restScales[j] = {node.scale[0], node.scale[1], node.scale[2]};
            // Up from the bone's node to its parent bone's (or the top).
            for (int32_t n = node.parent, steps = 0;
                 n >= 0 && static_cast<size_t>(n) < nodes.size() && boneOfNode[n] != bone.parent && steps < 1024;
                 n = nodes[n].parent, ++steps)
            {
                const assets::MeshNode& above = nodes[n];
                offset =
                    offset * trsMatrix({above.translation[0], above.translation[1], above.translation[2]},
                                       {above.rotation[0], above.rotation[1], above.rotation[2], above.rotation[3]},
                                       {above.scale[0], above.scale[1], above.scale[2]});
                hasOffset = true;
            }
        }
        else
        {
            skeleton->restRotations[j] = Quaternion::identity();
            skeleton->restScales[j] = {1, 1, 1};
        }
        skeleton->offsets.pushBack(offset);
        skeleton->hasOffset.pushBack(hasOffset ? 1 : 0);
        const uint32_t start = std::min<uint32_t>(bone.nameOffset, static_cast<uint32_t>(names.size()));
        const uint32_t length = std::min<uint32_t>(bone.nameLength, static_cast<uint32_t>(names.size()) - start);
        for (uint32_t c = 0; c < length; ++c)
        {
            skeleton->names.pushBack(names[start + c]);
        }
        skeleton->nameOffsets.pushBack(static_cast<uint32_t>(skeleton->names.size()));
        skeleton->nameHashes.pushBack(eventName(skeleton->name(static_cast<uint32_t>(j))));
    }
    return skeleton;
}

// From a clip's bytes; any thread (a load's job, ADR 0099).
Clip* loadClip(std::span<const uint8_t> bytes)
{
    Result<binary::File*> opened = binary::parseFile(bytes, assets::clipFileKind, assets::clipFileVersion);
    if (!opened)
    {
        return nullptr;
    }
    binary::File* file = opened.value();
    Clip* clip = create<Clip>(tag);
    Vector<assets::ClipInfo> info(tag);
    const bool read = readTable(*file, "INFO", info) && readTable(*file, "TRCK", clip->tracks) &&
                      readTable(*file, "ROTS", clip->rotations) && readTable(*file, "POSS", clip->translations) &&
                      readTable(*file, "SCLS", clip->scales) && readTable(*file, "NAME", clip->names);
    // Events and windows are optional (ADR 0081).
    (void)readTable(*file, "EVNT", clip->events);
    (void)readTable(*file, "WNDW", clip->windows);
    binary::closeFile(file);
    if (!read || info.empty() || info[0].sampleCount == 0 || info[0].sampleRate <= 0)
    {
        destroy(tag, clip);
        return nullptr;
    }
    clip->info = info[0];
    // Every offset in range, so sampling needn't check.
    const uint64_t samples = clip->info.sampleCount;
    for (const assets::ClipTrack& track : clip->tracks)
    {
        auto fits = [&](uint32_t offset, uint32_t bit, size_t values, size_t per) {
            const uint64_t count = (track.constant & bit) != 0 ? 1 : samples;
            return (uint64_t{offset} + count) * per <= values;
        };
        if (!fits(track.rotationOffset, static_cast<uint32_t>(assets::ClipChannel::Rotation), clip->rotations.size(),
                  4) ||
            !fits(track.translationOffset, static_cast<uint32_t>(assets::ClipChannel::Translation),
                  clip->translations.size(), 3) ||
            !fits(track.scaleOffset, static_cast<uint32_t>(assets::ClipChannel::Scale), clip->scales.size(), 3) ||
            uint64_t{track.nameOffset} + track.nameLength > clip->names.size())
        {
            destroy(tag, clip);
            return nullptr;
        }
    }
    return clip;
}

// A track's rotation at a sample, from smallest three.
Quaternion trackRotation(const Clip& clip, const assets::ClipTrack& track, uint32_t sample)
{
    const bool constant = (track.constant & static_cast<uint32_t>(assets::ClipChannel::Rotation)) != 0;
    const uint16_t* packed = clip.rotations.data() + (size_t{track.rotationOffset} + (constant ? 0 : sample)) * 4;
    float q[4] = {};
    float sum = 0.0f;
    const uint32_t dropped = packed[3] & 3;
    for (uint32_t c = 0, k = 0; c < 4; ++c)
    {
        if (c != dropped)
        {
            q[c] = (packed[k++] / 65535.0f * 2.0f - 1.0f) * 0.70710678f;
            sum += q[c] * q[c];
        }
    }
    q[dropped] = std::sqrt(std::max(1.0f - sum, 0.0f));
    return {q[0], q[1], q[2], q[3]};
}

Vector3 trackVector(const Vector<uint16_t>& values, uint32_t offset, bool constant, const float* lo, const float* hi,
                    uint32_t sample)
{
    const uint16_t* packed = values.data() + (size_t{offset} + (constant ? 0 : sample)) * 3;
    return {lo[0] + (hi[0] - lo[0]) * (packed[0] / 65535.0f), lo[1] + (hi[1] - lo[1]) * (packed[1] / 65535.0f),
            lo[2] + (hi[2] - lo[2]) * (packed[2] / 65535.0f)};
}

Vector3 trackTranslation(const Clip& clip, const assets::ClipTrack& track, uint32_t sample)
{
    return trackVector(clip.translations, track.translationOffset,
                       (track.constant & static_cast<uint32_t>(assets::ClipChannel::Translation)) != 0,
                       track.translationMin, track.translationMax, sample);
}

Vector3 trackScale(const Clip& clip, const assets::ClipTrack& track, uint32_t sample)
{
    return trackVector(clip.scales, track.scaleOffset,
                       (track.constant & static_cast<uint32_t>(assets::ClipChannel::Scale)) != 0, track.scaleMin,
                       track.scaleMax, sample);
}

constexpr float pi = 3.14159265358979f;

float wrapAngle(float angle)
{
    angle = std::fmod(angle + pi, 2 * pi);
    return (angle < 0 ? angle + 2 * pi : angle) - pi;
}

Quaternion nlerpScalar(Quaternion a, Quaternion b, float t)
{
    const float side = dot(a, b) < 0 ? -1.0f : 1.0f;
    return normalize(Quaternion{a.x * (1 - t) + b.x * side * t, a.y * (1 - t) + b.y * side * t,
                                a.z * (1 - t) + b.z * side * t, a.w * (1 - t) + b.w * side * t});
}

// The root bone's model matrix at a time: its own track sampled (the root
// has no parent bone, only, perhaps, nodes above it).
Matrix4x4 rootMatrix(const Binding& binding, const Skeleton& skeleton, float time)
{
    const Clip& clip = *binding.clip;
    const assets::ClipTrack& track = clip.tracks[binding.trackOf[binding.root]];
    const float at = std::max(time, 0.0f) * clip.info.sampleRate;
    const uint32_t i0 = std::min(static_cast<uint32_t>(at), clip.info.sampleCount - 1);
    const uint32_t i1 = std::min(i0 + 1, clip.info.sampleCount - 1);
    const float t = std::clamp(at - static_cast<float>(i0), 0.0f, 1.0f);
    const Vector3 p0 = trackTranslation(clip, track, i0), p1 = trackTranslation(clip, track, i1);
    const Vector3 s0 = trackScale(clip, track, i0), s1 = trackScale(clip, track, i1);
    Matrix4x4 m =
        trsMatrix(p0 + (p1 - p0) * t, nlerpScalar(trackRotation(clip, track, i0), trackRotation(clip, track, i1), t),
                  s0 + (s1 - s0) * t);
    return skeleton.hasOffset[binding.root] != 0 ? m * skeleton.offsets[binding.root] : m;
}

RootSample rootAt(const Binding& binding, const Skeleton& skeleton, float time)
{
    const Matrix4x4 m = rootMatrix(binding, skeleton, time);
    const Vector4& facing = m.rows[binding.facingAxis];
    // A turn of yaw about +y takes +z to (sin, 0, cos) and +x to (cos, 0, -sin).
    const float yaw = binding.facingAxis == 2 ? std::atan2(facing.x, facing.z) : std::atan2(-facing.z, facing.x);
    return {{m.rows[3].x, m.rows[3].y, m.rows[3].z}, yaw};
}

Binding* bind(const Clip& clip, const Skeleton& skeleton)
{
    Binding* binding = create<Binding>(tag);
    binding->clip = &clip;
    const size_t padded = size_t{skeleton.blocks} * wideLanes;
    binding->trackOf.resize(padded);
    binding->firstRotations.resize(padded);
    binding->firstPositions.resize(padded);
    binding->firstScales.resize(padded);
    for (Vector<uint8_t>* moving : {&binding->movingRotations, &binding->movingPositions, &binding->movingScales})
    {
        moving->resize(skeleton.blocks);
        std::fill(moving->begin(), moving->end(), uint8_t{0});
    }
    for (size_t j = 0; j < padded; ++j)
    {
        int32_t found = -1;
        for (size_t t = 0; j < skeleton.boneCount && t < clip.tracks.size() && found < 0; ++t)
        {
            found = clip.trackName(clip.tracks[t]) == skeleton.name(static_cast<uint32_t>(j)) ? static_cast<int32_t>(t)
                                                                                              : -1;
        }
        binding->trackOf[j] = found;
        if (found >= 0)
        {
            const assets::ClipTrack& track = clip.tracks[found];
            binding->firstRotations[j] = trackRotation(clip, track, 0);
            binding->firstPositions[j] = trackTranslation(clip, track, 0);
            binding->firstScales[j] = trackScale(clip, track, 0);
            const auto moves = [&](Vector<uint8_t>& moving, assets::ClipChannel channel) {
                if ((track.constant & static_cast<uint32_t>(channel)) == 0)
                {
                    moving[j / wideLanes] |= static_cast<uint8_t>(1u << (j % wideLanes));
                }
            };
            moves(binding->movingRotations, assets::ClipChannel::Rotation);
            moves(binding->movingPositions, assets::ClipChannel::Translation);
            moves(binding->movingScales, assets::ClipChannel::Scale);
        }
        else
        {
            binding->firstRotations[j] = skeleton.restRotations[j];
            binding->firstPositions[j] = skeleton.restPositions[j];
            binding->firstScales[j] = skeleton.restScales[j];
        }
    }
    for (uint32_t j = 0; j < skeleton.boneCount && binding->root < 0; ++j)
    {
        if (skeleton.parents[j] < 0)
        {
            binding->root = binding->trackOf[j] >= 0 ? static_cast<int32_t>(j) : -2;
        }
    }
    if (binding->root >= 0)
    {
        // Facing from the axis that lies flattest at the start, so its turn
        // about up is well defined.
        const Vector4& z = rootMatrix(*binding, skeleton, 0).rows[2];
        binding->facingAxis = z.x * z.x + z.z * z.z >= 0.25f * (z.x * z.x + z.y * z.y + z.z * z.z) ? 2 : 0;
        binding->first = rootAt(*binding, skeleton, 0);
        binding->last = rootAt(*binding, skeleton, clip.info.duration);
    }
    else
    {
        binding->root = -1;
    }
    return binding;
}

struct BindingKey
{
    AssetId clip;
    AssetId skeleton;
    bool operator==(const BindingKey& other) const
    {
        return clip == other.clip && skeleton == other.skeleton;
    }
};

struct BindingKeyHash
{
    uint64_t operator()(const BindingKey& key) const
    {
        return AssetIdHash()(key.clip) * 31 + AssetIdHash()(key.skeleton);
    }
};

// What's been read, by ID; null for an asset that couldn't be, so it isn't
// read again every frame (reloadAnimationAsset forgets it).
HashMap<AssetId, Skeleton*, AssetIdHash> skeletons{tag};
HashMap<AssetId, Clip*, AssetIdHash> clips{tag};
HashMap<BindingKey, Binding*, BindingKeyHash> bindings{tag};
HashMap<AssetId, StateMachine*, AssetIdHash> machines{tag};

// Loads in flight (ADR 0099), by ID: skeletons, clips, and state machines.
// An Animator using any of them holds still until they're published.
HashMap<AssetId, bool, AssetIdHash> loading{tag};

// Counts the changes to all of these: an asset published, or forgotten. What
// a pose found in them holds until it changes, so a crowd isn't looked up
// again every frame. Read before looking up, as that can load an asset.
uint64_t assetChanges = 1;

bool isLoading(const AssetId& id)
{
    return !isNone(id) && loading.find(id) != nullptr;
}

template <class T>
struct AnimationLoad
{
    AssetId id;
    HashMap<AssetId, T*, AssetIdHash>* into = nullptr;
    T* (*parse)(std::span<const uint8_t>) = nullptr;
    void (*published)(const T&) = nullptr;
    T* made = nullptr;
};

// The asset, or null: it couldn't be read, or it's loading (a load started
// now if need be; without job workers it's read before this returns).
template <class T>
T* cachedOrLoaded(HashMap<AssetId, T*, AssetIdHash>& into, const AssetId& id, T* (*parse)(std::span<const uint8_t>),
                  void (*published)(const T&) = nullptr)
{
    if (isNone(id))
    {
        return nullptr;
    }
    if (T** found = into.find(id))
    {
        return *found;
    }
    if (loading.find(id) != nullptr)
    {
        return nullptr;
    }
    loading.insertOrAssign(id, true);
    auto* load = create<AnimationLoad<T>>(tag);
    load->id = id;
    load->into = &into;
    load->parse = parse;
    load->published = published;
    assets::startLoad({
        .id = id,
        .context = load,
        .prepare =
            [](void* context, std::span<const uint8_t> bytes, bool found) {
                auto& self = *static_cast<AnimationLoad<T>*>(context);
                self.made = found ? self.parse(bytes) : nullptr;
            },
        .publish =
            [](void* context) {
                auto* self = static_cast<AnimationLoad<T>*>(context);
                loading.erase(self->id);
                self->into->insertOrAssign(self->id, self->made);
                ++assetChanges;
                if (self->made != nullptr && self->published != nullptr)
                {
                    self->published(*self->made);
                }
                destroy(tag, self);
            },
    });
    T** found = into.find(id);
    return found != nullptr ? *found : nullptr;
}

const Skeleton* skeletonOf(const AssetId& id)
{
    return cachedOrLoaded(skeletons, id, loadSkeleton);
}

const Clip* clipOf(const AssetId& id)
{
    return cachedOrLoaded(clips, id, loadClip);
}

const Binding* bindingOf(const AssetId& clipId, const AssetId& skeletonId, const Skeleton& skeleton)
{
    const Clip* clip = clipOf(clipId);
    if (clip == nullptr)
    {
        return nullptr;
    }
    const BindingKey key{clipId, skeletonId};
    if (Binding** found = bindings.find(key))
    {
        return *found;
    }
    Binding* made = bind(*clip, skeleton);
    bindings.insertOrAssign(key, made);
    return made;
}

// A state machine's clips start loading as soon as it's read.
void loadMachineClips(const StateMachine& machine)
{
    for (const assets::StateMotion& motion : machine.motions)
    {
        (void)clipOf(motion.clip);
    }
}

const StateMachine* machineOf(const AssetId& id)
{
    return cachedOrLoaded(machines, id, parseStateMachine, loadMachineClips);
}

// ---------------------------------------------------------------------------
// Poses
// ---------------------------------------------------------------------------

// What a state machine's motions play on a skeleton, by motion: each clip's
// binding and duration, found together once.
struct MachineClips
{
    uint64_t foundAt = 0; // assetChanges then
    Vector<const Binding*> bindings{tag};
    Vector<float> durations{tag};
};

HashMap<BindingKey, MachineClips*, BindingKeyHash> machineClips{tag}; // the machine's ID in place of a clip's

float clipDuration(const AssetId& id)
{
    const Clip* clip = clipOf(id);
    return clip != nullptr ? clip->info.duration : 0.0f;
}

// What plays an Animator's base (ADR 0162), from the components beside it:
// a ClipAnimationSource's clip, or a StateMachineAnimationSource's machine (which wins when
// both are there; the editor warns).
struct Source
{
    AssetId clip{};
    bool loop = true;
    AssetId machine{};
};

Source sourceOf(const ClipAnimationSource* clips, const StateMachineAnimationSource* machine)
{
    Source source;
    if (clips != nullptr)
    {
        source.clip = clips->clip;
        source.loop = clips->loop;
    }
    if (machine != nullptr)
    {
        source.machine = machine->stateMachine;
    }
    return source;
}

Source sourceOf(const ecs::World& world, ecs::Entity entity)
{
    return sourceOf(ecs::read<ClipAnimationSource>(world, entity),
                    ecs::read<StateMachineAnimationSource>(world, entity));
}

// One clip playing, with the one it's fading from.
struct Player
{
    AssetId clip{};
    float time = 0;
    AssetId previous{};
    float previousTime = 0;
    float fadeElapsed = 0;
    float fadeDuration = 0; // 0: no fade
    bool fresh = true;      // just started: an event at its first time counts
    // Resolved on the main thread before the jobs run.
    const Binding* binding = nullptr;
    const Binding* previousBinding = nullptr;
    uint64_t resolvedAt = 0; // assetChanges then; 0: not since it started

    void start(const AssetId& next, float fadeSeconds)
    {
        if (fadeSeconds > 0 && !isNone(clip))
        {
            previous = clip;
            previousTime = time;
            fadeElapsed = 0;
            fadeDuration = fadeSeconds;
        }
        else
        {
            previous = {};
            fadeDuration = 0;
        }
        clip = next;
        time = 0;
        fresh = true;
        resolvedAt = 0;
    }
};

// A state machine's state playing (ADR 0081): its clips at their weights,
// kept in step by one phase, so a blend space's walk and run plant their
// feet together.
struct StatePlay
{
    int32_t state = -1;
    float phase = 0; // 0 to 1 through the state
    bool fresh = true;
    // From the parameters, refreshed on the main thread every frame.
    uint32_t count = 0;
    AssetId clips[maxStateClips]{};
    float weights[maxStateClips]{};
    float durations[maxStateClips]{};
    const Binding* bindings[maxStateClips]{};
    float duration = 0; // the clips' durations, weighted
};

struct MachinePlay
{
    AssetId id{};
    const StateMachine* machine = nullptr;
    uint64_t foundAt = 0;                // assetChanges when `machine` was looked up
    const MachineClips* clips = nullptr; // its clips on the pose's skeleton
    uint64_t clipsAt = 0;                // assetChanges when `clips` was
    Vector<float> parameters{tag};
    StatePlay current;
    StatePlay previous;
    float fadeElapsed = 0;
    float fadeDuration = 0;
    int32_t transition = -1; // the transition last taken, by its place in the file (ADR 0165)

    void enter(uint32_t state, float blendSeconds, int32_t taken)
    {
        transition = taken;
        if (blendSeconds > 0 && current.state >= 0)
        {
            previous = current;
            fadeElapsed = 0;
            fadeDuration = blendSeconds;
        }
        else
        {
            previous = StatePlay{};
            fadeDuration = 0;
        }
        current = StatePlay{};
        current.state = static_cast<int32_t>(state);
    }
};

struct Layer
{
    bool active = false;
    LayerDesc desc{};
    Player player;
    float weight = 0;
    float fadeRate = 0; // weight per second toward desc.weight (or 0 when clearing)
    bool clearing = false;
    Vector<MaskEntry> mask{tag};
    Vector<float> boneWeights{tag}; // from the mask, per bone (padded); empty: unmasked
    bool masked = false;
};

enum class IkKind : uint32_t
{
    None,
    TwoBone,
    LookAt,
};

struct IkSlot
{
    IkKind kind = IkKind::None;
    TwoBoneIkDesc twoBone{};
    LookAtDesc lookAt{};
    float weight = 0;
    float goal = 0;
    float fadeRate = 0; // weight per second toward the goal (or 0 when clearing)
    bool clearing = false;
};

// A window open on a pose: from which source (0 the base, 1 + a layer), clip,
// and window of it.
struct WindowState
{
    AssetId clip{};
    uint32_t source = 0;
    uint32_t window = 0;
    float end = 0;
    ActiveAnimationWindow open{};
    bool seen = false;
};

// What a thread evaluates poses in, one after another: the pose's local
// transforms, and two more sets, sampled before blending into them. A set for
// each pose would be more than a crowd's CPU caches hold.
struct Workspace
{
    Vector<QuaternionWide> rotations{tag};
    Vector<Vector3Wide> positions{tag};
    Vector<Vector3Wide> scales{tag};
    Vector<QuaternionWide> scratchRotations{tag};
    Vector<Vector3Wide> scratchPositions{tag};
    Vector<Vector3Wide> scratchScales{tag};
    Vector<QuaternionWide> fadeRotations{tag};
    Vector<Vector3Wide> fadePositions{tag};
    Vector<Vector3Wide> fadeScales{tag};

    void fit(uint32_t blocks)
    {
        if (blocks <= rotations.size())
        {
            return;
        }
        for (Vector<QuaternionWide>* set : {&rotations, &scratchRotations, &fadeRotations})
        {
            set->resize(blocks);
        }
        for (Vector<Vector3Wide>* set :
             {&positions, &scratchPositions, &fadePositions, &scales, &scratchScales, &fadeScales})
        {
            set->resize(blocks);
        }
    }
};

struct Pose
{
    const ecs::World* world = nullptr;
    ecs::Entity entity{};
    uint32_t index = 0;    // in the pool
    uint32_t handle = 0;   // its entity's PoseHandle when last gathered
    uint64_t gathered = 0; // the last gathering that found it
    AssetId skeletonId{};
    const Skeleton* skeleton = nullptr;
    uint64_t skeletonAt = 0; // assetChanges when `skeleton` was looked up
    uint32_t blocks = 0;
    Vector<Matrix4x4> model{tag};
    Vector<uint8_t> marks{tag}; // per bone: IK's subtree
    // From the Animator, each frame.
    float speed = 1;
    bool loop = true;
    bool rootMotion = false;
    Player base;
    MachinePlay machine;
    Layer layers[maxLayers];
    IkSlot ik[maxIkSlots];
    Matrix4x4 toModel = Matrix4x4::identity(); // world to model space, for IK targets
    RootMotion moved{{0, 0, 0}, Quaternion::identity()};
    Vector<WindowState> windows{tag};
    bool posed = false;
    // The editor's preview (ADR 0161): a clip played in place of the
    // Animator's own clip and state machine, the component left as it is.
    bool overridden = false;
    AssetId preview{};

    void fit(const Skeleton* next)
    {
        skeleton = next;
        blocks = next != nullptr ? next->blocks : 0;
        model.resize(next != nullptr ? next->boneCount : 0);
        std::fill(model.begin(), model.end(), Matrix4x4::identity());
        marks.resize(model.size());
        std::fill(marks.begin(), marks.end(), uint8_t{0});
        for (Layer& layer : layers)
        {
            layer.boneWeights.clear();
            layer.masked = false;
            layer.player.resolvedAt = 0;
        }
        base.resolvedAt = 0;
        machine.clips = nullptr;
        // Bones by index mean nothing on another skeleton.
        for (IkSlot& slot : ik)
        {
            slot = IkSlot{};
        }
        posed = false;
    }
};

struct PoseKey
{
    const ecs::World* world;
    uint64_t entity;
    bool operator==(const PoseKey& other) const
    {
        return world == other.world && entity == other.entity;
    }
};

struct PoseKeyHash
{
    uint64_t operator()(const PoseKey& key) const
    {
        return Hash<uint64_t>()(static_cast<uint64_t>(reinterpret_cast<uintptr_t>(key.world)) * 0x9e3779b97f4a7c15ull ^
                                key.entity);
    }
};

Vector<Pose*> pool{tag}; // null: a free slot
Vector<uint32_t> freeSlots{tag};
HashMap<PoseKey, uint32_t, PoseKeyHash> poseOf{tag};

// The last update's events, every world's, each world's by timestamp.
struct Recorded
{
    const ecs::World* world;
    AnimationEvent event;
};
Vector<Recorded> recorded{tag};

// Drops a world's events, keeping the others' in order.
void forgetEvents(const ecs::World& world)
{
    size_t kept = 0;
    for (size_t i = 0; i < recorded.size(); ++i)
    {
        if (recorded[i].world != &world)
        {
            recorded[kept++] = recorded[i];
        }
    }
    recorded.resize(kept);
}

Pose* findPose(const ecs::World& world, ecs::Entity entity)
{
    const uint32_t* index = poseOf.find({&world, entity.value});
    return index != nullptr ? pool[*index] : nullptr;
}

void freePose(uint32_t index)
{
    Pose* pose = pool[index];
    poseOf.erase({pose->world, pose->entity.value});
    destroy(tag, pose);
    pool[index] = nullptr;
    freeSlots.pushBack(index);
}

// The entity's pose, made if it has an Animator and none yet; its skeleton
// read (again, if the Animator names another). `handle` is the entity's
// PoseHandle, which finds it sooner, or 0.
Pose* ensurePose(const ecs::World& world, ecs::Entity entity, const Animator& animator, uint32_t handle)
{
    Pose* pose = handle != 0 && handle <= pool.size() ? pool[handle - 1] : nullptr;
    if (pose == nullptr || pose->world != &world || pose->entity.value != entity.value)
    {
        pose = findPose(world, entity); // none, or a copy of another entity's
    }
    if (pose == nullptr)
    {
        pose = create<Pose>(tag);
        pose->world = &world;
        pose->entity = entity;
        uint32_t index;
        if (!freeSlots.empty())
        {
            index = freeSlots.back();
            freeSlots.popBack();
            pool[index] = pose;
        }
        else
        {
            index = static_cast<uint32_t>(pool.size());
            pool.pushBack(pose);
        }
        pose->index = index;
        poseOf.insertOrAssign({&world, entity.value}, index);
        pose->base.clip = sourceOf(world, entity).clip;
    }
    if (pose->skeletonAt != assetChanges || !(pose->skeletonId == animator.skeleton))
    {
        pose->skeletonAt = assetChanges;
        const Skeleton* skeleton = skeletonOf(animator.skeleton);
        if (!(pose->skeletonId == animator.skeleton) || pose->skeleton != skeleton)
        {
            pose->skeletonId = animator.skeleton;
            pose->fit(skeleton);
        }
    }
    return pose;
}

// The same by entity; null without an Animator.
Pose* ensurePose(const ecs::World& world, ecs::Entity entity)
{
    const Animator* animator = ecs::read<Animator>(world, entity);
    return animator != nullptr ? ensurePose(world, entity, *animator, 0) : nullptr;
}

// The pose follows its Animator: a new clip cuts to it (play() keeps the two
// the same), a new state machine starts in its start state.
void sync(Pose& pose, const Animator& animator, const Source& source)
{
    const AssetId clip = pose.overridden ? pose.preview : source.clip;
    const AssetId machineId = pose.overridden ? AssetId{} : source.machine;
    if (!(clip == pose.base.clip))
    {
        pose.base.start(clip, 0);
    }
    pose.speed = animator.speed;
    pose.loop = pose.overridden || source.loop;
    pose.rootMotion = animator.rootMotion;
    MachinePlay& play = pose.machine;
    if (play.foundAt == assetChanges && machineId == play.id)
    {
        return;
    }
    play.foundAt = assetChanges;
    const StateMachine* machine = machineOf(machineId);
    if (!(machineId == play.id) || machine != play.machine)
    {
        play.id = machineId;
        play.machine = machine;
        play.clips = nullptr;
        play.parameters.clear();
        play.current = StatePlay{};
        play.previous = StatePlay{};
        play.fadeDuration = 0;
        play.transition = -1;
        if (machine != nullptr)
        {
            for (const assets::StateParameter& parameter : machine->parameters)
            {
                play.parameters.pushBack(parameter.defaultValue);
            }
            play.current.state = static_cast<int32_t>(machine->info.start);
        }
    }
}

bool playsMachine(const Pose& pose)
{
    return pose.machine.machine != nullptr && pose.machine.current.state >= 0;
}

// Per-bone weights from a layer's mask: each entry's bone and everything
// below it, later entries over earlier ones.
void buildMask(Layer& layer, const Skeleton& skeleton)
{
    layer.masked = !layer.mask.empty();
    if (!layer.masked)
    {
        layer.boneWeights.clear();
        return;
    }
    layer.boneWeights.resize(size_t{skeleton.blocks} * wideLanes);
    std::fill(layer.boneWeights.begin(), layer.boneWeights.end(), 0.0f);
    for (const MaskEntry& entry : layer.mask)
    {
        if (entry.bone < 0 || static_cast<uint32_t>(entry.bone) >= skeleton.boneCount)
        {
            continue;
        }
        for (uint32_t j = static_cast<uint32_t>(entry.bone); j < skeleton.boneCount; ++j)
        {
            int32_t up = static_cast<int32_t>(j);
            while (up > entry.bone)
            {
                up = skeleton.parents[up];
            }
            if (up == entry.bone)
            {
                layer.boneWeights[j] = std::clamp(entry.weight, 0.0f, 1.0f);
            }
        }
    }
}

float advanceTime(float time, float delta, float duration, bool loop)
{
    time += delta;
    if (duration <= 0)
    {
        return 0;
    }
    if (loop)
    {
        time = std::fmod(time, duration);
        return time < 0 ? time + duration : time;
    }
    return std::clamp(time, 0.0f, duration);
}

void advancePlayer(Player& player, float delta, float speed, bool loop)
{
    player.time = advanceTime(player.time, delta * speed, clipDuration(player.clip), loop);
    player.fresh = false;
    if (player.fadeDuration > 0)
    {
        player.previousTime = advanceTime(player.previousTime, delta * speed, clipDuration(player.previous), loop);
        player.fadeElapsed += delta;
        if (player.fadeElapsed >= player.fadeDuration)
        {
            player.fadeDuration = 0;
            player.previous = {};
        }
    }
}

// Moves a state's phase on; how far, for its transitions' exit times.
StateProgress advanceState(const MachinePlay& play, StatePlay& state, float delta, float speed)
{
    const assets::StateEntry& entry = play.machine->states[static_cast<uint32_t>(state.state)];
    StateProgress progress{state.phase, state.phase, 0, entry.loop != 0, state.phase, 0};
    if (state.duration > 0)
    {
        progress.rate = entry.speed * speed / state.duration;
        const float raw = state.phase + delta * progress.rate;
        progress.raw = raw;
        if (progress.loop)
        {
            const float turns = std::floor(raw);
            state.phase = raw - turns;
            progress.wraps = turns > 0 ? static_cast<uint32_t>(turns) : 0;
        }
        else
        {
            state.phase = std::clamp(raw, 0.0f, 1.0f);
        }
    }
    progress.after = state.phase;
    state.fresh = false;
    return progress;
}

// --- Wide sampling and blending --------------------------------------------

QuaternionWide add(const QuaternionWide& a, const QuaternionWide& b)
{
    return {a.x + b.x, a.y + b.y, a.z + b.z, a.w + b.w};
}

QuaternionWide scale(const QuaternionWide& q, FloatWide s)
{
    return {q.x * s, q.y * s, q.z * s, q.w * s};
}

FloatWide dot(const QuaternionWide& a, const QuaternionWide& b)
{
    return multiplyAdd(a.x, b.x, multiplyAdd(a.y, b.y, multiplyAdd(a.z, b.z, a.w * b.w)));
}

QuaternionWide normalize(const QuaternionWide& q)
{
    return scale(q, FloatWide::splat(1.0f) / sqrt(dot(q, q)));
}

QuaternionWide conjugate(const QuaternionWide& q)
{
    return {-q.x, -q.y, -q.z, q.w};
}

// Normalized lerp along the shorter way: b is flipped where the two point
// apart (a quaternion and its negation are the same rotation).
QuaternionWide nlerp(const QuaternionWide& a, const QuaternionWide& b, FloatWide t)
{
    const FloatWide side = max(min(dot(a, b) * 1e30f, FloatWide::splat(1.0f)), FloatWide::splat(-1.0f));
    return normalize(add(scale(a, FloatWide::splat(1.0f) - t), scale(b, side * t)));
}

Vector3Wide lerpWide(const Vector3Wide& a, const Vector3Wide& b, FloatWide t)
{
    return a + (b - a) * t;
}

Vector3Wide multiplyWide(const Vector3Wide& a, const Vector3Wide& b)
{
    return {a.x * b.x, a.y * b.y, a.z * b.z};
}

// One sample of a block's rotations: trackRotation for each lane in
// `moving` (the others keep what's there), worked out together.
void sampleRotations(const Clip& clip, const int32_t* tracks, uint32_t moving, uint32_t sample, Quaternion* out)
{
    alignas(32) float three[3][wideLanes] = {};
    uint32_t dropped[wideLanes] = {};
    for (uint32_t left = moving; left != 0; left &= left - 1)
    {
        const int lane = std::countr_zero(left);
        const uint16_t* packed =
            clip.rotations.data() + (size_t{clip.tracks[tracks[lane]].rotationOffset} + sample) * 4;
        three[0][lane] = packed[0];
        three[1][lane] = packed[1];
        three[2][lane] = packed[2];
        dropped[lane] = packed[3] & 3;
    }
    FloatWide sum = FloatWide::splat(0);
    const FloatWide one = FloatWide::splat(1);
    for (float (&component)[wideLanes] : three)
    {
        const FloatWide value =
            (FloatWide::load(component) / FloatWide::splat(65535.0f) * 2.0f - one) * FloatWide::splat(0.70710678f);
        sum = sum + value * value;
        value.store(component);
    }
    alignas(32) float largest[wideLanes];
    sqrt(max(one - sum, FloatWide::splat(0))).store(largest);
    for (uint32_t left = moving; left != 0; left &= left - 1)
    {
        const int lane = std::countr_zero(left);
        const float x = three[0][lane], y = three[1][lane], z = three[2][lane], w = largest[lane];
        switch (dropped[lane])
        {
        case 0:
            out[lane] = {w, x, y, z};
            break;
        case 1:
            out[lane] = {x, w, y, z};
            break;
        case 2:
            out[lane] = {x, y, w, z};
            break;
        default:
            out[lane] = {x, y, z, w};
            break;
        }
    }
}

// A block's positions or scales: the first sample's, with the lanes that
// move interpolated.
Vector3Wide sampleVectors(const Clip& clip, const int32_t* tracks, uint32_t moving, uint32_t i0, uint32_t i1,
                          FloatWide t, const Vector3* first,
                          Vector3 (*sampleTrack)(const Clip&, const assets::ClipTrack&, uint32_t))
{
    if (moving == 0)
    {
        return Vector3Wide::load(first);
    }
    Vector3 a[wideLanes], b[wideLanes];
    std::copy_n(first, wideLanes, a);
    std::copy_n(first, wideLanes, b);
    for (uint32_t left = moving; left != 0; left &= left - 1)
    {
        const int lane = std::countr_zero(left);
        a[lane] = sampleTrack(clip, clip.tracks[tracks[lane]], i0);
        b[lane] = sampleTrack(clip, clip.tracks[tracks[lane]], i1);
    }
    return lerpWide(Vector3Wide::load(a), Vector3Wide::load(b), t);
}

// Samples a binding at a time into a set, wideLanes bones at a time: the two
// samples of what moves are decoded, then interpolated together.
void sample(const Skeleton& skeleton, const Binding* binding, float time, QuaternionWide* rotations,
            Vector3Wide* positions, Vector3Wide* scales)
{
    if (binding == nullptr)
    {
        for (uint32_t b = 0; b < skeleton.blocks; ++b)
        {
            const size_t first = size_t{b} * wideLanes;
            rotations[b] = normalize(QuaternionWide::load(skeleton.restRotations.data() + first));
            positions[b] = Vector3Wide::load(skeleton.restPositions.data() + first);
            scales[b] = Vector3Wide::load(skeleton.restScales.data() + first);
        }
        return;
    }
    const Clip& clip = *binding->clip;
    const float at = std::max(time, 0.0f) * clip.info.sampleRate;
    const uint32_t i0 = std::min(static_cast<uint32_t>(at), clip.info.sampleCount - 1);
    const uint32_t i1 = std::min(i0 + 1, clip.info.sampleCount - 1);
    const FloatWide t = FloatWide::splat(std::clamp(at - static_cast<float>(i0), 0.0f, 1.0f));
    for (uint32_t b = 0; b < skeleton.blocks; ++b)
    {
        const size_t first = size_t{b} * wideLanes;
        const int32_t* tracks = binding->trackOf.data() + first;
        Quaternion ra[wideLanes], rb[wideLanes];
        std::copy_n(binding->firstRotations.data() + first, wideLanes, ra);
        std::copy_n(binding->firstRotations.data() + first, wideLanes, rb);
        if (const uint32_t moving = binding->movingRotations[b]; moving != 0)
        {
            sampleRotations(clip, tracks, moving, i0, ra);
            sampleRotations(clip, tracks, moving, i1, rb);
        }
        rotations[b] = nlerp(QuaternionWide::load(ra), QuaternionWide::load(rb), t);
        positions[b] = sampleVectors(clip, tracks, binding->movingPositions[b], i0, i1, t,
                                     binding->firstPositions.data() + first, trackTranslation);
        scales[b] = sampleVectors(clip, tracks, binding->movingScales[b], i0, i1, t,
                                  binding->firstScales.data() + first, trackScale);
    }
}

// Blends `from` into the target set by t (0 keeps the target).
void blendInto(uint32_t blocks, QuaternionWide* rotations, Vector3Wide* positions, Vector3Wide* scales,
               const QuaternionWide* fromRotations, const Vector3Wide* fromPositions, const Vector3Wide* fromScales,
               float t)
{
    const FloatWide share = FloatWide::splat(t);
    for (uint32_t b = 0; b < blocks; ++b)
    {
        rotations[b] = nlerp(rotations[b], fromRotations[b], share);
        positions[b] = lerpWide(positions[b], fromPositions[b], share);
        scales[b] = lerpWide(scales[b], fromScales[b], share);
    }
}

// A player into the target set, crossfaded from its previous clip through
// the fade set.
void samplePlayer(Workspace& work, const Skeleton& skeleton, const Player& player, QuaternionWide* rotations,
                  Vector3Wide* positions, Vector3Wide* scales)
{
    sample(skeleton, player.binding, player.time, rotations, positions, scales);
    if (player.fadeDuration <= 0 || player.previousBinding == nullptr)
    {
        return;
    }
    sample(skeleton, player.previousBinding, player.previousTime, work.fadeRotations.data(), work.fadePositions.data(),
           work.fadeScales.data());
    const FloatWide t = FloatWide::splat(std::clamp(player.fadeElapsed / player.fadeDuration, 0.0f, 1.0f));
    for (uint32_t b = 0; b < skeleton.blocks; ++b)
    {
        rotations[b] = nlerp(work.fadeRotations[b], rotations[b], t);
        positions[b] = lerpWide(work.fadePositions[b], positions[b], t);
        scales[b] = lerpWide(work.fadeScales[b], scales[b], t);
    }
}

// A state's clips into the target set at their weights, each after the
// first sampled into the scratch set and blended in by its share so far.
void sampleState(Workspace& work, const Skeleton& skeleton, const StatePlay& state, QuaternionWide* rotations,
                 Vector3Wide* positions, Vector3Wide* scales)
{
    if (state.count == 0)
    {
        sample(skeleton, nullptr, 0, rotations, positions, scales);
        return;
    }
    sample(skeleton, state.bindings[0], state.phase * state.durations[0], rotations, positions, scales);
    float sum = state.weights[0];
    for (uint32_t i = 1; i < state.count; ++i)
    {
        if (state.weights[i] <= 0)
        {
            continue;
        }
        sample(skeleton, state.bindings[i], state.phase * state.durations[i], work.scratchRotations.data(),
               work.scratchPositions.data(), work.scratchScales.data());
        sum += state.weights[i];
        blendInto(skeleton.blocks, rotations, positions, scales, work.scratchRotations.data(),
                  work.scratchPositions.data(), work.scratchScales.data(), state.weights[i] / sum);
    }
}

// The base into the pose: its clip, or its state machine's state, each
// crossfaded from what it's leaving.
void sampleBase(Workspace& work, const Pose& pose)
{
    const Skeleton& skeleton = *pose.skeleton;
    if (!playsMachine(pose))
    {
        samplePlayer(work, skeleton, pose.base, work.rotations.data(), work.positions.data(), work.scales.data());
        return;
    }
    const MachinePlay& play = pose.machine;
    sampleState(work, skeleton, play.current, work.rotations.data(), work.positions.data(), work.scales.data());
    if (play.fadeDuration <= 0 || play.previous.state < 0)
    {
        return;
    }
    sampleState(work, skeleton, play.previous, work.fadeRotations.data(), work.fadePositions.data(),
                work.fadeScales.data());
    blendInto(skeleton.blocks, work.rotations.data(), work.positions.data(), work.scales.data(),
              work.fadeRotations.data(), work.fadePositions.data(), work.fadeScales.data(),
              1.0f - std::clamp(play.fadeElapsed / play.fadeDuration, 0.0f, 1.0f));
}

void applyLayer(Workspace& work, const Skeleton& skeleton, const Layer& layer)
{
    samplePlayer(work, skeleton, layer.player, work.scratchRotations.data(), work.scratchPositions.data(),
                 work.scratchScales.data());
    const Binding* binding = layer.player.binding;
    for (uint32_t b = 0; b < skeleton.blocks; ++b)
    {
        FloatWide w = FloatWide::splat(layer.weight);
        if (layer.masked)
        {
            w = w * FloatWide::load(layer.boneWeights.data() + size_t{b} * wideLanes);
        }
        if (layer.desc.blend == LayerBlend::Override)
        {
            work.rotations[b] = nlerp(work.rotations[b], work.scratchRotations[b], w);
            work.positions[b] = lerpWide(work.positions[b], work.scratchPositions[b], w);
            work.scales[b] = lerpWide(work.scales[b], work.scratchScales[b], w);
            continue;
        }
        if (binding == nullptr)
        {
            continue;
        }
        // Additive: the difference from the clip's first sample, scaled by
        // the weight, on top of the pose.
        const size_t first = size_t{b} * wideLanes;
        const QuaternionWide reference = QuaternionWide::load(binding->firstRotations.data() + first);
        const QuaternionWide delta = work.scratchRotations[b] * conjugate(reference);
        work.rotations[b] =
            normalize(nlerp(QuaternionWide::splat(Quaternion::identity()), delta, w) * work.rotations[b]);
        const Vector3Wide positionReference = Vector3Wide::load(binding->firstPositions.data() + first);
        work.positions[b] = work.positions[b] + (work.scratchPositions[b] - positionReference) * w;
        const Vector3Wide scaleReference = Vector3Wide::load(binding->firstScales.data() + first);
        const Vector3Wide one = Vector3Wide::splat({1, 1, 1});
        const Vector3Wide ratio = {work.scratchScales[b].x / scaleReference.x,
                                   work.scratchScales[b].y / scaleReference.y,
                                   work.scratchScales[b].z / scaleReference.z};
        work.scales[b] = multiplyWide(work.scales[b], lerpWide(one, ratio, w));
    }
}

// Local to model space, parents first: model = local * offset * parent's.
// The local matrices (trsMatrix) are made a block at a time.
void hierarchy(const Workspace& work, Pose& pose)
{
    const Skeleton& skeleton = *pose.skeleton;
    const FloatWide one = FloatWide::splat(1), two = FloatWide::splat(2);
    alignas(32) float rows[4][3][wideLanes]; // by row and column; the last column is 0, 0, 0, 1
    for (uint32_t b = 0; b < skeleton.blocks; ++b)
    {
        const QuaternionWide& q = work.rotations[b];
        const Vector3Wide& scale = work.scales[b];
        const FloatWide xx = q.x * q.x, yy = q.y * q.y, zz = q.z * q.z;
        const FloatWide xy = q.x * q.y, wz = q.z * q.w, xz = q.z * q.x;
        const FloatWide wy = q.y * q.w, yz = q.y * q.z, wx = q.x * q.w;
        ((one - two * (yy + zz)) * scale.x).store(rows[0][0]);
        (two * (xy + wz) * scale.x).store(rows[0][1]);
        (two * (xz - wy) * scale.x).store(rows[0][2]);
        (two * (xy - wz) * scale.y).store(rows[1][0]);
        ((one - two * (zz + xx)) * scale.y).store(rows[1][1]);
        (two * (yz + wx) * scale.y).store(rows[1][2]);
        (two * (xz + wy) * scale.z).store(rows[2][0]);
        (two * (yz - wx) * scale.z).store(rows[2][1]);
        ((one - two * (yy + xx)) * scale.z).store(rows[2][2]);
        work.positions[b].x.store(rows[3][0]);
        work.positions[b].y.store(rows[3][1]);
        work.positions[b].z.store(rows[3][2]);
        const uint32_t first = b * wideLanes;
        const uint32_t count = std::min<uint32_t>(wideLanes, skeleton.boneCount - first);
        for (uint32_t lane = 0; lane < count; ++lane)
        {
            const uint32_t j = first + lane;
            SimdMatrix m;
            for (int row = 0; row < 4; ++row)
            {
                m.rows[row] =
                    SimdVector::set(rows[row][0][lane], rows[row][1][lane], rows[row][2][lane], row == 3 ? 1.0f : 0.0f);
            }
            if (skeleton.hasOffset[j] != 0)
            {
                m = m * SimdMatrix::load(skeleton.offsets[j]);
            }
            const int32_t parent = skeleton.parents[j];
            pose.model[j] =
                (parent >= 0 ? m * SimdMatrix::load(pose.model[static_cast<uint32_t>(parent)]) : m).toMatrix4x4();
        }
    }
}

// --- What clips do in a frame: events, windows, root motion ----------------

// A clip's part in the base or a layer for one update: where it was, how far
// the update plays it, and its weight.
struct Contribution
{
    AssetId clip{};
    const Binding* binding = nullptr;
    float time = 0;   // before the update
    float amount = 0; // clip seconds the update plays it (never backward)
    float duration = 0;
    float weight = 0;
    float rate = 0; // clip seconds per second
    bool loop = false;
    bool fresh = false;
};

constexpr uint32_t maxContributions = 2 * maxStateClips;

float fadeShare(float elapsed, float duration)
{
    return duration > 0 ? std::clamp(elapsed / duration, 0.0f, 1.0f) : 1.0f;
}

// Durations come from the bindings: these run in the pose jobs too, where
// the caches mustn't be touched.
float durationOf(const Binding* binding)
{
    return binding != nullptr ? binding->clip->info.duration : 0.0f;
}

uint32_t playerContributions(const Player& player, float delta, float speed, bool loop, float weight, Contribution* out)
{
    uint32_t count = 0;
    const float t =
        player.fadeDuration > 0 && !isNone(player.previous) ? fadeShare(player.fadeElapsed, player.fadeDuration) : 1.0f;
    const float amount = std::max(delta * speed, 0.0f);
    if (!isNone(player.clip))
    {
        out[count++] = {player.clip, player.binding, player.time, amount,      durationOf(player.binding),
                        weight * t,  speed,          loop,        player.fresh};
    }
    if (t < 1)
    {
        out[count++] = {player.previous,
                        player.previousBinding,
                        player.previousTime,
                        amount,
                        durationOf(player.previousBinding),
                        weight * (1 - t),
                        speed,
                        loop,
                        false};
    }
    return count;
}

uint32_t stateContributions(const MachinePlay& play, const StatePlay& state, float delta, float speed, float weight,
                            Contribution* out)
{
    if (state.state < 0 || state.duration <= 0)
    {
        return 0;
    }
    const assets::StateEntry& entry = play.machine->states[static_cast<uint32_t>(state.state)];
    const float phaseRate = entry.speed * speed / state.duration;
    for (uint32_t i = 0; i < state.count; ++i)
    {
        const float rate = phaseRate * state.durations[i];
        out[i] = {state.clips[i],
                  state.bindings[i],
                  state.phase * state.durations[i],
                  std::max(delta * rate, 0.0f),
                  state.durations[i],
                  weight * state.weights[i],
                  rate,
                  entry.loop != 0,
                  state.fresh};
    }
    return state.count;
}

uint32_t baseContributions(const Pose& pose, float delta, Contribution* out)
{
    if (!playsMachine(pose))
    {
        return playerContributions(pose.base, delta, pose.speed, pose.loop, 1.0f, out);
    }
    const MachinePlay& play = pose.machine;
    const float t = play.previous.state >= 0 ? fadeShare(play.fadeElapsed, play.fadeDuration) : 1.0f;
    uint32_t count = stateContributions(play, play.current, delta, pose.speed, t, out);
    if (t < 1)
    {
        count += stateContributions(play, play.previous, delta, pose.speed, 1 - t, out + count);
    }
    return count;
}

float timeAfter(const Contribution& c)
{
    if (c.duration <= 0)
    {
        return 0;
    }
    return c.loop ? std::fmod(c.time + c.amount, c.duration) : std::min(c.time + c.amount, c.duration);
}

uint32_t wrapsOf(const Contribution& c)
{
    return c.loop && c.duration > 0 ? static_cast<uint32_t>((c.time + c.amount) / c.duration) : 0;
}

// Whether the update passes `time` on the clip, and how far through the
// update it does (0 to 1), the first time. A clip that just started passes
// its start too.
bool passes(const Contribution& c, float time, float& share)
{
    if (c.amount <= 0 || c.duration <= 0)
    {
        return false;
    }
    float at = time;
    if (c.loop)
    {
        while (c.fresh ? at < c.time : at <= c.time)
        {
            at += c.duration;
        }
    }
    else if (c.fresh ? at < c.time : at <= c.time)
    {
        return false;
    }
    if (at > c.time + c.amount)
    {
        return false;
    }
    share = (at - c.time) / c.amount;
    return true;
}

// The clip with the most weight, or -1.
int32_t dominant(const Contribution* contributions, uint32_t count)
{
    int32_t best = -1;
    for (uint32_t i = 0; i < count; ++i)
    {
        if (contributions[i].weight > 0 && contributions[i].binding != nullptr &&
            (best < 0 || contributions[i].weight > contributions[best].weight))
        {
            best = static_cast<int32_t>(i);
        }
    }
    return best;
}

// Times within the update: it covers the last frame's start to this one's.
struct FrameClock
{
    uint64_t start;
    float delta;

    uint64_t at(float share) const
    {
        const double back = (1.0 - share) * static_cast<double>(delta) * 1e9;
        return back >= static_cast<double>(start) ? 0 : start - static_cast<uint64_t>(back);
    }
};

void record(const ecs::World& world, const Pose& pose, AnimationEventKind kind, uint32_t name, float clipTime,
            uint64_t timestamp)
{
    recorded.pushBack({&world, {pose.entity, kind, name, clipTime, timestamp}});
}

// One source's events and windows (0 the base, 1 + a layer), from the clip
// with the most weight in it.
void passEvents(const ecs::World& world, Pose& pose, uint32_t source, const Contribution* contributions, uint32_t count,
                const FrameClock& clock)
{
    for (WindowState& window : pose.windows)
    {
        if (window.source == source)
        {
            window.seen = false;
        }
    }
    const int32_t best = dominant(contributions, count);
    const Contribution* one = best >= 0 ? &contributions[best] : nullptr;
    const Clip* clip = one != nullptr ? one->binding->clip : nullptr;
    if (clip != nullptr)
    {
        float share = 0;
        for (const assets::ClipEvent& event : clip->events)
        {
            if (passes(*one, event.time, share))
            {
                record(world, pose, AnimationEventKind::Event, event.name, event.time, clock.at(share));
            }
        }
        const float now = timeAfter(*one);
        const bool atEnd = !one->loop && now >= one->duration;
        for (uint32_t w = 0; w < clip->windows.size(); ++w)
        {
            const assets::ClipAnimationWindow& window = clip->windows[w];
            if (!(window.start <= now && (now < window.end || (atEnd && window.end >= one->duration))))
            {
                continue;
            }
            const uint64_t closes =
                one->rate > 0 ? clock.start + static_cast<uint64_t>(std::max(window.end - now, 0.0f) / one->rate * 1e9)
                              : UINT64_MAX;
            WindowState* open = nullptr;
            for (WindowState& state : pose.windows)
            {
                if (state.source == source && state.window == w && state.clip == one->clip)
                {
                    open = &state;
                }
            }
            if (open != nullptr)
            {
                open->seen = true;
                open->open.closes = closes;
                continue;
            }
            const uint64_t opened = passes(*one, window.start, share) ? clock.at(share) : clock.start;
            pose.windows.pushBack({one->clip, source, w, window.end, {window.name, opened, closes}, true});
            record(world, pose, AnimationEventKind::AnimationWindowOpen, window.name, window.start, opened);
        }
    }
    // What's no longer open closed: when its clip passed its end, or now.
    for (size_t i = pose.windows.size(); i-- > 0;)
    {
        const WindowState& state = pose.windows[i];
        if (state.source != source || state.seen)
        {
            continue;
        }
        float share = 0;
        const bool passed = one != nullptr && state.clip == one->clip && passes(*one, state.end, share);
        record(world, pose, AnimationEventKind::AnimationWindowClose, state.open.name, state.end,
               passed ? clock.at(share) : clock.start);
        pose.windows.removeSwap(i);
    }
}

// The root's travel from its clip's start to a time: along the ground, and
// turned about up.
struct Travel
{
    Vector3 translation{};
    float yaw = 0;
};

Travel travel(const Binding& binding, const Skeleton& skeleton, float time)
{
    const RootSample at = rootAt(binding, skeleton, time);
    const Vector3 moved = at.position - binding.first.position;
    return {{moved.x, 0, moved.z}, wrapAngle(at.yaw - binding.first.yaw)};
}

// What one clip's root did over the update, in the character's frame: the
// character turned with the root, so the root's travel is turned back by
// how far it had turned before.
Travel frameTravel(const Contribution& c, const Skeleton& skeleton)
{
    const Binding& binding = *c.binding;
    const Travel before = travel(binding, skeleton, c.time);
    const Travel after = travel(binding, skeleton, timeAfter(c));
    const float wraps = static_cast<float>(wrapsOf(c));
    const Vector3 lap = binding.last.position - binding.first.position;
    const Vector3 moved = after.translation - before.translation + Vector3{lap.x, 0, lap.z} * wraps;
    return {rotate(moved, Quaternion::fromAxisAngle({0, 1, 0}, -before.yaw)),
            wrapAngle(after.yaw - before.yaw) + wrapAngle(binding.last.yaw - binding.first.yaw) * wraps};
}

// Root motion's default move (ADR 0156): the transform, without a
// controller to walk it.
void moveTransform(ecs::World& world, ecs::Entity entity, Vector3 displacement, float)
{
    if (scenes::LocalTransform* local = ecs::get<scenes::LocalTransform>(world, entity))
    {
        local->position = local->position + displacement;
    }
}

RootMotionMove rootMotionMove = moveTransform;

void applyRootMotion(ecs::World& world, Pose& pose, const Contribution* contributions, uint32_t count, float delta)
{
    Vector3 moved{};
    float yaw = 0;
    for (uint32_t i = 0; i < count; ++i)
    {
        const Contribution& c = contributions[i];
        if (c.binding != nullptr && c.binding->root >= 0 && c.weight > 0)
        {
            const Travel step = frameTravel(c, *pose.skeleton);
            moved = moved + step.translation * c.weight;
            yaw += step.yaw * c.weight;
        }
    }
    scenes::LocalTransform* local = ecs::get<scenes::LocalTransform>(world, pose.entity);
    if (local == nullptr)
    {
        return;
    }
    const Quaternion turn = Quaternion::fromAxisAngle({0, 1, 0}, yaw);
    const Vector3 displacement = rotate(moved * local->scale, local->rotation);
    rootMotionMove(world, pose.entity, displacement, delta);
    local = ecs::get<scenes::LocalTransform>(world, pose.entity);
    local->rotation = normalize(concatenate(turn, local->rotation));
    pose.moved = {displacement, turn};
}

// The base's travel so far, taken out of the posed bones: the entity moved
// by it instead (applyRootMotion), so the root stays over the entity where
// it was at its clip's start, facing as it did.
void removeRootMotion(Pose& pose)
{
    Contribution contributions[maxContributions];
    const uint32_t count = baseContributions(pose, 0, contributions);
    Vector3 moved{}, pivot{};
    float yaw = 0, total = 0;
    for (uint32_t i = 0; i < count; ++i)
    {
        const Contribution& c = contributions[i];
        if (c.binding != nullptr && c.binding->root >= 0 && c.weight > 0)
        {
            const Travel so = travel(*c.binding, *pose.skeleton, c.time);
            moved = moved + so.translation * c.weight;
            pivot = pivot + c.binding->first.position * c.weight;
            yaw += so.yaw * c.weight;
            total += c.weight;
        }
    }
    if (total <= 0)
    {
        return;
    }
    pivot.y = 0;
    const Matrix4x4 back = Matrix4x4::translation(-moved) * Matrix4x4::translation(-pivot) *
                           Matrix4x4::rotation(Quaternion::fromAxisAngle({0, 1, 0}, -yaw)) *
                           Matrix4x4::translation(pivot);
    for (Matrix4x4& bone : pose.model)
    {
        bone = bone * back;
    }
}

// --- IK ---------------------------------------------------------------------

Vector3 positionOf(const Matrix4x4& m)
{
    return {m.rows[3].x, m.rows[3].y, m.rows[3].z};
}

// The shortest turn taking one direction to another (both unit length).
Quaternion turnBetween(Vector3 from, Vector3 to)
{
    const float d = dot(from, to);
    if (d > 0.999999f)
    {
        return Quaternion::identity();
    }
    if (d < -0.999999f)
    {
        const Vector3 side = cross(from, std::fabs(from.y) < 0.9f ? Vector3{0, 1, 0} : Vector3{1, 0, 0});
        return Quaternion::fromAxisAngle(normalize(side), pi);
    }
    const Vector3 axis = cross(from, to);
    return normalize(Quaternion{axis.x, axis.y, axis.z, 1 + d});
}

// Turns a bone and everything below it about a point, in model space.
void turnSubtree(Pose& pose, uint32_t bone, Vector3 pivot, Quaternion turn)
{
    const Matrix4x4 about = Matrix4x4::translation(-pivot) * Matrix4x4::rotation(turn) * Matrix4x4::translation(pivot);
    const Skeleton& skeleton = *pose.skeleton;
    pose.marks[bone] = 1;
    pose.model[bone] = pose.model[bone] * about;
    for (uint32_t j = bone + 1; j < skeleton.boneCount; ++j)
    {
        const int32_t parent = skeleton.parents[j];
        pose.marks[j] = parent >= 0 && pose.marks[parent] != 0 ? 1 : 0;
        if (pose.marks[j] != 0)
        {
            pose.model[j] = pose.model[j] * about;
        }
    }
    std::fill(pose.marks.begin() + bone, pose.marks.end(), uint8_t{0});
}

// Two-bone IK by the law of cosines: with the chain's two lengths and the
// distance to the target, the triangle's angle at the root says where the
// middle bone goes; the pole (or the current bend) says which way.
void solveTwoBone(Pose& pose, const TwoBoneIkDesc& desc, float weight)
{
    const Skeleton& skeleton = *pose.skeleton;
    if (desc.bone < 0 || static_cast<uint32_t>(desc.bone) >= skeleton.boneCount)
    {
        return;
    }
    const uint32_t c = static_cast<uint32_t>(desc.bone);
    const int32_t middleBone = skeleton.parents[c];
    const int32_t rootBone = middleBone >= 0 ? skeleton.parents[middleBone] : -1;
    if (rootBone < 0)
    {
        return;
    }
    const uint32_t b = static_cast<uint32_t>(middleBone), a = static_cast<uint32_t>(rootBone);
    const Vector3 rootAtPos = positionOf(pose.model[a]);
    const Vector3 middleAt = positionOf(pose.model[b]);
    const Vector3 endAt = positionOf(pose.model[c]);
    const Vector3 goal = endAt + (transformPoint(desc.target, pose.toModel) - endAt) * weight;
    const float upper = length(middleAt - rootAtPos);
    const float lower = length(endAt - middleAt);
    const Vector3 toGoal = goal - rootAtPos;
    const float reach = length(toGoal);
    if (upper < 1e-5f || lower < 1e-5f || reach < 1e-5f)
    {
        return;
    }
    const Vector3 along = toGoal * (1.0f / reach);
    const float distance = std::clamp(reach, std::fabs(upper - lower) + 1e-4f, std::max(upper + lower - 1e-4f, 1e-4f));
    const Vector3 hint = desc.usePole ? transformPoint(desc.pole, pose.toModel) - rootAtPos : middleAt - rootAtPos;
    Vector3 bend = hint - along * dot(hint, along);
    if (lengthSquared(bend) < 1e-10f)
    {
        const Vector3 current = middleAt - rootAtPos;
        bend = current - along * dot(current, along);
    }
    if (lengthSquared(bend) < 1e-10f)
    {
        bend = cross(along, std::fabs(along.y) < 0.9f ? Vector3{0, 1, 0} : Vector3{1, 0, 0});
    }
    bend = normalize(bend);
    const float cosine =
        std::clamp((upper * upper + distance * distance - lower * lower) / (2 * upper * distance), -1.0f, 1.0f);
    const float sine = std::sqrt(1 - cosine * cosine);
    const Vector3 middle = rootAtPos + along * (upper * cosine) + bend * (upper * sine);
    const Vector3 end = rootAtPos + along * distance;
    turnSubtree(pose, a, rootAtPos, turnBetween(normalize(middleAt - rootAtPos), normalize(middle - rootAtPos)));
    const Vector3 endNow = positionOf(pose.model[c]);
    turnSubtree(pose, b, middle, turnBetween(normalize(endNow - middle), normalize(end - middle)));
}

void solveLookAt(Pose& pose, const LookAtDesc& desc, float weight)
{
    if (desc.bone < 0 || static_cast<uint32_t>(desc.bone) >= pose.skeleton->boneCount)
    {
        return;
    }
    const uint32_t bone = static_cast<uint32_t>(desc.bone);
    const Matrix4x4& m = pose.model[bone];
    const Vector3 at = positionOf(m);
    const Vector3 aim = transformDirection(desc.aim, m);
    const Vector3 wanted = transformPoint(desc.target, pose.toModel) - at;
    if (lengthSquared(aim) < 1e-12f || lengthSquared(wanted) < 1e-12f)
    {
        return;
    }
    const Vector3 from = normalize(aim), to = normalize(wanted);
    const float angle = std::acos(std::clamp(dot(from, to), -1.0f, 1.0f));
    if (angle < 1e-5f)
    {
        return;
    }
    Vector3 axis = cross(from, to);
    if (lengthSquared(axis) < 1e-12f)
    {
        axis = cross(from, std::fabs(from.y) < 0.9f ? Vector3{0, 1, 0} : Vector3{1, 0, 0});
    }
    const float turn = std::min(angle, std::max(desc.maxAngle, 0.0f)) * weight;
    turnSubtree(pose, bone, at, Quaternion::fromAxisAngle(normalize(axis), turn));
}

void evaluate(Workspace& work, Pose& pose)
{
    if (pose.skeleton == nullptr)
    {
        return;
    }
    sampleBase(work, pose);
    for (const Layer& layer : pose.layers)
    {
        if (layer.active && layer.weight > 0)
        {
            applyLayer(work, *pose.skeleton, layer);
        }
    }
    hierarchy(work, pose);
    if (pose.rootMotion)
    {
        removeRootMotion(pose);
    }
    for (const IkSlot& slot : pose.ik)
    {
        if (slot.weight <= 0)
        {
            continue;
        }
        if (slot.kind == IkKind::TwoBone)
        {
            solveTwoBone(pose, slot.twoBone, slot.weight);
        }
        else if (slot.kind == IkKind::LookAt)
        {
            solveLookAt(pose, slot.lookAt, slot.weight);
        }
    }
    pose.posed = true;
}

void resolve(Player& player, const Pose& pose)
{
    if (player.resolvedAt == assetChanges)
    {
        return; // a fade since over leaves previousBinding, which only a fade reads
    }
    player.resolvedAt = assetChanges;
    player.binding = bindingOf(player.clip, pose.skeletonId, *pose.skeleton);
    player.previousBinding =
        player.fadeDuration > 0 ? bindingOf(player.previous, pose.skeletonId, *pose.skeleton) : nullptr;
}

// The clips of a pose's state machine on its skeleton, looked up again when
// an asset has changed.
const MachineClips& clipsOf(Pose& pose)
{
    MachinePlay& play = pose.machine;
    if (play.clips != nullptr && play.clipsAt == assetChanges)
    {
        return *play.clips;
    }
    const BindingKey key{play.id, pose.skeletonId};
    MachineClips** found = machineClips.find(key);
    MachineClips* clips = found != nullptr ? *found : create<MachineClips>(tag);
    if (found == nullptr)
    {
        machineClips.insertOrAssign(key, clips);
    }
    if (clips->foundAt != assetChanges)
    {
        clips->foundAt = assetChanges;
        clips->bindings.clear();
        clips->durations.clear();
        for (const assets::StateMotion& motion : play.machine->motions)
        {
            clips->durations.pushBack(clipDuration(motion.clip));
            clips->bindings.pushBack(bindingOf(motion.clip, pose.skeletonId, *pose.skeleton));
        }
    }
    play.clips = clips;
    play.clipsAt = clips->foundAt;
    return *clips;
}

// A state's clips and weights at the current parameters.
void refreshState(Pose& pose, StatePlay& state)
{
    const MachinePlay& play = pose.machine;
    state.count = 0;
    state.duration = 0;
    if (play.machine == nullptr || state.state < 0)
    {
        return;
    }
    const MachineClips& clips = clipsOf(pose);
    ClipWeight weights[maxStateClips];
    state.count = stateClips(*play.machine, static_cast<uint32_t>(state.state), play.parameters.span(), weights);
    for (uint32_t i = 0; i < state.count; ++i)
    {
        state.clips[i] = play.machine->motions[weights[i].motion].clip;
        state.weights[i] = weights[i].weight;
        state.durations[i] = clips.durations[weights[i].motion];
        state.bindings[i] = clips.bindings[weights[i].motion];
        state.duration += weights[i].weight * state.durations[i];
    }
}

// Everything the jobs read, found on the main thread.
void resolveAll(Pose& pose)
{
    resolve(pose.base, pose);
    refreshState(pose, pose.machine.current);
    refreshState(pose, pose.machine.previous);
    for (Layer& layer : pose.layers)
    {
        if (layer.active)
        {
            resolve(layer.player, pose);
            if (layer.masked != !layer.mask.empty() || (layer.masked && layer.boneWeights.empty()))
            {
                buildMask(layer, *pose.skeleton);
            }
        }
    }
}

// Every Animator of the world, its pose made and its skeleton read.
void gather(ecs::World& world, Vector<Pose*>& out)
{
    static uint64_t gatherings = 0;
    struct Gathering
    {
        const ecs::World* world;
        Vector<Pose*>* out;
        uint64_t number;
    };
    out.clear();
    Gathering gathering{&world, &out, ++gatherings};
    const ecs::ComponentId required[] = {ecs::componentIdOf<Animator>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const Gathering& to = *static_cast<const Gathering*>(data);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            const std::span<const Animator> animators = ecs::readColumn<Animator>(view);
            const ClipAnimationSource* clips = ecs::readColumn<ClipAnimationSource>(view).data();
            const StateMachineAnimationSource* machines = ecs::readColumn<StateMachineAnimationSource>(view).data();
            const PoseHandle* handles = ecs::readColumn<PoseHandle>(view).data();
            for (size_t i = 0; i < animators.size(); ++i)
            {
                const uint32_t handle = handles != nullptr ? handles[i].pose : 0;
                Pose* pose = ensurePose(*to.world, entities[i], animators[i], handle);
                pose->handle = handle;
                pose->gathered = to.number;
                sync(*pose, animators[i],
                     sourceOf(clips != nullptr ? clips + i : nullptr, machines != nullptr ? machines + i : nullptr));
                to.out->pushBack(pose);
            }
        },
        &gathering);
    ecs::destroyQuery(query);
    // Poses whose entity is gone, or lost its Animator, are freed.
    for (uint32_t i = 0; i < pool.size(); ++i)
    {
        const Pose* pose = pool[i];
        if (pose != nullptr && pose->world == &world && pose->gathered != gathering.number)
        {
            freePose(i);
        }
    }
}

void posePoses(ecs::World& world, ecs::CommandBuffer* commands)
{
    Vector<Pose*> poses(tag);
    gather(world, poses);
    for (Pose* pose : poses)
    {
        if (pose->skeleton == nullptr)
        {
            continue;
        }
        resolveAll(*pose);
        bool aims = false;
        for (const IkSlot& slot : pose->ik)
        {
            aims = aims || (slot.kind != IkKind::None && slot.weight > 0);
        }
        if (aims)
        {
            // Where the entity is now, root motion included; propagation
            // comes later in the frame.
            if (!invert(scenes::computeWorldTransform(world, pose->entity), pose->toModel))
            {
                pose->toModel = Matrix4x4::identity();
            }
        }
        // The handle, for skinning to find the pose by index.
        const PoseHandle handle{pose->index + 1};
        if (pose->handle != handle.pose)
        {
            if (commands != nullptr)
            {
                ecs::recordSet(*commands, pose->entity, handle);
            }
            else
            {
                ecs::addComponent(world, pose->entity, ecs::componentIdOf<PoseHandle>);
                *ecs::get<PoseHandle>(world, pose->entity) = handle;
            }
        }
    }
    // A workspace for this thread and each worker, big enough for any of them.
    static Vector<Workspace> workspaces{tag};
    uint32_t blocks = 0;
    for (const Pose* pose : poses)
    {
        blocks = std::max(blocks, pose->blocks);
    }
    workspaces.resize(std::max<size_t>(workspaces.size(), size_t{jobs::workerCount()} + 1));
    for (Workspace& workspace : workspaces)
    {
        workspace.fit(blocks);
    }
    // Jobs over the characters (ADR 0026), batched when there are many.
    jobs::parallelFor(
        static_cast<uint32_t>(poses.size()), 0,
        [](void* data, uint32_t begin, uint32_t end) {
            Pose** list = static_cast<Pose**>(data);
            Workspace& workspace = workspaces[static_cast<size_t>(jobs::currentWorker() + 1)];
            for (uint32_t i = begin; i < end; ++i)
            {
                evaluate(workspace, *list[i]);
            }
        },
        poses.data());
}

// A weight moving toward its goal at its rate (all at once without one).
float fadeToward(float weight, float goal, float rate, float delta)
{
    if (rate <= 0)
    {
        return goal;
    }
    return weight < goal ? std::min(weight + rate * delta, goal) : std::max(weight - rate * delta, goal);
}

// Advances the base; a transition taken at an exit time partway through the
// update returns how long ago it was taken, which the caller plays the new
// state for, so transitions fall where they would at any frame rate.
float advanceBase(Pose& pose, float delta)
{
    if (!playsMachine(pose))
    {
        advancePlayer(pose.base, delta, pose.speed, pose.loop);
        return 0;
    }
    MachinePlay& play = pose.machine;
    const StateProgress progress = advanceState(play, play.current, delta, pose.speed);
    if (play.fadeDuration > 0 && play.previous.state >= 0)
    {
        (void)advanceState(play, play.previous, delta, pose.speed);
        play.fadeElapsed += delta;
        if (play.fadeElapsed >= play.fadeDuration)
        {
            play.fadeDuration = 0;
            play.previous = StatePlay{};
        }
    }
    const int32_t taken =
        chooseTransition(*play.machine, static_cast<uint32_t>(play.current.state), play.parameters.span(), progress);
    if (taken >= 0)
    {
        consumeTriggers(*play.machine, static_cast<uint32_t>(taken), play.parameters.span());
        const assets::StateTransition& transition = play.machine->transitions[static_cast<uint32_t>(taken)];
        play.enter(transition.to, transition.blendSeconds, taken);
        refreshState(pose, play.current);
        return std::min(pastExit(transition, progress), delta);
    }
    return 0;
}

// The new state's share of the update after its transition: its events
// passed (the state it left keeps its weight, so the clip with the most
// weight still decides, as in any frame), its time and fade moved on.
void catchUp(const ecs::World& world, Pose& pose, float seconds, uint64_t frameStart)
{
    MachinePlay& play = pose.machine;
    const float t = play.previous.state >= 0 ? fadeShare(play.fadeElapsed + seconds, play.fadeDuration) : 1.0f;
    Contribution contributions[maxContributions];
    uint32_t count = stateContributions(play, play.current, seconds, pose.speed, t, contributions);
    if (t < 1)
    {
        count += stateContributions(play, play.previous, 0, pose.speed, 1 - t, contributions + count);
    }
    passEvents(world, pose, 0, contributions, count, FrameClock{frameStart, seconds});
    (void)advanceState(play, play.current, seconds, pose.speed);
    if (play.fadeDuration > 0)
    {
        play.fadeElapsed += seconds;
    }
}

// Whether a pose waits for something it uses to load (ADR 0099): its
// skeleton, state machine, or a clip it, its layers, or its machine plays.
// It holds still meanwhile, its time not moving.
bool poseWaiting(const Pose& pose)
{
    if (loading.empty())
    {
        return false;
    }
    if (isLoading(pose.skeletonId) || isLoading(pose.machine.id) || isLoading(pose.base.clip) ||
        isLoading(pose.base.previous))
    {
        return true;
    }
    for (const Layer& layer : pose.layers)
    {
        if (layer.active && (isLoading(layer.player.clip) || isLoading(layer.player.previous)))
        {
            return true;
        }
    }
    if (pose.machine.machine != nullptr)
    {
        for (const assets::StateMotion& motion : pose.machine.machine->motions)
        {
            if (isLoading(motion.clip))
            {
                return true;
            }
        }
    }
    return false;
}

// One pose's update: its events, root motion (unless the editor's preview
// holds the entity still), base, layers, and IK fades.
void advancePose(ecs::World& world, Pose& pose, float delta, uint64_t frameStart, bool moveRoot)
{
    const FrameClock clock{frameStart, delta};
    resolveAll(pose);
    // Where every clip was and how far it plays: events, windows, and
    // root motion come from these, before anything moves.
    Contribution base[maxContributions];
    const uint32_t baseCount = baseContributions(pose, delta, base);
    passEvents(world, pose, 0, base, baseCount, clock);
    for (uint32_t l = 0; l < maxLayers; ++l)
    {
        const Layer& layer = pose.layers[l];
        Contribution played[2];
        const uint32_t count =
            layer.active && layer.weight > 0
                ? playerContributions(layer.player, delta, layer.desc.speed, layer.desc.loop, layer.weight, played)
                : 0;
        passEvents(world, pose, 1 + l, played, count, clock);
    }
    pose.moved = {{0, 0, 0}, Quaternion::identity()};
    if (pose.rootMotion && moveRoot)
    {
        applyRootMotion(world, pose, base, baseCount, delta);
    }

    if (const float leftover = advanceBase(pose, delta); leftover > 0)
    {
        catchUp(world, pose, leftover, frameStart);
    }
    for (Layer& layer : pose.layers)
    {
        if (!layer.active)
        {
            continue;
        }
        advancePlayer(layer.player, delta, layer.desc.speed, layer.desc.loop);
        layer.weight = fadeToward(layer.weight, layer.clearing ? 0.0f : layer.desc.weight, layer.fadeRate, delta);
        if (layer.clearing && layer.weight <= 0)
        {
            layer = Layer{};
        }
    }
    for (IkSlot& slot : pose.ik)
    {
        if (slot.kind == IkKind::None)
        {
            continue;
        }
        slot.weight = fadeToward(slot.weight, slot.clearing ? 0.0f : slot.goal, slot.fadeRate, delta);
        if (slot.clearing && slot.weight <= 0)
        {
            slot = IkSlot{};
        }
    }
}

void advance(ecs::World& world, float delta, uint64_t frameStart)
{
    forgetEvents(world);
    const size_t firstEvent = recorded.size();
    Vector<Pose*> poses(tag);
    gather(world, poses);
    for (Pose* pose : poses)
    {
        if (pose->skeleton == nullptr || poseWaiting(*pose))
        {
            continue;
        }
        advancePose(world, *pose, delta, frameStart, true);
    }
    // Sprite animators move on in the same update (ADR 0107), their frame
    // events among these.
    Vector<AnimationEvent> spriteEvents(tag);
    render2d::advanceSpriteAnimators(world, delta, frameStart, spriteEvents);
    for (const AnimationEvent& event : spriteEvents)
    {
        recorded.pushBack({&world, event});
    }
    std::sort(recorded.begin() + firstEvent, recorded.end(), [](const Recorded& a, const Recorded& b) {
        if (a.event.timestamp != b.event.timestamp)
        {
            return a.event.timestamp < b.event.timestamp;
        }
        if (a.event.entity.value != b.event.entity.value)
        {
            return a.event.entity.value < b.event.entity.value;
        }
        return a.event.kind < b.event.kind;
    });
}

void updateSystem(const loop::SystemContext& context, void*)
{
    if (context.world != nullptr)
    {
        advance(*context.world, static_cast<float>(context.deltaSeconds), context.frameStartNs);
    }
}

void poseSystem(const loop::SystemContext& context, void*)
{
    if (context.world != nullptr)
    {
        posePoses(*context.world, context.commands);
    }
}

// --- Bone attachments (ADR 0096) -------------------------------------------

// The pose of the nearest Animator above the entity, if it's posed.
const Pose* poseAbove(const ecs::World& world, ecs::Entity entity)
{
    for (ecs::Entity at = ecs::parentOf(world, entity); at.value != 0; at = ecs::parentOf(world, at))
    {
        if (ecs::hasComponent(world, at, ecs::componentIdOf<Animator>))
        {
            const Pose* pose = findPose(world, at);
            return pose != nullptr && pose->skeleton != nullptr && pose->posed ? pose : nullptr;
        }
    }
    return nullptr;
}

int32_t boneNamed(const Skeleton& skeleton, uint32_t hash)
{
    for (uint32_t j = 0; j < skeleton.boneCount; ++j)
    {
        if (skeleton.nameHashes[j] == hash)
        {
            return static_cast<int32_t>(j);
        }
    }
    return -1;
}

void placeBoneAttachmentsOf(ecs::World& world)
{
    struct Found
    {
        ecs::Entity entity;
        uint32_t depth;
    };
    Vector<Found> found(tag);
    const ecs::ComponentId required[] = {ecs::componentIdOf<BoneAttachment>,
                                         ecs::componentIdOf<scenes::LocalTransform>};
    ecs::Query* query = ecs::createQuery(world, {.required = required});
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < ecs::entityCountOf(view); ++i)
            {
                static_cast<Vector<Found>*>(data)->pushBack({entities[i], 0});
            }
        },
        &found);
    ecs::destroyQuery(query);
    if (found.empty())
    {
        return;
    }
    // Parents first, so an attachment under an attachment (a hitbox on a
    // sword in a hand) sees its parent already placed.
    for (Found& attachment : found)
    {
        for (ecs::Entity at = ecs::parentOf(world, attachment.entity); at.value != 0 && attachment.depth < 1024;
             at = ecs::parentOf(world, at))
        {
            ++attachment.depth;
        }
    }
    std::stable_sort(found.begin(), found.end(), [](const Found& a, const Found& b) { return a.depth < b.depth; });
    for (const Found& entry : found)
    {
        const BoneAttachment attachment = *ecs::read<BoneAttachment>(world, entry.entity);
        const Pose* pose = attachment.bone != 0 ? poseAbove(world, entry.entity) : nullptr;
        const int32_t bone = pose != nullptr ? boneNamed(*pose->skeleton, attachment.bone) : -1;
        Matrix4x4 parentInverse;
        if (bone < 0 || static_cast<size_t>(bone) >= pose->model.size() ||
            !invert(scenes::computeWorldTransform(world, ecs::parentOf(world, entry.entity)), parentInverse))
        {
            continue;
        }
        const Quaternion turn = dot(attachment.rotation, attachment.rotation) > 1e-12f ? normalize(attachment.rotation)
                                                                                       : Quaternion::identity();
        // Its place relative to its parent; the bone's scale (and the
        // parent's) is left to the hierarchy, its own kept.
        const TransformParts parts = decompose(compose(attachment.position, turn, {1, 1, 1}) * pose->model[bone] *
                                               scenes::computeWorldTransform(world, pose->entity) * parentInverse);
        const scenes::LocalTransform* current = ecs::read<scenes::LocalTransform>(world, entry.entity);
        if (current->position.x != parts.position.x || current->position.y != parts.position.y ||
            current->position.z != parts.position.z || current->rotation.x != parts.rotation.x ||
            current->rotation.y != parts.rotation.y || current->rotation.z != parts.rotation.z ||
            current->rotation.w != parts.rotation.w)
        {
            scenes::LocalTransform* transform = ecs::get<scenes::LocalTransform>(world, entry.entity);
            transform->position = parts.position;
            transform->rotation = parts.rotation;
        }
    }
}

void boneAttachmentSystem(const loop::SystemContext& context, void*)
{
    if (context.world != nullptr)
    {
        placeBoneAttachmentsOf(*context.world);
    }
}

// The entity's pose, following its Animator; null without one.
Pose* currentPose(ecs::World& world, ecs::Entity entity)
{
    Pose* pose = ensurePose(world, entity);
    if (pose != nullptr)
    {
        sync(*pose, *ecs::read<Animator>(world, entity), sourceOf(world, entity));
    }
    return pose;
}

Result<void> setParameter(ecs::World& world, ecs::Entity entity, std::string_view name, assets::ParameterType type,
                          float value)
{
    Pose* pose = currentPose(world, entity);
    if (pose == nullptr)
    {
        return render2d::setSpriteParameter(world, entity, name, type, value);
    }
    const StateMachine* machine = pose->machine.machine;
    const int32_t index = machine != nullptr ? machine->findParameter(name) : -1;
    if (index < 0 || machine->parameters[static_cast<uint32_t>(index)].type != type)
    {
        return Status::NotFound;
    }
    pose->machine.parameters[static_cast<uint32_t>(index)] = value;
    return {};
}

// A slot taking a kind of IK and a weight: a new kind starts its fade from
// 0; a new weight fades from where the slot is.
void aimSlot(IkSlot& slot, IkKind kind, float weight, float fadeSeconds)
{
    weight = std::clamp(weight, 0.0f, 1.0f);
    fadeSeconds = std::max(fadeSeconds, 0.0f);
    if (slot.kind != kind)
    {
        slot = IkSlot{};
        slot.kind = kind;
        slot.weight = fadeSeconds > 0 ? 0.0f : weight;
        slot.goal = weight;
        slot.fadeRate = fadeSeconds > 0 ? weight / fadeSeconds : 0.0f;
        return;
    }
    if (weight != slot.goal || slot.clearing)
    {
        slot.goal = weight;
        slot.fadeRate = fadeSeconds > 0 ? std::fabs(weight - slot.weight) / fadeSeconds : 0.0f;
        if (slot.fadeRate <= 0)
        {
            slot.weight = weight;
        }
    }
    slot.clearing = false;
}

// The entity's pose with a skeleton that has the bone, and (for two-bone
// IK) its parent and theirs.
Pose* poseWithBone(ecs::World& world, ecs::Entity entity, uint32_t slot, int32_t bone, uint32_t ancestors)
{
    if (slot >= maxIkSlots)
    {
        return nullptr;
    }
    Pose* pose = currentPose(world, entity);
    if (pose == nullptr || pose->skeleton == nullptr || bone < 0 ||
        static_cast<uint32_t>(bone) >= pose->skeleton->boneCount)
    {
        return nullptr;
    }
    int32_t up = bone;
    for (uint32_t i = 0; i < ancestors; ++i)
    {
        up = pose->skeleton->parents[static_cast<uint32_t>(up)];
        if (up < 0)
        {
            return nullptr;
        }
    }
    return pose;
}

} // namespace

Result<void> play(ecs::World& world, ecs::Entity entity, AssetId clip, float fadeSeconds)
{
    Pose* pose = currentPose(world, entity);
    if (pose == nullptr || pose->skeleton == nullptr || (!isNone(clip) && clipOf(clip) == nullptr && !isLoading(clip)))
    {
        return Status::NotFound;
    }
    if (playsMachine(*pose) || !ecs::hasComponent(world, entity, ecs::componentIdOf<ClipAnimationSource>))
    {
        return Status::Unsupported;
    }
    pose->base.start(clip, std::max(fadeSeconds, 0.0f));
    ecs::get<ClipAnimationSource>(world, entity)->clip = clip;
    return {};
}

namespace {

// A player held at a moment: its fade done, no events for the jump.
void holdAt(Player& player, float seconds)
{
    float duration = clipDuration(player.clip);
    player.time = std::clamp(seconds, 0.0f, std::max(duration, 0.0f));
    player.previous = {};
    player.fadeDuration = 0;
    player.fadeElapsed = 0;
    player.fresh = false;
}

} // namespace

Result<void> setTime(ecs::World& world, ecs::Entity entity, int32_t layer, float seconds)
{
    if (layer >= static_cast<int32_t>(maxLayers) || layer < -1 || !std::isfinite(seconds))
    {
        return Status::NotFound;
    }
    Pose* pose = currentPose(world, entity);
    if (pose == nullptr)
    {
        return Status::NotFound;
    }
    if (layer >= 0)
    {
        Layer& at = pose->layers[layer];
        if (!at.active)
        {
            return Status::NotFound;
        }
        holdAt(at.player, seconds);
        return {};
    }
    if (playsMachine(*pose))
    {
        StatePlay& state = pose->machine.current;
        state.phase = state.duration > 0 ? std::clamp(seconds / state.duration, 0.0f, 1.0f) : 0.0f;
        state.fresh = false;
        pose->machine.previous = StatePlay{};
        pose->machine.fadeDuration = 0;
        return {};
    }
    if (isNone(pose->base.clip))
    {
        return Status::NotFound;
    }
    holdAt(pose->base, seconds);
    return {};
}

float timeOf(ecs::World& world, ecs::Entity entity, int32_t layer)
{
    if (layer >= static_cast<int32_t>(maxLayers) || layer < -1)
    {
        return 0;
    }
    Pose* pose = currentPose(world, entity);
    if (pose == nullptr)
    {
        return 0;
    }
    if (layer >= 0)
    {
        return pose->layers[layer].active ? pose->layers[layer].player.time : 0.0f;
    }
    if (playsMachine(*pose))
    {
        return pose->machine.current.phase * pose->machine.current.duration;
    }
    return pose->base.time;
}

Result<void> setLayer(ecs::World& world, ecs::Entity entity, uint32_t index, LayerDesc desc,
                      std::span<const MaskEntry> mask)
{
    if (index >= maxLayers)
    {
        return Status::NotFound;
    }
    Pose* pose = ensurePose(world, entity);
    if (pose == nullptr || pose->skeleton == nullptr || (clipOf(desc.clip) == nullptr && !isLoading(desc.clip)))
    {
        return Status::NotFound;
    }
    Layer& layer = pose->layers[index];
    desc.weight = std::clamp(desc.weight, 0.0f, 1.0f);
    desc.fadeSeconds = std::max(desc.fadeSeconds, 0.0f);
    if (!layer.active)
    {
        layer.player = Player{};
        layer.player.clip = desc.clip;
        layer.weight = desc.fadeSeconds > 0 ? 0.0f : desc.weight;
    }
    else if (!(layer.player.clip == desc.clip))
    {
        layer.player.start(desc.clip, desc.fadeSeconds);
    }
    layer.active = true;
    layer.clearing = false;
    layer.desc = desc;
    layer.fadeRate = desc.fadeSeconds > 0 ? std::fabs(desc.weight - layer.weight) / desc.fadeSeconds : 0.0f;
    layer.mask.assign(mask);
    buildMask(layer, *pose->skeleton);
    return {};
}

Result<void> clearLayer(ecs::World& world, ecs::Entity entity, uint32_t index, float fadeSeconds)
{
    if (index >= maxLayers)
    {
        return Status::NotFound;
    }
    Pose* pose = findPose(world, entity);
    if (pose == nullptr)
    {
        return Status::NotFound;
    }
    Layer& layer = pose->layers[index];
    if (!layer.active)
    {
        return {};
    }
    if (fadeSeconds <= 0)
    {
        layer = Layer{};
        return {};
    }
    layer.clearing = true;
    layer.fadeRate = layer.weight / fadeSeconds;
    return {};
}

Result<void> setFloat(ecs::World& world, ecs::Entity entity, std::string_view parameter, float setting)
{
    return setParameter(world, entity, parameter, assets::ParameterType::Float, setting);
}

Result<void> setBool(ecs::World& world, ecs::Entity entity, std::string_view parameter, bool setting)
{
    return setParameter(world, entity, parameter, assets::ParameterType::Bool, setting ? 1.0f : 0.0f);
}

Result<void> trigger(ecs::World& world, ecs::Entity entity, std::string_view parameter)
{
    return setParameter(world, entity, parameter, assets::ParameterType::Trigger, 1.0f);
}

int32_t currentState(const ecs::World& world, ecs::Entity entity)
{
    const Pose* pose = findPose(world, entity);
    if (pose == nullptr)
    {
        return render2d::spriteCurrentState(world, entity);
    }
    return playsMachine(*pose) ? pose->machine.current.state : -1;
}

StateMachinePlayback stateMachinePlayback(const ecs::World& world, ecs::Entity entity)
{
    const Pose* pose = findPose(world, entity);
    if (pose == nullptr)
    {
        return render2d::spriteStateMachinePlayback(world, entity);
    }
    StateMachinePlayback playback{-1, 0.0f, -1, 0.0f};
    if (!playsMachine(*pose))
    {
        return playback;
    }
    const MachinePlay& play = pose->machine;
    playback.state = play.current.state;
    playback.phase = play.current.phase;
    // A transition counts while its blend runs; one without a blend is over as it's taken.
    if (play.fadeDuration > 0 && play.previous.state >= 0)
    {
        playback.transition = play.transition;
        playback.transitionProgress = std::min(play.fadeElapsed / play.fadeDuration, 1.0f);
    }
    return playback;
}

Result<float> parameterValue(const ecs::World& world, ecs::Entity entity, std::string_view parameter)
{
    const Pose* pose = findPose(world, entity);
    if (pose == nullptr)
    {
        return render2d::spriteParameterValue(world, entity, parameter);
    }
    const MachinePlay& play = pose->machine;
    const int32_t index = playsMachine(*pose) ? play.machine->findParameter(parameter) : -1;
    if (index < 0 || static_cast<uint32_t>(index) >= play.parameters.size())
    {
        return Status::NotFound;
    }
    return play.parameters[static_cast<uint32_t>(index)];
}

int32_t findState(ecs::World& world, ecs::Entity entity, std::string_view name)
{
    const Pose* pose = currentPose(world, entity);
    if (pose == nullptr)
    {
        return render2d::spriteFindState(world, entity, name);
    }
    return pose->machine.machine != nullptr ? pose->machine.machine->findState(name) : -1;
}

uint32_t eventName(std::string_view name)
{
    uint32_t hash = 2166136261u;
    for (const char c : name)
    {
        hash = (hash ^ static_cast<uint8_t>(c)) * 16777619u;
    }
    return hash;
}

uint32_t events(const ecs::World& world, std::span<AnimationEvent> into)
{
    uint32_t count = 0;
    for (const Recorded& entry : recorded)
    {
        if (entry.world == &world)
        {
            if (count < into.size())
            {
                into[count] = entry.event;
            }
            ++count;
        }
    }
    return count;
}

uint32_t activeAnimationWindows(const ecs::World& world, ecs::Entity entity, std::span<ActiveAnimationWindow> into)
{
    const Pose* pose = findPose(world, entity);
    if (pose == nullptr)
    {
        return render2d::spriteActiveAnimationWindows(world, entity, into);
    }
    for (size_t i = 0; i < pose->windows.size() && i < into.size(); ++i)
    {
        into[i] = pose->windows[i].open;
    }
    return static_cast<uint32_t>(pose->windows.size());
}

RootMotion rootMotion(const ecs::World& world, ecs::Entity entity)
{
    const Pose* pose = findPose(world, entity);
    return pose != nullptr ? pose->moved : RootMotion{{0, 0, 0}, Quaternion::identity()};
}

Result<void> setTwoBoneIk(ecs::World& world, ecs::Entity entity, uint32_t slot, TwoBoneIkDesc desc)
{
    Pose* pose = poseWithBone(world, entity, slot, desc.bone, 2);
    if (pose == nullptr)
    {
        return Status::NotFound;
    }
    aimSlot(pose->ik[slot], IkKind::TwoBone, desc.weight, desc.fadeSeconds);
    pose->ik[slot].twoBone = desc;
    return {};
}

Result<void> setLookAt(ecs::World& world, ecs::Entity entity, uint32_t slot, LookAtDesc desc)
{
    Pose* pose = poseWithBone(world, entity, slot, desc.bone, 0);
    if (pose == nullptr)
    {
        return Status::NotFound;
    }
    aimSlot(pose->ik[slot], IkKind::LookAt, desc.weight, desc.fadeSeconds);
    pose->ik[slot].lookAt = desc;
    return {};
}

Result<void> clearIk(ecs::World& world, ecs::Entity entity, uint32_t slot, float fadeSeconds)
{
    Pose* pose = slot < maxIkSlots ? findPose(world, entity) : nullptr;
    if (pose == nullptr)
    {
        return Status::NotFound;
    }
    IkSlot& ik = pose->ik[slot];
    if (ik.kind == IkKind::None)
    {
        return {};
    }
    if (fadeSeconds <= 0)
    {
        ik = IkSlot{};
        return {};
    }
    ik.clearing = true;
    ik.fadeRate = ik.weight / fadeSeconds;
    return {};
}

int32_t findBone(ecs::World& world, ecs::Entity entity, std::string_view name)
{
    const Animator* animator = ecs::read<Animator>(world, entity);
    const Skeleton* skeleton = animator != nullptr ? skeletonOf(animator->skeleton) : nullptr;
    if (skeleton == nullptr)
    {
        return -1;
    }
    for (uint32_t j = 0; j < skeleton->boneCount; ++j)
    {
        if (skeleton->name(j) == name)
        {
            return static_cast<int32_t>(j);
        }
    }
    return -1;
}

Matrix4x4 boneModelTransform(const ecs::World& world, ecs::Entity entity, int32_t bone)
{
    const Pose* pose = findPose(world, entity);
    if (pose == nullptr || bone < 0 || static_cast<size_t>(bone) >= pose->model.size())
    {
        return Matrix4x4::identity();
    }
    return pose->model[bone];
}

namespace {

const Pose* poseAt(uint32_t pose)
{
    return pose >= 1 && pose <= pool.size() ? pool[pose - 1] : nullptr;
}

} // namespace

std::span<const Matrix4x4> poseBones(uint32_t pose)
{
    const Pose* found = poseAt(pose);
    return found != nullptr && found->posed && found->skeleton != nullptr ? found->model.span()
                                                                          : std::span<const Matrix4x4>{};
}

int32_t poseBoneIndex(uint32_t pose, std::string_view name)
{
    const Pose* found = poseAt(pose);
    const Skeleton* skeleton = found != nullptr ? found->skeleton : nullptr;
    for (uint32_t j = 0; skeleton != nullptr && j < skeleton->boneCount; ++j)
    {
        if (skeleton->name(j) == name)
        {
            return static_cast<int32_t>(j);
        }
    }
    return -1;
}

uint64_t poseSkeletonKey(uint32_t pose)
{
    const Pose* found = poseAt(pose);
    return found != nullptr && found->skeleton != nullptr ? found->skeleton->key : 0;
}

void drawSkeletons(const ecs::World& world, Vector4 color)
{
    for (const Pose* pose : pool)
    {
        if (pose == nullptr || pose->world != &world || pose->skeleton == nullptr || !pose->posed)
        {
            continue;
        }
        const scenes::WorldTransform* placed = ecs::read<scenes::WorldTransform>(world, pose->entity);
        const Matrix4x4 toWorld = placed != nullptr ? placed->matrix : Matrix4x4::identity();
        auto at = [&](uint32_t bone) {
            const Vector4& row = pose->model[bone].rows[3];
            return transformPoint(Vector3{row.x, row.y, row.z}, toWorld);
        };
        for (uint32_t j = 0; j < pose->skeleton->boneCount; ++j)
        {
            const int32_t parent = pose->skeleton->parents[j];
            if (parent >= 0)
            {
                debug::drawLine(at(static_cast<uint32_t>(parent)), at(j), color);
            }
        }
    }
}

bool reloadAnimationAsset(AssetId asset)
{
    bool loaded = render2d::reloadSpriteAnimationAsset(asset);
    ++assetChanges;
    // Bindings of either kind first: they point into the clip.
    Vector<BindingKey> stale(tag);
    for (const auto& entry : bindings)
    {
        if (entry.key.clip == asset || entry.key.skeleton == asset)
        {
            stale.pushBack(entry.key);
        }
    }
    for (const BindingKey& key : stale)
    {
        destroy(tag, *bindings.find(key));
        bindings.erase(key);
    }
    for (Pose* pose : pool)
    {
        if (pose == nullptr)
        {
            continue;
        }
        // Resolved again before the next evaluation.
        pose->base.binding = pose->base.previousBinding = nullptr;
        for (Layer& layer : pose->layers)
        {
            layer.player.binding = layer.player.previousBinding = nullptr;
        }
        for (StatePlay* state : {&pose->machine.current, &pose->machine.previous})
        {
            std::fill_n(state->bindings, maxStateClips, nullptr);
        }
    }
    if (Clip** clip = clips.find(asset))
    {
        loaded = loaded || *clip != nullptr;
        if (*clip != nullptr)
        {
            destroy(tag, *clip);
        }
        clips.erase(asset);
    }
    if (Skeleton** skeleton = skeletons.find(asset))
    {
        loaded = loaded || *skeleton != nullptr;
        for (Pose* pose : pool)
        {
            if (pose != nullptr && pose->skeleton == *skeleton)
            {
                pose->skeleton = nullptr; // read and fitted again by ensurePose
            }
        }
        if (*skeleton != nullptr)
        {
            destroy(tag, *skeleton);
        }
        skeletons.erase(asset);
    }
    if (StateMachine** machine = machines.find(asset))
    {
        loaded = loaded || *machine != nullptr;
        for (Pose* pose : pool)
        {
            if (pose != nullptr && pose->machine.machine == *machine)
            {
                pose->machine.machine = nullptr; // read again by sync, which starts it over
            }
        }
        if (*machine != nullptr)
        {
            destroyStateMachine(*machine);
        }
        machines.erase(asset);
    }
    return loaded;
}

void releasePoses(const ecs::World& world)
{
    for (uint32_t i = 0; i < pool.size(); ++i)
    {
        if (pool[i] != nullptr && pool[i]->world == &world)
        {
            freePose(i);
        }
    }
    render2d::releaseSpriteAnimators(world);
    forgetEvents(world);
}

uint32_t poseCount()
{
    return static_cast<uint32_t>(pool.size() - freeSlots.size());
}

Result<void> previewClip(ecs::World& world, ecs::Entity entity, AssetId clip)
{
    if (ecs::isAlive(world, entity) && ecs::hasComponent(world, entity, ecs::componentIdOf<Animator>))
    {
        Pose* pose = ensurePose(world, entity);
        pose->overridden = !isNone(clip);
        pose->preview = clip;
        sync(*pose, *ecs::read<Animator>(world, entity), sourceOf(world, entity));
        return {};
    }
    return render2d::previewSpriteClip(world, entity, clip) ? Result<void>{} : Result<void>{Status::NotFound};
}

Result<void> advancePreview(ecs::World& world, ecs::Entity entity, float deltaSeconds, uint64_t frameStartNs)
{
    if (ecs::isAlive(world, entity) && ecs::hasComponent(world, entity, ecs::componentIdOf<Animator>))
    {
        Pose* pose = currentPose(world, entity);
        if (pose->skeleton != nullptr && !poseWaiting(*pose))
        {
            advancePose(world, *pose, deltaSeconds, frameStartNs, false);
        }
        forgetEvents(world); // no game reads them in the editor's scene
        return {};
    }
    return render2d::advanceSpritePreview(world, entity, deltaSeconds, frameStartNs) ? Result<void>{}
                                                                                     : Result<void>{Status::NotFound};
}

Result<void> setPreviewTime(ecs::World& world, ecs::Entity entity, float seconds)
{
    if (!std::isfinite(seconds))
    {
        return Status::NotFound;
    }
    if (ecs::isAlive(world, entity) && ecs::hasComponent(world, entity, ecs::componentIdOf<Animator>))
    {
        return setTime(world, entity, -1, seconds);
    }
    return render2d::setSpritePreviewTime(world, entity, seconds) ? Result<void>{} : Result<void>{Status::NotFound};
}

float previewTime(ecs::World& world, ecs::Entity entity)
{
    if (!ecs::isAlive(world, entity))
    {
        return 0;
    }
    if (ecs::hasComponent(world, entity, ecs::componentIdOf<Animator>))
    {
        return timeOf(world, entity, -1);
    }
    return render2d::spritePreviewTime(world, entity);
}

float previewLength(ecs::World& world, ecs::Entity entity)
{
    if (!ecs::isAlive(world, entity))
    {
        return 0;
    }
    if (ecs::hasComponent(world, entity, ecs::componentIdOf<Animator>))
    {
        Pose* pose = currentPose(world, entity);
        if (playsMachine(*pose))
        {
            resolveAll(*pose); // the state's duration, from its clips at the parameters
            return pose->machine.current.duration;
        }
        return clipDuration(pose->base.clip);
    }
    return render2d::spritePreviewLength(world, entity);
}

void endPreview(ecs::World& world, ecs::Entity entity)
{
    if (Pose* pose = findPose(world, entity))
    {
        freePose(pose->index); // made again, from the start, when it's next posed
    }
    (void)render2d::endSpritePreview(world, entity);
}

void advancePoses(ecs::World& world, float deltaSeconds, uint64_t frameStartNs)
{
    advance(world, deltaSeconds, frameStartNs);
}

void evaluatePoses(ecs::World& world)
{
    posePoses(world, nullptr);
}

void placeBoneAttachments(ecs::World& world)
{
    placeBoneAttachmentsOf(world);
}

namespace {

// The load starter (ADR 0099): every Animator's skeleton, state machine
// (and so its clips), and clip. An Animator waits while any of them loads,
// as its pose would (poseWaiting).
uint32_t startAnimatorLoads(ecs::World& world)
{
    const ecs::ComponentId animators[] = {ecs::componentIdOf<Animator>};
    ecs::Query* query = ecs::createQuery(world, {.required = animators});
    struct Counting
    {
        const ecs::World* world;
        uint32_t waiting;
    };
    Counting counting{&world, 0};
    ecs::forEachChunk(
        *query,
        [](const ecs::ChunkView& view, void* data) {
            Counting& counting = *static_cast<Counting*>(data);
            const std::span<const Animator> column = ecs::readColumn<Animator>(view);
            const ecs::Entity* entities = ecs::entitiesOf(view);
            for (size_t i = 0; i < column.size(); ++i)
            {
                const Source source = sourceOf(*counting.world, entities[i]);
                (void)skeletonOf(column[i].skeleton);
                const StateMachine* machine = machineOf(source.machine);
                (void)clipOf(source.clip);
                bool loads = isLoading(column[i].skeleton) || isLoading(source.machine) || isLoading(source.clip);
                if (machine != nullptr)
                {
                    for (const assets::StateMotion& motion : machine->motions)
                    {
                        loads = loads || isLoading(motion.clip);
                    }
                }
                counting.waiting += loads ? 1 : 0;
            }
        },
        &counting);
    ecs::destroyQuery(query);
    return counting.waiting;
}

} // namespace

void registerAnimation()
{
    assets::registerLoadStarter(startAnimatorLoads);
    ecs::registerComponent<Animator>("Crucible.Animation.Animator");
    ecs::registerComponent<ClipAnimationSource>("Crucible.Animation.ClipAnimationSource");
    ecs::registerComponent<StateMachineAnimationSource>("Crucible.Animation.StateMachineAnimationSource");
    ecs::registerComponent<PoseHandle>("Crucible.Animation.PoseHandle");
    loop::registerDefaultSystem(
        {.name = updateSystemName, .phase = "Animation", .function = updateSystem, .gameplay = true});
    static constexpr std::string_view afterUpdate[] = {updateSystemName};
    loop::registerDefaultSystem(
        {.name = poseSystemName, .phase = "Animation", .function = poseSystem, .after = afterUpdate});
    ecs::registerComponent<BoneAttachment>("Crucible.Animation.BoneAttachment");
    static constexpr std::string_view afterPose[] = {poseSystemName};
    loop::registerDefaultSystem(
        {.name = boneAttachmentSystemName, .phase = "Animation", .function = boneAttachmentSystem, .after = afterPose});
}

void installRootMotion(RootMotionMove move)
{
    rootMotionMove = move != nullptr ? move : moveTransform;
}

} // namespace crucible::animation
