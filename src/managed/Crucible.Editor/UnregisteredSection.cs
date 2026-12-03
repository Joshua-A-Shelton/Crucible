using Crucible.Ecs;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// A component nothing registers, in the Inspector (ADR 0154): its saved
/// name, "Not registered: kept as it is", Remove (an undo step, as Remove
/// Component is), and Turn On &lt;plugin&gt; when an official plugin the
/// project doesn't use defines it. Read-only: its JSON is written back as
/// the file had it.
/// </summary>
internal sealed class UnregisteredSection : UIElement
{
    private readonly InspectorPanel _inspector;

    internal UnregisteredSection(InspectorPanel inspector, string component)
    {
        _inspector = inspector;
        Component = component;
        Label name = new(component) { VerticalAlignment = VerticalAlignment.Center };
        name.Classes.Add("component-title");
        Icon icon = EditorIcons.Icon("puzzle");
        icon.Classes.Add("entity-icon");
        icon.Margin = new Thickness(2, 0, 6, 0);
        DockPanel header = new();
        header.Classes.Add("component-header");
        DockPanel.SetDock(icon, Dock.Left);
        header.Add(icon);
        header.Add(name);

        Label note = new("Not registered: kept as it is");
        note.Classes.Add("placeholder");
        Remove = new Button("Remove");
        Remove.Clicked += _ => RemoveIt();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
        buttons.Add(Remove);
        if (inspector.Shell.OfficialPluginDefining(component) is { } plugin)
        {
            Plugin = plugin;
            TurnOn = new Button($"Turn On {plugin}");
            TurnOn.Clicked += _ => inspector.Shell.TurnOnOfficialPlugin(plugin);
            buttons.Add(TurnOn);
        }
        StackPanel fields = new() { Spacing = 6 };
        fields.Classes.Add("component-fields");
        fields.Add(note);
        fields.Add(buttons);
        StackPanel body = new() { Spacing = 4 };
        body.Classes.Add("component");
        body.Add(header);
        body.Add(fields);
        AddChild(body);
    }

    /// <summary>The component's saved name.</summary>
    public string Component { get; }

    /// <summary>Remove (the checks click it).</summary>
    internal Button Remove { get; }

    /// <summary>Turn On &lt;plugin&gt;, if an official plugin the project doesn't use defines it.</summary>
    internal Button? TurnOn { get; }

    /// <summary>That plugin's name.</summary>
    internal string? Plugin { get; }

    // From every entity selected, as one undo step.
    private void RemoveIt()
    {
        Shell shell = _inspector.Shell;
        IReadOnlyList<Entity> all = _inspector.Entities;
        shell.History.BeginGroup("Remove Component");
        foreach (Entity entity in all)
        {
            shell.RemoveComponent(entity, Component);
        }
        shell.History.EndGroup();
    }
}
