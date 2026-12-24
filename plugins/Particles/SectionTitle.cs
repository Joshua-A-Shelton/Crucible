using Crucible.UI;

namespace Crucible.Particles.Editor;

/// <summary>A section's title in an effect's tab (ADR 0185): a strip as the Inspector's components have.</summary>
internal sealed class SectionTitle : UIElement
{
    public SectionTitle(string text)
    {
        DockPanel strip = new();
        strip.Classes.Add("component-header");
        strip.Add(new Label(text) { VerticalAlignment = VerticalAlignment.Center });
        AddChild(strip);
    }
}
