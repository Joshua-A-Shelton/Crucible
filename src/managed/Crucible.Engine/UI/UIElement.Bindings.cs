namespace Crucible.UI;

// Polled bindings (ADR 0167): an element's bindings, updated by its root
// each frame while it's in a tree.
public partial class UIElement
{
    private UIBinding? _bindings;

    /// <summary>Whether it has bindings, which its root updates each frame.</summary>
    internal bool HasBindings => _bindings is not null;

    /// <summary>
    /// Reads <paramref name="value"/> each frame and calls
    /// <paramref name="apply"/> when it changed (and on the first frame):
    /// any property of any element, <c>bar.Watch(() =&gt; hp.Fraction, f =&gt; bar.Width = 200 * f)</c>.
    /// </summary>
    public UIBinding Watch<T>(Func<T> value, Action<T> apply) => AddBinding(new ValueBinding<T>(this, value, apply));

    /// <summary>Removes its bindings: it keeps what it shows now.</summary>
    public void Unbind()
    {
        while (_bindings is { } binding)
        {
            RemoveBinding(binding);
        }
    }

    internal UIBinding AddBinding(UIBinding binding)
    {
        bool first = _bindings is null;
        binding.Next = _bindings;
        _bindings = binding;
        if (first)
        {
            Root?.AddBound(this);
        }
        if (Root is not null)
        {
            binding.Update(); // shown at once, not a frame late
        }
        return binding;
    }

    internal void RemoveBinding(UIBinding binding)
    {
        ref UIBinding? link = ref _bindings;
        while (link is not null && link != binding)
        {
            link = ref link.Next;
        }
        if (link is null)
        {
            return;
        }
        link = binding.Next;
        binding.Next = null;
        binding.Detach();
        if (_bindings is null)
        {
            Root?.RemoveBound(this);
        }
    }

    internal void UpdateBindings()
    {
        for (UIBinding? binding = _bindings; binding is not null; binding = binding.Next)
        {
            binding.Update();
        }
    }
}
