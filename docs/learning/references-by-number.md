# References by number

A scene says which sorting layer a sprite is on as a number: its place in
the project's list. `2` is quick to compare while drawing, and small. But it
means nothing by itself: move the list's third layer to the top, and every
`2` in the project now means another layer. This note covers what the
editor does about that in File > Project Settings… (ADR 0186).

## Two ways out

One is to save something that doesn't change, a name or an ID, and look the
number up when a scene loads. Assets work this way in Crucible: scenes hold
an asset's ID, so moving its file breaks nothing.

The other is to keep the number, and fix every number when the list
changes. A layer's place is changed rarely, by hand, in the editor, so the
cost lands there rather than on every load. That's what sorting layers do.

## Changing only what must

A scene is a text file in version control. Reading it and saving it again
would do the job, but it may write other things differently, and the
change you'd review would be hundreds of lines rather than ten.

So the editor reads through the file noting where each layer's number
starts and ends in its bytes, and puts new digits there. Everything else is
copied as it was. It knows which numbers are layers from the component's
own fields, marked `[SortingLayer]`. For a component whose code is missing,
all there is to go by is the name `SortingLayer`.

## All or nothing

Half a project on the old numbers and half on the new would be worse than
no change, and there'd be no telling which half is which. So it's done in
two passes. The first works out every file's new contents and checks each
can be written; any problem stops it there, with nothing touched. The second
writes them. If one still fails, those already written are put back.

The files aren't all of it. A scene that's open may have changes not saved
yet, other tabs' undo steps hold components as they were, and there may be
something copied. All of them are given the new numbers as well.

## What undo has to remember

Moving a layer has an exact opposite: move it back. Deleting one doesn't.
Its sprites join another layer's, and from then on nothing in the numbers says
which came from where. So a delete writes down what was on the deleted
layer, and undo uses the list to send back those, and only those.
