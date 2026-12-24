using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>An emitter's name being typed in the list: ended by Enter or leaving it, which keep it, or Escape, which doesn't.</summary>
internal sealed class EmitterNameField(string text) : TextField(text)
{
    private const int ScancodeReturn = 40, ScancodeEscape = 41, ScancodeKeypadEnter = 88;

    public event Action<bool>? Ended;

    protected override void OnKeyDown(KeyEvent e)
    {
        int code = e.Scancode;
        base.OnKeyDown(e);
        if (code is ScancodeReturn or ScancodeKeypadEnter or ScancodeEscape)
        {
            e.Handled = true;
            Ended?.Invoke(code != ScancodeEscape);
        }
    }

    protected override void OnLostFocus(UIEvent e)
    {
        base.OnLostFocus(e);
        Ended?.Invoke(true);
    }
}
