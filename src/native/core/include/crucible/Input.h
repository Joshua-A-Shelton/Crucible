#pragma once

// Input actions (ADR 0141): what a game reads instead of raw events. A game's
// input asset (.crinput, imported as .crinp) holds action sets (Gameplay,
// Menu) of actions (Jump, Move), each bound to keys, mouse buttons, mouse
// motion and wheel, gamepad buttons, axes, and sticks, with dead zones,
// thresholds, invert and scale, four inputs as one 2D action, and modifier
// keys. This is Steam Input's own model, so Steam Input can become another
// source of the same actions.
//
// Each frame, in the Input phase after the UI (which marks the events it
// used, markEventHandled), the frame's events update the actions. Reading
// them is polling:
//   - isHeld, actionValue, actionVector: their state now;
//   - wasPressed, wasReleased: an edge. Per-frame systems see it the frame it
//     happened. Fixed-tick systems see it once, on the first tick after it:
//     not lost when a frame has no tick, not repeated when it has several.
//
// Players rebind (listenForBinding, setBinding); keeping their bindings is
// the C# side's (Input.json in the player's data folder). One player: any
// connected device drives the actions. Main thread.

#include <crucible/Export.h>
#include <crucible/Expose.h>
#include <crucible/Math.h>
#include <crucible/Platform.h>
#include <crucible/Result.h>

#include <cstdint>
#include <span>
#include <string_view>

namespace crucible::input {

// What an action gives.
enum class CRUCIBLE_EXPOSE ActionKind : uint32_t
{
    Digital, // held or not (Jump)
    Axis,    // -1 to 1 (Zoom), or unbounded from the mouse
    Vector,  // 2D, length at most 1 from keys and sticks (Move), unbounded from the mouse (Look); y up
};

// What a binding reads.
enum class CRUCIBLE_EXPOSE BindingSource : uint32_t
{
    None,
    Key,           // code: the scancode
    MouseButton,   // code: 1 left, 2 middle, 3 right, 4 and 5 the side buttons
    MouseMotion,   // code: 0 both (a Vector), 1 x, 2 y; pixels this frame times scale
    MouseWheel,    // code: 0 both (a Vector), 1 x, 2 y; notches this frame times scale
    GamepadButton, // code: GamepadButton
    GamepadAxis,   // code: GamepadAxis; triggers 0 to 1, sticks' axes -1 to 1 (y up)
    GamepadStick,  // code: 0 left, 1 right; a Vector, its dead zone radial
};

// Which part of a 2D action (or an axis) a digital input moves: four keys
// as Move, two as Zoom. Up and Right are +1, Down and Left -1.
enum class CRUCIBLE_EXPOSE CompositePart : uint32_t
{
    None,
    Up,
    Down,
    Left,
    Right,
};

// One binding of an action. Plain data, as the asset and the player's
// overrides hold it.
struct CRUCIBLE_EXPOSE Binding
{
    BindingSource source;
    int32_t code;
    uint32_t modifiers; // KeyModifiers that must be held too (Ctrl for Ctrl+S); none: any
    CompositePart part;
    float deadZone;  // sticks and axes: below it reads 0 (a stick's is radial)
    float outerZone; // and from here reads 1 (0: 1)
    float threshold; // an axis or stick read as digital: held from here (0: 0.5)
    float scale;     // multiplies the value (0: 1)
    bool invert;
};

// Handles: 0 is none.
struct CRUCIBLE_EXPOSE InputActionSet
{
    uint32_t value;
};

struct CRUCIBLE_EXPOSE InputAction
{
    uint32_t value;
};

// The kind of device the player last used, for button prompts.
enum class CRUCIBLE_EXPOSE DeviceKind : uint32_t
{
    KeyboardMouse,
    Gamepad,
};

// A gamepad's family, for its buttons' names and glyphs: South is A on Xbox
// pads, Cross on PlayStation ones, B on Nintendo ones.
enum class CRUCIBLE_EXPOSE GamepadFamily : uint32_t
{
    Generic,
    Xbox,
    PlayStation,
    Nintendo,
};

// The actions from an imported input asset's bytes, replacing any; each
// set starts as the asset says (enabled or not), every binding the asset's.
// No bytes: none. InvalidData if they aren't an input asset.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Result<void> loadActions(std::span<const uint8_t> file);

// By name ("Gameplay", "Jump"); none if there's no such set or action.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE InputActionSet actionSet(std::string_view name);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE InputAction action(std::string_view name);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE std::string_view actionName(InputAction action);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE ActionKind actionKind(InputAction action);
// The loaded actions, numbered from 1 to their count.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE uint32_t actionCount();

// An action in a disabled set reads as nothing. One held as its set is
// enabled waits for its input's release before it's held again (the
// Escape that opened a menu doesn't also close it).
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE void enableActionSet(InputActionSet set);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE void disableActionSet(InputActionSet set);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE bool isActionSetEnabled(InputActionSet set);

CRUCIBLE_EXPORT CRUCIBLE_EXPOSE bool isHeld(InputAction action);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE bool wasPressed(InputAction action);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE bool wasReleased(InputAction action);
// A Digital action's is 0 or 1, a Vector's its length.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE float actionValue(InputAction action);
// An Axis's is (value, 0), a Digital's (0 or 1, 0).
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Vector2 actionVector(InputAction action);

// An action's bindings, numbered from 0; a binding past the last is none.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE uint32_t bindingCount(InputAction action);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE Binding binding(InputAction action, uint32_t index);
// Replaces one (a player's own); an index past the last adds one.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE void setBinding(InputAction action, uint32_t index, Binding binding);
// Every action's bindings back to the asset's.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE void resetBindings();
// Raised by every change to a binding, for saving them.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE uint32_t bindingsVersion();

// Rebinding: the next input on that kind of device (a key or mouse button;
// a gamepad button, or an axis or stick pushed past half) becomes the
// action's binding at index, its processing kept. Escape cancels listening
// for a key. Only one listens at a time; while it does, actions read as
// nothing.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE void listenForBinding(InputAction action, uint32_t index, DeviceKind device);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE void cancelListening();
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE bool isListening();

// Button prompts: the kind of device the player last used, the last
// gamepad's family, and an action's binding for a kind of device by name
// ("Space", "W/A/S/D", "A", "Cross", "Left Stick"); empty if it has none.
// The name is valid until the next call.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE DeviceKind lastDevice();
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE GamepadFamily lastGamepadFamily();
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE std::string_view bindingName(InputAction action, DeviceKind device);

// The loaded sets, numbered from 1 to their count, and their names: for a
// source that has sets of its own (Steam Input, ADR 0145) to follow them.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE uint32_t actionSetCount();
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE std::string_view actionSetName(InputActionSet set);

// Another source's value for an action (ADR 0145): Steam Input's, for the
// controllers it handles. It counts as one more binding (added to the
// bindings', then clamped as theirs are) from the next updateActions until
// it's set again; zero takes it away. Nonzero, the player's last device is
// a gamepad.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE void setExternalAction(InputAction action, Vector2 value);

// The UI used this frame's event at index: it doesn't reach the actions.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE void markEventHandled(uint32_t index);

// The loop's (ADR 0141): the frame's events update the actions, once, in
// the Input phase; fixed ticks are bracketed so their edges are their own.
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void updateActions(std::span<const platform::InputEvent> events);
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void beginFixedTick();
CRUCIBLE_EXPORT CRUCIBLE_EXPOSE_INTERNAL void endFixedTick();

// The imported file (ADR 0141): kind tag("INPT"), version 1.
//   INFO  InputFileInfo
//   SETS  InputSetRecord, one per set
//   ACTS  InputActionRecord, one per action
//   BIND  Binding, every action's in turn
//   NAME  the sets' and actions' names, UTF-8, one after another
inline constexpr uint32_t inputFileVersion = 1;

struct CRUCIBLE_EXPOSE InputFileInfo
{
    uint32_t setCount;
    uint32_t actionCount;
    uint32_t bindingCount;
    uint32_t nameBytes;
};

struct CRUCIBLE_EXPOSE InputSetRecord
{
    uint32_t nameOffset; // into NAME
    uint32_t nameLength;
    uint32_t enabled; // at start
    uint32_t pad;
};

struct CRUCIBLE_EXPOSE InputActionRecord
{
    uint32_t set; // into SETS
    ActionKind kind;
    uint32_t nameOffset;
    uint32_t nameLength;
    uint32_t firstBinding; // into BIND
    uint32_t bindingCount;
};

} // namespace crucible::input
