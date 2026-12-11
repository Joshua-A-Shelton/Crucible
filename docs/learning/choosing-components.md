# Choosing components

How editors let people pick from a long list (ADR 0127).

## When a menu stops working

A menu is quick for a handful of choices: everything is visible, one click
picks. Past a screenful it fails: items fall off the edge, and a reader
has to scan every name to find one. Long lists need a different tool.

## Search first

The fastest way to find one item among many is to type part of its name.
A picker that opens with the cursor already in a search field lets people
who know what they want type three letters and press Enter, without
touching the mouse. Matching the description as well as the name helps
people who know what they need but not what it's called ("light" finds
every kind).

## Groups for browsing

People who don't know what exists need to browse, and a list grouped by
what things are for (physics, lights, audio) reads far better than one
alphabetical column. Groups come from an attribute on each type, so a
game's own components join the right group, or one named after the game.

## Reusing what the platform has

.NET already defines `[Category]` and `[Description]` attributes for
exactly this, used by visual designers for decades. Reusing them means
nothing new for game programmers to learn, and other tools already
understand them.

## One job per component

A component holding two ways of doing one thing, with a hidden rule for
which wins, confuses people: they change the field that doesn't count
and see nothing happen. Crucible's Animator once held a Clip and a State
Machine, the machine silently winning (ADR 0162). Engines answer this
differently. Unity's Animator always runs a state machine, so even one
looping clip needs one. Unreal keeps one component with an explicit mode
and hides the other mode's fields. Godot splits a player of clips from a
tree of states that drives it.

Crucible now splits too: the Animator is the pose (skeleton, speed, root
motion), and a ClipPlayer or a StateMachinePlayer beside it says what
plays. Each shows only fields that matter, the choice is visible as
which component is there, and having both is warned about rather than
quietly resolved. The cost of a split, changing saved files, is paid
once; a confusing component is paid for every time someone opens it.
