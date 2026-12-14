using System.Numerics;
using Crucible.Binary;
using Crucible.Text;
using Crucible.UI;

namespace Crucible.Tests;

// Polled bindings (ADR 0167), under JIT and NativeAOT: values read each
// frame, applied only on change; inputs written back; lists bound to a count.
[NotInParallel("text")]
public class UIBindingTests
{
    private sealed class Rig : IDisposable
    {
        public readonly UIRoot Root = new();
        public readonly StackPanel Panel = new();
        private readonly FontHandle _font = LoadNotoSans();

        public Rig()
        {
            Root.DefaultFont = _font;
            Root.Content = Panel;
        }

        public T Add<T>(T element) where T : UIElement
        {
            Panel.Add(element);
            Frame();
            return element;
        }

        public void Frame() => Root.UpdateLayout(new Vector2(400, 600));

        public void Dispose()
        {
            Root.Content = null;
            Fonts.Release(_font);
        }

        private static FontHandle LoadNotoSans()
        {
            byte[] font = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fonts", "NotoSans-Regular.ttf"));
            string path = Path.Combine(Path.GetTempPath(), "crucible-binding-" + Guid.NewGuid().ToString("N") + ".crfont");
            try
            {
                using ImportedFileWriter writer = new(Tag.Of("FONT"), 1);
                writer.Add(Tag.Of("DATA"), 1, font).Write(path, Compression.None);
                return Fonts.Load(File.ReadAllBytes(path));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    [Test]
    public async Task ALabelShowsItsValueFormattedOnlyWhenItChanges()
    {
        using Rig rig = new();
        int health = 10, formats = 0;
        Label label = rig.Add(new Label());
        label.Bind(() => health, value =>
        {
            ++formats;
            return $"HP {value}";
        });
        await Assert.That(label.Text).IsEqualTo("HP 10"); // at once, not a frame late
        rig.Frame();
        rig.Frame();
        await Assert.That(formats).IsEqualTo(1);
        health = 7;
        rig.Frame();
        await Assert.That(label.Text).IsEqualTo("HP 7");
        await Assert.That(formats).IsEqualTo(2);
    }

    [Test]
    public async Task BindingsRunOnlyInATree()
    {
        using Rig rig = new();
        int reads = 0;
        Label label = new();
        label.Bind(() =>
        {
            ++reads;
            return "outside";
        });
        rig.Frame();
        await Assert.That(reads).IsEqualTo(0);
        rig.Add(label);
        await Assert.That(label.Text).IsEqualTo("outside");
        rig.Panel.Remove(label);
        int before = reads;
        rig.Frame();
        await Assert.That(reads).IsEqualTo(before);
    }

    [Test]
    public async Task AToggleFollowsItsValueAndWritesThePlayersChangesBack()
    {
        using Rig rig = new();
        bool subtitles = false;
        int writes = 0;
        Toggle toggle = rig.Add(new Toggle("Subtitles"));
        toggle.Bind(() => subtitles, value =>
        {
            ++writes;
            subtitles = value;
        });
        subtitles = true; // the game changed it
        rig.Frame();
        await Assert.That(toggle.IsOn).IsTrue();
        await Assert.That(writes).IsEqualTo(0); // its own change isn't written back
        toggle.IsOn = false; // the player changed it
        await Assert.That(subtitles).IsFalse();
        await Assert.That(writes).IsEqualTo(1);
        rig.Frame();
        await Assert.That(toggle.IsOn).IsFalse();
    }

    [Test]
    public async Task ASliderAndAChoiceAreTwoWay()
    {
        using Rig rig = new();
        float volume = 40;
        int difficulty = 1;
        Slider slider = rig.Add(new Slider { Minimum = 0, Maximum = 100 });
        Spinner spinner = rig.Add(new Spinner { Options = ["Easy", "Normal", "Hard"] });
        slider.Bind(() => volume, value => volume = value);
        spinner.Bind(() => difficulty, value => difficulty = value);
        await Assert.That(slider.Value).IsEqualTo(40f);
        await Assert.That(spinner.SelectedIndex).IsEqualTo(1);
        slider.Value = 75;
        spinner.SelectedIndex = 2;
        await Assert.That(volume).IsEqualTo(75f);
        await Assert.That(difficulty).IsEqualTo(2);
    }

    [Test]
    public async Task ATextFieldIsLeftAloneWhileFocused()
    {
        using Rig rig = new();
        string name = "Ayla";
        TextField field = rig.Add(new TextField());
        field.Bind(() => name, value => name = value);
        await Assert.That(field.Text).IsEqualTo("Ayla");
        field.Focus();
        name = "Changed elsewhere";
        rig.Frame();
        await Assert.That(field.Text).IsEqualTo("Ayla");
        field.Text = "Ayla the Brave"; // typed
        await Assert.That(name).IsEqualTo("Ayla the Brave");
    }

    [Test]
    public async Task AListFollowsItsCountAndRefillsItsRows()
    {
        using Rig rig = new();
        List<string> items = ["Potion", "Ether"];
        ListBox list = rig.Add(new ListBox { Height = 300, CreateItem = () => new Label() });
        list.BindItems(() => items.Count, (row, index) => ((Label)row).Text = items[index]);
        rig.Frame();
        await Assert.That(list.ItemCount).IsEqualTo(2);
        items.Add("Elixir");
        rig.Frame();
        rig.Frame();
        await Assert.That(list.ItemCount).IsEqualTo(3);
        items[0] = "Hi-Potion"; // same count: the visible rows are filled again
        rig.Frame();
        Label? first = (list.RowOf(0)?.Content) as Label;
        await Assert.That(first?.Text).IsEqualTo("Hi-Potion");
    }

    [Test]
    public async Task WatchAppliesAnyValueAndUnbindStopsIt()
    {
        using Rig rig = new();
        float fraction = 0.5f;
        UIElement bar = rig.Add(new UIElement { Height = 10 });
        UIBinding binding = bar.Watch(() => fraction, value => bar.Width = 200 * value);
        await Assert.That(bar.Width).IsEqualTo(100f);
        binding.Remove();
        fraction = 1;
        rig.Frame();
        await Assert.That(bar.Width).IsEqualTo(100f);
        Label label = rig.Add(new Label());
        label.Bind(() => fraction, value => $"{value}");
        label.Unbind();
        fraction = 0.25f;
        rig.Frame();
        await Assert.That(label.Text).IsEqualTo("1");
    }

    [Test]
    public async Task UnchangedBindingsAllocateNothing()
    {
        using Rig rig = new();
        int gold = 120;
        float hp = 0.5f;
        Label label = rig.Add(new Label());
        label.Bind(() => gold, value => $"{value} G");
        UIElement bar = rig.Add(new UIElement { Height = 10 });
        bar.Watch(() => hp, value => bar.Width = 100 * value);
        Toggle toggle = rig.Add(new Toggle("On"));
        bool on = true;
        toggle.Bind(() => on, value => on = value);
        for (int i = 0; i < 10; ++i)
        {
            rig.Root.UpdateBindings(); // warmed up
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; ++i)
        {
            rig.Root.UpdateBindings();
        }
        await Assert.That(GC.GetAllocatedBytesForCurrentThread() - before).IsEqualTo(0L);
    }
}
