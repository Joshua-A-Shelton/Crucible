using Crucible.Ecs;
using Crucible.Serialization;

namespace Crucible.Foliage;

/// <summary>
/// Grows plants over the entity's mesh (ADR 0183): <c>Foliage</c> names what
/// grows (a <c>.crfoliage</c>'s layers), and <c>Density</c> where (a
/// <c>.crdensity</c> map; none for everywhere). The plants aren't entities:
/// they're placed around the camera, and drawn fewer and simpler with
/// distance. Declared in C++ (the plugin's Native/Foliage.h); this half adds
/// saving.
/// </summary>
[System.ComponentModel.Category("Rendering"), System.ComponentModel.Description("Grows grass and small plants over the entity's mesh.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("sprout")]
public partial struct GroundCover;
