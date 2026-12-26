using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Ecs;
using Crucible.Editor;

namespace Crucible.Particles.Editor;

/// <summary>
/// What an effect's tab edits (ADR 0185): its emitters, with an undo history
/// of their own. Each step holds them all before and after; there are few.
/// </summary>
internal sealed class ParticleEffectDocument
{
    private JsonObject _file; // the file's other settings are kept as they are
    private Step? _open;      // the last step, while the same edit may go on
    private long _openTicks;

    private ParticleEffectDocument(JsonObject file, List<EmitterData> emitters, string text, bool is2D)
    {
        (_file, Emitters, SavedText, Is2D) = (file, emitters, text, is2D);
        History.Changed += _ => Changed?.Invoke();
        Check();
    }

    /// <summary>A file's document; throws, saying what's wrong, for one that doesn't read.</summary>
    public static ParticleEffectDocument Parse(string text, bool is2D = false)
    {
        (JsonObject file, List<EmitterData> emitters) = Read(text, is2D);
        return new ParticleEffectDocument(file, emitters, text, is2D);
    }

    /// <summary>A <c>.crparticles2d</c>'s, not a <c>.crparticles</c>'s.</summary>
    public bool Is2D { get; }

    private static (JsonObject, List<EmitterData>) Read(string text, bool is2D)
    {
        List<EmitterData> emitters = ParticlesImporter.Read(Encoding.UTF8.GetBytes(text), is2D);
        return ((JsonObject)JsonNode.Parse(text)!, emitters);
    }

    /// <summary>The emitters; changed only by <see cref="Edit"/>.</summary>
    public List<EmitterData> Emitters { get; private set; }

    public UndoHistory History { get; } = new();

    public bool IsDirty => History.IsDirty;

    /// <summary>The file as read or last saved.</summary>
    public string SavedText { get; private set; }

    /// <summary>What an import would find wrong; empty for nothing.</summary>
    public string Problem { get; private set; } = "";

    /// <summary>Goes up with every change.</summary>
    public int Version { get; private set; }

    /// <summary>After any change: an edit, an undo or redo, a save, or a reload.</summary>
    public event Action? Changed;

    public string Text() => ParticlesImporter.Format(_file, Emitters);

    /// <summary>
    /// Changes it as one undo step. Edits of the same <paramref name="key"/>
    /// join the last step within a second, or for as long as
    /// <paramref name="held"/> says a drag goes on.
    /// </summary>
    public void Edit(string title, string key, Action<List<EmitterData>> change, bool held = false)
    {
        List<EmitterData> before = Copy(Emitters);
        string was = Text();
        change(Emitters);
        if (Text() == was)
        {
            return;
        }
        Check();
        List<EmitterData> after = Copy(Emitters);
        long now = Environment.TickCount64;
        bool joins = _open is not null && key.Length > 0 && _open.Key == key && History.NextUndo == _open &&
                     (_open.IsHeld || !held && now - _openTicks < 1000);
        _openTicks = now;
        if (joins)
        {
            _open!.After = after;
            _open.IsHeld = held;
            Changed?.Invoke();
            return;
        }
        _open = new Step(this, title, key, before, after) { IsHeld = held };
        History.Push(_open);
    }

    /// <summary>A drag was let go: what comes next is another step.</summary>
    public void EndHeld()
    {
        if (_open is { IsHeld: true })
        {
            _open = null;
        }
    }

    /// <summary>An emitter hidden from the preview, or shown again: no edit, and not in the file.</summary>
    public void Hide(int emitter, bool hidden)
    {
        Emitters[emitter].Hidden = hidden;
        ++Version;
        Changed?.Invoke();
    }

    public void MarkSaved(string text)
    {
        SavedText = text;
        _open = null;
        History.MarkSaved();
        Changed?.Invoke();
    }

    /// <summary>The file changed with nothing unsaved here: what's there now. Throws as <see cref="Parse"/> does.</summary>
    public void Reload(string text)
    {
        (_file, Emitters) = Read(text, Is2D);
        SavedText = text;
        _open = null;
        Check();
        History.Clear();
        Changed?.Invoke();
    }

    private void Check()
    {
        ++Version;
        Problem = "";
        try
        {
            ParticlesImporter.Read(Encoding.UTF8.GetBytes(Text()), Is2D);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            Problem = exception.Message;
        }
    }

    private static List<EmitterData> Copy(List<EmitterData> emitters) => [.. emitters.Select(emitter => emitter.Clone())];

    private void Restore(List<EmitterData> emitters)
    {
        // What's hidden stays so.
        List<EmitterData> restored = Copy(emitters);
        foreach (EmitterData emitter in restored)
        {
            emitter.Hidden = Emitters.Find(one => one.Identity == emitter.Identity)?.Hidden ?? emitter.Hidden;
        }
        Emitters = restored;
        _open = null;
        Check();
    }

    private sealed class Step(ParticleEffectDocument document, string title, string key, List<EmitterData> before, List<EmitterData> after)
        : UndoStep(title)
    {
        public string Key => key;

        public bool IsHeld { get; set; }

        public List<EmitterData> After { get; set; } = after;

        public override void Undo(World world) => document.Restore(before);

        public override void Redo(World world) => document.Restore(After);
    }
}
