// Input actions (ADR 0141): an asset's sets and actions loaded; digital,
// axis, and vector actions from keys, buttons, sticks, and the mouse, with
// their processing; edges per frame and per fixed tick; sets enabled and
// disabled; what the UI used left out; rebinding; and prompts' names.

#include <crucible/BinaryFile.h>
#include <crucible/Input.h>
#include <crucible/Memory.h>

#include <doctest/doctest.h>

#include <cmath>
#include <string>
#include <vector>

using namespace crucible;
using namespace crucible::input;
using platform::GamepadAxis;
using platform::GamepadButton;
using platform::InputEvent;
using platform::InputEventType;

namespace {

constexpr int32_t keyA = 4, keyD = 7, keyJ = 13, keyS = 22, keyW = 26, keyEscape = 41, keySpace = 44;
constexpr uint32_t ctrl = 2;

struct TestAction
{
    std::string name;
    ActionKind kind;
    std::vector<Binding> bindings;
};

struct TestSet
{
    std::string name;
    bool enabled;
    std::vector<TestAction> actions;
};

Binding key(int32_t code, CompositePart part = CompositePart::None, uint32_t modifiers = 0)
{
    return {.source = BindingSource::Key, .code = code, .modifiers = modifiers, .part = part};
}

// An INPT file as the importer writes one.
std::vector<uint8_t> file(const std::vector<TestSet>& sets)
{
    std::vector<InputSetRecord> setRecords;
    std::vector<InputActionRecord> actionRecords;
    std::vector<Binding> bindings;
    std::string names;
    for (const TestSet& set : sets)
    {
        setRecords.push_back(
            {static_cast<uint32_t>(names.size()), static_cast<uint32_t>(set.name.size()), set.enabled ? 1u : 0u, 0});
        names += set.name;
        for (const TestAction& action : set.actions)
        {
            actionRecords.push_back({static_cast<uint32_t>(setRecords.size() - 1), action.kind,
                                     static_cast<uint32_t>(names.size()), static_cast<uint32_t>(action.name.size()),
                                     static_cast<uint32_t>(bindings.size()),
                                     static_cast<uint32_t>(action.bindings.size())});
            names += action.name;
            bindings.insert(bindings.end(), action.bindings.begin(), action.bindings.end());
        }
    }
    const InputFileInfo info{static_cast<uint32_t>(setRecords.size()), static_cast<uint32_t>(actionRecords.size()),
                             static_cast<uint32_t>(bindings.size()), static_cast<uint32_t>(names.size())};
    binary::Writer* writer = binary::createWriter(binary::tag("INPT"), inputFileVersion);
    auto add = [&](const char (&tag)[5], const void* data, size_t size) {
        REQUIRE(
            binary::addSection(*writer, binary::tag(tag), 1, std::span(static_cast<const uint8_t*>(data), size), 16));
    };
    add("INFO", &info, sizeof(info));
    add("SETS", setRecords.data(), setRecords.size() * sizeof(InputSetRecord));
    add("ACTS", actionRecords.data(), actionRecords.size() * sizeof(InputActionRecord));
    add("BIND", bindings.data(), bindings.size() * sizeof(Binding));
    add("NAME", names.data(), names.size());
    Vector<std::byte> bytes(MemoryTag::General);
    REQUIRE(binary::writeToMemory(*writer, binary::Compression::None, bytes));
    binary::destroyWriter(writer);
    return {reinterpret_cast<const uint8_t*>(bytes.data()),
            reinterpret_cast<const uint8_t*>(bytes.data()) + bytes.size()};
}

// The game's: Gameplay (Jump, Move, Zoom, Save, Look) and Menu (Back), off at first.
void loadGame()
{
    const Binding stick{.source = BindingSource::GamepadStick, .code = 0, .deadZone = 0.2f, .outerZone = 0.9f};
    const std::vector<uint8_t> bytes =
        file({{"Gameplay",
               true,
               {{"Jump", ActionKind::Digital, {key(keySpace), {.source = BindingSource::GamepadButton, .code = 0}}},
                {"Move",
                 ActionKind::Vector,
                 {key(keyW, CompositePart::Up), key(keyS, CompositePart::Down), key(keyA, CompositePart::Left),
                  key(keyD, CompositePart::Right), stick}},
                {"Zoom",
                 ActionKind::Axis,
                 {{.source = BindingSource::GamepadAxis,
                   .code = static_cast<int32_t>(GamepadAxis::RightTrigger),
                   .deadZone = 0.1f}}},
                {"Save", ActionKind::Digital, {key(keyS, CompositePart::None, ctrl)}},
                {"Look", ActionKind::Vector, {{.source = BindingSource::MouseMotion, .code = 0, .scale = 0.5f}}}}},
              {"Menu", false, {{"Back", ActionKind::Digital, {key(keyEscape)}}}}});
    REQUIRE(loadActions(bytes));
}

InputEvent keyEvent(InputEventType type, int32_t code, uint32_t modifiers = 0)
{
    InputEvent event{};
    event.type = type;
    event.code = code;
    event.modifiers = modifiers;
    return event;
}

InputEvent axisEvent(GamepadAxis axis, float value)
{
    InputEvent event{};
    event.type = InputEventType::GamepadAxis;
    event.code = static_cast<int32_t>(axis);
    event.value = 1; // the gamepad
    event.x = value;
    return event;
}

void frame(std::vector<InputEvent> events = {})
{
    updateActions(events);
}

} // namespace

TEST_CASE("An input asset's sets and actions are found by name and a wrong one isn't loaded")
{
    loadGame();
    CHECK(actionCount() == 6);
    CHECK(action("Jump").value != 0);
    CHECK(actionKind(action("Move")) == ActionKind::Vector);
    CHECK(std::string(actionName(action("Zoom"))) == "Zoom");
    CHECK(action("Fly").value == 0);
    CHECK(isActionSetEnabled(actionSet("Gameplay")));
    CHECK_FALSE(isActionSetEnabled(actionSet("Menu")));
    const uint8_t junk[] = {1, 2, 3, 4};
    CHECK(loadActions(junk).status() == Status::InvalidData);
    CHECK(actionCount() == 6); // the last kept
    REQUIRE(loadActions({}));
    CHECK(actionCount() == 0);
}

TEST_CASE("A digital action is held while its key is and has its edges for a frame")
{
    loadGame();
    const InputAction jump = action("Jump");
    frame({keyEvent(InputEventType::KeyDown, keySpace)});
    CHECK(isHeld(jump));
    CHECK(wasPressed(jump));
    CHECK(actionValue(jump) == 1);
    frame();
    CHECK(isHeld(jump));
    CHECK_FALSE(wasPressed(jump));
    frame({keyEvent(InputEventType::KeyUp, keySpace)});
    CHECK_FALSE(isHeld(jump));
    CHECK(wasReleased(jump));
    frame();
    CHECK_FALSE(wasReleased(jump));
}

TEST_CASE("Fixed ticks see a press once whether a frame has no tick or several")
{
    loadGame();
    const InputAction jump = action("Jump");
    // A tap within one frame, then a frame with no tick: the next tick sees it.
    frame({keyEvent(InputEventType::KeyDown, keySpace), keyEvent(InputEventType::KeyUp, keySpace)});
    CHECK_FALSE(isHeld(jump));
    frame();
    beginFixedTick();
    CHECK(wasPressed(jump));
    CHECK(wasReleased(jump));
    endFixedTick();
    // A second tick in the same frame doesn't see it again.
    beginFixedTick();
    CHECK_FALSE(wasPressed(jump));
    endFixedTick();
    // Outside ticks, per frame: the tap's frame is past.
    CHECK_FALSE(wasPressed(jump));
}

TEST_CASE("Four keys make a 2D action of length at most one and a stick's dead zone is radial")
{
    loadGame();
    const InputAction move = action("Move");
    frame({keyEvent(InputEventType::KeyDown, keyW), keyEvent(InputEventType::KeyDown, keyD)});
    const Vector2 diagonal = actionVector(move);
    CHECK(diagonal.x == doctest::Approx(std::sqrt(0.5f)));
    CHECK(diagonal.y == doctest::Approx(std::sqrt(0.5f)));
    frame({keyEvent(InputEventType::KeyUp, keyW), keyEvent(InputEventType::KeyUp, keyD)});
    CHECK(actionValue(move) == 0);
    // Inside the dead zone: nothing; up is +y; past the outer zone: full.
    frame({axisEvent(GamepadAxis::LeftX, 0.15f)});
    CHECK(actionValue(move) == 0);
    frame({axisEvent(GamepadAxis::LeftX, 0), axisEvent(GamepadAxis::LeftY, -0.55f)});
    CHECK(actionVector(move).x == doctest::Approx(0));
    CHECK(actionVector(move).y == doctest::Approx(0.5f));
    frame({axisEvent(GamepadAxis::LeftY, -0.95f)});
    CHECK(actionVector(move).y == doctest::Approx(1));
    frame({axisEvent(GamepadAxis::LeftY, 0)});
}

TEST_CASE("A trigger's axis is shaped and the mouse's motion is scaled with y up")
{
    loadGame();
    frame({axisEvent(GamepadAxis::RightTrigger, 0.55f)});
    CHECK(actionValue(action("Zoom")) == doctest::Approx(0.5f));
    InputEvent motion{};
    motion.type = InputEventType::MouseMotion;
    motion.dx = 10;
    motion.dy = 4; // down on screen
    frame({axisEvent(GamepadAxis::RightTrigger, 0), motion});
    CHECK(actionVector(action("Look")).x == doctest::Approx(5));
    CHECK(actionVector(action("Look")).y == doctest::Approx(-2));
    frame(); // the motion was that frame's alone
    CHECK(actionValue(action("Look")) == 0);
}

TEST_CASE("A binding with a modifier is held only with it held too")
{
    loadGame();
    frame({keyEvent(InputEventType::KeyDown, keyS)});
    CHECK_FALSE(isHeld(action("Save")));
    frame({keyEvent(InputEventType::KeyUp, keyS), keyEvent(InputEventType::KeyDown, keyS, ctrl)});
    CHECK(isHeld(action("Save")));
    frame({keyEvent(InputEventType::KeyUp, keyS)});
}

TEST_CASE("A set enabled while its key is held waits for a release and a disabled one reads nothing")
{
    loadGame();
    const InputAction back = action("Back");
    const InputActionSet menu = actionSet("Menu");
    frame({keyEvent(InputEventType::KeyDown, keyEscape)});
    CHECK_FALSE(isHeld(back)); // Menu is off
    enableActionSet(menu);
    frame();
    CHECK_FALSE(isHeld(back));
    CHECK_FALSE(wasPressed(back));
    frame({keyEvent(InputEventType::KeyUp, keyEscape)});
    frame({keyEvent(InputEventType::KeyDown, keyEscape)});
    CHECK(wasPressed(back));
    disableActionSet(menu);
    CHECK_FALSE(isHeld(back));
    frame({keyEvent(InputEventType::KeyUp, keyEscape)});
}

TEST_CASE("An event the UI used doesn't reach the actions")
{
    loadGame();
    markEventHandled(0);
    frame({keyEvent(InputEventType::KeyDown, keySpace)});
    CHECK_FALSE(isHeld(action("Jump")));
    // Its release still releases.
    frame({keyEvent(InputEventType::KeyUp, keySpace)});
    frame({keyEvent(InputEventType::KeyDown, keySpace)});
    CHECK(isHeld(action("Jump")));
    frame({keyEvent(InputEventType::KeyUp, keySpace)});
}

TEST_CASE("Listening rebinds an action to the next key and Escape cancels it and reset brings the asset's back")
{
    loadGame();
    const InputAction jump = action("Jump");
    const uint32_t version = bindingsVersion();
    listenForBinding(jump, 0, DeviceKind::KeyboardMouse);
    CHECK(isListening());
    frame({keyEvent(InputEventType::KeyDown, keyJ)});
    CHECK_FALSE(isListening());
    CHECK(binding(jump, 0).code == keyJ);
    CHECK(bindingsVersion() != version);
    frame({keyEvent(InputEventType::KeyUp, keyJ)});
    frame({keyEvent(InputEventType::KeyDown, keyJ)});
    CHECK(isHeld(jump));
    frame({keyEvent(InputEventType::KeyUp, keyJ)});
    listenForBinding(jump, 0, DeviceKind::KeyboardMouse);
    frame({keyEvent(InputEventType::KeyDown, keyEscape)});
    CHECK_FALSE(isListening());
    CHECK(binding(jump, 0).code == keyJ);
    frame({keyEvent(InputEventType::KeyUp, keyEscape)});
    // A gamepad's button, for the gamepad's binding.
    listenForBinding(jump, 1, DeviceKind::Gamepad);
    frame({keyEvent(InputEventType::KeyDown, keySpace)}); // not the gamepad: still listening
    CHECK(isListening());
    InputEvent button{};
    button.type = InputEventType::GamepadButtonDown;
    button.code = static_cast<int32_t>(GamepadButton::North);
    button.value = 1;
    frame({keyEvent(InputEventType::KeyUp, keySpace), button});
    CHECK(binding(jump, 1).source == BindingSource::GamepadButton);
    CHECK(binding(jump, 1).code == static_cast<int32_t>(GamepadButton::North));
    button.type = InputEventType::GamepadButtonUp;
    frame({button});
    resetBindings();
    CHECK(binding(jump, 0).code == keySpace);
}

TEST_CASE("Prompts know the last device and name an action's binding for it")
{
    loadGame();
    frame({keyEvent(InputEventType::KeyDown, keySpace), keyEvent(InputEventType::KeyUp, keySpace)});
    CHECK(lastDevice() == DeviceKind::KeyboardMouse);
    CHECK_FALSE(bindingName(action("Jump"), DeviceKind::KeyboardMouse).empty());
    InputEvent button{};
    button.type = InputEventType::GamepadButtonDown;
    button.value = 1;
    frame({button});
    CHECK(lastDevice() == DeviceKind::Gamepad);
    // No gamepad is connected here, so its family is generic.
    CHECK(std::string(bindingName(action("Jump"), DeviceKind::Gamepad)) == "South");
    CHECK(std::string(bindingName(action("Move"), DeviceKind::Gamepad)) == "Left Stick");
    CHECK(bindingName(action("Back"), DeviceKind::Gamepad).empty());
    button.type = InputEventType::GamepadButtonUp;
    frame({button});
}

TEST_CASE("Another source drives actions as one more binding and sets are listed by name")
{
    loadGame();
    REQUIRE(actionSetCount() == 2);
    CHECK(std::string(actionSetName(InputActionSet{1})) == "Gameplay");
    CHECK(std::string(actionSetName(InputActionSet{2})) == "Menu");
    CHECK(actionSetName(InputActionSet{3}).empty());

    const InputAction jump = action("Jump");
    const InputAction move = action("Move");
    frame({keyEvent(InputEventType::KeyDown, keySpace)});
    CHECK(lastDevice() == DeviceKind::KeyboardMouse);
    frame({keyEvent(InputEventType::KeyUp, keySpace)});
    // Steam Input's Jump: pressed from the next update, held until set to zero.
    setExternalAction(jump, {1, 0});
    CHECK(lastDevice() == DeviceKind::Gamepad);
    frame();
    CHECK(isHeld(jump));
    CHECK(wasPressed(jump));
    frame();
    CHECK(isHeld(jump));
    setExternalAction(jump, {});
    frame();
    CHECK(wasReleased(jump));
    // Added to the bindings', and clamped as theirs are.
    setExternalAction(move, {0.6f, 0});
    frame({keyEvent(InputEventType::KeyDown, keyD)});
    CHECK(actionVector(move).x == doctest::Approx(1));
    frame({keyEvent(InputEventType::KeyUp, keyD)});
    CHECK(actionVector(move).x == doctest::Approx(0.6f));
    setExternalAction(move, {});
    frame();
    CHECK(actionValue(move) == 0);
    // A disabled set's action reads nothing, whatever the source.
    const InputAction back = action("Back");
    setExternalAction(back, {1, 0});
    frame();
    CHECK_FALSE(isHeld(back));
    setExternalAction(back, {});
}
