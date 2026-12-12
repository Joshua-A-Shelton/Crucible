using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;

namespace Crucible.Editor;

/// <summary>
/// What an animation state machine's tab edits (ADR 0165): the machine as
/// its <c>.cranimstates</c> has it, and where its states sit on the graph
/// (kept in its sidecar's editor data, not the file), with an undo history
/// of its own. Every edit is a step holding the whole before and after; the
/// machines are small. Saving writes the file and the sidecar.
/// </summary>
internal sealed class AnimationStateMachineDocument
{
    /// <summary>The key of the graph's "Any State" node in <see cref="Layout"/>.</summary>
    internal const string AnyStateKey = "AnyState";

    private readonly Shell _shell;
    private SnapshotStep? _last;
    private long _lastTicks;

    public AnimationStateMachineDocument(Shell shell, AssetId asset, string path, AnimationStateMachineDefinition machine,
        Dictionary<string, Vector2> layout, string text)
    {
        _shell = shell;
        Asset = asset;
        Path = path;
        Machine = machine;
        Layout = layout;
        SavedText = text;
        History.Changed += _ => Changed?.Invoke();
    }

    public AssetId Asset { get; }

    /// <summary>Its file under Assets.</summary>
    public string Path { get; }

    public string Title => System.IO.Path.GetFileName(Path);

    public AnimationStateMachineDefinition Machine { get; private set; }

    /// <summary>Where each state (by name) and the Any State node sit on the graph.</summary>
    public Dictionary<string, Vector2> Layout { get; private set; }

    public UndoHistory History { get; } = new();

    public bool IsDirty => History.IsDirty;

    /// <summary>The file as it was read or last saved: a change on disk to something else reloads it while nothing is unsaved.</summary>
    public string SavedText
    {
        get;
        private set
        {
            field = value;
            _saved = null;
        }
    }

    private AnimationStateMachineDefinition? _saved;

    /// <summary>The machine as last saved: what a playing character runs (the live view matches it to the graph by name).</summary>
    public AnimationStateMachineDefinition SavedMachine
    {
        get
        {
            if (_saved is null)
            {
                try
                {
                    _saved = AnimationStateMachineDefinition.Parse(SavedText);
                }
                catch (System.Text.Json.JsonException)
                {
                    _saved = new AnimationStateMachineDefinition();
                }
            }
            return _saved;
        }
    }

    /// <summary>After any change: an edit, an undo or redo, a save, or a reload.</summary>
    public event Action? Changed;

    /// <summary>
    /// Changes it as one undo step. Edits of the same <paramref name="key"/>
    /// within a second join the last step (a number scrubbed, a state dragged),
    /// so one undo takes them all back.
    /// </summary>
    public void Edit(string title, string key, Action<AnimationStateMachineDefinition, Dictionary<string, Vector2>> change)
    {
        Snapshot before = Take();
        change(Machine, Layout);
        Snapshot after = Take();
        if (before == after)
        {
            return;
        }
        long now = Environment.TickCount64;
        if (_last is not null && _last.Key == key && key.Length > 0 && now - _lastTicks < 1000 && History.NextUndo == _last)
        {
            _last.After = after;
            _lastTicks = now;
            History.MarkUnsaved();
            Changed?.Invoke();
            return;
        }
        _last = new SnapshotStep(this, title, key, before, after);
        _lastTicks = now;
        History.Push(_last);
    }

    public bool Undo() => History.Undo(_shell.World);

    public bool Redo() => History.Redo(_shell.World);

    /// <summary>Writes the file and the layout; false (and logged) if it can't.</summary>
    public bool Save()
    {
        string text = Machine.ToJson();
        if (!_shell.SaveAnimationStateMachine(this, text, LayoutJson()))
        {
            return false;
        }
        SavedText = text;
        History.MarkSaved();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Reads the file again (changed on disk, nothing unsaved): what's there now, the history cleared.</summary>
    public void Reload(AnimationStateMachineDefinition machine, string text)
    {
        Machine = machine;
        SavedText = text;
        History.Clear();
        _last = null;
        Changed?.Invoke();
    }

    /// <summary>The layout as the sidecar keeps it: each name's [x, y].</summary>
    public JsonObject LayoutJson()
    {
        JsonObject layout = [];
        foreach ((string name, Vector2 at) in Layout.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            layout[name] = new JsonArray(MathF.Round(at.X), MathF.Round(at.Y));
        }
        return layout;
    }

    /// <summary>A layout read from the sidecar's editor data; empty if it has none.</summary>
    public static Dictionary<string, Vector2> ReadLayout(JsonObject? editor)
    {
        Dictionary<string, Vector2> layout = new(StringComparer.Ordinal);
        if (editor?["Layout"] is JsonObject saved)
        {
            foreach ((string name, JsonNode? node) in saved)
            {
                if (node is JsonArray { Count: 2 } at && at[0] is JsonValue x && at[1] is JsonValue y &&
                    x.TryGetValue(out double ax) && y.TryGetValue(out double ay))
                {
                    layout[name] = new Vector2((float)ax, (float)ay);
                }
            }
        }
        return layout;
    }

    private Snapshot Take() => new(Machine.ToJson(), LayoutJson().ToJsonString());

    private void Restore(Snapshot snapshot)
    {
        Machine = AnimationStateMachineDefinition.Parse(snapshot.Machine);
        Layout = ReadLayout(new JsonObject { ["Layout"] = JsonNode.Parse(snapshot.Layout) });
        Changed?.Invoke();
    }

    private sealed record Snapshot(string Machine, string Layout);

    // An edit: the whole machine and layout before and after.
    private sealed class SnapshotStep(AnimationStateMachineDocument document, string title, string key, Snapshot before, Snapshot after)
        : UndoStep(title)
    {
        public string Key { get; } = key;

        public Snapshot After { get; set; } = after;

        // In the tab's own history the machine is what's saved, so its edits
        // count as unsaved work as a scene's do in the editor's.
        public override bool ChangesScene => true;

        public override void Undo(World world) => document.Restore(before);

        public override void Redo(World world) => document.Restore(After);
    }

    /// <summary>A position on the graph's grid, in whole units, for the checks' text.</summary>
    internal static string Format(Vector2 at) =>
        string.Create(CultureInfo.InvariantCulture, $"{at.X:0},{at.Y:0}");
}
