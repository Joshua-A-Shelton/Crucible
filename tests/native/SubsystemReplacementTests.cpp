// Replacing audio with a native module (ADR 0074, 0075), on the shared core
// as the launcher and editor use it: the module's system takes the
// contract's name, as a gameplay system, and its service answers; the
// engine registering its defaults afterwards leaves them in place. (Physics
// is a plugin, ADR 0156: another physics is another plugin.)

#include "SubsystemTestSupport.h"

#include <crucible/Audio.h>
#include <crucible/Module.h>

#include <doctest/doctest.h>

using namespace crucible;

namespace {

void* userDataOf(std::string_view name)
{
    const int32_t index = test::systemIndex(name);
    return index < 0 ? nullptr : loop::nativeSystemUserData(static_cast<uint32_t>(index));
}

} // namespace

TEST_CASE("A module replaces audio")
{
    // The engine's defaults first, as when the launcher starts.
    audio::registerAudio();
    CHECK(userDataOf("Audio.Update") == nullptr);

    REQUIRE(loadModule(CRUCIBLE_TEST_SUBSYSTEMS));
    CHECK(userDataOf("Audio.Update") != nullptr);
    CHECK(loop::nativeSystemIsGameplay(static_cast<uint32_t>(test::systemIndex("Audio.Update"))));
    CHECK(audio::playOneShot({}, 0, {0, 0, 0}, 1, audio::masterBus) == 9);

    // The defaults again (a schedule built later): the module's stay.
    audio::registerAudio();
    CHECK(userDataOf("Audio.Update") != nullptr);
}
