// The Foliage plugin's module (ADR 0137, 0183): built with the engine,
// loaded (or linked) in projects using the plugin, before the game's.

#include "Foliage.h"

#include <crucible/Module.h>

CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
{
    crucible::linkEngineComponents();
    crucible::foliage::startFoliage();
    return true;
}

CRUCIBLE_MODULE_EXPORT void crucibleModuleStop()
{
    crucible::foliage::stopFoliage();
}
