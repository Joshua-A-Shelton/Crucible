# UI

Menus and HUDs use the same UI library the editor is built from, with a
theme of their own. A UI is a tree of C# elements, laid out, styled by a
theme, drawn in one render step, and fed the window's input. The UiShowcase
sample is a game menu built this way.

## A menu in code

```csharp
using Crucible.Render;
using Crucible.UI;

var root = new UIRoot { Theme = theme };
RenderSchedule.Default.InsertAfter("Tonemap", "UI", root);   // draw it over the game

var main = new StackPanel { Spacing = 10, Width = 300 };
main.Classes.Add("panel");
var play = new Button("Play");
play.Classes.Add("primary");
play.Clicked += _ => StartGame();
main.Add(play);

var page = new AnchorPanel();
page.Add(main);
AnchorPanel.SetAnchors(main, Anchors.Center);
root.Content = page;
```

## Layout

| Panel | Arranges |
|---|---|
| `StackPanel` | Children in a row or column |
| `Grid` | Rows and columns, sized Auto, in pixels, or as shares of the rest (Star) |
| `DockPanel` | Children against its edges, the last filling the middle |
| `AnchorPanel` | Children pinned to its corners, edges or center: HUD corners, centered menus |

Layout is in logical units, scaled to the monitor, and every element
snaps to whole pixels. Only what changed is laid out again ([UI
layout](../learning/ui-layout.md)).

## Controls

The library has:
- `Button`, `Toggle`, `Slider`, `Spinner`, `ComboBox`;
- `TextField` and `NumberField`, with selection, undo and the clipboard;
- `ListBox` (only visible rows exist), `TreeView`;
- menus, `Popup` dialogs, tooltips, colour pickers and icons.

Controls are made of typed parts, which are elements you can style like
any other ([Controls](../learning/controls.md)).

To draw something no control does, such as a minimap, a meter or a graph,
override `OnDraw(Canvas)`. The canvas draws rounded rectangles, outlines,
lines, images, nine-slices and text.

## Themes

A theme is a `.crstyle` file of rules: a selector, and the values it sets.

```json
{
  "$guid": "…",
  "Styles": [
    { "Selector": "Label", "Set": { "Font": "<font asset ID>", "FontSize": 18 } },
    { "Selector": ".panel", "Set": { "Background": "#262a32", "CornerRadii": 10, "Padding": 24 } },
    {
      "Selector": "Button.primary",
      "Set": { "Background": "#2f6fdb" },
      "Transitions": { "Background": { "Duration": 0.12, "Easing": "EaseOut" } }
    },
    { "Selector": "Button.primary:hover", "Set": { "Background": "#4c8bf5" } }
  ]
}
```

- **Selectors** are a type, classes and states (`Button.primary:hover`).
  The more specific rule wins. There are no parent or descendant parts yet.
- **Transitions** animate a value when it changes.
- **Animations run on real time,** so a pause menu animates over a paused
  game.
- **Precedence:** a value set in code beats the theme, and an animation
  beats both.

See [Themes and
tokens](../learning/themes-and-tokens.md) and [Styling and
animation](../learning/styling-and-animation.md).

## Input

- **Pointer events bubble** from the element under the pointer up through
  its parents until one handles them. `UIRoot.HandledPointer` tells your
  game the UI used a click, so a click on a button doesn't also fire a
  weapon.
- **Keyboard and gamepad navigation are built in.** Arrows and the D-pad
  move focus to the nearest control in that direction. South activates and
  East cancels. Dialogs and menus keep focus inside them ([UI
  input](../learning/ui-input.md)).

## Text

Text is shaped with HarfBuzz and drawn from glyph atlases at the exact
size, so small text is sharp. Scaled or animated text uses distance
fields instead. Fonts are `.ttf` or `.otf` assets. Latin scripts are
supported now ([Shaping and line
breaking](../learning/shaping-and-line-breaking.md)).
