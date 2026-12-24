#pragma once

// Particle effects (ADR 0185), the official Particles plugin's: fire, smoke,
// sparks, and weather. An effect is an asset of one or more emitters. It
// plays on an entity with a ParticleEffect, or anywhere with playEffect(),
// and its particles are never entities: they're simulated on jobs once
// everything has moved, and drawn as particle batches. Shared with C# as
// Crucible.Particles.

#include <crucible/AssetSource.h>
#include <crucible/Ecs.h>
#include <crucible/Expose.h>
#include <crucible/Math.h>
#include <crucible/Systems.h>

#include <cstdint>

namespace crucible::particles {

// Aligned as C# aligns an AssetId (to 4).
struct CRUCIBLE_EXPOSE alignas(4) ParticleEffect
{
    CRUCIBLE_HINT_ASSET(".crpar") assets::AssetId effect; // what it plays
    bool playOnStart; // from when the entity is first seen; else Effects.Play starts it
};

// An effect that was played; zero for none. Once it has finished, everything
// done with it does nothing.
struct CRUCIBLE_EXPOSE PlayingEffect
{
    uint32_t index;
    uint32_t generation;
};

// Everything here is for the main thread, between systems' jobs.

// Plays in the world the game's systems run on. `seed` makes one play the
// same way again; 0 is another way each time.
CRUCIBLE_EXPOSE_INTERNAL PlayingEffect playEffect(assets::AssetId effect, Vector3 position, Quaternion rotation,
                                                  uint32_t seed);
CRUCIBLE_EXPOSE_INTERNAL void moveEffect(PlayingEffect effect, Vector3 position, Quaternion rotation);
// No more particles: the living finish, or with `clear` are gone at once.
CRUCIBLE_EXPOSE_INTERNAL void stopEffect(PlayingEffect effect, bool clear);
// Until its last particle is gone.
CRUCIBLE_EXPOSE_INTERNAL bool isEffectPlaying(PlayingEffect effect);

// An entity's ParticleEffect, from its start; without one, nothing.
CRUCIBLE_EXPOSE_INTERNAL void playEntityEffect(ecs::World& world, ecs::Entity entity);
CRUCIBLE_EXPOSE_INTERNAL void stopEntityEffect(ecs::World& world, ecs::Entity entity, bool clear);
CRUCIBLE_EXPOSE_INTERNAL bool isEntityEffectPlaying(ecs::World& world, ecs::Entity entity);

// Reads an effect again, starting those playing it over: the editor's, once
// it's reimported. True if anything here used it.
CRUCIBLE_EXPOSE bool reloadParticles(assets::AssetId effect);

struct CRUCIBLE_EXPOSE ParticleStats
{
    uint32_t effects;   // playing, in every world
    uint32_t particles; // alive, in the last step
    uint32_t batches;   // added in the last gather, before culling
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
