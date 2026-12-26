#pragma once

// Where plants are pressed down (ADR 0183): cells of a quarter meter, seen
// from above, kept only around what has walked there lately. Tramplers press
// them and they spring back; the materials read those near the camera.

#include <crucible/HashMap.h>
#include <crucible/Math.h>
#include <crucible/Vector.h>

#include <cstdint>

namespace crucible::foliage {

struct TrampledCell
{
    float pressed; // 0 standing to 1 flat
    float awayX;   // the way plants there lie: 1 long, once there's a way
    float awayZ;
    float bottom; // of what pressed it, in world space
    float top;
    float rate; // springs back by this a second
};

// Foliage.slang's trampledCell() reads what write() makes: keep these alike.
inline constexpr float trampledCellSize = 0.25f;
inline constexpr int32_t trampledPatchCells = 16; // a patch is 4 m a side
inline constexpr uint32_t trampledHeader = 4;     // words before the window's table

struct TrampledPatch
{
    TrampledCell cells[trampledPatchCells * trampledPatchCells];
};

// The patches a frame's materials can read, for telling which plants need to.
struct TrampledArea
{
    float minX, minZ, maxX, maxZ;
};

// Cells from low to high, both included; none as it starts.
struct CellBox
{
    int32_t lowX = 0, lowZ = 0, highX = -1, highZ = -1;
};

class Trampling
{
public:
    explicit Trampling(MemoryTag memory);
    ~Trampling();
    Trampling(const Trampling&) = delete;
    Trampling& operator=(const Trampling&) = delete;

    // How far from the camera plants are pressed, in meters, and the most
    // patches write() takes (the project's settings, ADR 0186).
    void limit(float distance, uint32_t patchCount);
    // Springs back for that long, and forgets what stands again.
    void step(float seconds);
    // Presses plants down within `radius` of `center`, to stand again
    // `recovery` seconds after it has gone. While it's there they turn to lie
    // away from it, as far as the last step() gives them time to.
    // Far from its middle, only plants near the camera are pressed.
    void press(Vector3 center, float radius, float recovery, Vector3 camera);
    // The same all the way from where it was at the last step().
    void press(Vector3 from, Vector3 to, float radius, float recovery, Vector3 camera);
    // What's pressed at a point: its cell, null for untouched ground.
    const TrampledCell* at(float x, float z) const;
    bool empty() const
    {
        return patches.size() == 0;
    }
    // The nearest patches around the camera as Foliage.slang reads them, and
    // where each is; both empty if none is near.
    void write(Vector3 camera, Vector<uint32_t>& words, Vector<TrampledArea>& areas) const;

private:
    void press(Vector3 center, float radius, float recovery, Vector3 camera, float turning);
    void pressIn(const CellBox& box, const CellBox& done, Vector3 center, float radius, float reach, float rate,
                 float turning);

    HashMap<uint64_t, TrampledPatch*> patches;
    float stepped = 0;   // the last step's seconds
    int32_t window = 16; // patches a side around the camera
    uint32_t mostPatches = 64;
    MemoryTag memoryTag;
};

} // namespace crucible::foliage
