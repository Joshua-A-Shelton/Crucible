using System.Numerics;
using System.Text;
using Crucible.Platform;
using Crucible.Render;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The UI Theme Editor's live preview (ADR 0173): the theme being edited,
/// over the default one as the game gets it, on a UI root of its own drawn
/// offscreen at the chosen screen size: Controls, a page of every control
/// (each also disabled), or a layout from the project. The pointer reaches
/// its controls, so :hover and :pressed show; a click also picks the element
/// under it for Applied Styles.
/// </summary>
internal sealed class UIThemePreview : UIElement, IDisposable
{
    private readonly UIThemeWorkspace _workspace;
    private readonly UIRoot _root = new();
    private readonly RenderSchedule _schedule = RenderSchedule.Create();
    private SurfaceHandle _surface;
    private TextureHandle _texture;
    private bool _drawn;
    private string _themeFrom = "";
    private string _content = "";
    private bool _hovering;

    public UIThemePreview(UIThemeWorkspace workspace)
    {
        _workspace = workspace;
        Zoom = new PreviewZoom(this, () => _workspace.ScreenSize);
        ClipToBounds = true;
        IsFocusable = true;
        _schedule.Add("UI", _root);
        _root.TakesKeyboard = false;
        _root.TakesGamepad = false;
    }

    /// <summary>How it's zoomed (ADR 0174); its toolbar group is in the tab's toolbar.</summary>
    internal PreviewZoom Zoom { get; }

    /// <summary>The theme it draws with: the default one with the file's over it (null until one reads).</summary>
    internal Theme? Theme { get; private set; }

    /// <summary>How many of <see cref="Theme"/>'s styles are the default theme's, before the file's.</summary>
    internal int DefaultStyles { get; private set; }

    /// <summary>Whether text in it has no font, as it would have none in the game (ADR 0168).</summary>
    internal bool LacksFont => _root.TextLacksFont;

    /// <summary>Its offscreen image (the checks read it).</summary>
    internal SurfaceHandle Surface => _surface;

    /// <summary>What it shows: a layout's path that couldn't be read says so here; null if it's shown.</summary>
    internal string? ContentProblem { get; private set; }

    /// <summary>The element clicked last, for Applied Styles; null for none.</summary>
    internal UIElement? Picked { get; private set; }

    /// <summary>The top element shown.</summary>
    internal UIElement? Content => _root.Content;

    /// <summary>
    /// Uses the file's text as the theme, if it reads (else the last that
    /// did stays). What's wrong, or null.
    /// </summary>
    internal InvalidDataException? ShowTheme(string text)
    {
        if (text == _themeFrom && Theme is not null)
        {
            return null;
        }
        Theme read;
        try
        {
            read = Theme.Parse(text);
        }
        catch (InvalidDataException exception)
        {
            return exception;
        }
        _themeFrom = text;
        Theme = GameUI.OverDefault(read);
        DefaultStyles = Theme.Styles.Count - read.Styles.Count;
        _root.Theme = Theme;
        _root.TextLacksFont = false; // every element measures again with the new theme
        return null;
    }

    /// <summary>Shows Controls (an empty path) or the layout at a path under Assets.</summary>
    internal void ShowContent(string layoutPath)
    {
        string file = layoutPath.Length == 0 ? "" : Shell.Current?.Project?.FileOf(layoutPath) ?? "";
        string key = layoutPath + "|" + (file.Length > 0 && File.Exists(file) ? File.GetLastWriteTimeUtc(file).Ticks : 0);
        if (key == _content && _root.Content is not null)
        {
            return;
        }
        _content = key;
        Picked = null;
        ContentProblem = null;
        if (layoutPath.Length == 0)
        {
            _root.Content = Controls();
        }
        else
        {
            try
            {
                UILayoutNode top = UILayoutNode.Parse(File.ReadAllBytes(file));
                _root.Content = UILayout.Build(top, []);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                _root.Content = null;
                ContentProblem = $"{layoutPath} won't build: {exception.Message}";
            }
        }
        _root.TextLacksFont = false;
        _root.UpdateLayout(_workspace.ScreenSize * _root.Scale);
    }

    /// <summary>
    /// Controls: every control the library has, each beside a disabled one,
    /// with a panel holding a title and a caption, as a game's menus would.
    /// </summary>
    internal static UIElement Controls()
    {
        StackPanel rows = new() { Spacing = 12, Margin = new Thickness(32) };
        Label title = new("Controls");
        title.Classes.Add("title");
        rows.Add(title);
        Add("Label", () => new Label("A label"));
        Add("Button", () => new Button { Text = "Button" });
        Add("Toggle", () => new Toggle { Text = "Toggle", IsOn = true });
        Add("ProgressBar", () => new ProgressBar { Value = 0.4f, Width = 200 });
        Add("Slider", () => new Slider { Minimum = 0, Maximum = 1, Value = 0.4f, Width = 200 });
        Add("Spinner", () => new Spinner { Options = ["One", "Two", "Three"], SelectedIndex = 0, Width = 200 });
        Add("ComboBox", () => new ComboBox { Options = ["One", "Two", "Three"], SelectedIndex = 0, Width = 200 });
        Add("TextField", () => new TextField { Text = "Text", Width = 200 });
        Add("NumberField", () => new NumberField { Value = 12, Width = 200 });
        Add("ListBox", () => new ListBox
        {
            ItemCount = 3, Width = 200, Height = 96,
            BindItem = (item, index) => ((Label)item).Text = $"Item {index + 1}",
        });
        StackPanel panel = new() { Spacing = 6 };
        panel.Classes.Add("panel");
        Label heading = new("A panel");
        heading.Classes.Add("title");
        Label caption = new("Elements with the class panel, title, and caption");
        caption.Classes.Add("caption");
        panel.Add(heading);
        panel.Add(caption);
        rows.Add(panel);
        return new ScrollView { Content = rows };

        void Add(string name, Func<UIElement> make)
        {
            StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 16 };
            row.Add(new Label(name) { Width = 120, VerticalAlignment = VerticalAlignment.Center });
            UIElement enabled = make(), disabled = make();
            disabled.State |= UIState.Disabled;
            row.Add(enabled);
            row.Add(disabled);
            rows.Add(row);
        }
    }

    internal void Tick()
    {
        Zoom.Tick();
        if (Root is null || ActualSize.X < 1 || ActualSize.Y < 1)
        {
            return;
        }
        Vector2 size = _workspace.ScreenSize;
        uint width = (uint)MathF.Max(size.X, 1), height = (uint)MathF.Max(size.Y, 1);
        if (_surface.Value == 0)
        {
            _surface = Crucible.Render.Api.CreateOffscreenSurface(width, height);
            if (Crucible.Render.Api.SurfaceTexture(_surface, out _texture) < 0)
            {
                return;
            }
            RenderSchedule.SetSurfaceSchedule(_surface, _schedule);
        }
        else if (Crucible.Render.Api.ResizeOffscreenSurface(_surface, width, height) < 0)
        {
            return;
        }
        if (Crucible.Render.Api.RenderFrame(_surface, default, 0, 0.05f, 0.05f, 0.06f, 1) >= 0)
        {
            _drawn = true;
            InvalidateVisual();
        }
    }

    /// <summary>A point of the screen it shows, in the editor root's units.</summary>
    internal Vector2 ToView(Vector2 screen)
    {
        (Vector2 origin, float scale) = Fit();
        return new Vector2(Bounds.X, Bounds.Y) + origin + screen * scale;
    }

    // Where the screen sits in the view, and its scale.
    private (Vector2 Origin, float Scale) Fit() => Zoom.Place();

    // A point in the view, in the shown screen's pixels.
    private Vector2 ToScreen(Vector2 view)
    {
        (Vector2 origin, float scale) = Fit();
        return (view - new Vector2(Bounds.X, Bounds.Y) - origin) / scale * _root.Scale;
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (!_drawn)
        {
            return;
        }
        (Vector2 origin, float scale) = Fit();
        canvas.DrawImage(_texture, origin, _workspace.ScreenSize * scale);
        canvas.StrokeRect(origin, _workspace.ScreenSize * scale, new Vector4(1, 1, 1, 0.25f), 1);
        if (Picked is { Root: not null } picked)
        {
            canvas.StrokeRect(origin + new Vector2(picked.Bounds.X, picked.Bounds.Y) * scale, picked.ActualSize * scale,
                new Vector4(0.25f, 0.6f, 1, 1), 2);
        }
    }

    protected override void OnPointerMove(PointerEvent e)
    {
        if (Zoom.Move(e))
        {
            e.Handled = true;
            return;
        }
        _hovering = true;
        Send(InputEventType.MouseMotion, e.Position);
    }

    protected override void OnPointerLeave(PointerEvent e)
    {
        if (_hovering)
        {
            _hovering = false;
            Send(InputEventType.MouseMotion, new Vector2(-1e5f, -1e5f)); // off its screen: nothing hovered
        }
    }

    protected override void OnPointerDown(PointerEvent e)
    {
        Focus();
        e.Handled = true;
        if (Zoom.Down(e) || e.Button != PointerButton.Left)
        {
            return;
        }
        Send(InputEventType.MouseButtonDown, e.Position);
        Pick(ToScreen(e.Position) / _root.Scale);
    }

    protected override void OnPointerWheel(PointerEvent e) => e.Handled = Zoom.Wheel(e);

    protected override void OnKeyDown(KeyEvent e)
    {
        if (e.Keycode == Keycode.Space)
        {
            Zoom.SpaceHeld = true;
            e.Handled = true;
        }
    }

    // Space held: a left drag pans (ADR 0175).
    protected override void OnKeyUp(KeyEvent e)
    {
        if (e.Keycode == Keycode.Space)
        {
            Zoom.SpaceHeld = false;
            e.Handled = true;
        }
    }

    protected override void OnLostFocus(UIEvent e) => Zoom.SpaceHeld = false;


    protected override void OnPointerUp(PointerEvent e)
    {
        if (Zoom.Up(e))
        {
            return;
        }
        if (e.Button == PointerButton.Left)
        {
            Send(InputEventType.MouseButtonUp, e.Position);
        }
    }

    /// <summary>Picks the element at a point of the shown screen, in units (a click does).</summary>
    internal void Pick(Vector2 at)
    {
        Picked = _root.HitTest(at);
        _workspace.Picked(Picked);
        InvalidateVisual();
    }

    private void Send(InputEventType type, Vector2 view)
    {
        Vector2 at = ToScreen(view);
        InputEvent[] events = [new() { Type = type, X = at.X, Y = at.Y, Code = type == InputEventType.MouseMotion ? 0 : 1 }];
        _root.ProcessInput(events);
        InvalidateVisual();
    }

    public void Dispose()
    {
        _root.Content = null;
        if (_surface.Value != 0)
        {
            Crucible.Render.Api.DestroySurface(_surface);
            _surface = default;
        }
        _schedule.Dispose();
    }
}
