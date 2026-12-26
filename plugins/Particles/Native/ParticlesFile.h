#pragma once

// An effect, as imported (ADR 0185): .crpar, written by the Particles
// importer from an authored .crparticles (JSON). A PART file (kind
// tag("PART"), version 1):
//   EMIT  EmitterInfo, one per emitter
//   BRST  EmitterBurst, each emitter's together
//   LIFE  LifeRow, lifeRows of them per emitter: its curves and color ramp,
//         sampled, so they cost one lookup however many points they have
//   NAME  the emitters' names, UTF-8, one after another
//
// A 2D effect is a .crpar2d, from a .crparticles2d: a PAR2 file (kind
// tag("PAR2"), version 1) of the same sections and one more:
//   EM2D  Emitter2DInfo, one per emitter: what only 2D's have

#include <crucible/AssetSource.h>
#include <crucible/BinaryFile.h>
#include <crucible/Expose.h>

#include <cstdint>

namespace crucible::particles {

inline constexpr uint32_t particlesFileKind = binary::tag("PART");
inline constexpr uint32_t particlesFileVersion = 1;
inline constexpr uint32_t particles2DFileKind = binary::tag("PAR2");
inline constexpr uint32_t particles2DFileVersion = 1;
inline constexpr uint32_t lifeRows = 128; // from birth, the first, to death, the last

enum class CRUCIBLE_EXPOSE EmitterSpace : uint32_t
{
    World, // left behind where they were made
    Local, // carried along with the effect
};

// Where particles start and which way they go, around the effect's origin,
// its up being Y.
enum class CRUCIBLE_EXPOSE EmitterShape : uint32_t
{
    Point,  // up
    Sphere, // out from the center
    Cone,   // from a disc: up in its middle, leaning out to `angle` at its rim
    Box,    // up
    Ring,   // from a circle: out from its center, raised by `angle`
};

struct CRUCIBLE_EXPOSE EmitterInfo
{
    assets::AssetId material;
    uint32_t nameOffset; // into NAME
    uint32_t nameLength;
    EmitterSpace space;
    uint32_t maxParticles;

    float delay;    // seconds
    float duration; // seconds; a loop's length
    uint32_t looping;
    float rate; // particles a second
    uint32_t firstBurst;
    uint32_t burstCount;

    EmitterShape shape;
    float radius;
    float angle; // radians
    float boxSize[3];
    uint32_t surfaceOnly;

    // Each particle's own, between the two.
    float lifetime[2]; // seconds
    float speed[2];    // meters per second; below 0, the other way
    float size[2];     // meters
    float turn[2];     // radians, clockwise
    float spin[2];     // radians a second
    float colorA[3];   // sRGB, 0 to 1
    float colorB[3];

    float gravity;        // 1 falls as things do
    float drag;           // of its speed, a second
    float wind;           // of the scene's Wind; 1 moves with it
    float turbulence;     // meters per second
    float turbulenceSize; // meters from one eddy to the next

    uint32_t facing; // render::ParticleFacing
    float stretch;   // seconds of its movement added to its length, facing Along
    uint32_t sorted; // farthest first
    uint32_t columns;
    uint32_t rows;
    float frameRate; // 0: once over its life, or its own frame throughout
    uint32_t randomFrame;
};

// Where a 2D emitter's particles start and which way they go, its up being Y.
enum class CRUCIBLE_EXPOSE EmitterShape2D : uint32_t
{
    Point,     // up
    Circle,    // out from the center
    Fan,       // from a line `radius` to each side: up in its middle, leaning out to `angle` at its ends
    Rectangle, // up
};

// Which of an emitter's particles are over the others.
enum class CRUCIBLE_EXPOSE EmitterInFront : uint32_t
{
    Newest,
    Oldest,
};

// Of a 2D emitter, beside its EmitterInfo, whose `size` is then times the
// picture's own, whose `facing` is Camera (as the picture is) or Along, and
// whose `shape` and `sorted` say nothing. `boxSize`'s first two are the
// rectangle's, and `surfaceOnly` is its edge, or the circle's.
struct CRUCIBLE_EXPOSE Emitter2DInfo
{
    assets::AssetId texture; // none: a white square
    EmitterShape2D shape;
    EmitterInFront inFront;
    uint32_t unlit; // left as drawn by 2D lights
};

struct CRUCIBLE_EXPOSE EmitterBurst
{
    float time; // seconds after the delay
    uint32_t count;
};

// What a particle is at an age, times what it started with.
struct CRUCIBLE_EXPOSE LifeRow
{
    float size;
    float speed;
    float spin;
    float opacity;
    float color[3];
    float materialData; // 2D's: the material's first number, itself
};

} // namespace crucible::particles
