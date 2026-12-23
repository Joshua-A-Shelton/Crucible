using System.Numerics;

namespace Crucible.UI;

/// <summary>
/// A question with buttons (ADR 0068): a modal popup centered on the root,
/// its message above a row of buttons, the first focused. Choosing one
/// closes it and raises <see cref="Chosen"/> with its index; Escape (or the
/// gamepad's cancel) closes it with -1. A message too long for the window
/// scrolls above the buttons: the wheel, or up and down.
/// </summary>
public sealed class Dialog : Popup
{
    private readonly Label _message = new() { Wrap = true };
    private readonly ScrollView _view;
    private bool _answered;

    public Dialog(string message, params string[] buttons)
    {
        IsModal = true;
        _message.Text = message;
        _message.Classes.Add("dialog-message");
        StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.End };
        for (int i = 0; i < buttons.Length; ++i)
        {
            int index = i;
            Button button = new(buttons[i]);
            button.Clicked += _ => Answer(index);
            row.Add(button);
        }
        StackPanel body = new() { Spacing = 16 };
        body.Classes.Add("dialog");
        _view = new ScrollView { Content = _message };
        body.Add(_view);
        body.Add(row);
        Content = body;
        Closed += _ =>
        {
            if (!_answered)
            {
                _answered = true;
                Chosen?.Invoke(this, -1);
            }
        };
    }

    public string Message
    {
        get => _message.Text;
        set => _message.Text = value;
    }

    /// <summary>The button chosen, by index; -1 when it was canceled.</summary>
    public event Action<Dialog, int>? Chosen;

    // The buttons keep their height; the message gets what's left.
    protected override Vector2 MeasureCore(Vector2 available)
    {
        Vector2 size = MeasureWith(float.PositiveInfinity, available);
        return size.Y <= available.Y
            ? size
            : MeasureWith(MathF.Max(_view.DesiredSize.Y - (size.Y - available.Y), 0), available);
    }

    private Vector2 MeasureWith(float messageHeight, Vector2 available)
    {
        if (_view.HeightLimit != messageHeight)
        {
            _view.HeightLimit = messageHeight;
            for (UIElement at = _view; at != this; at = at.Parent!)
            {
                at.MarkDirty(); // measured right after
            }
        }
        return base.MeasureCore(available);
    }

    // The buttons are in a row, so up and down are the message's.
    protected override void OnNavigate(NavigationEvent e)
    {
        if (e.Direction is NavigationDirection.Up or NavigationDirection.Down)
        {
            float before = _view.Offset.Y;
            _view.ScrollBy(Orientation.Vertical, e.Direction == NavigationDirection.Down ? _view.WheelStep : -_view.WheelStep);
            e.Handled = _view.Offset.Y != before;
        }
    }

    private void Answer(int index)
    {
        if (_answered)
        {
            return;
        }
        _answered = true;
        Close();
        Chosen?.Invoke(this, index);
    }
}
