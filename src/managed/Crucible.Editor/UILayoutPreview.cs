using System.Numerics;
using Crucible.Platform;
using Crucible.Render;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The layout editor's live preview (ADR 0167): the layout built into a UI
/// root of its own, drawn offscreen with the game's UI theme at the chosen
/// screen size, shown fitted in the middle of the tab. A click selects the
/// deepest element under it; an element in an anchor panel drags to move.
/// </summary>
internal sealed class UILayoutPreview : UIElement, IDisposable
{
    private static int _reimports;
    private readonly UILayoutWorkspace _workspace;
    private readonly UIRoot _root = new();
    private readonly RenderSchedule _schedule = RenderSchedule.Create();
    private readonly Dictionary<UILayoutNode, UIElement> _made = new(ReferenceEqualityComparer.Instance);
    private UILayoutNode? _top;
    private string _builtFrom = "";
    private string? _problem;
    private SurfaceHandle _surface;
    private TextureHandle _texture;
    private bool _drawn;
    private int _themeFor = -1;
    private Assets.AssetId _theme;
    private (int[] Path, Anchors From, Vector2 Start)? _drag;

    public UILayoutPreview(UILayoutWorkspace workspace)
    {
        _workspace = workspace;
        Zoom = new PreviewZoom(this, () => _workspace.ScreenSize);
        ClipToBounds = true;
        IsFocusable = true;
        _schedule.Add("UI", _root);
    }

    /// <summary>
    /// Whether text in it has no font, as it would have none in the game: the
    /// preview has no font of its own (ADR 0168), so the theme must give one.
    /// </summary>
    internal bool LacksFont => _root.TextLacksFont;

    /// <summary>How it's zoomed (ADR 0174); its toolbar group is in the tab's toolbar.</summary>
    internal PreviewZoom Zoom { get; }

    /// <summary>Its offscreen image (the checks read it).</summary>
    internal SurfaceHandle Surface => _surface;

    /// <summary>A point of the screen it shows, in the editor root's units.</summary>
    internal Vector2 ToView(Vector2 screen)
    {
        (Vector2 origin, float scale) = Fit();
        return new Vector2(Bounds.X, Bounds.Y) + origin + screen * scale;
    }

    /// <summary>An asset was imported again: previews read their theme again and rebuild.</summary>
    internal static void AssetReimported() => ++_reimports;

    /// <summary>The element a node made in the last build; null if none.</summary>
    internal UIElement? ElementOf(UILayoutNode? node) => node is not null ? _made.GetValueOrDefault(node) : null;

    /// <summary>Builds the layout; what's wrong (the last good build kept) or null.</summary>
    internal string? Show(UILayoutNode top)
    {
        // Built again only when the file would change: a selection keeps the elements.
        string text = top.Write();
        if (text == _builtFrom && _top is not null)
        {
            _top = top;
            Remap(top);
            return _problem;
        }
        _builtFrom = text;
        Dictionary<UILayoutNode, UIElement> made = new(ReferenceEqualityComparer.Instance);
        UIElement built;
        try
        {
            built = UILayout.Build(top, made);
        }
        catch (InvalidDataException exception)
        {
            return _problem = exception.Message;
        }
        _root.Content = built;
        _root.TextLacksFont = false; // the new elements say again
        _made.Clear();
        foreach ((UILayoutNode node, UIElement element) in made)
        {
            _made[node] = element;
        }
        _madeOrder.Clear();
        _madeOrder.AddRange(top.Walk().Select(each => each.Node));
        _top = top;
        // Laid out now, so a click before the next frame finds it.
        _root.UpdateLayout(_workspace.ScreenSize * _root.Scale);
        return _problem = null;
    }

    // The same file, read again (an undo restores a copy): its nodes matched to the elements by place.
    private void Remap(UILayoutNode top)
    {
        if (_made.Count == 0)
        {
            return;
        }
        Dictionary<UILayoutNode, UIElement> old = new(_made, ReferenceEqualityComparer.Instance);
        UILayoutNode[] before = [.. old.Keys];
        List<UILayoutNode> after = [.. top.Walk().Select(each => each.Node)];
        if (before.Length != after.Count || before.Any(node => !after.Contains(node)))
        {
            // Another tree of the same text: match in walk order.
            List<UILayoutNode> walked = [.. _madeOrder];
            _made.Clear();
            for (int i = 0; i < Math.Min(walked.Count, after.Count); ++i)
            {
                _made[after[i]] = old[walked[i]];
            }
            _madeOrder.Clear();
            _madeOrder.AddRange(after);
        }
    }

    private readonly List<UILayoutNode> _madeOrder = [];

    internal void Tick()
    {
        Zoom.Tick();
        if (Root is null || ActualSize.X < 1 || ActualSize.Y < 1)
        {
            return;
        }
        Assets.AssetId wanted = Shell.Current?.Project?.UITheme ?? Assets.AssetId.None;
        if (_themeFor != _reimports || wanted != _theme)
        {
            if (GameUI.ReadTheme(wanted) is { } theme)
            {
                _root.Theme = theme;
                _root.TextLacksFont = false; // every element measures again with the new theme
                _theme = wanted;
                _themeFor = _reimports;
            }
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

    // Where the screen sits in the view, and its scale.
    private (Vector2 Origin, float Scale) Fit() => Zoom.Place();

    protected override void OnDraw(Canvas canvas)
    {
        if (!_drawn)
        {
            return;
        }
        (Vector2 origin, float scale) = Fit();
        canvas.DrawImage(_texture, origin, _workspace.ScreenSize * scale);
        canvas.StrokeRect(origin, _workspace.ScreenSize * scale, new Vector4(1, 1, 1, 0.25f), 1);
        if (_workspace.Selected is { } path && ElementOf(_workspace.Layout?.At(path)) is { } element)
        {
            canvas.StrokeRect(origin + new Vector2(element.Bounds.X, element.Bounds.Y) * scale, element.ActualSize * scale,
                new Vector4(0.25f, 0.6f, 1, 1), 2);
        }
    }

    protected override void OnPointerDown(PointerEvent e)
    {
        Focus();
        e.Handled = true;
        if (Zoom.Down(e) || e.Button != PointerButton.Left || _top is null)
        {
            return;
        }
        (Vector2 origin, float scale) = Fit();
        Vector2 at = (e.Position - new Vector2(Bounds.X, Bounds.Y) - origin) / scale;
        UILayoutNode? hit = Deepest(_top, at);
        if (hit is null)
        {
            return;
        }
        _workspace.Select(hit);
        if (_workspace.Selected is { Length: > 0 } path && ElementOf(hit) is { Parent: AnchorPanel } element)
        {
            _drag = (path, element.Anchors, e.Position);
        }
    }

    protected override void OnPointerMove(PointerEvent e)
    {
        if (Zoom.Move(e))
        {
            e.Handled = true;
            return;
        }
        if (_drag is { } drag)
        {
            e.Handled = true;
            _workspace.MoveAnchored(drag.Path, drag.From, (e.Position - drag.Start) / Fit().Scale);
        }
    }

    protected override void OnPointerUp(PointerEvent e)
    {
        if (!Zoom.Up(e))
        {
            _drag = null;
        }
    }

    protected override void OnPointerWheel(PointerEvent e) => e.Handled = Zoom.Wheel(e);

    protected override void OnKeyDown(KeyEvent e)
    {
        if (e.Keycode == Keycode.Space)
        {
            Zoom.SpaceHeld = true;
            e.Handled = true;
        }
        else if (e.Keycode is Keycode.Delete && e.Modifiers == KeyModifiers.None)
        {
            _workspace.DeleteSelected();
            e.Handled = true;
        }
        else if (e.Keycode == Keycode.F2)
        {
            _workspace.BeginRename();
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

    // The deepest element under a point, the last drawn first.
    private UILayoutNode? Deepest(UILayoutNode node, Vector2 at)
    {
        if (ElementOf(node) is not { } element || !element.Bounds.Contains(at.X, at.Y))
        {
            return null;
        }
        for (int i = node.Children.Count - 1; i >= 0; --i)
        {
            if (Deepest(node.Children[i], at) is { } inner)
            {
                return inner;
            }
        }
        return node;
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
