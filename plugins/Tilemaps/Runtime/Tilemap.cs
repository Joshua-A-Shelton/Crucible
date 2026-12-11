using System.Numerics;
using Crucible.Ecs;
using Crucible.Serialization;

namespace Crucible.Tilemaps;

/// <summary>
/// One layer of tiles from a tilemap asset, drawn at its entity's
/// Transform2D (ADR 0108, 0112): <c>Layer</c> names it by its id. Declared
/// in C++ (the plugin's Native/Tilemap.h); this half adds saving and the
/// tint it starts with: white. A <see cref="TilemapCollider2D"/> on the
/// same entity collides with that layer's tiles' shapes. Was the engine's
/// Crucible.Render2D.Tilemap (ADR 0138).
/// </summary>
[System.ComponentModel.Category("2D"), System.ComponentModel.Description("Draws one layer of a tilemap, and can collide with its tiles' shapes.")]
[Component, Serialized]
[FormerlyNamed("Crucible.Render2D.Tilemap")]
[Crucible.Scenes.ComponentIcon("grid-2x2")]
public partial struct Tilemap
{
    public Tilemap()
    {
        Tint = Vector4.One;
    }
}

/// <summary>
/// Collides with its entity's <see cref="Tilemap"/> layer's tiles' shapes
/// (ADR 0108, 0159): a collider on the Physics2D plugin, for static and
/// kinematic bodies. Declared in C++ (the plugin's Native/Tilemap.h); this
/// half adds saving and the friction it starts with. Was a Collider2D of
/// shape Outlines, upgraded as it's read.
/// </summary>
[System.ComponentModel.Category("Physics/2D"), System.ComponentModel.Description("Collides with the tiles of the entity's tilemap layer.")]
[Component, Serialized]
[Crucible.Scenes.ComponentIcon("grid-2x2-check")]
public partial struct TilemapCollider2D
{
    public TilemapCollider2D() => Friction = 0.5f;
}

/// <summary>
/// A map whose layers are the entity's children (ADR 0112), each child's
/// Tilemap drawing one layer of <c>Map</c>. The editor's map mode edits
/// them as one; nothing at run time reads it. Declared in C++ (the plugin's
/// Native/Tilemap.h); this half adds saving.
/// </summary>
[System.ComponentModel.Category("2D"), System.ComponentModel.Description("Makes the entity a map: its children draw the map's layers.")]
[Component, Serialized]
[FormerlyNamed("Crucible.Render2D.TilemapLayers")]
[Crucible.Scenes.ComponentIcon("layers")]
public partial struct TilemapLayers;
