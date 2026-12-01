// The Tilemaps plugin's module (ADR 0137, 0138): built with the engine,
// loaded (or linked) in projects using the plugin, before the game's.

#include "Tilemap.h"

#include <crucible/Module.h>

CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
{
    crucible::linkEngineComponents();
    crucible::tilemaps::startDrawing();
    crucible::tilemaps::startCollision();
    return true;
}

CRUCIBLE_MODULE_EXPORT void crucibleModuleStop()
{
    crucible::tilemaps::stopCollision();
    crucible::tilemaps::stopDrawing();
}
