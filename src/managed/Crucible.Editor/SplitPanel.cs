using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A box divided into parts by dividers that can be dragged (ADR 0119): side
/// by side (<see cref="Orientation.Horizontal"/>) or stacked. A part is any
/// element, another split included, so a tab can be laid out any way
/// (<see cref="Workspace.Arrange(SplitPanel)"/>).
/// </summary>
public sealed class SplitPanel : UIElement
{
    /// <summary>
    /// <paramref name="name"/> is what its dividers' places are remembered
    /// by: unlike any other split's in its tab, and the same every time.
    /// </summary>
    public SplitPanel(string name, Orientation orientation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Split = new DockSplit(orientation) { HoldsAnything = true };
        AddChild(Split);
    }

    public Orientation Orientation => Split.Orientation;

    /// <summary>
    /// Adds a part after those there, starting with
    /// <paramref name="share"/> of the room. Shares are relative to each
    /// other: 0.7 and 0.3 are the same as 7 and 3.
    /// </summary>
    public void Add(UIElement part, float share)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (!float.IsFinite(share) || share <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(share), share, "A part's share is above 0");
        }
        Split.Add(part, share);
    }

    internal DockSplit Split { get; }

    // Every split in an element, itself included, however deep.
    internal static IEnumerable<SplitPanel> In(UIElement element)
    {
        if (element is SplitPanel split)
        {
            yield return split;
        }
        foreach (UIElement child in element.Children)
        {
            foreach (SplitPanel inner in In(child))
            {
                yield return inner;
            }
        }
    }
}
