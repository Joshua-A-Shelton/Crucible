# Editor tools as plugins

How a tool built into an editor moves out into a plugin, and the small
hooks that make that possible (ADR 0139).

## Find every way in

A built-in tool is rarely one file. The Sprite Sheet Editor was a panel,
but the editor also opened it in three other places: a button in the
Inspector, a texture becoming a sprite, and a dropped pixel-art image.
Moving the panel alone would have left those three calling something that
isn't there.

So the first step is a list of everywhere the editor reaches the tool,
and each one becomes either a general hook or the plugin's own job.

## Make the hook general

Each way in became something any plugin can use, not just this one:

- **The Inspector button.** The Inspector now lists every editor that
  opens the selected asset ("Open in …"). The Sprite Sheet Editor
  registers as an opener of textures, so its button appears. So does any
  other plugin's editor of textures.
- **"A texture became a sprite."** The editor now announces applied
  import settings, along with what they were before. The plugin decides
  for itself that a change to Sprite means "open me".
- **The light gizmos.** The transform tools drew them, so another tool
  hid them. Now a plugin registers a *gizmo* for a component, and the
  viewport draws it whatever tool is on, whenever the selected entity has
  that component.

A good hook names a situation ("an asset's settings were applied"), not
a feature ("open the Sprite Sheet Editor").

## Let the tool answer first

Edit > Delete used to ask chain editing directly: "do you have a point
selected?". The general form is to ask whatever tool is active
(`ViewportTool.Delete()`). Edit Points answers yes when it has a point,
and Delete only deletes the entity if no tool took it.

## Keep the runtime where it is

Only the editing moved. Chains still collide, sprites still animate, and
lights still light in a project without these plugins. That project just
can't shape a chain, slice a sheet, or see a light's cone.

## Try it

1. Select a spot light: its cone shows under Move, Rotate, and Scale.
2. Make a texture's usage Sprite and Apply: the Sprite Sheet Editor opens.
3. Set the project file's `"Official"` to `["Tilemaps"]` and open it
   again. The Inspector's Open in Sprite Sheet Editor is gone, P does
   nothing, and the cone no longer shows.
