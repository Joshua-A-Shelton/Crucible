# 0165 — The animation state machine editor

**Status:** Accepted (2026-12-11), the review's order 3 after ADR 0161.
Built, and tried by the owner; names settled as built (2026-12-11;
docs/naming.md).
Its first step: editing. The second, a live view of a character playing
the machine, is built too (below), tried by the owner, and its names
settled as built (2026-12-11).

## Context

State machines are hand-edited JSON (ADR 0081, `.cranimstates` since ADR
0163). ADR 0026 planned a graph editor for the action RPG; the review made
it sooner, since every game with animation needs one (findings, "State
machines are hand-edited JSON").

A `.cranimstates` held its own GUID (`$guid`), like materials, so it had
no sidecar. Where an editor keeps the graph's layout (where each state
sits) was the question that made that matter.

## Decision

Decided with the owner (2026-12-11):

- **A workspace tab in the core editor** (ADR 0119), opened from a
  `.cranimstates` (double-click, "Edit Animation State Machine"), one tab
  per machine. Parameters on the left, the graph in the middle, the
  selection's Details on the right; the toolbar has Add State, Frame All,
  and what the import would find wrong ("Won't import: …", the importer's
  own message). Every game with animation needs it, so it isn't a plugin.
- **Its own undo history, Ctrl+S saving.** The machine isn't a world, so
  it isn't an `EditorDocument`; the tab keeps an `UndoHistory` of its own,
  each edit a step holding the whole machine and layout before and after
  (they're small). Ctrl+Z, Ctrl+Y (and Ctrl+Shift+Z), and Ctrl+S are its
  commands, winning while focus is in the tab. Edits of one field in quick
  succession (a number scrubbed, a box dragged) join one step. The tab is
  marked while unsaved, and closing it or quitting asks first: workspaces
  now say what they hold unsaved (`Workspace.Unsaved`), a document's or
  their own.
- **Behaviour in the file, everything else in the sidecar.** The owner's
  rule: a `.cranimstates` is behaviour, and `.crmeta` is what's known about
  an asset, so the layout goes in the sidecar, and so does the GUID:
  - sidecars gain an `"Editor"` section, editor-only data the import
    ignores (it isn't part of the import key, so moving a box imports
    nothing); `AssetDatabase.EditorData` and `SetEditorData` read and write
    it;
  - the importer stops being `IsText` (version 4): a `.cranimstates` gets a
    sidecar like any asset, and the editor writes the file without
    `$guid`;
  - a file that still has `$guid` keeps that ID when its sidecar is first
    made, so references survive; the samples' two were moved by hand.
- **The graph.** States are boxes, Any State a node of its own (its
  transitions start there), the start state marked with an accent bar and
  a "Start" badge. Transitions are arrows, side by side when two states
  link both ways. Drag a box to move it (on a 10-unit grid); drag from its
  edge (or Shift+drag) to another box to add a transition; click an arrow
  to select it; double-click empty space, or right-click it, to add a
  state. A state's menu: Set as Start, Add Transition (then click the
  target), Rename (F2), Delete. The wheel zooms about the pointer; the
  middle button, or dragging empty space, pans. States without a place
  (a machine never opened, or one edited by hand) are placed in rows
  under the rest, right of Any State.
- **Details.** A state: its name, Set as Start, Plays (Clip or Blend), its
  clip or its blend parameter and clips (each at a point on the
  parameter), Speed, Loop. A transition: its blend time, an exit time
  (optional), and its conditions, each a parameter and a test fitting its
  kind (> or < a value; is true or is false; is set), with the order it's
  checked in when its state has several. Parameters: name, kind, and the
  value it starts at. Renaming a state or a parameter renames its uses.
- **Create > Animation State Machine** in the Assets panel makes "New
  Animation State Machine.cranimstates", empty, and opens it.
- **No more Done** (the owner, after trying it): every workspace's toolbar
  loses ADR 0119's Done button, since the tab's × closes it the same way
  (asking first if anything is unsaved).
- **A model of the file** in `Crucible.Assets`,
  `AnimationStateMachineDefinition`: read leniently (an unfinished state is
  kept, to finish), written as the importer reads it (defaults left out,
  `>` and `<` unescaped), checked by running the importer's own `Build`.

## Consequences

- Map mode and every other workspace close from their tab only.
- One file to hand-edit for behaviour, as before; a hand edit while the
  tab has nothing unsaved is read again.
- Old projects' `.cranimstates` keep their IDs; the `$guid` line can stay
  until the editor next saves the file.
- Other own-ID kinds (materials, scenes, prefabs) keep their GUIDs inside;
  this changes only state machines, which needed a sidecar for the layout.
- The live view is next: the selected character's current state and
  transition highlighted, its parameters shown and set while the scene
  previews.

## Step 2: the live view

Decided with the owner (2026-12-11):

- **It watches the selected entity** when its `StateMachineAnimationSource`
  (or the 2D one) plays this machine, and nothing otherwise, as the
  Inspector does. The toolbar says whose ("Watching: Walker").
- **A Preview button in the tab** runs the same scene preview as the
  Inspector's strip (ADR 0161; nothing reaches the scene), or pauses it.
  The strip starts it paused when the entity is selected, so the tab is
  live, standing still, as soon as the character is selected. In Play the
  game drives it and the button is off.
- **A Live section** under Parameters, while it animates: each parameter as
  the character has it now; changing a Float or a Bool, or Set on a
  Trigger, sets the character's, never the file's. The defaults above stay
  the file's.
- **The graph lights what's playing:** the current state filled with the
  theme's `playing` colour and outlined, a bar along its bottom for how far
  through it is; the transition blending drawn in accent with a dot moving
  along it as the blend goes.
- **The engine says what a machine is doing:** `stateMachinePlayback` gives
  the state, its phase, and the transition blending (by its place in the
  file, which the runtime now remembers as it takes one) with how far
  through; `parameterValue` gives a parameter's value. Both cover the 3D
  and sprite animators, and games get them as `Animator.Playback` and
  `Animator.Parameter`. Sprites switch states at once, so they never have
  a transition blending.
- What plays is the machine as last saved, so the tab matches its states
  and transitions to the graph by name: an unsaved rename shows nothing lit
  until it's saved. Saving reimports it, and the running preview picks the
  new one up from its start state.

## Names

- `AnimationStateMachineDefinition` (with `Parameter`, `State`, `BlendClip`,
  `Condition`, `Transition`), `AnimationStateMachineDefinitionTests`;
- `AnimationStateMachineWorkspace` (ID "AnimationStateMachine"),
  `AnimationStateMachineDocument`, `GraphView`; the parts "Parameters",
  "Details"; the node "Any State", the badge "Start"; the menu items
  "Add State", "Set as Start", "Add Transition", "Rename", "Delete",
  "Frame All"; a state's "Clip" and "Blend";
- the sidecar's "Editor" section and its "Layout" (a state's name, or
  "AnyState", to [x, y]); `AssetDatabase.EditorData`, `SetEditorData`;
  `Workspace.Unsaved`, `UnsavedWork`;
- "Edit Animation State Machine"; Create > "Animation State Machine",
  "New Animation State Machine.cranimstates";
- `AnimationStateMachineWorkspaceChecks`, `launcher.jit.animation-state-machine`;
- `docs/learning/state-machine-graphs.md`, "Editing state machines as
  graphs".

Step 2, settled as built (2026-12-11; docs/naming.md):
- native `StateMachinePlayback` (`state`, `phase`, `transition`,
  `transitionProgress`), `stateMachinePlayback`, `parameterValue`; C#
  `Animator.Playback`, `Animator.Parameter`;
- the toolbar's Preview button ("Preview", "Pause") and "Watching: …"; the
  "Live" section and its Triggers' "Set";
- `AnimationStateMachineWorkspace.Watched`, `IsLive`, `Live`,
  `LiveParameters`, `PreviewOrPause`; `AnimationStateMachineDocument.SavedMachine`;
- native tests "A state machine's playback names its state and phase and the
  transition blending", "A parameter's value is read by name", "A sprite's
  state machine playback has no transition"; `animation-state-machine-live.png`;
- a "Watching it play" section in the learning note.
