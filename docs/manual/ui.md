# 10. UI

Crucible has one UI system, used by games and by the editor alike: the
editor's every panel, menu, and field is built from the same elements a
game's menus and HUD are. This chapter covers how it's designed, the
elements and layout, styling with themes, input and gamepad navigation,
animation, custom drawing, and putting UI in a game.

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
| Lists | `ListBox`, `TreeView` |
| Containers | `ScrollView`, `Popup`, `Dialog` |
| Menus | `MenuBar`, `Menu`, `ContextMenu`, `MenuItem` |
| Pictures | `Image` (a texture, with nine-slice), `Icon` (Lucide icons) |
| Windows | `TitleBar` (a custom title bar with window buttons) |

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
like other assets, or built in code.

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
per corner), images and nine-slices, text, lines and polylines, and
shadows, with clip and transform stacks. Colours are sRGB with straight
alpha. A new **panel** type overrides `MeasureCore` and `ArrangeCore`
instead.

## 10.8 UI in a game

A **`UIRoot`** puts a tree on a window: it's a render step, drawn after
the scene's image is finished.

```csharp
[System(Phases.Update)]
public sealed class GameUi : GameSystem
{
    private readonly UIRoot _root = new();
    private readonly Label _score = new("Score 0");

    public override void Start(FrameContext context)
    {
        AnchorPanel hud = new();
        AnchorPanel.SetAnchors(_score, Anchors.At(new Vector2(1, 0), new Vector2(-24, 24)));
        hud.Add(_score);
        _root.Content = hud;
        _root.Window = context.Window;                                  // its input, and its display scale
        if (AssetSource.Read(MyStyles.Hud) is { } style)                // a .crstyle's imported bytes
        {
            Theme theme = Theme.CreateDefault();
            foreach (Style rule in Theme.Load(style).Styles) theme.Add(rule);
            _root.Theme = theme;
        }
        RenderSchedule.Default.InsertAfter("Tonemap", "UI", _root);    // drawn over the finished image
    }

    public override void Update(FrameContext context) => _score.Text = $"Score {Score}";

    public override void Stop(FrameContext context) => RenderSchedule.Default.Remove("UI");
}
```

Once a root has a window, the engine's `UIInputSystem` feeds it that
window's events each frame. UI is drawn after tonemapping, so its
colours are exactly as styled. The **UiShowcase** sample builds a full
menu this way (screens, options with every kind of control, a quit
dialog, gamepad navigation) and checks it headlessly at several display
scales.

Every game repeats this wiring for now; the engine doesn't yet provide a
game UI root of its own, which is an open item.
