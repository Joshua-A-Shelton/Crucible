#pragma once

// Marks a function or struct for the binding generator (ADR 0017), which
// generates its C ABI shim, C# bindings, and layout checks.
//
// The annotation exists only while the generator parses (it defines
// CRUCIBLE_BINDGEN); in normal builds, with any compiler, the macro is empty.
//
//     CRUCIBLE_EXPOSE bool hasRenderBackend();
//     struct CRUCIBLE_EXPOSE Probe { int32_t number; };
//     enum class CRUCIBLE_EXPOSE Kind : uint32_t { A, B };
//
// A function returning Result<T> throws a CrucibleException in C# when it
// fails (ADR 0030). CRUCIBLE_EXPOSE_STATUS marks one whose failures are
// expected, or that runs every frame: its C# form returns the Status and
// hands the value back through an out parameter instead.
//
// CRUCIBLE_EXPOSE_INTERNAL exposes a function as an internal C# method: for
// the engine's own C# and its tests, not for games (the job trampoline, the
// launcher-owned setup functions).
//
// CRUCIBLE_EXPOSE_AS("System.Numerics.Vector3") exposes a struct as an
// existing C# type with the same layout, instead of generating a mirror
// (ADR 0024's amendment): the math storage types cross as System.Numerics.
//
// Editor hints on an exposed struct's fields (ADR 0070) become the C#
// mirror's [Color], [Range], [Limits], [Tooltip], [Header], [Layers], and
// [YawPitchRoll] (ADR 0069, 0075), which the inspector reads. A field's comment (after it on its line, or the comment
// lines just above it) is its tooltip unless CRUCIBLE_HINT_TOOLTIP gives one.
//
//     CRUCIBLE_HINT_COLOR Vector3 color; // linear
//     CRUCIBLE_HINT_RANGE(0, 3.14159f) float innerConeAngle;     // a slider
//     CRUCIBLE_HINT_LIMITS(0, 10000) float mass;                   // kept between, without a slider
//     CRUCIBLE_HINT_YAW_PITCH_ROLL math::Quaternion rotation;      // angles labelled P, Y, R (pitch, yaw, roll)
//     CRUCIBLE_HINT_LAYERS uint32_t mask; // a layer mask, shown by layer name
//
// Pickers (ADR 0089) offer only valid choices: an asset field names the
// imported extensions it accepts (or only models with a skeleton), an
// entity field the components its entity needs (its own left out), and a
// mesh index the field holding its model ([AssetKind], [Skinned],
// [EntityWith], [MeshOf] in C#).
//
//     CRUCIBLE_HINT_ASSET(".crmesh") assets::AssetId model;
//     CRUCIBLE_HINT_ASSET_SKINNED assets::AssetId skeleton;
//     CRUCIBLE_HINT_MATERIAL_FOR(Sprite) assets::AssetId material; // Mesh, Sprite, or Particle ([MaterialFor])
//     CRUCIBLE_HINT_ENTITY_WITH(RigidBody) ecs::Entity other;
//     CRUCIBLE_HINT_MESH_OF(model) int32_t mesh;
//
// A folding section of the component's card in the Inspector, closed until
// it's clicked, from the field it's on to the next one's (ADR 0189;
// [Section] in C#).
//
//     CRUCIBLE_HINT_SECTION("Sorting") bool useSpriteLayer;
//
// A name hash (animation::eventName; 0 for none) is picked by name (ADR
// 0096): a bone of the nearest Animator's skeleton above the entity, or a
// window on the project's clips ([BoneName], [AnimationWindowName] in C#).
//
//     CRUCIBLE_HINT_BONE uint32_t bone;
//     CRUCIBLE_HINT_ANIMATION_WINDOW uint32_t window;
//
// A component's icon in the editor (ADR 0131), a Lucide name, on the
// struct: the C# mirror's [ComponentIcon].
//
//     struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_ICON("lightbulb") Lantern { ... };
//
// What a component needs on its entity, and a field of one it holds at a
// value (ADR 0157), on the struct: the editor adds them with it and keeps
// them while it's there ([RequiresComponents], [HoldsField] in C#). A field
// shown only while another holds one of some values ([ShownWhen]).
//
//     struct CRUCIBLE_EXPOSE CRUCIBLE_HINT_REQUIRES(RigidBody, CapsuleCollider)
//         CRUCIBLE_HINT_HOLDS(RigidBody, kind, Kinematic) CharacterController { ... };
//     CRUCIBLE_HINT_SHOWN_WHEN(kind, Dynamic) float mass;
//
// A field renamed since scenes were saved with it, as C# names it (ADR 0189;
// [FormerlyNamed] in C#): what was saved under the old name is still read.
// One for each name it had.
//
//     CRUCIBLE_FORMERLY_NAMED("Window") uint32_t animationWindow;
//
// Names are placeholders (docs/naming.md).

#if defined(CRUCIBLE_BINDGEN)
#define CRUCIBLE_EXPOSE __attribute__((annotate("crucible_expose")))
#define CRUCIBLE_EXPOSE_STATUS __attribute__((annotate("crucible_expose"), annotate("crucible_status")))
#define CRUCIBLE_EXPOSE_AS(csharpType)                                                                                 \
    __attribute__((annotate("crucible_expose"), annotate("crucible_expose_as:" csharpType)))
#define CRUCIBLE_EXPOSE_INTERNAL __attribute__((annotate("crucible_expose"), annotate("crucible_internal")))
#define CRUCIBLE_FORMERLY_NAMED(name) __attribute__((annotate("crucible_formerly_named:" name)))
#define CRUCIBLE_HINT_COLOR __attribute__((annotate("crucible_hint_color")))
#define CRUCIBLE_HINT_RANGE(min, max) __attribute__((annotate("crucible_hint_range:" #min ":" #max)))
#define CRUCIBLE_HINT_LIMITS(min, max) __attribute__((annotate("crucible_hint_limits:" #min ":" #max)))
#define CRUCIBLE_HINT_YAW_PITCH_ROLL __attribute__((annotate("crucible_hint_yaw_pitch_roll")))
#define CRUCIBLE_HINT_TOOLTIP(text) __attribute__((annotate("crucible_hint_tooltip:" text)))
#define CRUCIBLE_HINT_HEADER(text) __attribute__((annotate("crucible_hint_header:" text)))
#define CRUCIBLE_HINT_SECTION(text) __attribute__((annotate("crucible_hint_section:" text)))
#define CRUCIBLE_HINT_LAYERS __attribute__((annotate("crucible_hint_layers")))
#define CRUCIBLE_HINT_SORTING_LAYER __attribute__((annotate("crucible_hint_sorting_layer")))
#define CRUCIBLE_HINT_ASSET(...) __attribute__((annotate("crucible_hint_asset:" #__VA_ARGS__)))
#define CRUCIBLE_HINT_ASSET_SKINNED __attribute__((annotate("crucible_hint_asset_skinned")))
#define CRUCIBLE_HINT_MATERIAL_FOR(use) __attribute__((annotate("crucible_hint_material_for:" #use)))
#define CRUCIBLE_HINT_ENTITY_WITH(...) __attribute__((annotate("crucible_hint_entity_with:" #__VA_ARGS__)))
#define CRUCIBLE_HINT_MESH_OF(field) __attribute__((annotate("crucible_hint_mesh_of:" #field)))
#define CRUCIBLE_HINT_BONE __attribute__((annotate("crucible_hint_bone")))
#define CRUCIBLE_HINT_ANIMATION_WINDOW __attribute__((annotate("crucible_hint_animation_window")))
#define CRUCIBLE_HINT_ICON(name) __attribute__((annotate("crucible_hint_icon:" #name)))
#define CRUCIBLE_HINT_SHOWN_WHEN(field, ...)                                                                           \
    __attribute__((annotate("crucible_hint_shown_when:" #field "," #__VA_ARGS__)))
#define CRUCIBLE_HINT_REQUIRES(...) __attribute__((annotate("crucible_hint_requires:" #__VA_ARGS__)))
#define CRUCIBLE_HINT_HOLDS(component, field, value)                                                                   \
    __attribute__((annotate("crucible_hint_holds:" #component "," #field "," #value)))
#else
#define CRUCIBLE_EXPOSE
#define CRUCIBLE_EXPOSE_STATUS
#define CRUCIBLE_EXPOSE_AS(csharpType)
#define CRUCIBLE_EXPOSE_INTERNAL
#define CRUCIBLE_FORMERLY_NAMED(name)
#define CRUCIBLE_HINT_COLOR
#define CRUCIBLE_HINT_RANGE(min, max)
#define CRUCIBLE_HINT_LIMITS(min, max)
#define CRUCIBLE_HINT_YAW_PITCH_ROLL
#define CRUCIBLE_HINT_TOOLTIP(text)
#define CRUCIBLE_HINT_HEADER(text)
#define CRUCIBLE_HINT_SECTION(text)
#define CRUCIBLE_HINT_LAYERS
#define CRUCIBLE_HINT_SORTING_LAYER
#define CRUCIBLE_HINT_ASSET(...)
#define CRUCIBLE_HINT_ASSET_SKINNED
#define CRUCIBLE_HINT_MATERIAL_FOR(use)
#define CRUCIBLE_HINT_ENTITY_WITH(...)
#define CRUCIBLE_HINT_MESH_OF(field)
#define CRUCIBLE_HINT_BONE
#define CRUCIBLE_HINT_ANIMATION_WINDOW
#define CRUCIBLE_HINT_ICON(name)
#define CRUCIBLE_HINT_SHOWN_WHEN(field, ...)
#define CRUCIBLE_HINT_REQUIRES(...)
#define CRUCIBLE_HINT_HOLDS(component, field, value)
#endif
