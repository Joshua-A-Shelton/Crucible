// A native module replacing audio, for SubsystemReplacementTests (ADR
// 0075): the contract's system name registered again, its own service
// installed.

#include <crucible/Audio.h>
#include <crucible/Module.h>
#include <crucible/Systems.h>

namespace {

int marker = 0; // its systems' user data: what the tests look for

void nothing(const crucible::loop::SystemContext&, void*) {}

uint32_t voice9(crucible::assets::AssetId, uint64_t, crucible::Vector3, float, uint32_t)
{
    return 9;
}

} // namespace

CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
{
    crucible::linkEngineComponents();
    crucible::audio::AudioService audio = crucible::audio::audioService();
    audio.playOneShot = voice9;
    crucible::audio::installAudio(audio);
    crucible::loop::registerSystem(
        {.name = crucible::audio::updateSystemName, .phase = "LateUpdate", .function = nothing, .userData = &marker});
    return true;
}

CRUCIBLE_MODULE_EXPORT void crucibleModuleStop() {}
