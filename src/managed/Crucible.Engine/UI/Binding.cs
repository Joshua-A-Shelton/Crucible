namespace Crucible.UI;

/// <summary>
/// A polled binding (ADR 0167): a function the UI calls once a frame, as its
/// root lays out, whose value is applied to an element only when it changed.
/// Game state lives in plain components that can't announce changes, so the
/// UI asks instead. Bindings are delegates, never property paths, so they
/// work under NativeAOT; after the first frame they allocate nothing unless
/// the value changed (a label's text is formatted then). Made by
/// <see cref="UIElement.Watch"/> and the controls' <c>Bind</c> methods
/// (<see cref="UIBindings"/>); removed with <see cref="Remove"/> or
/// <see cref="UIElement.Unbind"/>.
/// </summary>
public abstract class UIBinding
{
    internal UIBinding? Next;
    private Action? _detach;

    private protected UIBinding(UIElement element) => Element = element;

    /// <summary>The element it updates.</summary>
    public UIElement Element { get; }

    /// <summary>Reads the value, and applies it if it changed (or on the first update).</summary>
    internal abstract void Update();

    /// <summary>Stops it: the element keeps what it shows now.</summary>
    public void Remove() => Element.RemoveBinding(this);

    internal void Detach()
    {
        _detach?.Invoke();
        _detach = null;
    }

    internal void OnDetach(Action detach) => _detach = detach;
}

/// <summary>A value polled and applied on change; with <see cref="Write"/>, also written back by the control.</summary>
internal sealed class ValueBinding<T>(UIElement element, Func<T> read, Action<T> apply) : UIBinding(element)
{
    private T _last = default!;
    private bool _has;
    private bool _applying;

    /// <summary>Whether to leave the element alone this frame (a text field being typed in).</summary>
    public Func<bool>? Holds { get; init; }

    internal override void Update()
    {
        if (Holds?.Invoke() == true)
        {
            return;
        }
        T value = read();
        if (_has && EqualityComparer<T>.Default.Equals(value, _last))
        {
            return;
        }
        _last = value;
        _has = true;
        _applying = true;
        try
        {
            apply(value);
        }
        finally
        {
            _applying = false;
        }
    }

    /// <summary>The control changed it: written back unless it's the binding's own change.</summary>
    public void Write(T value, Action<T> write)
    {
        if (_applying)
        {
            return;
        }
        _last = value;
        _has = true;
        write(value);
    }
}

/// <summary>A list polled for its count; its visible rows filled again each frame.</summary>
internal sealed class ItemsBinding(ListBox list, Func<int> count, Action<UIElement, int> bind) : UIBinding(list)
{
    internal override void Update()
    {
        int items = Math.Max(count(), 0);
        if (items != list.ItemCount)
        {
            list.ItemCount = items; // every row bound again
            return;
        }
        list.RebindRealized(bind);
    }
}

/// <summary>The controls' polled bindings (ADR 0167): one way for what shows a value, two ways for inputs.</summary>
public static class UIBindings
{
    /// <summary>Shows <paramref name="text"/>, read each frame.</summary>
    public static UIBinding Bind(this Label label, Func<string> text) =>
        label.AddBinding(new ValueBinding<string>(label, text, value => label.Text = value));

    /// <summary>Shows a value, read each frame and formatted only when it changed: <c>hp.Bind(() =&gt; health.Current, v =&gt; $"HP {v}")</c>.</summary>
    public static UIBinding Bind<T>(this Label label, Func<T> value, Func<T, string> format) =>
        label.AddBinding(new ValueBinding<T>(label, value, read => label.Text = format(read)));

    /// <summary>A button's text, read each frame.</summary>
    public static UIBinding Bind(this ButtonBase button, Func<string> text) =>
        button.AddBinding(new ValueBinding<string>(button, text, value => button.Text = value));

    /// <summary>Shows <paramref name="get"/>'s value; the player's changes go to <paramref name="set"/>.</summary>
    public static UIBinding Bind(this Toggle toggle, Func<bool> get, Action<bool> set)
    {
        ValueBinding<bool> binding = new(toggle, get, value => toggle.IsOn = value);
        Action<Toggle> changed = control => binding.Write(control.IsOn, set);
        toggle.Changed += changed;
        binding.OnDetach(() => toggle.Changed -= changed);
        return toggle.AddBinding(binding);
    }

    /// <summary>Shows <paramref name="get"/>'s value; the player's changes go to <paramref name="set"/>.</summary>
    public static UIBinding Bind(this Slider slider, Func<float> get, Action<float> set)
    {
        ValueBinding<float> binding = new(slider, get, value => slider.Value = value);
        Action<Slider> changed = control => binding.Write(control.Value, set);
        slider.ValueChanged += changed;
        binding.OnDetach(() => slider.ValueChanged -= changed);
        return slider.AddBinding(binding);
    }

    /// <summary>Shows <paramref name="get"/>'s value; the player's changes go to <paramref name="set"/>.</summary>
    public static UIBinding Bind(this NumberField field, Func<double> get, Action<double> set)
    {
        ValueBinding<double> binding = new(field, get, value => field.Value = value);
        Action<NumberField> changed = control => binding.Write(control.Value, set);
        field.ValueChanged += changed;
        binding.OnDetach(() => field.ValueChanged -= changed);
        return field.AddBinding(binding);
    }

    /// <summary>Shows the chosen option's index; the player's choice goes to <paramref name="set"/>.</summary>
    public static UIBinding Bind(this Spinner spinner, Func<int> get, Action<int> set)
    {
        ValueBinding<int> binding = new(spinner, get, value => spinner.SelectedIndex = value);
        Action<Spinner> changed = control => binding.Write(control.SelectedIndex, set);
        spinner.SelectionChanged += changed;
        binding.OnDetach(() => spinner.SelectionChanged -= changed);
        return spinner.AddBinding(binding);
    }

    /// <summary>Shows the chosen option's index; the player's choice goes to <paramref name="set"/>.</summary>
    public static UIBinding Bind(this ComboBox box, Func<int> get, Action<int> set)
    {
        ValueBinding<int> binding = new(box, get, value => box.SelectedIndex = value);
        Action<ComboBox> changed = control => binding.Write(control.SelectedIndex, set);
        box.SelectionChanged += changed;
        binding.OnDetach(() => box.SelectionChanged -= changed);
        return box.AddBinding(binding);
    }

    /// <summary>
    /// Shows <paramref name="get"/>'s text, except while the field has focus
    /// (the player is typing); each change the player makes goes to <paramref name="set"/>.
    /// </summary>
    public static UIBinding Bind(this TextField field, Func<string> get, Action<string> set)
    {
        ValueBinding<string> binding = new(field, get, value => field.Text = value) { Holds = () => field.IsFocused };
        Action<TextField> changed = control => binding.Write(control.Text, set);
        field.TextChanged += changed;
        binding.OnDetach(() => field.TextChanged -= changed);
        return field.AddBinding(binding);
    }

    /// <summary>
    /// Binds a list to a count read each frame: when it changes every row is
    /// made again; otherwise <paramref name="bind"/> fills the visible rows
    /// again each frame, so they follow the items' values.
    /// <see cref="ListBox.CreateItem"/> still makes a row's content.
    /// </summary>
    public static UIBinding BindItems(this ListBox list, Func<int> count, Action<UIElement, int> bind)
    {
        list.BindItem = bind;
        return list.AddBinding(new ItemsBinding(list, count, bind));
    }
}
