# 10. UI

Crucible has one UI system, used by games and by the editor alike: the
editor's every panel, menu, and field is built from the same elements a
game's menus and HUD are. This chapter covers how it's designed, the
elements and layout, styling with themes, input and gamepad navigation,
animation, custom drawing, putting UI in a game, binding values to
controls, layout files, and the layout editor.

## 10.1 Design

- **A retained element tree.** UI is a tree of objects (`UIElement`s)
  that persist between frames: a `Button` is created once, styled, and
  raises `Clicked` when clicked. The tree only lays out and redraws what
  changed, which suits both a dense editor and a game's menus. For one-off
  custom visuals (a minimap, a node graph, a timeline), any element can
  **draw itself** immediately in its own rectangle (§10.7), so you get
  immediate-mode convenience where it's needed without giving up docking,
  focus, and scrolling around it.
- **C# logic, native text.** Elements, layout, styling, events, and
  animation are C#, so UI hot-reloads with game code. Text shaping
  (HarfBuzz) and glyph rasterization (FreeType) are native.
- **One rendering path.** UI draws through the same batched command API
  the renderer's C# steps use: usually a single instanced draw for a whole
  screen of UI, with shapes drawn as signed distance fields so edges and
  rounded corners are antialiased at any scale.
- **Panels, not flexbox.** Layout is a handful of panels (stack, grid,
  dock, anchor) that are easy to learn and to debug, and games add their
  own panel types by overriding two methods. Flexbox's extra
  expressiveness was given up for that.
- **Styling is a small selector language**, not CSS: element type,
  classes, states, and nesting, without a cascade's surprises.
- **Latin text for now.** Text is UTF-8 throughout, and shaping sits
  behind HarfBuzz, so non-Latin scripts (CJK, right-to-left) can come
  later without changing the API.

## 10.2 Elements

Every element has:

| Property | Means |
|---|---|
| `Width`, `Height` | A fixed size; NaN (the default) sizes by content or by its slot |
| `MinWidth`, `MinHeight`, `MaxWidth`, `MaxHeight` | Limits; a minimum wins over the space available (it overflows) |
| `Margin`, `Padding` | Space outside and inside, as a `Thickness` (all four sides, or left, top, right, bottom) |
| `HorizontalAlignment`, `VerticalAlignment` | `Stretch` (the default), `Start`, `Center`, `End`, within its slot |
| `Visibility` | `Visible`, `Hidden` (takes room, not drawn), `Collapsed` (takes no room) |
| `Opacity` | 0 to 1, for it and its children |
| `Background`, `CornerRadii`, `BorderWidth`, `BorderColor` | Its box |
| `GradientFrom`, `GradientTo`, `GradientDirection`, `GradientLength` | A gradient background (blended in linear light) |
| `ShadowColor`, `ShadowBlur`, `ShadowOffset` | A drop shadow |
| `RenderTransform`, `TransformOrigin` | A transform for drawing and hit testing, not layout (for animation) |
| `IsHitTestVisible`, `ClipToBounds`, `IsEnabled` | Input, clipping, and the disabled state |
| `Classes` | Style classes (§10.4) |
| `ToolTip` | Text shown on hover |

The controls:

| Kind | Elements |
|---|---|
| Text | `Label` (with `Trimming`: `End` adds "…", `Path` keeps the last path segment), `TextField` (single line, with selection, clipboard, undo) |
| Buttons | `Button`, `Toggle` (a checkbox), each raising `Clicked` / `Changed` |
| Values | `Slider`, `NumberField`, `Spinner` (‹ value ›, for gamepad menus), `ComboBox` (a drop-down), `ColorField` and `ColorPicker`, `LayerMaskField` |
| Progress | `ProgressBar`: filled from the left by its `Value`, 0 to 1; it takes no input. `ProgressFill` styles the filled part |
| Lists | `ListBox`, `TreeView` |
| Containers | `ScrollView`, `Popup`, `Dialog` |
| Menus | `MenuBar`, `Menu`, `ContextMenu`, `MenuItem` |
| Pictures | `Image` (a texture, with nine-slice), `Icon` (Lucide icons) |
| Windows | `TitleBar` (a custom title bar with window buttons) |

A `ListBox` or `TreeView` makes rows only for the items in view and reuses
them as it scrolls, so thousands of items cost no more than a screenful.
That holds whether it has a height of its own and scrolls itself, or has
none and sits in a `ScrollView`, as tall as all its rows, scrolling with the
rest of the page. When a `ListBox` gets shorter and the focused item was
past its new end, focus goes to the new last item, so a gamepad carries on
from there.

A `Popup` with an `Anchor` opens beside it, and closes if the anchor leaves
the tree, is hidden, or is scrolled wholly out of view. A `Dialog` whose message is too long for the window scrolls it
above the buttons, by the wheel or by up and down.

## 10.3 Layout

Layout is **measure, then arrange**: each element is asked how big it
wants to be given the space available (`MeasureCore`), then given its
rectangle (`ArrangeCore`). A change marks only its own branch for layout
again, so a ticking timer label doesn't lay out the whole screen.

| Panel | Lays out |
|---|---|
| `StackPanel` | Children in a row or column (`Orientation`, `Spacing`) |
| `Grid` | Rows and columns, each `Auto` (fits its content), `Pixels(n)`, or `Star(weight)` (shares what's left), with spacing and spans (`Grid.SetRow`, `SetColumn`, `SetRowSpan`, `SetColumnSpan`) |
| `DockPanel` | Children against its edges; the last fills the rest |
| `AnchorPanel` | Each child's edges anchored at fractions of the panel plus offsets: HUD corners, centred menus, resizing layouts |

```csharp
AnchorPanel hud = new();

Label score = new("Score 0");
AnchorPanel.SetAnchors(score, Anchors.At(new Vector2(1, 0), new Vector2(-24, 24)));   // top right, 24 in
hud.Add(score);

StackPanel menu = new() { Spacing = 10, Width = 300 };
menu.Add(new Button("Continue"));
menu.Add(new Button("Quit"));
AnchorPanel.SetAnchors(menu, Anchors.Center);
hud.Add(menu);

Grid options = new() { ColumnSpacing = 16, RowSpacing = 12 };
options.Columns.AddRange([GridLength.Pixels(140), GridLength.Star()]);
```

**Units and pixels.** Layout is in **logical units**, scaled by the
display's scale factor (1 at 100%, 2 on a 200% display). Each element's
edges are rounded to whole physical pixels, so neighbours share edges
with no gaps or blurry half-pixel lines at any scale.

## 10.4 Styling

A **theme** is a list of styles, each a **selector** and the properties
it sets. Themes are written as `.crstyle` files (JSON, ID inside), imported
like other assets, or built in code; the editor edits them in a tab of
their own (§10.12).

```json
{
  "$guid": "3f6a1c2e-8b4d-4e7a-9c1f-5d2b8a7e4c02",
  "Tokens": { "accent": "#2f6fdb", "radius": 10 },
  "Styles": [
    { "Selector": "Label", "Set": { "Font": "3f6a1c2e-8b4d-4e7a-9c1f-5d2b8a7e4c01", "FontSize": 18 } },
    { "Selector": ".panel", "Set": { "Background": "#262a32", "CornerRadii": "@radius", "Padding": 24,
                                     "BorderWidth": 1, "BorderColor": "#3a404b" } },
    { "Selector": "Label.title", "Set": { "FontSize": 40, "Margin": [0, 0, 0, 12] } },
    { "Selector": "Button.primary", "Set": { "Background": "@accent" },
      "Transitions": { "Background": { "Duration": 0.12, "Easing": "EaseOut" } } },
    { "Selector": "Button.primary:hover", "Set": { "Background": "@accent/80%" } },
    { "Selector": ".panel > Label", "Set": { "Foreground": "#9aa0aa" } }
  ]
}
```

**Selectors** name an element type (which matches its subclasses too),
classes (`.primary`), and states (`:hover`, `:pressed`, `:focus`,
`:disabled`): `Button.primary.large:hover`. `*` matches anything.
`A B` matches a B anywhere inside an A; `A > B` only directly inside.
When several styles set the same property, the more specific wins
(classes and states count before the type), then the later one.

**Tokens** are named values styles share: `"@accent"` uses one,
`"@accent/80%"` a colour token at that opacity, and a token may name
another. Changing a token restyles everything using it.

**Transitions** animate a property when a style change sets it (a button
fading to its hover colour), by duration and easing.

**Fonts** are assets: a `.ttf` or `.otf` imports to a font, which styles
name by ID. Text is rasterized at its exact size, with FreeType's hinting, which
keeps small text crisp. The native text code can also make
distance-field glyphs, for text that's large, scaled, turned, or
animated, but the UI doesn't use them yet.

Setting a property in code wins over styles; `element.ClearValue(property)`
returns it to the theme's. Every root starts with the default theme
(`Theme.CreateDefault()`), which games extend or replace.

## 10.5 Input, focus, and navigation

Input reaches the UI **before** the game's input actions, each frame: an
event the UI uses (a click on a button, a key typed into a field) is
marked handled and doesn't reach the actions, so clicking "Resume" doesn't
also fire a shot (chapter 9, §9.4).

- **Pointer events** go to the element under the pointer, then **bubble**
  up through its parents until one handles them (`e.Handled = true`).
- **Keyboard focus** goes to one element; Tab and Shift+Tab move it in tab
  order (`TabIndex`).
- **Gamepad and arrow-key navigation** moves focus **spatially**: to the
  nearest focusable element in that direction, with held directions
  repeating. An element can override where each direction goes. The South
  button activates; East is **cancel**, raising `Canceled` on the focused
  element and up through its parents (a menu screen goes back on it).
- **Focus scopes** keep focus inside a popup, dialog, or menu while it's
  open, so navigation can't wander behind it.
- **A modal popup** (`IsModal`, as every `Dialog` is) also keeps the pointer
  from what's behind it: no presses, hover, tooltips, or wheel. The UI counts
  a press or the wheel as used then, so the game's own actions don't see it.

```csharp
Options.Canceled += (_, e) => { ShowMain(); e.Handled = true; };   // B / Escape goes back
Play.Focus();                                                       // where a gamepad starts
```

## 10.6 Animation

```csharp
screen.Opacity = 0;
screen.Animate(UIElement.OpacityProperty, 1f, seconds: 0.15f, Easing.EaseOut);   // fade in
```

Any styled property can be animated to a value (a tween), and styles can
transition properties when they change (§10.4). That's all the animation
UI has for now: there are no timelines or keyframes.

## 10.7 Drawing your own

Any element can draw itself by overriding `OnDraw`, in its own
coordinates (0, 0 to `ActualSize`), after its background and before its
children:

```csharp
public sealed class HealthBar : UIElement
{
    public float Fraction { get; set { field = value; InvalidateVisual(); } } = 1;

    protected override void OnDraw(Canvas canvas)
    {
        Vector2 size = ActualSize;
        canvas.FillRect(Vector2.Zero, size, new Vector4(0.1f, 0.1f, 0.1f, 0.8f), radius: 4);
        canvas.FillRect(Vector2.Zero, new Vector2(size.X * Fraction, size.Y), new Vector4(0.8f, 0.2f, 0.2f, 1), radius: 4);
    }
}
```

`Canvas` draws filled and stroked rectangles (solid or gradient, a radius
per corner), images and nine-slices, text (parts of it in their own
colours, given as `TextSpanColor`s), lines and polylines, and shadows,
with clip and transform stacks. Colours are sRGB with straight
alpha. A new **panel** type overrides `MeasureCore` and `ArrangeCore`
instead.

## 10.8 UI in a game

### The game's root

The engine keeps one **`UIRoot`** for the game, **`GameUI.Root`**. A
game sets its `Content`; the engine does the rest:

- it gives the root the game's window (its input and display scale);
- it adds the root to the render schedule as a step named "UI", right
  after Tonemap, so UI is drawn over the finished image with its colours
  exactly as styled. The step is added the first time the root has
  content;
- it themes the root from the project's **UI Theme** (Project Settings): a
  `.crstyle` asset whose tokens and styles are layered over the default
  theme. With none set, the default theme alone is used;
- it clears the root's content when the game stops, so the editor's next
  Play starts empty.

```csharp
[System(Phases.Update)]
public sealed class Hud : GameSystem
{
    public override void Start(FrameContext context)
    {
        Label score = new();
        score.Bind(() => Score, value => $"Score {value}");   // §10.9
        AnchorPanel page = new();
        AnchorPanel.SetAnchors(score, Anchors.At(new Vector2(1, 0), new Vector2(-24, 24)));
        page.Add(score);
        GameUI.Root.Content = page;
    }
}
```

In the editor's Play the root is drawn only on the Game panel's image,
not on the Scene views, and pointer positions are taken relative to the
panel and scaled to the game's image, so clicks land where they look.
The root takes input only while the Game panel has it (after a click in
the panel). Saving the UI Theme's file reloads the theme while playing.

**Fonts.** The engine has no font of its own. A new project starts with
one: File > New Project copies Noto Sans and its licence (the SIL Open
Font License, which lets a game ship it) into `Assets/Fonts`, and writes
`Assets/UI/Theme.crstyle`, chosen as the UI Theme, whose one rule gives
every element that font:

```json
{ "Selector": "*", "Set": { "Font": "<the font's ID>" } }
```

Change the font there, or delete both and use your own. Text with no
font, from neither the theme nor `GameUI.Root.DefaultFont`, isn't drawn;
the first time the game's UI has some, a warning in the Log says so.
Noto Sans covers Latin, Greek and Cyrillic; other scripts need a font that
has them, since there's no fallback from one font to another. Cooking
packs the fonts a theme names.

A game that wants a root of its own (a second window, or a root drawn on
its own surface) still makes a `UIRoot` itself, as the **UiShowcase**
sample does. If the render schedule already has a step named "UI" (a
game written before `GameUI` existed), `GameUI.Root` isn't added and a
warning says so.

### 10.9 Binding values

A **binding** keeps a control showing a value: a function the UI calls
once a frame, touching the control only when the value changed.

```csharp
health.Bind(() => world.Get<Health>(player).Current, value => $"HP {value}");
title.Bind(() => quest.Title);                                   // text as is
volume.Bind(() => settings.Volume, value => settings.Volume = value);   // two-way
difficulty.Bind(() => settings.Difficulty, index => settings.Difficulty = index);
```

- **Labels** bind text, or any value with a format function; **buttons**
  bind their text.
- **Inputs** (`Toggle`, `Slider`, `NumberField`, `Spinner`, `ComboBox`,
  `TextField`) take a second function that writes the user's change
  back. A text field isn't overwritten while it has focus,
  so typing isn't interrupted.
- **Any element** can watch a value and apply it however it likes:
  `panel.Watch(() => player.IsDead, dead => panel.Visibility = dead ?
  Visibility.Visible : Visibility.Collapsed)`.
- **Lists** bind a count and a function that fills one item:
  `inventory.BindItems(() => items.Count, (item, index) => ...)`. When
  the count changes the list's rows are made again; otherwise only the
  rows on screen are refilled each frame.

`Bind` and `Watch` return a `UIBinding`; `binding.Remove()` stops it,
and `element.Unbind()` removes all of an element's. Bindings run in
`UIRoot.UpdateBindings`, which the root calls at the start of each
layout pass, so they only run while the element is in a root.

**Cost.** A binding is polled: its function runs every frame even when
nothing changed. Values are compared without boxing, and text is
formatted again only when the value changed, so an unchanged binding
allocates nothing. A HUD with tens of bindings costs nothing you'll see;
a screen with thousands should bind only what's visible. Polling is
deliberate: game state lives in plain struct components, which can't
raise change events, and a polled function reads them where they are.

### 10.10 Layout files

A screen's arrangement can live in a **UI Layout** asset, a `.crui`
file, instead of code. The file holds the elements; code finds the named
ones and gives them behaviour:

```csharp
UILayout menu = UILayout.Load(MyUi.MainMenu);
menu.Find<Button>("Play").Clicked += _ => StartGame();
menu.Find<Slider>("Volume").Bind(() => settings.Volume, value => settings.Volume = value);
GameUI.Root.Content = menu.Root;
```

`Find<T>` throws if there's no element of that name, or it isn't a `T`,
so a renamed element fails loudly where it's used. A layout loads under
NativeAOT: the element types it can name are registered by generated
code (§10.10.3).

#### The file

A `.crui` is JSON: one element, with its children inside it.

```json
{
  "Type": "AnchorPanel",
  "Children": [
    {
      "Type": "StackPanel", "Name": "Menu", "Classes": ["panel"],
      "Anchors": "Center", "Width": 320, "Spacing": 12,
      "Children": [
        { "Type": "Label", "Text": "Crucible", "Classes": ["title"] },
        { "Type": "Button", "Name": "Play", "Text": "Play" },
        { "Type": "Slider", "Name": "Volume", "Minimum": 0, "Maximum": 100, "Value": 70 },
        {
          "Type": "Grid", "Columns": [120, "*"], "Rows": ["Auto"], "ColumnSpacing": 8,
          "Children": [
            { "Type": "Label", "Text": "Name" },
            { "Type": "TextField", "Name": "PlayerName", "Column": 1 }
          ]
        }
      ]
    }
  ]
}
```

- **`Type`** is required: an engine control by its class name
  (`Button`), or a game's own by its full name (`MyGame.UI.HealthBar`).
- **`Name`** is optional, and unique in the file: what `Find` looks for.
- **`Classes`** are the theme's classes it has (§10.4).
- **`Children`**: panels hold any number; a button or scroll view holds
  one (its content); other elements hold none.
- **Every other key is a property**, set as code sets it, applied in a
  fixed order so a slider's range is set before its value and a list of
  options before the selected index, whatever the file's order.

Properties come from two places:

- **Styled properties**, anything a theme can set by name (`Margin`,
  `Padding`, `Width`, `Background`, `Foreground`, `Font`, ...), written
  as in a `.crstyle`: numbers, colours as `"#rrggbb"` or `"#rrggbbaa"`
  (sRGB), thicknesses as one number or `[horizontal, vertical]` or
  `[left, top, right, bottom]`, enums by name. A value set in a layout
  overrides the theme, as one set in code does.
- **The layout table**, for what styles don't set:

| Property | On | Value |
|---|---|---|
| `ToolTip`, `IsFocusable`, `TabIndex`, `IsHitTestVisible` | any element | text, true/false, a whole number |
| `Anchors` | an element in an `AnchorPanel` | a preset (`"Fill"`, `"Center"`, `"TopLeft"`, `"Top"`, `"TopRight"`, `"Left"`, `"Right"`, `"BottomLeft"`, `"Bottom"`, `"BottomRight"`), or `{ "Min": [x, y], "Max": [x, y], "OffsetMin": [x, y], "OffsetMax": [x, y] }` |
| `Row`, `Column`, `RowSpan`, `ColumnSpan` | an element in a `Grid` | whole numbers |
| `Dock` | an element in a `DockPanel` | `"Left"`, `"Top"`, `"Right"`, `"Bottom"` |
| `Orientation`, `Spacing` | `StackPanel` | `"Vertical"` or `"Horizontal"`; units |
| `Columns`, `Rows`, `ColumnSpacing`, `RowSpacing` | `Grid` | lists of units, `"Auto"`, or shares (`"*"`, `"2*"`); units |
| `Text`, `Wrap` | `Label` | text; true/false |
| `Text` | buttons, `TextField` | text |
| `IsOn` | `Toggle` | true/false |
| `Multiline`, `IsReadOnly` | `TextField` | true/false |
| `Minimum`, `Maximum`, `Step`, `Value` | `Slider`, `NumberField` | numbers |
| `Value` | `ProgressBar` | a number, 0 to 1 |
| `Options`, `SelectedIndex` | `Spinner`, `ComboBox` | a list of text; a whole number |
| `Wraps` | `Spinner` | true/false |
| `EstimatedItemHeight` | `ListBox` | units |
| `Texture`, `Stretch`, `SliceInsets`, `Pixelated` | `Image` | an asset ID; `"Fill"`, `"Uniform"`, ...; a thickness; true/false |

A mistake is reported with where it is: `Menu > Label 2's Spacing: a
Label has no property Spacing`. The import checks only that the file is
well formed; types and property names are checked when the layout is
built, since a game's own types are only known to the running game.

Importing records the textures and fonts a layout names, so cooking a
package includes them.

#### Changes while playing

In the editor's Play, saving a layout builds every loaded copy of it
again in place. Named elements of the same type, and the top element,
are kept rather than made again, so code holding them, their bindings,
and their handlers carry on. A kept element is emptied first: its
children, classes, and styled values set on it go, and the file's are
applied again. A table property (a label's `Text`, a slider's range)
that the old file set and the new one doesn't goes back to what a new
element has; one that game code set and no file did, such as a tooltip
set in code, is kept. A file that won't build is logged, and the layout
is left as it was.

An image's `Texture` in a layout names an asset, which the image
acquires while it's in a UI tree and releases when it leaves, as text
does its font: a layout you stop showing holds no textures, and one built
but not yet shown holds none either. In code that's
`Image.TextureAsset`; `Image.Texture` takes a texture handle that your
code acquired and releases itself.

#### Your own element types

Every public, non-abstract `UIElement` type with a public parameterless
constructor, in the engine or a game, is registered for layouts by
generated code; there's no attribute. A game's types are registered when
its code loads and forgotten when it unloads (hot reload, Stop).
`UILayout.RegisterType<T>(name)` registers one made another way. Their
properties in a file are their styled properties
(`StyledProperty<T>.Register`, §10.4); the layout table is the
engine's.

### 10.11 The layout editor

Double-click a `.crui` in the Assets panel (or **Edit UI Layout**) to
open it in a tab of its own; **Create > UI Layout** makes a new one, an
anchor panel filling the screen.

- **Left, the element tree.** Drag an element onto another to move it
  inside, or between two to move it there. **F2** renames, **Delete**
  deletes, **Ctrl+D** duplicates (names numbered: `Play2`), and the
  context menu adds any element type. **Add Element** in the toolbar puts
  a new element inside the selected one if it holds more, otherwise after
  it; the common panels and controls come first, the rest under More.
- **Middle, the preview:** the layout built and drawn with the project's
  UI Theme, at the screen size chosen in the toolbar (1280×720,
  1920×1080, 2560×1440, portrait 1080×1920, or the Game panel's current
  size, or **Fill**, the preview's own size), fitted to the tab until you
  pan or zoom: the wheel pans (Shift+wheel sideways, or scroll a
  trackpad), Ctrl+wheel zooms about the pointer, a middle-button drag or
  a drag with Space held pans, and **Fit** and **100%** in the toolbar
  put it back. A click selects the deepest element under
  it. An element in an anchor panel can be dragged to move it: the drag
  changes its anchors' offsets, in whole units, as one undo step.
  Elements in stacks, grids, and dock panels are placed by their parent,
  so rearrange them in the tree.
- **Right, the properties:** the selected element's type, its `Name` and
  `Classes`, then each property it sets with a field for what it holds
  (a colour picker for colours, a choice of assets for textures and
  fonts, number fields for thicknesses and vectors, one option a line
  for options, `120, *, Auto` for grid sizes), and **Add Property**,
  listing what it can have and doesn't yet: its place in its parent
  first, then its own, then the styled ones.

The tab has its own undo history (**Ctrl+Z**, **Ctrl+Y** while focus is
in it, separate from the scene's), **Ctrl+S** saves, and its title is
marked while there are unsaved changes. If the layout wouldn't build (a
property its type doesn't have, say), the toolbar says why and the
preview keeps its last good build. The preview has no font of its own,
so text shows there only as it would in the game: if the theme gives
some text no font, the toolbar says so, with a button to fix it. If the
project has no UI theme (a project made before New Project gave one),
**Add Font and Theme** does what New Project does: it adds Noto Sans
and its licence to `Assets/Fonts/` and `Assets/UI/Theme.crstyle` with a
`*` style setting it, and chooses that as the project's UI theme, reusing
any of those files already there. If the project has a theme that gives
no font, **Open Theme** opens it in the theme editor (§10.12) to add one.
A file changed on disk while nothing is unsaved is read again.

### 10.12 The theme editor

Double-click a `.crstyle` in the Assets panel (or **Edit UI Theme**) to
open it in a tab of its own; **Create > UI Theme** makes a new one, a
single `*` style setting nothing. A new theme isn't the game's until
Project Settings chooses it as the UI Theme.

The theme is edited as text, the same JSON as §10.4, with the game's UI
drawn beside it as you type:

- **Left, the text,** in a monospaced font with line numbers, coloured
  by what each part is: keys, selectors, `@token`s, strings, numbers,
  comments. Tab indents two spaces (Shift+Tab takes them away) and Enter
  keeps the line's indent. Comments and layout are yours: saving writes
  the text exactly as it is.
- **Middle, the preview:** the theme over the default theme, as the game
  gets it, at the chosen screen size. It shows **Controls**, a page of
  every control beside a disabled copy (with a panel holding a `title`
  and a `caption`), or any layout in the project. The pointer reaches the
  controls, so hovering and pressing show their `:hover` and `:pressed`
  styles. It starts at **Fill**, the UI laid out at the preview's own
  size so nothing is left around it; choose a fixed screen size to see a
  real resolution. It pans and zooms as the layout editor's preview does
  (§10.11); the toolbar shows the zoom, with **Fit** and **100%** (one
  screen pixel to one of the editor's).
- **Right, Applied Styles:** click an element in the preview to list the
  styles that match it, most specific first, with what each sets as
  written. A value another style above it wins over (or that code set on
  the element) is marked overridden. A style's button takes the caret to
  its line; the default theme's are listed but aren't in the file.

The text helps with what's awkward to type:

- **Completion:** as you type a key or a value, a list of what fits there
  opens under it, narrowed as you type: the file's and a style's keys,
  the properties the selector's control has (with what each holds),
  controls and `:states` in a selector, an enum's values, the project's
  fonts, and the file's tokens after `@`. Up and Down choose, Enter or Tab
  writes the choice (closing a key with its `":`), Escape closes the list.
  **Ctrl+Space** opens it anywhere.
- **Colors** written in hex, or tokens naming one, have a small square of
  their color just before them. Click a hex color's square for the color
  picker, which rewrites the value as you pick (undone as one step); a
  token's square takes you to the token.
- **Fonts:** a `Font` value shows its file's name after the line. Click it
  to choose one of the project's fonts, which writes its GUID.
- **Mistakes:** while the text doesn't read as a theme, the preview keeps
  the last one that did, the line that's wrong is marked, and the toolbar
  says what's wrong there. If the `$guid` isn't the theme's own (a theme
  pasted from another project), the toolbar warns that saving would make
  it a different asset.

The tab has its own undo history (**Ctrl+Z**, **Ctrl+Y**), **Ctrl+S**
saves, and its title is marked while unsaved. A file changed on disk
while nothing is unsaved is read again, so another text editor works
alongside it (**Open in Default App** in the Assets panel opens one), and
the game's UI in Play picks the saved theme up as before.
