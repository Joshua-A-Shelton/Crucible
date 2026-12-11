// The Physics2D plugin's module (ADR 0159): Box2D's components, systems,
// and 2D hitboxes registered at its start (Box2dPhysics.cpp,
// Hitboxes2D.cpp), and its hooks undone at its stop. Built with the engine,
// loaded (or linked) in projects using the plugin, before the plugins using
// it (Tilemaps) and the game's.

#include "Physics2D.h"

#include <crucible/Module.h>

CRUCIBLE_MODULE_EXPORT bool crucibleModuleStart()
{
    crucible::linkEngineComponents();
    crucible::physics2d::registerPhysics2D();
    return true;
}

CRUCIBLE_MODULE_EXPORT void crucibleModuleStop()
{
    crucible::physics2d::unregisterPhysics2D();
}
