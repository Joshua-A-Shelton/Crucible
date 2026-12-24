// The Particles plugin's module (ADR 0137, 0185): built with the engine,
// loaded (or linked) in projects using the plugin, before the game's.

#include "Particles.h"

#include <crucible/Module.h>

CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
{
    crucible::linkEngineComponents();
    crucible::particles::startParticles();
    return true;
}

CRUCIBLE_MODULE_EXPORT void crucibleModuleStop()
{
    crucible::particles::stopParticles();
}
