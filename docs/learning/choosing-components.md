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
motion), and a ClipAnimationSource or a StateMachineAnimationSource beside it says what
plays. Each shows only fields that matter, the choice is visible as
which component is there, and having both is warned about rather than
quietly resolved. The cost of a split, changing saved files, is paid
once; a confusing component is paid for every time someone opens it.

## Names that can't be read two ways

A component's name is the first thing anyone reads about it, in the Add
Component list and on its card, usually without its description. Words
that mean something else in a game are risky there. "Player" is the
plain example: the animation components beside an Animator were drafted
as ClipPlayer and StateMachinePlayer, which could as easily be about the
person holding the controller. They became ClipAnimationSource and
StateMachineAnimationSource (ADR 0163): the job (animation) and its role
(where the Animator's motion comes from) are both in the name.

The same goes for assets. A "State Machine" asset whose states can only
play clips promises more than it does, and anyone who later wants a
state machine for an enemy's behaviour finds the name already taken by
something that can't help them. Naming it an Animation State Machine
says what it can hold and leaves the plain name free.
