using System.Globalization;
using System.Numerics;
using Crucible.Assets;
using Crucible.Platform;
using Crucible.UI;
using Machine = Crucible.Assets.AnimationStateMachineDefinition;

namespace Crucible.Editor;

/// <summary>
/// An animation state machine edited as a graph (ADR 0165): its tab,
/// opened from a <c>.cranimstates</c>, one per machine. Parameters on the
/// left; the graph in the middle, states as boxes and transitions as arrows
/// (Any State's from the node of that name); the selected state's or
/// transition's details on the right. It has its own undo history (Ctrl+Z,
/// Ctrl+Y while focus is in it), Ctrl+S saves the file and, in its sidecar,
/// where the states sit; the toolbar says what the import would find wrong.
/// </summary>
internal sealed partial class AnimationStateMachineWorkspace : Workspace
{
    /// <summary>The workspace's ID, as registered.</summary>
    internal const string WorkspaceKey = "AnimationStateMachine";

    private readonly Shell _shell;
    private readonly StackPanel _parameters = new() { Spacing = 10 };
    private readonly StackPanel _details = new() { Spacing = 6 };
    private readonly Label _problem = new() { VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
    private bool _refreshing;
    private string _shownFor = "";
    private TextField? _renameField;

    public AnimationStateMachineWorkspace(Shell shell) : base(TitleOf(shell, Opening?.Asset ?? AssetId.None))
    {
        _shell = shell;
        Graph = new GraphView(this);
        _problem.Classes.Add("warning");
        Toolbar.Add(new Command("AnimationStateMachine.AddState", "Add State", () => AddStateAt(Graph.Center())), "plus");
        Toolbar.Add(new Command("AnimationStateMachine.Frame", "Frame All", () => Graph.FrameAll()), "scan");
        Commands.Add(new Command("AnimationStateMachine.Undo", "Undo", () => StateMachine?.Undo())
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Z),
        });
        Commands.Add(new Command("AnimationStateMachine.Redo", "Redo", () => StateMachine?.Redo())
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.Y),
        });
        Commands.Add(new Command("AnimationStateMachine.RedoShift", "Redo", () => StateMachine?.Redo())
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl | KeyModifiers.Shift, Keycode.Z),
        });
        Commands.Add(new Command("AnimationStateMachine.Save", "Save", () => StateMachine?.Save())
        {
            Shortcut = new Shortcut(KeyModifiers.Ctrl, Keycode.S),
        });

        Label parametersHeading = new("Parameters");
        parametersHeading.Classes.Add("field-header");
        Button addParameter = new("Add Parameter") { HorizontalAlignment = HorizontalAlignment.Start };
        addParameter.Clicked += _ => AddParameter();
        StackPanel left = new() { Spacing = 6, Margin = new Thickness(8) };
        left.Add(parametersHeading);
        left.Add(_parameters);
        left.Add(addParameter);
        BuildLive(left);
        Label detailsHeading = new("Details");
        detailsHeading.Classes.Add("field-header");
        StackPanel right = new() { Spacing = 6, Margin = new Thickness(8) };
        right.Add(detailsHeading);
        right.Add(_details);
        Arrange(new ScrollView { Content = left }, Graph, new ScrollView { Content = right });

        if (Load(shell) is { } document)
        {
            StateMachine = document;
            document.Changed += () =>
            {
                ShowUnsaved(document.IsDirty);
                Refresh();
            };
            Refresh();
        }
    }

    /// <summary>What it edits; null if its file couldn't be read.</summary>
    internal AnimationStateMachineDocument? StateMachine { get; }

    /// <summary>The graph.</summary>
    internal GraphView Graph { get; }

    /// <summary>The state selected (by name), or the transition (by its place in the file); neither: nothing.</summary>
    internal string? SelectedState { get; private set; }

    internal int SelectedTransition { get; private set; } = -1;

    /// <summary>What the import would find wrong; empty if nothing.</summary>
    internal string Problem => _problem.Text;

    /// <summary>One tab per state machine.</summary>
    public override bool AllowsSeveral => true;

    public override bool KeepOpen() => StateMachine is not null && base.KeepOpen();

    protected internal override UnsavedWork? Unsaved => StateMachine is { IsDirty: true } machine ? new(machine.Title, machine.Save) : null;

    public override void Tick()
    {
        TickLive();
        // Changed on disk (by hand, or undone in Assets) while nothing here is unsaved: read again.
        if (StateMachine is { IsDirty: false } machine && _shell.Project is { } project)
        {
            string? text = ReadText(project.FileOf(machine.Path));
            if (text is not null && text != machine.SavedText)
            {
                try
                {
                    machine.Reload(Machine.Parse(text), text);
                }
                catch (System.Text.Json.JsonException)
                {
                    // Half written, or broken by hand: kept as it was until it reads.
                }
            }
        }
    }

    // -----------------------------------------------------------------------
    // Selection and edits
    // -----------------------------------------------------------------------

    internal void Select(string? state, int transition = -1)
    {
        SelectedState = state;
        SelectedTransition = state is null ? transition : -1;
        Refresh();
    }

    internal void AddStateAt(Vector2 at)
    {
        if (StateMachine is not { } document)
        {
            return;
        }
        string name = Machine.Unused("New State", candidate => document.Machine.FindState(candidate) is not null);
        document.Edit("Add State", "", (machine, layout) =>
        {
            machine.States.Add(new Machine.State { Name = name });
            layout[name] = at;
        });
        Select(name);
    }

    internal void AddTransition(string? from, string to)
    {
        if (StateMachine is not { } document)
        {
            return;
        }
        int index = document.Machine.Transitions.Count;
        document.Edit("Add Transition", "", (machine, _) => machine.Transitions.Add(new Machine.Transition { From = from, To = to, Blend = 0.25f }));
        Select(null, index);
    }

    internal void SetStart(string state) => StateMachine?.Edit("Set as Start", "", (machine, _) =>
        machine.Start = machine.States.Count > 0 && machine.States[0].Name == state ? "" : state);

    internal void MoveNode(string key, Vector2 at) => StateMachine?.Edit("Move", "move " + key, (_, layout) => layout[key] = at);

    internal void DeleteSelected()
    {
        if (StateMachine is not { } document)
        {
            return;
        }
        if (SelectedState is { } state)
        {
            document.Edit("Delete State", "", (machine, layout) =>
            {
                machine.RemoveState(state);
                layout.Remove(state);
            });
            Select(null);
        }
        else if (SelectedTransition >= 0 && SelectedTransition < document.Machine.Transitions.Count)
        {
            int index = SelectedTransition;
            document.Edit("Delete Transition", "", (machine, _) => machine.Transitions.RemoveAt(index));
            Select(null);
        }
    }

    internal bool RenameState(string from, string to)
    {
        if (StateMachine is not { } document || document.Machine.FindState(to) is not null && to != from || to.Trim().Length == 0)
        {
            return false;
        }
        to = to.Trim();
        // Followed before the edit: its refresh would otherwise find the old name gone and select nothing.
        if (SelectedState == from)
        {
            SelectedState = to;
        }
        document.Edit("Rename State", "", (machine, layout) =>
        {
            machine.RenameState(from, to);
            if (layout.Remove(from, out Vector2 at))
            {
                layout[to] = at;
            }
        });
        Refresh();
        return true;
    }

    /// <summary>Puts the selected state's name in Details up for typing.</summary>
    internal void BeginRename()
    {
        if (_renameField is { } field && SelectedState is not null)
        {
            field.Focus();
            field.Select(0, field.Text.Length);
        }
    }

    private void AddParameter()
    {
        if (StateMachine is not { } document)
        {
            return;
        }
        string name = Machine.Unused("New Parameter", candidate => document.Machine.FindParameter(candidate) is not null);
        document.Edit("Add Parameter", "", (machine, _) => machine.Parameters.Add(new Machine.Parameter { Name = name }));
    }

    // -----------------------------------------------------------------------
    // The parts, made again after each change
    // -----------------------------------------------------------------------

    private void Refresh()
    {
        if (StateMachine is not { } document || _refreshing)
        {
            return;
        }
        _refreshing = true;
        try
        {
            Machine machine = document.Machine;
            if (SelectedState is { } state && machine.FindState(state) is null)
            {
                SelectedState = null;
            }
            if (SelectedTransition >= machine.Transitions.Count)
            {
                SelectedTransition = -1;
            }
            _problem.Text = machine.Problem() is { } problem ? $"Won't import: {problem}" : "";
            _problem.ToolTip = _problem.Text;
            PlaceNew(document);
            // Made again only when what they show changed, so a field being typed in keeps focus.
            string shown = machine.ToJson() + "|" + SelectedState + "|" + SelectedTransition;
            if (shown != _shownFor)
            {
                _shownFor = shown;
                FillParameters(document);
                FillDetails(document);
            }
            Graph.InvalidateVisual();
        }
        finally
        {
            _refreshing = false;
        }
    }

    // States without a place get one: below what's there, in rows; Any State top left.
    private static void PlaceNew(AnimationStateMachineDocument document)
    {
        Dictionary<string, Vector2> layout = document.Layout;
        if (!layout.ContainsKey(AnimationStateMachineDocument.AnyStateKey))
        {
            layout[AnimationStateMachineDocument.AnyStateKey] = new Vector2(0, 0);
        }
        // In rows of four under the lowest placed already.
        float top = layout.Values.Max(at => at.Y) + 100;
        int placed = 0;
        foreach (Machine.State state in document.Machine.States.Where(state => !layout.ContainsKey(state.Name)).ToList())
        {
            // Right of Any State's place, so its arrows don't cross it.
            layout[state.Name] = new Vector2(200 + placed % 4 * 200, top + placed / 4 * 100);
            ++placed;
        }
    }

    private void FillParameters(AnimationStateMachineDocument document)
    {
        _parameters.Clear();
        List<Machine.Parameter> parameters = document.Machine.Parameters;
        for (int i = 0; i < parameters.Count; ++i)
        {
            int index = i;
            Machine.Parameter parameter = parameters[i];
            TextField name = new() { Text = parameter.Name, MinWidth = 0 };
            name.Committed += field =>
            {
                string to = field.Text.Trim();
                string from = parameter.Name;
                if (to.Length == 0 || to != from && document.Machine.FindParameter(to) is not null)
                {
                    field.Text = from;
                    _shell.Status(to.Length == 0 ? "A parameter needs a name" : $"There's a parameter named {to} already");
                    return;
                }
                document.Edit("Rename Parameter", "", (machine, _) => machine.RenameParameter(from, to));
            };
            ComboBox type = new() { Options = ["Float", "Bool", "Trigger"], SelectedIndex = (int)parameter.Type, Width = 76 };
            type.SelectionChanged += box =>
            {
                if (box.SelectedIndex >= 0 && box.SelectedIndex != (int)parameter.Type)
                {
                    document.Edit("Change Parameter", "", (machine, _) =>
                    {
                        machine.Parameters[index].Type = (ParameterType)box.SelectedIndex;
                        machine.Parameters[index].Default = 0;
                    });
                }
            };
            UIElement value = parameter.Type switch
            {
                ParameterType.Float => Number(parameter.Default, -1e6, 1e6, 0.1, field =>
                    document.Edit("Change Default", "default " + index, (machine, _) => machine.Parameters[index].Default = (float)field.Value)),
                ParameterType.Bool => Check(parameter.Default != 0, toggle =>
                    document.Edit("Change Default", "", (machine, _) => machine.Parameters[index].Default = toggle.IsOn ? 1 : 0)),
                _ => new Label(""),
            };
            Button remove = Remove(() => document.Edit("Remove Parameter", "", (machine, _) => machine.Parameters.RemoveAt(index)));
            // Two lines, to fit a narrow column: its name, then its kind and the value it starts at.
            type.Width = 84;
            StackPanel entry = new() { Spacing = 3 };
            entry.Add(WithRemove(name, remove));
            entry.Add(Line(type, value));
            _parameters.Add(entry);
        }
        if (parameters.Count == 0)
        {
            Label none = new("None yet: gameplay sets parameters, and transitions test them.") { Wrap = true };
            none.Classes.Add("placeholder");
            _parameters.Add(none);
        }
    }

    private void FillDetails(AnimationStateMachineDocument document)
    {
        _details.Clear();
        _renameField = null;
        Machine machine = document.Machine;
        if (SelectedState is { } name && machine.FindState(name) is { } state)
        {
            StateDetails(document, state);
        }
        else if (SelectedTransition >= 0)
        {
            TransitionDetails(document, SelectedTransition);
        }
        else
        {
            Label hint = new("Select a state or a transition. Right-click the graph to add states; drag from a state's edge to another to add a transition.")
            {
                Wrap = true,
            };
            hint.Classes.Add("placeholder");
            _details.Add(hint);
        }
    }

    private void StateDetails(AnimationStateMachineDocument document, Machine.State state)
    {
        string name = state.Name;
        Machine Find() => document.Machine;
        Machine.State Edited(Machine machine) => machine.FindState(name)!;
        TextField rename = new() { Text = name, MinWidth = 0 };
        _renameField = rename;
        rename.Committed += field =>
        {
            if (field.Text.Trim() != name && !RenameState(name, field.Text))
            {
                field.Text = name;
                _shell.Status(field.Text.Trim().Length == 0 ? "A state needs a name" : $"There's a state named {field.Text.Trim()} already");
            }
        };
        _details.Add(Row("Name", rename));
        bool isStart = Find().StartState == name;
        Button start = new(isStart ? "The start state" : "Set as Start") { HorizontalAlignment = HorizontalAlignment.Start };
        start.State |= isStart ? UIState.Disabled : 0;
        start.Clicked += _ => SetStart(name);
        _details.Add(start);
        ComboBox kind = new() { Options = ["Clip", "Blend"], SelectedIndex = state.IsBlend ? 1 : 0 };
        kind.SelectionChanged += box =>
        {
            if (box.SelectedIndex >= 0 && box.SelectedIndex == 1 != state.IsBlend)
            {
                document.Edit("Change State", "", (machine, _) =>
                {
                    Machine.State edited = Edited(machine);
                    edited.BlendParameter = box.SelectedIndex == 1
                        ? machine.Parameters.FirstOrDefault(parameter => parameter.Type == ParameterType.Float)?.Name ?? ""
                        : null;
                    edited.BlendClips.Clear();
                    edited.Clip = AssetId.None;
                });
            }
        };
        _details.Add(Row("Plays", kind));
        if (!state.IsBlend)
        {
            _details.Add(Row("Clip", ClipChoice(state.Clip, clip => document.Edit("Change Clip", "", (machine, _) => Edited(machine).Clip = clip))));
        }
        else
        {
            string[] floats = [.. Find().Parameters.Where(parameter => parameter.Type == ParameterType.Float).Select(parameter => parameter.Name)];
            ComboBox by = new() { Options = floats, SelectedIndex = Array.IndexOf(floats, state.BlendParameter) };
            by.SelectionChanged += box =>
            {
                if (box.SelectedIndex >= 0 && floats[box.SelectedIndex] != state.BlendParameter)
                {
                    document.Edit("Change Blend", "", (machine, _) => Edited(machine).BlendParameter = floats[box.SelectedIndex]);
                }
            };
            _details.Add(Row("Blends by", floats.Length > 0 ? by : Placeholder("Add a Float parameter first")));
            for (int i = 0; i < state.BlendClips.Count; ++i)
            {
                int index = i;
                Machine.BlendClip clip = state.BlendClips[i];
                UIElement choice = ClipChoice(clip.Clip, chosen => document.Edit("Change Clip", "", (machine, _) => Edited(machine).BlendClips[index].Clip = chosen));
                NumberField at = Number(clip.At, -1e6, 1e6, 0.1, field =>
                    document.Edit("Change Blend", $"at {name} {index}", (machine, _) => Edited(machine).BlendClips[index].At = (float)field.Value));
                at.Width = 64;
                at.ToolTip = "Where it sits on the parameter";
                Button remove = Remove(() => document.Edit("Remove Clip", "", (machine, _) => Edited(machine).BlendClips.RemoveAt(index)));
                at.HorizontalAlignment = HorizontalAlignment.Start;
                StackPanel entry = new() { Spacing = 3 };
                entry.Add(WithRemove(choice, remove));
                entry.Add(Row("At", at));
                _details.Add(entry);
            }
            Button add = new("Add Clip") { HorizontalAlignment = HorizontalAlignment.Start };
            add.Clicked += _ => document.Edit("Add Clip", "", (machine, _) =>
            {
                List<Machine.BlendClip> clips = Edited(machine).BlendClips;
                clips.Add(new Machine.BlendClip { At = clips.Count == 0 ? 0 : clips.Max(clip => clip.At) + 1 });
            });
            _details.Add(add);
        }
        _details.Add(Row("Speed", Number(state.Speed, 0, 100, 0.1, field =>
            document.Edit("Change Speed", "speed " + name, (machine, _) => Edited(machine).Speed = (float)field.Value))));
        _details.Add(Row("Loop", Check(state.Loop, toggle =>
            document.Edit("Change Loop", "", (machine, _) => Edited(machine).Loop = toggle.IsOn))));
    }

    private void TransitionDetails(AnimationStateMachineDocument document, int index)
    {
        Machine.Transition transition = document.Machine.Transitions[index];
        Machine.Transition Edited(Machine machine) => machine.Transitions[index];
        Label route = new($"{transition.From ?? "Any State"} to {transition.To}");
        route.Classes.Add("field-header");
        _details.Add(route);
        _details.Add(Row("Blend (s)", Number(transition.Blend, 0, 60, 0.05, field =>
            document.Edit("Change Blend", "blend " + index, (machine, _) => Edited(machine).Blend = (float)field.Value))));
        Toggle exits = new("Exit time") { IsOn = transition.ExitTime is not null };
        exits.ToolTip = "Taken only once its state has played this share of itself";
        exits.Changed += toggle => document.Edit("Change Exit Time", "", (machine, _) => Edited(machine).ExitTime = toggle.IsOn ? 1 : null);
        _details.Add(exits);
        if (transition.ExitTime is { } exit)
        {
            _details.Add(Row("Exit at", Number(exit, 0, 1, 0.05, field =>
                document.Edit("Change Exit Time", "exit " + index, (machine, _) => Edited(machine).ExitTime = (float)field.Value))));
        }
        Label conditions = new("Conditions (all must hold)");
        conditions.Classes.Add("field-header");
        _details.Add(conditions);
        List<Machine.Parameter> parameters = document.Machine.Parameters;
        string[] names = [.. parameters.Select(parameter => parameter.Name)];
        for (int i = 0; i < transition.Conditions.Count; ++i)
        {
            int at = i;
            Machine.Condition condition = transition.Conditions[i];
            Machine.Condition EditedCondition(Machine machine) => Edited(machine).Conditions[at];
            ComboBox parameter = new() { Options = names, SelectedIndex = Array.IndexOf(names, condition.Parameter) };
            parameter.SelectionChanged += box =>
            {
                if (box.SelectedIndex >= 0 && names[box.SelectedIndex] != condition.Parameter)
                {
                    document.Edit("Change Condition", "", (machine, _) =>
                    {
                        Machine.Condition edited = EditedCondition(machine);
                        edited.Parameter = names[box.SelectedIndex];
                        (edited.Op, edited.Value) = DefaultTest(machine.FindParameter(edited.Parameter)!.Type);
                    });
                }
            };
            Button remove = Remove(() => document.Edit("Remove Condition", "", (machine, _) => Edited(machine).Conditions.RemoveAt(at)));
            // Two lines: the parameter, then its test.
            UIElement test = new Label("");
            switch (document.Machine.FindParameter(condition.Parameter)?.Type)
            {
                case ParameterType.Float:
                    {
                        ComboBox op = Op([">", "<"], condition.Op, chosen =>
                            document.Edit("Change Condition", "", (machine, _) => EditedCondition(machine).Op = chosen));
                        NumberField value = Number(condition.Value, -1e6, 1e6, 0.1, field =>
                            document.Edit("Change Condition", $"value {index} {at}", (machine, _) => EditedCondition(machine).Value = (float)field.Value));
                        op.Width = 56;
                        test = Line(op, value);
                        break;
                    }
                case ParameterType.Bool:
                    {
                        ComboBox truth = Op(["is true", "is false"], condition.Op == "==" == (condition.Value != 0) ? "is true" : "is false", chosen =>
                            document.Edit("Change Condition", "", (machine, _) =>
                            {
                                EditedCondition(machine).Op = "==";
                                EditedCondition(machine).Value = chosen == "is true" ? 1 : 0;
                            }));
                        truth.Width = 96;
                        truth.HorizontalAlignment = HorizontalAlignment.Start;
                        test = truth;
                        break;
                    }
                case ParameterType.Trigger:
                    {
                        test = new Label("is set") { VerticalAlignment = VerticalAlignment.Center };
                        break;
                    }
            }
            StackPanel entry = new() { Spacing = 3, Margin = new Thickness(0, 0, 0, 4) };
            entry.Add(WithRemove(parameter, remove));
            entry.Add(test);
            _details.Add(entry);
        }
        Button add = new("Add Condition") { HorizontalAlignment = HorizontalAlignment.Start };
        add.State |= parameters.Count > 0 ? 0 : UIState.Disabled;
        add.ToolTip = parameters.Count > 0 ? "" : "Add a parameter first";
        add.Clicked += _ => document.Edit("Add Condition", "", (machine, _) =>
        {
            Machine.Parameter first = machine.Parameters[0];
            (string op, float value) = DefaultTest(first.Type);
            Edited(machine).Conditions.Add(new Machine.Condition { Parameter = first.Name, Op = op, Value = value });
        });
        _details.Add(add);
        int from = document.Machine.Transitions.Where(other => other.From == transition.From).ToList().IndexOf(transition);
        int count = document.Machine.Transitions.Count(other => other.From == transition.From);
        if (count > 1)
        {
            Label order = new($"Checked {Ordinal(from + 1)} of {count} from {transition.From ?? "Any State"}: the first that holds is taken.") { Wrap = true };
            order.Classes.Add("placeholder");
            _details.Add(order);
        }
    }

    private static (string Op, float Value) DefaultTest(ParameterType type) => type switch
    {
        ParameterType.Float => (">", 0),
        ParameterType.Bool => ("==", 1),
        _ => ("", 0),
    };

    // -----------------------------------------------------------------------
    // Small parts
    // -----------------------------------------------------------------------

    // A clip: None, then each clip in the project (a model's, a sprite sheet's), by where it is.
    private UIElement ClipChoice(AssetId held, Action<AssetId> chosen)
    {
        ComboBox box = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        List<AssetId> ids = [];
        void Fill()
        {
            ids.Clear();
            List<string> labels = [];
            ids.Add(AssetId.None);
            labels.Add("None");
            if (_shell.Database is { } database)
            {
                foreach (AssetEntry asset in database.Assets)
                {
                    foreach (AssetEntry sub in database.SubAssetsOf(asset.Id))
                    {
                        string kind = database.KindOf(sub.Id);
                        if (kind == Crucible.Assets.Importers.MeshImporter.ClipExtension || kind == Crucible.Assets.Importers.TextureImporter.ClipExtension || sub.Id == held)
                        {
                            ids.Add(sub.Id);
                            labels.Add($"{asset.Path}: {sub.SubAssetName}");
                        }
                    }
                }
            }
            box.Options = labels;
            box.SelectedIndex = ids.IndexOf(held);
        }
        Fill();
        box.Opening += _ => Fill();
        box.SelectionChanged += b =>
        {
            if (b.SelectedIndex >= 0 && b.SelectedIndex < ids.Count && ids[b.SelectedIndex] != held)
            {
                chosen(ids[b.SelectedIndex]);
            }
        };
        box.ToolTip = box.SelectedIndex >= 0 ? box.Options[box.SelectedIndex] : "";
        return box;
    }

    private static ComboBox Op(string[] options, string current, Action<string> chosen)
    {
        ComboBox box = new() { Options = options, SelectedIndex = Array.IndexOf(options, current), Width = 48 };
        box.SelectionChanged += b =>
        {
            if (b.SelectedIndex >= 0 && options[b.SelectedIndex] != current)
            {
                chosen(options[b.SelectedIndex]);
            }
        };
        return box;
    }

    private static NumberField Number(float value, double minimum, double maximum, double step, Action<NumberField> changed)
    {
        NumberField field = new() { Minimum = minimum, Maximum = maximum, Step = step, Value = value, Width = 72 };
        field.ValueChanged += changed;
        return field;
    }

    private static Toggle Check(bool on, Action<Toggle> changed)
    {
        Toggle toggle = new() { IsOn = on, VerticalAlignment = VerticalAlignment.Center };
        toggle.Changed += changed;
        return toggle;
    }

    private static Button Remove(Action remove)
    {
        Button button = EditorIcons.Button("x", "Remove");
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Clicked += _ => remove();
        return button;
    }

    // A field with its remove button after it.
    private static DockPanel WithRemove(UIElement field, Button remove)
    {
        DockPanel row = new();
        DockPanel.SetDock(remove, Dock.Right);
        remove.Margin = new Thickness(4, 0, 0, 0);
        row.Add(remove);
        row.Add(field);
        return row;
    }

    // Two fields side by side, the first its own width, the second the rest.
    private static DockPanel Line(UIElement first, UIElement second)
    {
        DockPanel row = new();
        DockPanel.SetDock(first, Dock.Left);
        second.Margin = new Thickness(4, 0, 0, 0);
        if (second is NumberField number)
        {
            number.Width = float.NaN;
        }
        row.Add(first);
        row.Add(second);
        return row;
    }

    private static Label Placeholder(string text)
    {
        Label label = new(text) { Wrap = true };
        label.Classes.Add("placeholder");
        return label;
    }

    private static DockPanel Row(string label, UIElement field)
    {
        DockPanel row = new();
        Label name = new(label) { Width = 72, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(name, Dock.Left);
        row.Add(name);
        row.Add(field);
        return row;
    }

    private static string Ordinal(int number) => number.ToString(CultureInfo.InvariantCulture) + (number % 100 is 11 or 12 or 13 ? "th"
        : (number % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    private static string TitleOf(Shell shell, AssetId asset) => Path.GetFileName(shell.Database?.Find(asset)?.Path ?? "?");

    private static string? ReadText(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The file and its layout, read; null (and logged) if it can't be.
    private AnimationStateMachineDocument? Load(Shell shell)
    {
        string path = shell.Database?.Find(Asset)?.Path ?? "";
        if (path.Length == 0 || shell.Project is not { } project || ReadText(project.FileOf(path)) is not { } text)
        {
            return null;
        }
        try
        {
            return new AnimationStateMachineDocument(shell, Asset, path, Machine.Parse(text),
                AnimationStateMachineDocument.ReadLayout(shell.Database?.EditorData(Asset)), text);
        }
        catch (System.Text.Json.JsonException exception)
        {
            shell.Log($"Can't open {path}: {exception.Message}");
            return null;
        }
    }
}
