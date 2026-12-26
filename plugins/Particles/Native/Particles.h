#pragma once

// Particle effects (ADR 0185), the official Particles plugin's: fire, smoke,
// sparks, and weather. An effect is an asset of one or more emitters. It
// plays on an entity with a ParticleEffect, or anywhere with playEffect(),
// and its particles are never entities: they're simulated on jobs once
// everything has moved, and drawn as particle batches. Shared with C# as
// Crucible.Particles.

#include "ParticlesFile.h"

#include <crucible/AssetSource.h>
#include <crucible/Ecs.h>
#include <crucible/Expose.h>
#include <crucible/Math.h>
#include <crucible/SmallCurve.h>
#include <crucible/Systems.h>

#include <cstdint>
#include <span>

namespace crucible::particles {

// Aligned as C# aligns an AssetId (to 4).
struct CRUCIBLE_EXPOSE alignas(4) ParticleEffect
{
    CRUCIBLE_HINT_ASSET(".crpar") assets::AssetId effect; // what it plays
    bool playOnStart; // from when the entity is first seen; else Effects.Play starts it
};

// The same for a 2D effect, drawn among the sprites.
struct CRUCIBLE_EXPOSE alignas(4) ParticleEffect2D
{
    CRUCIBLE_HINT_ASSET(".crpar2d") assets::AssetId effect; // what it plays
    bool playOnStart;    // from when the entity is first seen; else Effects.Play starts it
    bool useSpriteLayer; // drawn in the sorting layer of the nearest sprite, on its entity or above it
    CRUCIBLE_HINT_SORTING_LAYER uint32_t sortingLayer; // which of the project's sorting layers it's in
    // within the layer, higher draws on top; counted from the sprite's while its layer is used
    int32_t orderInLayer;
};

// An effect that was played; zero for none. Once it has finished, everything
// done with it does nothing.
struct CRUCIBLE_EXPOSE PlayingEffect
{
    uint32_t index;
    uint32_t generation;
};

// How a ribbon's width lies.
enum class CRUCIBLE_EXPOSE RibbonFacing : uint32_t
{
    Camera, // turned to the camera
    AxisX,  // along the entity's own X axis
    AxisY,
    AxisZ,
};

// A trail through where its entity has been (ADR 0185).
struct CRUCIBLE_EXPOSE Ribbon
{
    CRUCIBLE_HINT_MATERIAL_FOR(Particle) assets::AssetId material; // what it's drawn with; one that particles can use
    CRUCIBLE_HINT_COLOR Vector4 color; // its color and opacity; each part keeps the one it was laid with
    float width;                       // how wide it is, in meters, times the entity's scale
    float duration;                    // how long each part of the trail lasts, in seconds
    bool emitting;                     // whether it leaves a trail now; off, what's there fades
    CRUCIBLE_FORMERLY_NAMED("Window")
    CRUCIBLE_HINT_ANIMATION_WINDOW uint32_t
        animationWindow; // the animation window it leaves a trail in; none: whenever emitting
    CRUCIBLE_HINT_SECTION("Over life")
    CRUCIBLE_HINT_RANGE(0, 1000) animation::SmallCurve widthOverLife; // times Width, from the entity to the tail
    CRUCIBLE_HINT_RANGE(0, 1)
    animation::SmallCurve opacityOverLife;   // times Color's opacity, from the entity to the tail
    animation::SmallColorRamp colorOverLife; // times Color, from the entity to the tail
    CRUCIBLE_HINT_SECTION("Look")
    CRUCIBLE_HINT_COLOR Vector4 tint; // times the color of the whole trail at once
    RibbonFacing facing;              // turned to the camera, or its width along one of the entity's own axes
    // meters of trail to each repeat of the texture, times the entity's scale; 0 stretches it once over the whole trail
    float textureLength;
};

// How a 2D ribbon's width lies.
enum class CRUCIBLE_EXPOSE RibbonFacing2D : uint32_t
{
    Path,  // across the way it moves
    AxisX, // along the entity's own X axis
    AxisY,
};

// A trail through where its entity has been, drawn among the sprites (ADR 0189).
struct CRUCIBLE_EXPOSE alignas(4) Ribbon2D
{
    CRUCIBLE_HINT_ASSET(".crtexture") assets::AssetId texture; // its picture; none is a solid band
    CRUCIBLE_HINT_COLOR Vector4 color; // its color and opacity; each part keeps the one it was laid with
    float width;                       // how wide it is, in pixels of its texture, times the entity's scale
    float duration;                    // how long each part of the trail lasts, in seconds
    bool emitting;                     // whether it leaves a trail now; off, what's there fades
    CRUCIBLE_HINT_ANIMATION_WINDOW uint32_t
        animationWindow; // the animation window it leaves a trail in; none: whenever emitting
    CRUCIBLE_HINT_SECTION("Over life")
    CRUCIBLE_HINT_RANGE(0, 1000) animation::SmallCurve widthOverLife; // times Width, from the entity to the tail
    CRUCIBLE_HINT_RANGE(0, 1)
    animation::SmallCurve opacityOverLife; // times Color's opacity, from the entity to the tail
    CRUCIBLE_HINT_RANGE(0, 1)
    animation::SmallCurve materialDataOverLife; // the material's own value, from the entity to the tail
    animation::SmallColorRamp colorOverLife;    // times Color, from the entity to the tail
    CRUCIBLE_HINT_SECTION("Look")
    CRUCIBLE_HINT_MATERIAL_FOR(Sprite) assets::AssetId material; // a sprite material, or none for a plain one
    CRUCIBLE_HINT_COLOR Vector4 tint;                            // times the color of the whole trail at once
    RibbonFacing2D facing; // its width across the way it moves, or along one of the entity's own axes
    // pixels of trail to each repeat of the texture, times the entity's scale; 0 stretches it once over the whole trail
    float textureLength;
    bool unlit; // left as drawn by 2D lights
    CRUCIBLE_HINT_SECTION("Sorting")
    bool useSpriteLayer; // drawn in the sorting layer of the nearest sprite, on its entity or above it
    CRUCIBLE_HINT_SORTING_LAYER uint32_t sortingLayer; // which of the project's sorting layers it's in
    // within the layer, higher draws on top; counted from the sprite's while its layer is used
    int32_t orderInLayer;
};

// Everything here is for the main thread, between systems' jobs.

// Plays in the world the game's systems run on. `seed` makes one play the
// same way again; 0 is another way each time.
CRUCIBLE_EXPOSE_INTERNAL PlayingEffect playEffect(assets::AssetId effect, Vector3 position, Quaternion rotation,
                                                  uint32_t seed);
// A 2D effect; `rotation` is an angle, in radians. In front of what's in the
// same layer and order.
CRUCIBLE_EXPOSE_INTERNAL PlayingEffect playEffect2D(assets::AssetId effect, Vector2 position, uint32_t sortingLayer,
                                                    int32_t orderInLayer, float rotation, uint32_t seed);
// Either kind: a 2D one turns about Z, and stays at depth 0. Without `turns`
// it keeps the rotation it has.
CRUCIBLE_EXPOSE_INTERNAL void moveEffect(PlayingEffect effect, Vector3 position, Quaternion rotation, bool turns);
// No more particles: the living finish, or with `clear` are gone at once.
CRUCIBLE_EXPOSE_INTERNAL void stopEffect(PlayingEffect effect, bool clear);
// Until its last particle is gone.
CRUCIBLE_EXPOSE_INTERNAL bool isEffectPlaying(PlayingEffect effect);

// An entity's ParticleEffect or ParticleEffect2D, from its start; without
// one, nothing.
CRUCIBLE_EXPOSE_INTERNAL void playEntityEffect(ecs::World& world, ecs::Entity entity);
CRUCIBLE_EXPOSE_INTERNAL void stopEntityEffect(ecs::World& world, ecs::Entity entity, bool clear);
CRUCIBLE_EXPOSE_INTERNAL bool isEntityEffectPlaying(ecs::World& world, ecs::Entity entity);

// An entity's trail, of either kind, gone at once: it begins again from where the entity is.
CRUCIBLE_EXPOSE_INTERNAL void clearRibbon(ecs::World& world, ecs::Entity entity);

// Reads an effect again, starting those playing it over: the editor's, once
// it's reimported. True if anything here used it.
CRUCIBLE_EXPOSE bool reloadParticles(assets::AssetId effect);

// The editor's, for worlds no game runs on (ADR 0185): a scene being edited,
// or a preview. Only the entities named play, or with `all` every one with a
// ParticleEffect or ParticleEffect2D, whatever its playOnStart; one that ends plays again soon
// after. The rest stop at once. Does nothing in a playing game's world. With
// `wholeWorld` the world's time goes on by `seconds` too, its wind with it: a
// preview's, which can be paused or slowed.
CRUCIBLE_EXPOSE_INTERNAL void stepEditedEffects(ecs::World& world, std::span<const ecs::Entity> playing, bool all,
                                                float seconds, bool wholeWorld);
// Those playing, from their start.
CRUCIBLE_EXPOSE_INTERNAL void restartEditedEffects(ecs::World& world);
// An effect as it's being edited: what importing it would make
// (ParticlesFile.h), but that an emitter with maxParticles 0 is hidden.
// Whatever plays it goes on with that, without starting over, until
// reloadParticles reads the imported one. `flat` is a 2D effect's, empty for
// a 3D one. False if it isn't sound.
CRUCIBLE_EXPOSE_INTERNAL bool changeParticles(assets::AssetId effect, std::span<const EmitterInfo> emitters,
                                              std::span<const EmitterBurst> bursts, std::span<const LifeRow> life,
                                              std::span<const Emitter2DInfo> flat);

// The editor's: these entities' ribbons are drawn as samples of themselves,
// curving away behind them, until it's called again. For a world no game runs
// on.
CRUCIBLE_EXPOSE_INTERNAL void showRibbonSamples(ecs::World& world, std::span<const ecs::Entity> entities);

struct CRUCIBLE_EXPOSE EffectCost
{
    uint32_t particles; // alive
    float coverage;     // how many times over they'd cover the view, near enough
    Vector3 boundsMin;  // of them all, in world space; the origin for none
    Vector3 boundsMax;
};
// Of one entity's effect, or every one in the world for none. `slopes`: the
// tangents of half the view's width and height, in angle.
CRUCIBLE_EXPOSE_INTERNAL EffectCost effectCost(ecs::World& world, ecs::Entity entity, Vector3 camera,
                                               Quaternion rotation, Vector2 slopes);

struct CRUCIBLE_EXPOSE ParticleStats
{
    uint32_t effects;   // playing, in every world
    uint32_t particles; // alive, in the last step
    uint32_t batches;   // and 2D's runs, added in the last gather, before culling
    uint64_t stepNs;    // the last step's time on the main thread: starting its jobs
    uint64_t waitNs;    // spent since then waiting for those to finish
    uint64_t jobNs;     // how long those took, one after another
};
CRUCIBLE_EXPOSE ParticleStats particleStats();

// The game's time passes in a gameplay phase, so the editor's Pause holds the
// particles, though drawing phases, the step's among them, go on.
inline constexpr std::string_view timeSystemName = "Particles.Time";
void passParticleTime(const loop::SystemContext& context, void* userData);
inline constexpr std::string_view stepSystemName = "Particles.Step";
void stepParticles(const loop::SystemContext& context, void* userData);
// The game's end, the editor's Stop too: its effects go.
void endParticles(const loop::SystemContext& context, void* userData);

void startParticles();
void stopParticles();

} // namespace crucible::particles
