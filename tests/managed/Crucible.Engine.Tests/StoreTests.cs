using System.Drawing;
using Crucible.Input;
using Crucible.Store;

namespace Crucible.Tests;

// The store-neutral API (ADR 0145), under JIT and NativeAOT: quiet without
// a store, keeping what it's told, and a store's calls routed to it.
[NotInParallel("store")]
public class StoreTests
{
    private sealed class FakeStore : StoreBackend
    {
        public readonly List<string> Calls = [];

        public override string Name => "Fake";

        public override bool UnlockAchievement(string id)
        {
            Calls.Add($"unlock {id}");
            return true;
        }

        public override void ShowAchievementProgress(string id, uint current, uint max) => Calls.Add($"progress {id} {current}/{max}");

        public override bool SetIntStat(string name, int value)
        {
            Calls.Add($"stat {name}={value}");
            return true;
        }

        public override bool SaveStats()
        {
            Calls.Add("save");
            return true;
        }

        public override bool SetPresence(string key, string value)
        {
            Calls.Add($"presence {key}={value}");
            return true;
        }

        public override bool HasKeyboard => true;

        public override bool ShowKeyboard(Rectangle field, bool multiline)
        {
            Calls.Add($"keyboard {field.X},{field.Y} {field.Width}x{field.Height} {multiline}");
            return true;
        }

        public void Open(bool open) => ReportOverlay(open);
    }

    [Test]
    public async Task WithoutAStoreTheCallsAreQuietAndKeptAndAStoresAreRoutedToIt()
    {
        Store.Store.Install(null);
        try
        {
            await Assert.That(Store.Store.Name).IsEqualTo("None");
            await Assert.That(Store.Store.IsAvailable).IsFalse();
            await Assert.That(Achievements.Unlock("ACH_WIN")).IsTrue();
            await Assert.That(Achievements.IsUnlocked("ACH_WIN")).IsTrue();
            await Assert.That(Achievements.Clear("ACH_WIN")).IsTrue();
            await Assert.That(Achievements.IsUnlocked("ACH_WIN")).IsFalse();
            await Assert.That(Store.Stats.SetInt("Kills", 3) && Store.Stats.SetFloat("Distance", 2.5f)).IsTrue();
            await Assert.That(Store.Stats.GetInt("Kills")).IsEqualTo(3);
            await Assert.That(Store.Stats.GetFloat("Distance")).IsEqualTo(2.5f);
            await Assert.That(TextInput.IsAvailable).IsFalse();
            await Assert.That(TextInput.ShowKeyboard(new Rectangle(0, 0, 10, 10))).IsFalse();
            await Assert.That(InputGlyphs.For(new InputAction { Value = 1 }).Index).IsEqualTo(0u);

            FakeStore fake = new();
            Store.Store.Install(fake);
            List<bool> overlay = [];
            Overlay.Changed += overlay.Add;
            try
            {
                await Assert.That(Store.Store.IsAvailable).IsTrue();
                Achievements.Unlock("ACH_WIN");
                Achievements.ShowProgress("ACH_TEN", 3, 10);
                Store.Stats.SetInt("Kills", 4);
                Store.Stats.Save();
                Presence.Set("steam_display", "#InLevel");
                await Assert.That(TextInput.ShowKeyboard(new Rectangle(5, 6, 70, 8), multiline: true)).IsTrue();
                await Assert.That(string.Join("; ", fake.Calls)).IsEqualTo(
                    "unlock ACH_WIN; progress ACH_TEN 3/10; stat Kills=4; save; presence steam_display=#InLevel; keyboard 5,6 70x8 True");
                fake.Open(true);
                await Assert.That(Overlay.IsOpen).IsTrue();
                fake.Open(true); // once
                // A store taken out with its overlay open closes it.
                Store.Store.Install(null);
                await Assert.That(Overlay.IsOpen).IsFalse();
                await Assert.That(string.Join(",", overlay)).IsEqualTo("True,False");
            }
            finally
            {
                Overlay.Changed -= overlay.Add;
            }
        }
        finally
        {
            Store.Store.Install(null);
        }
    }
}
