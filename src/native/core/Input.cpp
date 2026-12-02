// Input actions (ADR 0141): the loaded sets and actions, the devices' state
// the frame's events leave, each action's value from its bindings, and its
// edges kept twice, per frame and per fixed tick.

#include <crucible/BinaryFile.h>
#include <crucible/Input.h>
#include <crucible/Log.h>
#include <crucible/Vector.h>

#include <SDL3/SDL.h>

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstring>

namespace crucible::input {

using platform::GamepadAxis;
using platform::GamepadButton;
using platform::InputEvent;
using platform::InputEventType;

namespace {

constexpr MemoryTag tag = MemoryTag::Platform;
constexpr int32_t scancodeEscape = 41;
constexpr uint32_t maxScancodes = 512;
constexpr uint32_t maxGamepads = 16;
constexpr uint32_t buttonCount = 15;
constexpr uint32_t axisCount = 6;

struct SetState
{
    uint32_t nameOffset = 0;
    uint32_t nameLength = 0;
    bool enabled = false;
    bool startsEnabled = false;
};

struct ActionState
{
    uint32_t set = 0;
    ActionKind kind = ActionKind::Digital;
    uint32_t nameOffset = 0;
    uint32_t nameLength = 0;
    Vector<Binding> defaults{tag};
    Vector<Binding> bindings{tag};
    Vector2 value{};
    Vector2 external{}; // another source's (Steam Input's)
    bool held = false;
    bool suppressed = false; // enabled while held: waits for a release
    bool pressedFrame = false;
    bool releasedFrame = false;
    bool pressedTick = false; // since the last fixed tick
    bool releasedTick = false;
};

struct Gamepad
{
    int32_t id = 0; // 0: none
    bool buttons[buttonCount] = {};
    float axes[axisCount] = {};
};

struct State
{
    Vector<char> names{tag};
    Vector<SetState> sets{tag};
    Vector<ActionState> actions{tag};
    // The devices: keys and mouse buttons down, this frame's mouse motion
    // and wheel, and each gamepad's buttons and axes (the last one used drives sticks).
    bool keys[maxScancodes] = {};
    uint32_t modifiers = 0;
    bool mouseButtons[8] = {};
    Vector2 mouseMotion{};
    Vector2 mouseWheel{};
    Gamepad gamepads[maxGamepads] = {};
    int32_t lastGamepad = 0;
    DeviceKind lastDevice = DeviceKind::KeyboardMouse;
    GamepadFamily lastFamily = GamepadFamily::Generic;
    // This frame's events the UI used.
    Vector<uint32_t> handled{tag};
    bool inFixedTick = false;
    uint32_t bindingsVersion = 0;
    // Rebinding.
    uint32_t listenAction = 0;
    uint32_t listenIndex = 0;
    DeviceKind listenDevice = DeviceKind::KeyboardMouse;
    char name[256] = {};
};

State state;

ActionState* actionOf(InputAction action)
{
    return action.value >= 1 && action.value <= state.actions.size() ? &state.actions[action.value - 1] : nullptr;
}

SetState* setOf(InputActionSet set)
{
    return set.value >= 1 && set.value <= state.sets.size() ? &state.sets[set.value - 1] : nullptr;
}

std::string_view nameAt(uint32_t offset, uint32_t length)
{
    return offset + uint64_t{length} <= state.names.size() ? std::string_view(state.names.data() + offset, length)
                                                           : std::string_view();
}

Gamepad* gamepadOf(int32_t id, bool add)
{
    for (Gamepad& pad : state.gamepads)
    {
        if (pad.id == id)
        {
            return &pad;
        }
    }
    if (!add)
    {
        return nullptr;
    }
    for (Gamepad& pad : state.gamepads)
    {
        if (pad.id == 0)
        {
            pad = Gamepad{.id = id};
            return &pad;
        }
    }
    return nullptr;
}

GamepadFamily familyOf(int32_t id)
{
    switch (SDL_GetGamepadTypeForID(static_cast<SDL_JoystickID>(id)))
    {
    case SDL_GAMEPAD_TYPE_XBOX360:
    case SDL_GAMEPAD_TYPE_XBOXONE:
        return GamepadFamily::Xbox;
    case SDL_GAMEPAD_TYPE_PS3:
    case SDL_GAMEPAD_TYPE_PS4:
    case SDL_GAMEPAD_TYPE_PS5:
        return GamepadFamily::PlayStation;
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO:
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT:
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT:
    case SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR:
        return GamepadFamily::Nintendo;
    default:
        return GamepadFamily::Generic;
    }
}

// An axis's value with the binding's dead zone, outer zone, invert, and scale.
float shaped(float raw, const Binding& binding)
{
    const float outer = binding.outerZone > 0 ? binding.outerZone : 1.0f;
    const float magnitude = std::fabs(raw);
    float value = 0;
    if (magnitude > binding.deadZone && outer > binding.deadZone)
    {
        value = std::copysign(std::min((magnitude - binding.deadZone) / (outer - binding.deadZone), 1.0f), raw);
    }
    value *= binding.invert ? -1.0f : 1.0f;
    return value * (binding.scale != 0 ? binding.scale : 1.0f);
}

float axisOf(GamepadAxis axis)
{
    const Gamepad* pad = gamepadOf(state.lastGamepad, false);
    if (pad == nullptr || static_cast<uint32_t>(axis) >= axisCount)
    {
        return 0;
    }
    const float raw = pad->axes[static_cast<uint32_t>(axis)];
    // Sticks' y up, as the actions' vectors are.
    return axis == GamepadAxis::LeftY || axis == GamepadAxis::RightY ? -raw : raw;
}

bool buttonDown(int32_t button)
{
    if (button < 0 || static_cast<uint32_t>(button) >= buttonCount)
    {
        return false;
    }
    for (const Gamepad& pad : state.gamepads)
    {
        if (pad.id != 0 && pad.buttons[button])
        {
            return true;
        }
    }
    return false;
}

bool modifiersHeld(uint32_t required)
{
    return (state.modifiers & required) == required;
}

// A binding's 2D contribution, and whether it's a digital input pushed.
Vector2 contribution(const Binding& binding, ActionKind kind)
{
    const float scale = binding.scale != 0 ? binding.scale : 1.0f;
    const float threshold = binding.threshold > 0 ? binding.threshold : 0.5f;
    bool down = false;
    switch (binding.source)
    {
    case BindingSource::Key:
        down = binding.code >= 0 && static_cast<uint32_t>(binding.code) < maxScancodes && state.keys[binding.code] &&
               modifiersHeld(binding.modifiers);
        break;
    case BindingSource::MouseButton:
        down = binding.code >= 0 && binding.code < 8 && state.mouseButtons[binding.code] &&
               modifiersHeld(binding.modifiers);
        break;
    case BindingSource::GamepadButton:
        down = buttonDown(binding.code);
        break;
    case BindingSource::MouseMotion:
    case BindingSource::MouseWheel:
    {
        const Vector2 delta = binding.source == BindingSource::MouseMotion ? state.mouseMotion : state.mouseWheel;
        const float sign = binding.invert ? -1.0f : 1.0f;
        // Mouse y down on screen; the actions' y is up.
        const Vector2 v{delta.x * scale * sign,
                        (binding.source == BindingSource::MouseMotion ? -delta.y : delta.y) * scale * sign};
        if (binding.code == 1)
        {
            return {v.x, 0};
        }
        if (binding.code == 2)
        {
            return kind == ActionKind::Vector ? Vector2{0, v.y} : Vector2{v.y, 0};
        }
        return v;
    }
    case BindingSource::GamepadAxis:
    {
        const float value = shaped(axisOf(static_cast<GamepadAxis>(binding.code)), binding);
        if (kind == ActionKind::Digital)
        {
            down = value >= threshold;
            break;
        }
        switch (binding.part)
        {
        case CompositePart::Up:
            return {0, value};
        case CompositePart::Down:
            return {0, -value};
        case CompositePart::Left:
            return {-value, 0};
        case CompositePart::Right:
            return {value, 0};
        default:
            // A stick's y axis moves a vector's y; anything else its x.
            return kind == ActionKind::Vector && (binding.code == static_cast<int32_t>(GamepadAxis::LeftY) ||
                                                  binding.code == static_cast<int32_t>(GamepadAxis::RightY))
                       ? Vector2{0, value}
                       : Vector2{value, 0};
        }
    }
    case BindingSource::GamepadStick:
    {
        const bool right = binding.code == 1;
        Vector2 raw{axisOf(right ? GamepadAxis::RightX : GamepadAxis::LeftX),
                    axisOf(right ? GamepadAxis::RightY : GamepadAxis::LeftY)};
        // Radial: the stick's direction kept, its tilt shaped.
        const float length = std::sqrt(raw.x * raw.x + raw.y * raw.y);
        if (length <= 1e-6f)
        {
            return {};
        }
        Binding magnitude = binding;
        magnitude.invert = false;
        const float shapedLength = shaped(length, magnitude);
        Vector2 v{raw.x / length * shapedLength, raw.y / length * shapedLength};
        if (binding.invert)
        {
            v.y = -v.y;
        }
        if (kind == ActionKind::Digital)
        {
            down = std::sqrt(v.x * v.x + v.y * v.y) >= threshold;
            break;
        }
        return v;
    }
    default:
        return {};
    }
    if (!down)
    {
        return {};
    }
    switch (binding.part)
    {
    case CompositePart::Up:
        return {0, scale};
    case CompositePart::Down:
        return {0, -scale};
    case CompositePart::Left:
        return {-scale, 0};
    case CompositePart::Right:
        return {scale, 0};
    default:
        return kind == ActionKind::Vector ? Vector2{0, scale} : Vector2{scale, 0};
    }
}

bool fromMouse(const Binding& binding)
{
    return binding.source == BindingSource::MouseMotion || binding.source == BindingSource::MouseWheel;
}

// The action's value from its bindings now.
Vector2 evaluate(const ActionState& action)
{
    Vector2 sum = action.external;
    bool mouse = false;
    for (const Binding& binding : action.bindings)
    {
        const Vector2 v = contribution(binding, action.kind);
        sum.x += v.x;
        sum.y += v.y;
        mouse = mouse || (fromMouse(binding) && (v.x != 0 || v.y != 0));
    }
    if (action.kind == ActionKind::Digital)
    {
        return {sum.x != 0 || sum.y != 0 ? 1.0f : 0.0f, 0};
    }
    if (mouse)
    {
        return sum; // the mouse's deltas aren't bounded
    }
    if (action.kind == ActionKind::Axis)
    {
        return {std::clamp(sum.x, -1.0f, 1.0f), 0};
    }
    const float length = std::sqrt(sum.x * sum.x + sum.y * sum.y);
    return length > 1 ? Vector2{sum.x / length, sum.y / length} : sum;
}

bool heldFrom(const ActionState& action, Vector2 value)
{
    if (action.kind == ActionKind::Digital)
    {
        return value.x != 0;
    }
    return std::sqrt(value.x * value.x + value.y * value.y) >= 0.5f;
}

void clearActionState(ActionState& action)
{
    action.value = {};
    action.held = false;
    action.pressedFrame = action.releasedFrame = false;
}

bool readTable(const binary::File& file, const char (&name)[5], void* out, uint64_t size)
{
    const int32_t index = binary::findSection(file, binary::tag(name));
    if (index < 0 || binary::sectionInfo(file, static_cast<uint32_t>(index)).size != size)
    {
        return false;
    }
    return size == 0 || static_cast<bool>(binary::readSection(file, static_cast<uint32_t>(index),
                                                              std::span(static_cast<uint8_t*>(out), size)));
}

// Listening: the event, if it's the next input on that device, as the binding.
bool listenTo(const InputEvent& event)
{
    ActionState* action = actionOf({state.listenAction});
    if (action == nullptr)
    {
        state.listenAction = 0;
        return false;
    }
    Binding binding = state.listenIndex < action->bindings.size() ? action->bindings[state.listenIndex] : Binding{};
    bool taken = false;
    if (state.listenDevice == DeviceKind::KeyboardMouse)
    {
        if (event.type == InputEventType::KeyDown && event.value == 0)
        {
            if (event.code == scancodeEscape)
            {
                state.listenAction = 0;
                return true;
            }
            binding.source = BindingSource::Key;
            binding.code = event.code;
            taken = true;
        }
        else if (event.type == InputEventType::MouseButtonDown)
        {
            binding.source = BindingSource::MouseButton;
            binding.code = event.code;
            taken = true;
        }
    }
    else if (event.type == InputEventType::GamepadButtonDown)
    {
        binding.source = BindingSource::GamepadButton;
        binding.code = event.code;
        taken = true;
    }
    else if (event.type == InputEventType::GamepadAxis && std::fabs(event.x) >= 0.5f)
    {
        const auto axis = static_cast<GamepadAxis>(event.code);
        const bool stick = axis != GamepadAxis::LeftTrigger && axis != GamepadAxis::RightTrigger;
        if (action->kind == ActionKind::Vector && stick)
        {
            binding.source = BindingSource::GamepadStick;
            binding.code = axis == GamepadAxis::RightX || axis == GamepadAxis::RightY ? 1 : 0;
        }
        else
        {
            binding.source = BindingSource::GamepadAxis;
            binding.code = event.code;
            // Up on a stick is negative raw; the actions' y is up.
            const bool yAxis = axis == GamepadAxis::LeftY || axis == GamepadAxis::RightY;
            binding.invert = action->kind == ActionKind::Digital && (yAxis ? event.x > 0 : event.x < 0);
        }
        taken = true;
    }
    if (!taken)
    {
        return false;
    }
    setBinding({state.listenAction}, state.listenIndex, binding);
    state.listenAction = 0;
    return true;
}

} // namespace

Result<void> loadActions(std::span<const uint8_t> file)
{
    if (file.empty())
    {
        // None: a game without an input asset.
        state.names.clear();
        state.sets.clear();
        state.actions.clear();
        state.listenAction = 0;
        ++state.bindingsVersion;
        return {};
    }
    Result<binary::File*> opened = binary::parseFile(file, binary::tag("INPT"), inputFileVersion);
    if (!opened)
    {
        return Status::InvalidData;
    }
    binary::File& parsed = *opened.value();
    InputFileInfo info{};
    bool good = readTable(parsed, "INFO", &info, sizeof(info));
    Vector<InputSetRecord> sets(tag);
    Vector<InputActionRecord> actions(tag);
    Vector<Binding> bindings(tag);
    Vector<char> names(tag);
    if (good)
    {
        sets.resize(info.setCount);
        actions.resize(info.actionCount);
        bindings.resize(info.bindingCount);
        names.resize(info.nameBytes);
        good = readTable(parsed, "SETS", sets.data(), sets.size() * sizeof(InputSetRecord)) &&
               readTable(parsed, "ACTS", actions.data(), actions.size() * sizeof(InputActionRecord)) &&
               readTable(parsed, "BIND", bindings.data(), bindings.size() * sizeof(Binding)) &&
               readTable(parsed, "NAME", names.data(), names.size());
    }
    binary::closeFile(&parsed);
    for (const InputSetRecord& set : sets)
    {
        good = good && uint64_t{set.nameOffset} + set.nameLength <= names.size();
    }
    for (const InputActionRecord& action : actions)
    {
        good = good && action.set < sets.size() && uint64_t{action.nameOffset} + action.nameLength <= names.size() &&
               uint64_t{action.firstBinding} + action.bindingCount <= bindings.size() &&
               static_cast<uint32_t>(action.kind) <= static_cast<uint32_t>(ActionKind::Vector);
    }
    if (!good)
    {
        return Status::InvalidData;
    }
    state.names = static_cast<Vector<char>&&>(names);
    state.sets.clear();
    for (const InputSetRecord& set : sets)
    {
        state.sets.pushBack({set.nameOffset, set.nameLength, set.enabled != 0, set.enabled != 0});
    }
    state.actions.clear();
    for (const InputActionRecord& record : actions)
    {
        ActionState& action = state.actions.emplaceBack();
        action.set = record.set;
        action.kind = record.kind;
        action.nameOffset = record.nameOffset;
        action.nameLength = record.nameLength;
        action.defaults.assign(std::span<const Binding>(bindings.data() + record.firstBinding, record.bindingCount));
        action.bindings.assign(action.defaults.span());
    }
    state.listenAction = 0;
    ++state.bindingsVersion;
    return {};
}

InputActionSet actionSet(std::string_view name)
{
    for (uint32_t i = 0; i < state.sets.size(); ++i)
    {
        if (nameAt(state.sets[i].nameOffset, state.sets[i].nameLength) == name)
        {
            return {i + 1};
        }
    }
    return {};
}

InputAction action(std::string_view name)
{
    for (uint32_t i = 0; i < state.actions.size(); ++i)
    {
        if (nameAt(state.actions[i].nameOffset, state.actions[i].nameLength) == name)
        {
            return {i + 1};
        }
    }
    return {};
}

std::string_view actionName(InputAction action)
{
    const ActionState* found = actionOf(action);
    return found != nullptr ? nameAt(found->nameOffset, found->nameLength) : std::string_view();
}

ActionKind actionKind(InputAction action)
{
    const ActionState* found = actionOf(action);
    return found != nullptr ? found->kind : ActionKind::Digital;
}

uint32_t actionCount()
{
    return static_cast<uint32_t>(state.actions.size());
}

void enableActionSet(InputActionSet set)
{
    SetState* found = setOf(set);
    if (found == nullptr || found->enabled)
    {
        return;
    }
    found->enabled = true;
    for (ActionState& action : state.actions)
    {
        if (action.set + 1 == set.value)
        {
            clearActionState(action);
            action.suppressed = heldFrom(action, evaluate(action));
        }
    }
}

void disableActionSet(InputActionSet set)
{
    SetState* found = setOf(set);
    if (found == nullptr || !found->enabled)
    {
        return;
    }
    found->enabled = false;
    for (ActionState& action : state.actions)
    {
        if (action.set + 1 == set.value)
        {
            clearActionState(action);
            action.suppressed = false;
        }
    }
}

bool isActionSetEnabled(InputActionSet set)
{
    const SetState* found = setOf(set);
    return found != nullptr && found->enabled;
}

bool isHeld(InputAction action)
{
    const ActionState* found = actionOf(action);
    return found != nullptr && found->held;
}

bool wasPressed(InputAction action)
{
    const ActionState* found = actionOf(action);
    return found != nullptr && (state.inFixedTick ? found->pressedTick : found->pressedFrame);
}

bool wasReleased(InputAction action)
{
    const ActionState* found = actionOf(action);
    return found != nullptr && (state.inFixedTick ? found->releasedTick : found->releasedFrame);
}

float actionValue(InputAction action)
{
    const ActionState* found = actionOf(action);
    if (found == nullptr)
    {
        return 0;
    }
    return found->kind == ActionKind::Vector
               ? std::sqrt(found->value.x * found->value.x + found->value.y * found->value.y)
               : found->value.x;
}

Vector2 actionVector(InputAction action)
{
    const ActionState* found = actionOf(action);
    return found != nullptr ? found->value : Vector2{};
}

uint32_t bindingCount(InputAction action)
{
    const ActionState* found = actionOf(action);
    return found != nullptr ? static_cast<uint32_t>(found->bindings.size()) : 0;
}

Binding binding(InputAction action, uint32_t index)
{
    const ActionState* found = actionOf(action);
    return found != nullptr && index < found->bindings.size() ? found->bindings[index] : Binding{};
}

void setBinding(InputAction action, uint32_t index, Binding binding)
{
    ActionState* found = actionOf(action);
    if (found == nullptr)
    {
        return;
    }
    if (index >= found->bindings.size())
    {
        found->bindings.pushBack(binding);
    }
    else
    {
        found->bindings[index] = binding;
    }
    ++state.bindingsVersion;
}

void resetBindings()
{
    for (ActionState& action : state.actions)
    {
        action.bindings.assign(action.defaults.span());
    }
    ++state.bindingsVersion;
}

uint32_t bindingsVersion()
{
    return state.bindingsVersion;
}

void listenForBinding(InputAction action, uint32_t index, DeviceKind device)
{
    if (actionOf(action) == nullptr)
    {
        return;
    }
    state.listenAction = action.value;
    state.listenIndex = index;
    state.listenDevice = device;
}

void cancelListening()
{
    state.listenAction = 0;
}

bool isListening()
{
    return state.listenAction != 0;
}

DeviceKind lastDevice()
{
    return state.lastDevice;
}

GamepadFamily lastGamepadFamily()
{
    return state.lastFamily;
}

namespace {

const char* buttonName(int32_t button, GamepadFamily family)
{
    static const char* const generic[buttonCount] = {"South",       "East",          "West",           "North",
                                                     "Back",        "Guide",         "Start",          "Left Stick",
                                                     "Right Stick", "Left Shoulder", "Right Shoulder", "D-pad Up",
                                                     "D-pad Down",  "D-pad Left",    "D-pad Right"};
    static const char* const xbox[buttonCount] = {"A",    "B",        "X",          "Y",          "View",
                                                  "Xbox", "Menu",     "LS",         "RS",         "LB",
                                                  "RB",   "D-pad Up", "D-pad Down", "D-pad Left", "D-pad Right"};
    static const char* const playStation[buttonCount] = {
        "Cross", "Circle", "Square", "Triangle", "Share",      "PS",         "Options",    "L3",
        "R3",    "L1",     "R1",     "D-pad Up", "D-pad Down", "D-pad Left", "D-pad Right"};
    static const char* const nintendo[buttonCount] = {"B",    "A",        "Y",          "X",           "-",
                                                      "Home", "+",        "Left Stick", "Right Stick", "L",
                                                      "R",    "D-pad Up", "D-pad Down", "D-pad Left",  "D-pad Right"};
    if (button < 0 || static_cast<uint32_t>(button) >= buttonCount)
    {
        return "";
    }
    switch (family)
    {
    case GamepadFamily::Xbox:
        return xbox[button];
    case GamepadFamily::PlayStation:
        return playStation[button];
    case GamepadFamily::Nintendo:
        return nintendo[button];
    default:
        return generic[button];
    }
}

const char* axisName(int32_t axis, GamepadFamily family)
{
    switch (static_cast<GamepadAxis>(axis))
    {
    case GamepadAxis::LeftX:
    case GamepadAxis::LeftY:
        return "Left Stick";
    case GamepadAxis::RightX:
    case GamepadAxis::RightY:
        return "Right Stick";
    case GamepadAxis::LeftTrigger:
        return family == GamepadFamily::PlayStation ? "L2" : family == GamepadFamily::Nintendo ? "ZL" : "LT";
    case GamepadAxis::RightTrigger:
        return family == GamepadFamily::PlayStation ? "R2" : family == GamepadFamily::Nintendo ? "ZR" : "RT";
    default:
        return "";
    }
}

// One binding's name; empty for another kind of device.
void appendName(const Binding& binding, DeviceKind device, char* out, size_t size)
{
    const bool gamepad = binding.source == BindingSource::GamepadButton ||
                         binding.source == BindingSource::GamepadAxis || binding.source == BindingSource::GamepadStick;
    if (binding.source == BindingSource::None || gamepad != (device == DeviceKind::Gamepad))
    {
        return;
    }
    char one[64] = {};
    switch (binding.source)
    {
    case BindingSource::Key:
    {
        const SDL_Keycode key = SDL_GetKeyFromScancode(static_cast<SDL_Scancode>(binding.code), SDL_KMOD_NONE, false);
        const char* name = SDL_GetKeyName(key);
        std::snprintf(one, sizeof(one), "%s%s%s%s%s", (binding.modifiers & 2) != 0 ? "Ctrl+" : "",
                      (binding.modifiers & 4) != 0 ? "Alt+" : "", (binding.modifiers & 1) != 0 ? "Shift+" : "",
                      (binding.modifiers & 8) != 0 ? "Gui+" : "", name != nullptr && *name != 0 ? name : "?");
        break;
    }
    case BindingSource::MouseButton:
        std::snprintf(one, sizeof(one), "%s",
                      binding.code == 1   ? "Left Mouse"
                      : binding.code == 2 ? "Middle Mouse"
                      : binding.code == 3 ? "Right Mouse"
                                          : "Mouse Button");
        break;
    case BindingSource::MouseMotion:
        std::snprintf(one, sizeof(one), "Mouse");
        break;
    case BindingSource::MouseWheel:
        std::snprintf(one, sizeof(one), "Mouse Wheel");
        break;
    case BindingSource::GamepadButton:
        std::snprintf(one, sizeof(one), "%s", buttonName(binding.code, state.lastFamily));
        break;
    case BindingSource::GamepadAxis:
        std::snprintf(one, sizeof(one), "%s", axisName(binding.code, state.lastFamily));
        break;
    case BindingSource::GamepadStick:
        std::snprintf(one, sizeof(one), "%s", binding.code == 1 ? "Right Stick" : "Left Stick");
        break;
    default:
        break;
    }
    const size_t used = std::strlen(out);
    if (one[0] == 0 || std::strstr(out, one) != nullptr)
    {
        return; // two halves of one stick, say, named once
    }
    std::snprintf(out + used, size - used, "%s%s", used > 0 ? "/" : "", one);
}

} // namespace

std::string_view bindingName(InputAction action, DeviceKind device)
{
    state.name[0] = 0;
    const ActionState* found = actionOf(action);
    if (found == nullptr)
    {
        return {};
    }
    // A composite's parts all; otherwise its first binding for the device.
    for (const Binding& binding : found->bindings)
    {
        appendName(binding, device, state.name, sizeof(state.name));
        if (state.name[0] != 0 && binding.part == CompositePart::None)
        {
            break;
        }
    }
    return state.name;
}

uint32_t actionSetCount()
{
    return static_cast<uint32_t>(state.sets.size());
}

std::string_view actionSetName(InputActionSet set)
{
    const SetState* found = setOf(set);
    return found != nullptr ? nameAt(found->nameOffset, found->nameLength) : std::string_view{};
}

void setExternalAction(InputAction action, Vector2 value)
{
    if (ActionState* found = actionOf(action))
    {
        found->external = value;
        if (value.x != 0 || value.y != 0)
        {
            state.lastDevice = DeviceKind::Gamepad;
        }
    }
}

void markEventHandled(uint32_t index)
{
    state.handled.pushBack(index);
}

namespace {

// Each action from its bindings now, and its edges: this frame's, and the
// fixed ticks' kept until a tick has run. Run after each event that moves a
// device, so a tap inside one frame still presses and releases.
void step()
{
    for (ActionState& action : state.actions)
    {
        const bool enabled = action.set < state.sets.size() && state.sets[action.set].enabled;
        const Vector2 value = enabled && state.listenAction == 0 ? evaluate(action) : Vector2{};
        bool held = heldFrom(action, value);
        if (action.suppressed)
        {
            action.suppressed = held;
            held = false;
        }
        action.value = action.suppressed ? Vector2{} : value;
        if (held && !action.held)
        {
            action.pressedFrame = action.pressedTick = true;
        }
        if (!held && action.held)
        {
            action.releasedFrame = action.releasedTick = true;
        }
        action.held = held;
    }
}

} // namespace

void updateActions(std::span<const InputEvent> events)
{
    state.mouseMotion = {};
    state.mouseWheel = {};
    for (ActionState& action : state.actions)
    {
        action.pressedFrame = action.releasedFrame = false;
    }
    for (uint32_t i = 0; i < events.size(); ++i)
    {
        const InputEvent& event = events[i];
        const bool used = std::find(state.handled.begin(), state.handled.end(), i) != state.handled.end();
        // The devices' state always follows (a release over the UI still releases).
        switch (event.type)
        {
        case InputEventType::KeyDown:
        case InputEventType::KeyUp:
            if (event.code >= 0 && static_cast<uint32_t>(event.code) < maxScancodes)
            {
                const bool down = event.type == InputEventType::KeyDown;
                state.keys[event.code] = down && !used ? true : down ? state.keys[event.code] : false;
            }
            state.modifiers = event.modifiers;
            state.lastDevice = DeviceKind::KeyboardMouse;
            break;
        case InputEventType::MouseButtonDown:
        case InputEventType::MouseButtonUp:
            if (event.code >= 0 && event.code < 8)
            {
                const bool down = event.type == InputEventType::MouseButtonDown;
                state.mouseButtons[event.code] = down && !used ? true : down ? state.mouseButtons[event.code] : false;
            }
            state.modifiers = event.modifiers;
            state.lastDevice = DeviceKind::KeyboardMouse;
            break;
        case InputEventType::MouseMotion:
            if (!used)
            {
                state.mouseMotion.x += event.dx;
                state.mouseMotion.y += event.dy;
            }
            break;
        case InputEventType::MouseWheel:
            if (!used)
            {
                state.mouseWheel.x += event.dx;
                state.mouseWheel.y += event.dy;
            }
            state.lastDevice = DeviceKind::KeyboardMouse;
            break;
        case InputEventType::GamepadAdded:
            gamepadOf(event.value, true);
            break;
        case InputEventType::GamepadRemoved:
            if (Gamepad* pad = gamepadOf(event.value, false))
            {
                *pad = Gamepad{};
            }
            break;
        case InputEventType::GamepadButtonDown:
        case InputEventType::GamepadButtonUp:
            if (Gamepad* pad = gamepadOf(event.value, true);
                pad != nullptr && event.code >= 0 && static_cast<uint32_t>(event.code) < buttonCount)
            {
                const bool down = event.type == InputEventType::GamepadButtonDown;
                pad->buttons[event.code] = down && !used ? true : down ? pad->buttons[event.code] : false;
                state.lastGamepad = event.value;
                state.lastDevice = DeviceKind::Gamepad;
                state.lastFamily = familyOf(event.value);
            }
            break;
        case InputEventType::GamepadAxis:
            if (Gamepad* pad = gamepadOf(event.value, true);
                pad != nullptr && event.code >= 0 && static_cast<uint32_t>(event.code) < axisCount)
            {
                pad->axes[event.code] = used ? 0 : event.x;
                if (std::fabs(event.x) >= 0.5f)
                {
                    state.lastGamepad = event.value;
                    state.lastDevice = DeviceKind::Gamepad;
                    state.lastFamily = familyOf(event.value);
                }
            }
            break;
        default:
            break;
        }
        if (state.listenAction != 0 && !used)
        {
            listenTo(event);
        }
        switch (event.type)
        {
        case InputEventType::KeyDown:
        case InputEventType::KeyUp:
        case InputEventType::MouseButtonDown:
        case InputEventType::MouseButtonUp:
        case InputEventType::GamepadButtonDown:
        case InputEventType::GamepadButtonUp:
        case InputEventType::GamepadAxis:
        case InputEventType::GamepadRemoved:
            step();
            break;
        default:
            break;
        }
    }
    state.handled.clear();
    step(); // the mouse's motion and wheel, the frame's whole
}

void beginFixedTick()
{
    state.inFixedTick = true;
}

void endFixedTick()
{
    state.inFixedTick = false;
    for (ActionState& action : state.actions)
    {
        action.pressedTick = false;
        action.releasedTick = false;
    }
}

} // namespace crucible::input
