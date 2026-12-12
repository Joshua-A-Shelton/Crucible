# Editing state machines as graphs

How an editor turns a state machine's rules into boxes and arrows, and
where it keeps what only the editor needs (ADR 0165).

## Why a graph

A state machine is states and the transitions between them, each
transition with conditions on parameters gameplay sets (see "State
machines and events"). As a list in a file, the rules are complete but
the shape isn't visible: which states lead where, which can't be reached,
which are dead ends. A graph shows the shape at a glance: states as
boxes, transitions as arrows. That's why nearly every engine's animator
is a graph editor.

A graph editor is a view of the same data, not a different format. The
file stays the source of truth; the editor reads it, changes it, and
writes it back as a person would. Hand edits keep working.

## Behaviour and what's known about it

The file says how the machine behaves. Where each box sits on the screen
doesn't change behaviour, so it doesn't belong there: a box moved
shouldn't look like a change to the machine in version control, or make
the importer run again. It goes in the asset's sidecar (`.crmeta`), which
already holds what's known *about* an asset: its ID, its importer, its
settings. Sidecars now have an "Editor" section the importer never reads,
so it isn't part of the import key.

The same reasoning moved the machine's ID from the file to the sidecar.

## Any State

Some transitions should be possible from every state: a hit reaction, a
death. Listing them on each state is repetitive and easy to get wrong
when states are added. Instead they're written once "from any state",
and drawn from a node of their own. It's not a state the machine can be
in; it's where those arrows start.

## Order matters

When a state has several transitions whose conditions hold at once, the
first in the file wins. A graph hides order (arrows have no sequence), so
the editor says it in words where it matters: "Checked 2nd of 3 from
Idle: the first that holds is taken."

## Names as references

Transitions name their states, and conditions their parameters. Renaming
one in a text editor means finding every use; the graph editor renames the
uses with it, so a rename is one change and can't leave a dangling name.

## Undo by snapshot

Each edit stores the whole machine before and after. That's wasteful for
a scene, but a state machine is a few kilobytes, and snapshots can't get
out of step the way a list of small reversible operations can. Edits of
one field in quick succession (dragging a box, scrubbing a number) join
into one step, so one undo takes back the whole drag.

## Watching it play

A graph shows what *can* happen; while tuning, you want to see what *does*.
With a character selected and previewing (or the game playing), the graph
lights the state it's in, a bar for how far through, and the transition
it's blending along, a dot moving as the blend goes. Its parameters show
live beside the graph, and setting one there pokes the character, not the
file: a quick way to ask "what happens if Speed goes to 0.5?".

The editor shows what the engine is running, which is the file as last
saved, not the edits on screen. It matches the two by name, which is why a
renamed state stays dark until it's saved. Engines differ here: some
recompile the graph on every edit so the preview follows at once, at the
cost of a running character jumping about while you type.

## Asking the importer

The editor can hold a machine the importer would refuse: a state with no
clip yet, a condition on a parameter just removed. Instead of rules of
its own, which could disagree with the importer, it runs the importer's
own check and shows its message in the toolbar.
