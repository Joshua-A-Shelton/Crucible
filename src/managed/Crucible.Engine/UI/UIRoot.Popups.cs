using System.Drawing;
using System.Numerics;

namespace Crucible.UI;

// The popup layer (ADR 0063): popups laid out, drawn, and hit-tested above
// the content, newest on top.
public sealed partial class UIRoot
{
    private readonly List<Popup> _popups = [];
    private readonly Dictionary<Popup, UIElement?> _focusBefore = [];

    /// <summary>The open popups, oldest first.</summary>
    public IReadOnlyList<Popup> Popups => _popups;

    internal void OpenPopup(Popup popup)
    {
        if (popup.Owner == this)
        {
            return;
        }
        if (popup.Owner is not null || popup.Parent is not null || popup.Root is not null)
        {
            throw new InvalidOperationException("The popup is already in a tree");
        }
        // A menu bar's menu gives focus back to what had it before its title
        // did (a click on it, say), not to the title.
        _focusBefore[popup] = popup is MenuPopup && IsBarItem(_focused) ? _focusBeforeBar : _focused;
        if (popup.IsModal)
        {
            LeaveHover(); // what's behind it no longer has the pointer
        }
        _popups.Add(popup);
        popup.Owner = this;
        popup.Attach(this);
        MarkAll(popup);
        InvalidateLayout();
        if (popup.Anchor is { } anchor && anchor.Root == this)
        {
            // Scrolled away since it was focused: it has to be in view to open beside.
            ScrollView.ShowThrough(anchor, anchor.Bounds);
        }
        // Laid out now, so focus can go inside.
        UpdateLayout(_size * _scale);
        if (popup.Owner != this)
        {
            return; // its anchor is hidden: closed again
        }
        if (!MoveFocusInto(popup))
        {
            ClearFocus();
        }
    }

    internal void ClosePopup(Popup popup) => ClosePopup(popup, true);

    // Focus goes back to what had it, scrolled into view or, if the page was
    // scrolled away from it on purpose, left where it is.
    private void ClosePopup(Popup popup, bool scrollBack)
    {
        int at = _popups.IndexOf(popup);
        if (at < 0)
        {
            return;
        }
        // Popups opened from it close with it.
        for (int i = _popups.Count - 1; i > at; --i)
        {
            ClosePopup(_popups[i]);
        }
        _popups.Remove(popup);
        Detached(popup);
        popup.Attach(null);
        popup.Owner = null;
        InvalidateLayout();
        if (_focusBefore.Remove(popup, out UIElement? before) && before is not null && before.Root == this)
        {
            SetFocus(before, scrollBack);
        }
        popup.RaiseClosed();
    }

    // After a layout: a popup whose anchor is hidden, or scrolled wholly out
    // of view, closes rather than follow it over the rest of the page.
    private void CloseOutOfView()
    {
        for (int i = _popups.Count - 1; i >= 0; i = Math.Min(i, _popups.Count) - 1)
        {
            if (_popups[i].Anchor is { } anchor && anchor.Root == this && !InView(anchor))
            {
                ClosePopup(_popups[i], false);
            }
        }
    }

    private static bool InView(UIElement element)
    {
        if (!element.IsShown)
        {
            return false;
        }
        RectangleF a = element.Bounds;
        for (UIElement? at = element.Parent; at is not null; at = at.Parent)
        {
            if (at is ScrollView)
            {
                RectangleF view = at.Bounds;
                if (Past(a.Top, a.Bottom, view.Top, view.Bottom) || Past(a.Left, a.Right, view.Left, view.Right))
                {
                    return false;
                }
            }
        }
        return true;
    }

    // Wholly past one end of the view, along one axis; an empty one at its edge isn't.
    private static bool Past(float start, float end, float viewStart, float viewEnd) =>
        (end <= viewStart && start < viewStart) || (start >= viewEnd && end > viewEnd);

    // Lays out the open popups after the content.
    private void LayoutPopups()
    {
        foreach (Popup popup in _popups)
        {
            popup.Measure(popup.Room(_size));
            popup.Arrange(popup.Place(_size));
        }
    }

    private void DrawPopups()
    {
        foreach (Popup popup in _popups)
        {
            popup.Draw(_canvas);
        }
    }

    // The newest popup under the point first, then the content.
    private UIElement? HitLayers(Vector2 point)
    {
        for (int i = _popups.Count - 1; i >= 0; --i)
        {
            if (_popups[i].HitTest(point) is { } hit)
            {
                return hit;
            }
            if (_popups[i].IsModal)
            {
                return null; // nothing behind it reacts
            }
        }
        return _content?.HitTest(point);
    }

    private bool HasModal
    {
        get
        {
            foreach (Popup popup in _popups)
            {
                if (popup.IsModal)
                {
                    return true;
                }
            }
            return false;
        }
    }

    // Popups beside something leaving the tree close with it. Focus doesn't
    // go back into what's leaving.
    private void CloseAnchoredTo(UIElement leaving)
    {
        for (int i = _popups.Count - 1; i >= 0; i = Math.Min(i, _popups.Count) - 1)
        {
            Popup popup = _popups[i];
            if (popup.Anchor is { } anchor && IsWithin(anchor, leaving))
            {
                if (_focusBefore.TryGetValue(popup, out UIElement? before) && before is not null && IsWithin(before, leaving))
                {
                    _focusBefore[popup] = null;
                }
                ClosePopup(popup);
            }
        }
    }

    // A press outside the newest popup closes it, and is used up doing so.
    // Menus (ADR 0066) close as a chain: the menus above the one pressed in
    // close and the press acts there; outside every menu, they all close.
    private bool DismissPopups(Vector2 point)
    {
        if (_popups.Count == 0)
        {
            return false;
        }
        Popup top = _popups[^1];
        if (top.Bounds.Contains(point.X, point.Y))
        {
            return false;
        }
        if (top.IsModal)
        {
            return true; // only its own answer closes it
        }
        if (!top.IsMenu)
        {
            ClosePopup(top);
            return true;
        }
        int at = _popups.Count - 1;
        while (at >= 0 && _popups[at].IsMenu && !_popups[at].Bounds.Contains(point.X, point.Y))
        {
            --at;
        }
        ClosePopup(_popups[at + 1]); // and every popup above it
        return at < 0 || !_popups[at].IsMenu; // a dialog they opened over is outside them too
    }

    private bool MoveFocusInto(UIElement scope)
    {
        List<UIElement> candidates = [];
        Collect(scope, candidates);
        return candidates.Count > 0 && SetFocus(TabOrder(candidates)[0]);
    }
}
