using System.Drawing;
using Crucible.Input;
using Crucible.Render;

namespace Crucible.Store;

/// <summary>
/// The store a game runs under (ADR 0145): Steam's, from the official Steam
/// plugin, or none. A game's code calls <see cref="Achievements"/>,
/// <see cref="Stats"/>, <see cref="Presence"/>, <see cref="Overlay"/>,
/// <see cref="TextInput"/>, and <see cref="InputGlyphs"/>, the same under
/// any store; without one they're quiet (the editor's Play logs what a store
/// would have been told). Main thread.
/// </summary>
public static class Store
{
    private static StoreBackend _current = new QuietStore();

    /// <summary>The store now; a quiet one when none is installed.</summary>
    public static StoreBackend Current => _current;

    /// <summary>Its name ("Steam"); "None" without one.</summary>
    public static string Name => _current.Name;

    /// <summary>Whether a real store is installed and running.</summary>
    public static bool IsAvailable => _current is not QuietStore;

    /// <summary>Installs a store (a plugin's, as it starts); null puts the quiet one back.</summary>
    public static void Install(StoreBackend? backend)
    {
        bool open = Overlay.IsOpen;
        _current = backend ?? new QuietStore();
        if (open)
        {
            Overlay.Report(false);
        }
    }
}

/// <summary>
/// What a store implements (ADR 0145). Every member does nothing by
/// default, so a store implements what it has. Its overlay's opening and
/// closing it reports through <see cref="ReportOverlay"/>.
/// </summary>
public abstract class StoreBackend
{
    /// <summary>Its name ("Steam").</summary>
    public abstract string Name { get; }

    /// <summary>Unlocks an achievement, by the ID the store knows it by; false if it can't.</summary>
    public virtual bool UnlockAchievement(string id) => false;

    public virtual bool IsAchievementUnlocked(string id) => false;

    /// <summary>Shows progress towards an achievement (the store's notification); it unlocks nothing.</summary>
    public virtual void ShowAchievementProgress(string id, uint current, uint max)
    {
    }

    /// <summary>Locks an achievement again: for testing them.</summary>
    public virtual bool ClearAchievement(string id) => false;

    public virtual int GetIntStat(string name) => 0;

    public virtual bool SetIntStat(string name, int value) => false;

    public virtual float GetFloatStat(string name) => 0;

    public virtual bool SetFloatStat(string name, float value) => false;

    /// <summary>Sends the stats set since the last time (Steam's StoreStats).</summary>
    public virtual bool SaveStats() => false;

    public virtual bool SetPresence(string key, string value) => false;

    public virtual void ClearPresence()
    {
    }

    /// <summary>Whether it has an on-screen keyboard to show now (on the Steam Deck, say).</summary>
    public virtual bool HasKeyboard => false;

    /// <summary>Shows its on-screen keyboard for a text field at <paramref name="field"/> (window pixels).</summary>
    public virtual bool ShowKeyboard(Rectangle field, bool multiline) => false;

    /// <summary>A prompt's picture for an action, for the controller the player uses; none if it has none.</summary>
    public virtual TextureHandle GlyphFor(InputAction action) => default;

    /// <summary>For a store to report its overlay opening (true) or closing.</summary>
    protected static void ReportOverlay(bool open) => Overlay.Report(open);
}

// No store: nothing is sent anywhere; achievements and stats are kept in
// memory, and logged, so the editor's Play shows what a store would be told.
internal sealed class QuietStore : StoreBackend
{
    private readonly HashSet<string> _unlocked = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _ints = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _floats = new(StringComparer.Ordinal);

    public override string Name => "None";

    public override bool UnlockAchievement(string id)
    {
        if (_unlocked.Add(id))
        {
            Diagnostics.Log.Info($"Crucible.Store: achievement {id} unlocked (no store)");
        }
        return true;
    }

    public override bool IsAchievementUnlocked(string id) => _unlocked.Contains(id);

    public override bool ClearAchievement(string id) => _unlocked.Remove(id);

    public override int GetIntStat(string name) => _ints.GetValueOrDefault(name);

    public override bool SetIntStat(string name, int value)
    {
        _ints[name] = value;
        return true;
    }

    public override float GetFloatStat(string name) => _floats.GetValueOrDefault(name);

    public override bool SetFloatStat(string name, float value)
    {
        _floats[name] = value;
        return true;
    }

    public override bool SaveStats() => true;
}

/// <summary>Achievements (ADR 0145), by the IDs the store knows them by ("ACH_WIN_ONE_GAME").</summary>
public static class Achievements
{
    /// <summary>Unlocks one, at once (with the store's notification); false if the store can't.</summary>
    public static bool Unlock(string id) => Store.Current.UnlockAchievement(id ?? "");

    public static bool IsUnlocked(string id) => Store.Current.IsAchievementUnlocked(id ?? "");

    /// <summary>Shows the player how far along one is ("3 of 10"); it unlocks nothing.</summary>
    public static void ShowProgress(string id, uint current, uint max) => Store.Current.ShowAchievementProgress(id ?? "", current, max);

    /// <summary>Locks one again: for testing them, never in a shipped game.</summary>
    public static bool Clear(string id) => Store.Current.ClearAchievement(id ?? "");
}

/// <summary>
/// Stats (ADR 0145), by the names the store knows them by: whole numbers
/// and decimals. Set ones are kept until <see cref="Save"/> sends them.
/// </summary>
public static class Stats
{
    public static int GetInt(string name) => Store.Current.GetIntStat(name ?? "");

    public static bool SetInt(string name, int value) => Store.Current.SetIntStat(name ?? "", value);

    public static float GetFloat(string name) => Store.Current.GetFloatStat(name ?? "");

    public static bool SetFloat(string name, float value) => Store.Current.SetFloatStat(name ?? "", value);

    /// <summary>Sends what was set: at a level's end, say, not every frame.</summary>
    public static bool Save() => Store.Current.SaveStats();
}

/// <summary>Rich presence (ADR 0145): what the player's friends see them doing, as keys and values.</summary>
public static class Presence
{
    public static bool Set(string key, string value) => Store.Current.SetPresence(key ?? "", value ?? "");

    public static void Clear() => Store.Current.ClearPresence();
}

/// <summary>The store's overlay (ADR 0145): whether it's open, for a game to pause under it.</summary>
public static class Overlay
{
    /// <summary>Whether it's open now.</summary>
    public static bool IsOpen { get; private set; }

    /// <summary>Raised as it opens (true) or closes.</summary>
    public static event Action<bool>? Changed;

    internal static void Report(bool open)
    {
        if (open != IsOpen)
        {
            IsOpen = open;
            Changed?.Invoke(open);
        }
    }
}

/// <summary>
/// The store's on-screen keyboard (ADR 0145), on the Steam Deck: the UI's
/// text fields show it as they take focus from a gamepad.
/// </summary>
public static class TextInput
{
    /// <summary>Whether there's one to show now.</summary>
    public static bool IsAvailable => Store.Current.HasKeyboard;

    /// <summary>Shows it for a text field at <paramref name="field"/>, in window pixels; false if there's none.</summary>
    public static bool ShowKeyboard(Rectangle field, bool multiline = false) =>
        Store.Current.HasKeyboard && Store.Current.ShowKeyboard(field, multiline);
}

/// <summary>Button prompts' pictures from the store (ADR 0145): Steam Input's, for the controller in use.</summary>
public static class InputGlyphs
{
    /// <summary>An action's picture; none (its value 0) when the store has none, as without one.</summary>
    public static TextureHandle For(InputAction action) => Store.Current.GlyphFor(action);
}
