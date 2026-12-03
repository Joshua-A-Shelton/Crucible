# Choosing plugins

Crucible keeps optional parts of the engine in *official plugins*
(Tilemaps, the Sprite Sheet Editor, Steam, …) so a game that doesn't use
them doesn't carry them (ADR 0123). This note covers how a project picks
them (ADR 0153).

## When you make a project

File > New Project… asks for a name, a folder, and which official
plugins to use. The folder starts in your home folder, never beside the
project you have open: a project made inside another one's folder ends up
inside that game's code, and its build trips over it. Every box starts
ticked; untick what you know you won't
need. The name also names your game's code, so it's letters, digits, and
underscores, not starting with a digit.

## Why the list is written by name

A project file lists its official plugins by name:
`"Official": ["Chains", "Tilemaps"]`. There's also a shorthand, `"*"`,
meaning "all of them", which older projects use. The checklist never
writes `"*"`: with it, a new official plugin in a later engine version
would switch itself on in your project without you choosing it. Written
by name, a new plugin stays off until you tick it.

## Changing your mind: File > Plugins…

The same checklist, for the open project, plus the project's own plugins
(the folders in its `Plugins/`), listed so you can see them. OK applies
the change by opening the project again, which is the simplest way to
load a different set of plugins cleanly.

## Turning one off that's in use

If scenes or prefabs use components from a plugin you untick, the editor
lists them and asks before going on. Going on removes those components
from the files, because without the plugin nothing could load or save
them. The editor can't undo that, so the question reminds you to have the
files in version control. A plugin nothing uses just switches off.
