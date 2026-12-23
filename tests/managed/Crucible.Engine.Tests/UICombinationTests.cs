using System.Drawing;
using System.Numerics;
using Crucible.Platform;
using Crucible.UI;
using static Crucible.Tests.TreeViewTests;

namespace Crucible.Tests;

// Controls put together, as games do: dialogs over pages, lists and dropdowns
// in scroll views, popups whose control goes away. Each control has tests of
// its own; these are for what goes wrong between two of them.
[NotInParallel("text")]
public class UICombinationTests
{
    private const int Return = 40, Escape = 41, Tab = 43, Right = 79, Left = 80, Down = 81, Up = 82;
    private static readonly Vector2 _corner = new(395, 295); // outside anything these tests put in the middle

    private static Vector2 Center(UIElement element) =>
        new(element.Bounds.X + element.Bounds.Width / 2, element.Bounds.Y + element.Bounds.Height / 2);

    private static InputEvent Wheel(Vector2 at, float notches) =>
        new() { Type = InputEventType.MouseWheel, X = at.X, Y = at.Y, Dy = notches };

    private static InputEvent Pad(GamepadButton button) =>
        new() { Type = InputEventType.GamepadButtonDown, Code = (int)button };

    private static void Click(Rig rig, UIElement element) => ClickAt(rig, Center(element));

    private static void ClickAt(Rig rig, Vector2 at) => rig.Send(Motion(at), Button(at, true), Button(at, false));

    private static bool Shows(UIElement view, UIElement element) =>
        element.Bounds.Top >= view.Bounds.Top - 0.01f && element.Bounds.Bottom <= view.Bounds.Bottom + 0.01f;

    // A page of buttons, taller than its view.
    private static (ScrollView View, Button[] Buttons) Page(float height = 200, int count = 30)
    {
        StackPanel items = new();
        Button[] buttons = [.. Enumerable.Range(0, count).Select(i => new Button($"Button {i}") { Height = 30 })];
        foreach (Button button in buttons)
        {
            items.Add(button);
        }
        return (new ScrollView { Content = items, Width = 300, Height = height }, buttons);
    }

    private static ListBox Items(int count, float? height = 100)
    {
        ListBox list = new()
        {
            ItemCount = count,
            CreateItem = () => new Label(),
            BindItem = (element, index) =>
            {
                ((Label)element).Text = $"Item {index}";
                element.ToolTip = $"About {index}";
            },
        };
        if (height is { } h)
        {
            list.Height = h;
        }
        return list;
    }

    private static StackPanel Stack(params UIElement[] elements)
    {
        StackPanel panel = new();
        foreach (UIElement element in elements)
        {
            panel.Add(element);
        }
        return panel;
    }

    // A dialog of the test's own content: modal, centered.
    private static Popup Modal(Rig rig, params UIElement[] elements)
    {
        Popup dialog = new() { IsModal = true, Content = Stack(elements) };
        dialog.Open(rig.Root);
        rig.Layout();
        return dialog;
    }

    private static int FocusedRow(Rig rig) => rig.Root.FocusedElement is ListItem row ? row.Index : -1;

    // ---- Dialogs over a page ----

    [Test]
    public async Task NothingBehindAModalReactsToTheWheelOrThePointer()
    {
        using Rig rig = new();
        (ScrollView view, Button[] buttons) = Page();
        rig.Add(view);
        buttons[0].ToolTip = "Behind";
        rig.Root.ToolTipDelay = 0;
        Vector2 behind = Center(buttons[0]);
        rig.Send(Motion(behind));
        await Assert.That((buttons[0].State & UIState.Hover) != 0).IsTrue();
        Popup dialog = Modal(rig, new Button("OK"));
        await Assert.That(dialog.Bounds.Contains(behind.X, behind.Y)).IsFalse();
        // It lets go of the pointer as the dialog opens, and doesn't take it back.
        await Assert.That((buttons[0].State & UIState.Hover) != 0).IsFalse();
        await Assert.That(rig.Root.ShownToolTip).IsNull();
        rig.Send(Motion(behind + Vector2.One));
        rig.Layout();
        await Assert.That((buttons[0].State & UIState.Hover) != 0).IsFalse();
        await Assert.That(rig.Root.ShownToolTip).IsNull();
        rig.Send(Wheel(behind, -2));
        await Assert.That(view.Offset.Y).IsEqualTo(0f);
        await Assert.That(rig.Root.HandledPointer).IsTrue(); // nor does the game zoom its camera
        dialog.Close();
        rig.Send(Motion(behind), Wheel(behind, -2));
        await Assert.That(view.Offset.Y).IsGreaterThan(0f);
    }

    [Test]
    public async Task KeysStayInAModalWhenNothingInItHasFocus()
    {
        using Rig rig = new();
        Button behind = rig.Add(new Button("Behind"));
        behind.Focus();
        Dialog dialog = new("Leave the village?", "Yes", "No");
        dialog.Open(rig.Root);
        rig.Layout();
        // A press on its message takes focus from its buttons.
        Vector2 message = new(dialog.Bounds.X + 20, dialog.Bounds.Y + 20);
        ClickAt(rig, message);
        await Assert.That(dialog.IsOpen).IsTrue();
        rig.Send(Key(Tab));
        await Assert.That(rig.Root.FocusedElement is Button { Text: "Yes" }).IsTrue();
        ClickAt(rig, message);
        rig.Send(Key(Escape));
        await Assert.That(dialog.IsOpen).IsFalse();
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(behind);
    }

    [Test]
    public async Task AListInADialogTakesKeysAndTheWheelAndEscapeClosesTheDialog()
    {
        using Rig rig = new();
        Button behind = rig.Add(new Button("Behind"));
        behind.Focus();
        ListBox list = Items(50);
        int activated = -1;
        list.ItemActivated += (_, index) => activated = index;
        Popup dialog = Modal(rig, list, new Button("Close"));
        list.FocusItem(0);
        for (int i = 0; i < 12; ++i)
        {
            rig.Send(Key(Down));
        }
        await Assert.That(FocusedRow(rig)).IsEqualTo(12);
        await Assert.That(Shows(list, rig.Root.FocusedElement!)).IsTrue();
        rig.Send(Key(Return));
        await Assert.That(activated).IsEqualTo(12);
        await Assert.That(dialog.IsOpen).IsTrue();
        float before = list.ScrollView.Offset.Y;
        rig.Send(Wheel(Center(list), -1));
        await Assert.That(list.ScrollView.Offset.Y).IsGreaterThan(before);
        rig.Send(Key(Escape));
        await Assert.That(dialog.IsOpen).IsFalse();
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(behind);
    }

    [Test]
    public async Task ADropdownInADialogClosesBeforeTheDialog()
    {
        using Rig rig = new();
        ComboBox combo = new() { Options = ["Easy", "Normal", "Hard"], SelectedIndex = 0 };
        Button ok = new("OK");
        int clicks = 0;
        ok.Clicked += _ => ++clicks;
        // OK first: the dropdown opens below, clear of it.
        Popup dialog = Modal(rig, ok, combo);

        Click(rig, combo);
        await Assert.That(combo.IsOpen).IsTrue();
        rig.Send(Key(Down), Key(Return));
        await Assert.That(combo.SelectedOption).IsEqualTo("Normal");
        await Assert.That(dialog.IsOpen).IsTrue();
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(combo);

        Click(rig, combo);
        rig.Send(Key(Escape));
        await Assert.That(combo.IsOpen).IsFalse();
        await Assert.That(dialog.IsOpen).IsTrue();

        foreach (Vector2 outside in new[] { Center(ok), _corner }) // in the dialog, and outside both
        {
            Click(rig, combo);
            await Assert.That(combo.IsOpen).IsTrue();
            ClickAt(rig, outside);
            await Assert.That(combo.IsOpen).IsFalse();
            await Assert.That(dialog.IsOpen).IsTrue();
        }
        await Assert.That(clicks).IsEqualTo(0); // the press was used up closing it
        rig.Send(Key(Escape));
        await Assert.That(dialog.IsOpen).IsFalse();
    }

    [Test]
    public async Task ADialogOpenedFromAMenuGivesFocusBackToWhatHadItBeforeTheMenu()
    {
        using Rig rig = new();
        Button page = rig.Add(new Button("Page"));
        page.Focus();
        ContextMenu menu = new();
        Dialog dialog = new("Delete it?", "Delete", "Keep");
        menu.Add("Delete", () => dialog.Open(rig.Root));
        menu.Open(page, new Vector2(200, 100));
        rig.Layout();
        rig.Send(Key(Return));
        await Assert.That(menu.IsOpen).IsFalse();
        await Assert.That(dialog.IsOpen).IsTrue();
        await Assert.That(rig.Root.FocusedElement is Button { Text: "Delete" }).IsTrue();
        rig.Send(Key(Return));
        await Assert.That(dialog.IsOpen).IsFalse();
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(page);
    }

    [Test]
    public async Task ADialogOverADialogGivesFocusBackToTheFirst()
    {
        using Rig rig = new();
        Button page = rig.Add(new Button("Page"));
        page.Focus();
        Button quit = new("Quit"), stay = new("Stay");
        Popup first = Modal(rig, stay, quit);
        Dialog second = new("Without saving?", "Yes", "No");
        quit.Clicked += _ => second.Open(rig.Root);
        Click(rig, quit);
        await Assert.That(second.IsOpen).IsTrue();
        // The first is behind now.
        ClickAt(rig, _corner);
        rig.Send(Key(Escape));
        await Assert.That(second.IsOpen).IsFalse();
        await Assert.That(first.IsOpen).IsTrue();
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(quit);
        rig.Send(Key(Escape));
        await Assert.That(first.IsOpen).IsFalse();
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(page);
    }

    [Test]
    public async Task MenusInADialogCloseFromTheInnermostAndLeaveTheDialog()
    {
        using Rig rig = new();
        Button sword = new("Sword") { Width = 200, Height = 60 };
        Popup dialog = Modal(rig, sword);
        int clicks = 0;
        sword.Clicked += _ => ++clicks;
        Menu send = new();
        send.Add("To the chest", () => { });
        ContextMenu menu = new();
        MenuItem more = menu.Add(new MenuItem("Send") { Submenu = send });
        sword.PointerDown += (_, e) =>
        {
            if (e.Button == PointerButton.Right)
            {
                menu.Open(sword, e.Position);
            }
        };
        Vector2 at = new(sword.Bounds.X + 10, sword.Bounds.Bottom - 10);
        void OpenBoth()
        {
            rig.Send(Motion(at), Button(at, true, 3), Button(at, false, 3));
            rig.Send(Key(Right));
        }
        OpenBoth();
        await Assert.That(menu.IsOpen && send.IsOpen).IsTrue();
        rig.Send(Key(Escape));
        await Assert.That(send.IsOpen).IsFalse();
        await Assert.That(menu.IsOpen).IsTrue();
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(more);
        rig.Send(Key(Escape));
        await Assert.That(menu.IsOpen).IsFalse();
        await Assert.That(dialog.IsOpen).IsTrue();
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(sword);

        // A press in the dialog outside them closes both, and is used up as it is over a page.
        OpenBoth();
        ClickAt(rig, new Vector2(sword.Bounds.X + 10, sword.Bounds.Y + 10));
        await Assert.That(menu.IsOpen || send.IsOpen).IsFalse();
        await Assert.That(dialog.IsOpen).IsTrue();
        await Assert.That(clicks).IsEqualTo(0);
        OpenBoth();
        ClickAt(rig, _corner);
        await Assert.That(menu.IsOpen || send.IsOpen).IsFalse();
        await Assert.That(dialog.IsOpen).IsTrue();
    }

    [Test]
    public async Task ADialogTallerThanTheWindowKeepsItsButtonsAndScrollsItsMessage()
    {
        using Rig rig = new();
        string message = string.Join(" ", Enumerable.Repeat("The old road is closed past the mill.", 80));
        Dialog dialog = new(message, "Accept", "Refuse");
        int answer = -2;
        dialog.Chosen += (_, choice) => answer = choice;
        dialog.Open(rig.Root);
        rig.Layout();
        await Assert.That(dialog.Bounds.Height).IsLessThanOrEqualTo(300f);
        UIElement accept = rig.Root.FocusedElement!;
        await Assert.That(accept is Button { Text: "Accept" }).IsTrue();
        await Assert.That(Shows(dialog, accept)).IsTrue();
        ScrollView view = Below(dialog).OfType<ScrollView>().First();
        await Assert.That(view.Bounds.Bottom).IsLessThanOrEqualTo(accept.Bounds.Top);
        // The wheel scrolls it, and so do the keys and the gamepad, which can't point at it.
        rig.Send(Wheel(Center(view), -1));
        float wheeled = view.Offset.Y;
        await Assert.That(wheeled).IsGreaterThan(0f);
        rig.Send(Pad(GamepadButton.DpadDown));
        await Assert.That(view.Offset.Y).IsGreaterThan(wheeled);
        rig.Send(Key(Up), Key(Up));
        await Assert.That(view.Offset.Y).IsEqualTo(0f);
        Click(rig, accept);
        await Assert.That(answer).IsEqualTo(0);

        // A short one has nothing to scroll.
        Dialog small = new("Rest here?", "Yes", "No");
        small.Open(rig.Root);
        rig.Layout();
        ScrollView shorter = Below(small).OfType<ScrollView>().First();
        await Assert.That(shorter.VerticalBar.Visibility).IsEqualTo(Visibility.Collapsed);
        await Assert.That(small.Bounds.Height).IsLessThan(150f);
    }

    private static IEnumerable<UIElement> Below(UIElement element) =>
        element.Children.SelectMany(child => Below(child).Prepend(child));

    // ---- Controls in scroll views ----

    [Test]
    public async Task ADropdownStaysByItsControlAsThePageScrolls()
    {
        using Rig rig = new();
        ComboBox combo = new() { Options = ["Low", "High"], SelectedIndex = 0 };
        ScrollView view = rig.Add(new ScrollView
        {
            Content = Stack(new UIElement { Height = 100 }, combo, new UIElement { Height = 600 }),
            Width = 300,
            Height = 200,
        });
        view.Offset = new Vector2(0, 60);
        rig.Layout();
        Click(rig, combo);
        await Assert.That(combo.Popup.Bounds.Top).IsEqualTo(combo.Bounds.Bottom);
        view.Offset = new Vector2(0, 80);
        rig.Layout();
        await Assert.That(combo.Popup.Bounds.Top).IsEqualTo(combo.Bounds.Bottom);
        await Assert.That(combo.IsOpen).IsTrue();
        // Any of it in view still counts.
        view.Offset = new Vector2(0, 100 + combo.Bounds.Height - 2);
        rig.Layout();
        await Assert.That(combo.IsOpen).IsTrue();
    }

    [Test]
    public async Task ADropdownClosesOnceItsControlIsOutOfView()
    {
        using Rig rig = new();
        ComboBox combo = new() { Options = ["Low", "High"], SelectedIndex = 0 };
        StackPanel tab = Stack(new UIElement { Height = 100 }, combo);
        ScrollView view = rig.Add(new ScrollView
        {
            Content = Stack(tab, new UIElement { Height = 900 }),
            Width = 300,
            Height = 200,
        });
        rig.Layout();
        Click(rig, combo);
        await Assert.That(combo.IsOpen).IsTrue();
        rig.Send(Wheel(new Vector2(280, 20), -5)); // over the page, beside the list
        await Assert.That(view.Offset.Y).IsEqualTo(240f);
        await Assert.That(combo.IsOpen).IsFalse();
        await Assert.That(combo.SelectedOption).IsEqualTo("Low");
        // The page stays there, though the control has focus again.
        rig.Layout();
        await Assert.That(view.Offset.Y).IsEqualTo(240f);
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(combo);
        // Opened from there, it's brought back into view.
        rig.Send(Key(Return));
        await Assert.That(combo.IsOpen).IsTrue();
        await Assert.That(Shows(view, combo)).IsTrue();
        await Assert.That(rig.Root.FocusedElement is ListItem).IsTrue();

        // Hidden, with the tab it's on, does the same.
        tab.Visibility = Visibility.Collapsed;
        rig.Layout();
        await Assert.That(combo.IsOpen).IsFalse();
        await Assert.That(rig.Root.FocusedElement).IsNull();
    }

    [Test]
    public async Task TheWheelOverAListScrollsItThenThePageAtItsEnd()
    {
        using Rig rig = new();
        ListBox list = Items(12);
        ScrollView view = rig.Add(new ScrollView
        {
            Content = Stack(list, new UIElement { Height = 600 }),
            Width = 300,
            Height = 200,
        });
        rig.Layout();
        Vector2 over = new(100, 50);
        rig.Send(Wheel(over, -1));
        await Assert.That(list.ScrollView.Offset.Y).IsGreaterThan(0f);
        await Assert.That(view.Offset.Y).IsEqualTo(0f);
        list.ScrollView.Offset = new Vector2(0, float.MaxValue);
        rig.Layout();
        rig.Send(Wheel(over, -1));
        await Assert.That(view.Offset.Y).IsEqualTo(view.WheelStep);
    }

    [Test]
    public async Task ALongListAsTallAsItsRowsInAScrollViewMakesOnlyTheRowsInView()
    {
        using Rig rig = new();
        ListBox list = Items(5000, null); // no height of its own: the page scrolls it
        ScrollView view = rig.Add(new ScrollView
        {
            Content = Stack(new Button("Above") { Height = 30 }, list, new Button("Below") { Height = 30 }),
            Width = 300,
            Height = 200,
        });
        rig.Layout();
        await Assert.That(list.RealizedCount).IsGreaterThan(5);
        await Assert.That(list.RealizedCount).IsLessThan(30);
        view.Offset = new Vector2(0, 40000);
        rig.Layout();
        await Assert.That(list.RealizedCount).IsLessThan(30);
        // The view is full of rows.
        foreach (float y in new[] { 5f, 100f, 180f })
        {
            UIElement? hit = rig.Root.HitTest(new Vector2(20, y));
            await Assert.That(hit is Label or ListItem).IsTrue().Because($"{hit?.GetType().Name} at {y}");
        }
        list.FocusItem(4999);
        rig.Layout();
        await Assert.That(FocusedRow(rig)).IsEqualTo(4999);
        await Assert.That(Shows(view, rig.Root.FocusedElement!)).IsTrue();
        rig.Send(Key(Up), Key(Up));
        await Assert.That(FocusedRow(rig)).IsEqualTo(4997);
        await Assert.That(Shows(view, rig.Root.FocusedElement!)).IsTrue();
    }

    [Test]
    public async Task TheWheelOverANumberFieldScrollsThePageUnlessItsFocused()
    {
        using Rig rig = new();
        NumberField number = new() { Value = 5, Step = 1 };
        ScrollView view = rig.Add(new ScrollView
        {
            Content = Stack(number, new UIElement { Height = 600 }),
            Width = 300,
            Height = 200,
        });
        rig.Send(Wheel(Center(number), -0.1f));
        await Assert.That(number.Value).IsEqualTo(5.0);
        await Assert.That(view.Offset.Y).IsGreaterThan(0f);
        view.Offset = Vector2.Zero;
        rig.Layout();
        Click(rig, number);
        rig.Send(Wheel(Center(number), 1));
        await Assert.That(number.Value).IsEqualTo(6.0);
        rig.Send(Wheel(Center(number), -1));
        await Assert.That(number.Value).IsEqualTo(5.0);
        await Assert.That(view.Offset.Y).IsEqualTo(0f);
    }

    [Test]
    public async Task DraggingASliderNeverScrollsThePage()
    {
        using Rig rig = new();
        Slider slider = new() { Width = 200 };
        ScrollView view = rig.Add(new ScrollView
        {
            Content = Stack(new UIElement { Height = 80 }, slider, new UIElement { Height = 600 }),
            Width = 300,
            Height = 200,
        });
        view.Offset = new Vector2(0, 20);
        rig.Layout();
        Vector2 at = Center(slider);
        rig.Send(Motion(at), Button(at, true));
        // Out of the slider, and out of the view.
        rig.Send(Motion(new Vector2(at.X + 50, 290)), Motion(new Vector2(390, 290)));
        await Assert.That(slider.Value).IsEqualTo(1f);
        await Assert.That(view.Offset.Y).IsEqualTo(20f);
        rig.Send(Button(new Vector2(390, 290), false), Motion(at));
        await Assert.That(slider.Value).IsEqualTo(1f); // let go
    }

    [Test]
    public async Task FocusScrollsIntoViewThroughNestedScrollViews()
    {
        using Rig rig = new();
        (ScrollView inner, Button[] buttons) = Page(150, 20);
        (ScrollView second, Button[] others) = Page(150, 20);
        ScrollView outer = rig.Add(new ScrollView
        {
            Content = Stack(new UIElement { Height = 170 }, inner, new UIElement { Height = 100 }, second, new UIElement { Height = 900 }),
            Width = 300,
            Height = 200,
        });
        rig.Layout();
        Button[] order = [.. buttons, .. others];
        order[0].Focus();
        rig.Layout();
        for (int i = 1; i < order.Length; ++i)
        {
            rig.Send(Key(Tab));
            await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(order[i]);
            await Assert.That(Shows(outer, order[i])).IsTrue().Because($"button {i} by Tab in the outer view");
            await Assert.That(Shows(i < 20 ? inner : second, order[i])).IsTrue().Because($"button {i} by Tab in the inner view");
        }
        for (int i = order.Length - 2; i >= 0; --i)
        {
            rig.Send(Pad(GamepadButton.DpadUp));
            await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(order[i]);
            await Assert.That(Shows(outer, order[i])).IsTrue().Because($"button {i} by D-pad in the outer view");
        }
        // Focused from code, far down a view that's itself out of sight.
        outer.Offset = Vector2.Zero;
        rig.Layout();
        others[^1].Focus();
        rig.Layout();
        await Assert.That(Shows(outer, others[^1])).IsTrue();
        await Assert.That(Shows(second, others[^1])).IsTrue();
    }

    // ---- Lists whose rows come and go ----

    private static TreeView Tree(List<ulong> nodes) => new()
    {
        Height = 120,
        CanDrag = true,
        ChildrenOf = node => node is null ? nodes : [],
        BindRow = row => row.Text = $"Node {row.Node}",
    };

    [Test]
    public async Task ScrollingARowBeingRenamedAwayKeepsTheRename()
    {
        using Rig rig = new();
        TreeView tree = rig.Add(Tree([.. Enumerable.Range(1, 100).Select(i => (ulong)i)]));
        tree.Refresh();
        rig.Layout();
        List<string> renamed = [];
        tree.Renamed += (_, node, text) => renamed.Add($"{node}={text}");
        tree.BeginRename(2);
        rig.Type("Mill");
        rig.Send(Wheel(Center(tree), -30));
        await Assert.That(renamed.Count).IsEqualTo(0);
        await Assert.That(rig.Root.FocusedElement is TextField { Text: "Mill" }).IsTrue();
        // No other row shows the field.
        await Assert.That(Below(tree).OfType<TreeRow>().Count(row => row.IsRenaming)).IsEqualTo(1);
        rig.Type("er"); // typing brings it back
        rig.Send(Key(Return));
        await Assert.That(string.Join(",", renamed)).IsEqualTo("2=Miller");
        await Assert.That(tree.RowOf(2)!.IsRenaming).IsFalse();
        await Assert.That(FocusedRow(rig)).IsEqualTo(1);
    }

    [Test]
    public async Task ATreeChangingAroundARenameEndsItWithoutRenamingAnother()
    {
        using Rig rig = new();
        List<ulong> nodes = [1, 2, 3, 4];
        TreeView tree = rig.Add(Tree(nodes));
        tree.Refresh();
        rig.Layout();
        List<string> renamed = [];
        tree.Renamed += (_, node, text) => renamed.Add($"{node}={text}");
        tree.BeginRename(3);
        rig.Type("Inn");
        nodes.Remove(1); // the rows below move up one
        tree.Refresh();
        rig.Layout();
        await Assert.That(Below(tree).OfType<TreeRow>().Any(row => row.IsRenaming)).IsFalse();
        await Assert.That(renamed.Count).IsEqualTo(0);
        await Assert.That(tree.RowOf(4)!.Text).IsEqualTo("Node 4");
        // The node itself going ends it too.
        tree.BeginRename(4);
        rig.Type("Inn");
        nodes.Remove(4);
        tree.Refresh();
        rig.Layout();
        await Assert.That(Below(tree).OfType<TreeRow>().Any(row => row.IsRenaming)).IsFalse();
        await Assert.That(tree.RowCount).IsEqualTo(2);
    }

    [Test]
    public async Task AListLosingItsFocusedRowFocusesItsLast()
    {
        using Rig rig = new();
        Button above = rig.Add(new Button("Above"));
        ListBox list = rig.Add(Items(10));
        list.FocusItem(9);
        list.ItemCount = 9; // the last potion drunk
        rig.Layout();
        await Assert.That(FocusedRow(rig)).IsEqualTo(8);
        rig.Send(Key(Up));
        await Assert.That(FocusedRow(rig)).IsEqualTo(7);
        list.ItemCount = 5; // several at once
        rig.Layout();
        await Assert.That(FocusedRow(rig)).IsEqualTo(4);
        list.ItemCount = 0;
        rig.Layout();
        await Assert.That(rig.Root.FocusedElement).IsNull();
        rig.Send(Key(Down)); // focus starts over
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(above);
        // Without the focus, a shrinking list doesn't take it.
        list.ItemCount = 10;
        rig.Layout();
        list.ItemCount = 3;
        rig.Layout();
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(above);
    }

    [Test]
    public async Task ADragInATreeOutlivesItsRowButNotItsNode()
    {
        using Rig rig = new();
        List<ulong> nodes = [1, 2, 3, 4];
        TreeView tree = rig.Add(Tree(nodes));
        tree.Refresh();
        rig.Layout();
        List<string> drops = [];
        tree.Dropped += (_, drop) => drops.Add($"{drop.Node} on {drop.Target}");
        Vector2 last = Center(tree.RowOf(4)!.Parent!), first = Center(tree.RowOf(1)!.Parent!);
        rig.Send(Motion(last), Button(last, true), Motion(first));
        await Assert.That(tree.ShowsDrop).IsTrue();
        // Another node goes, and the row pressed with it (it was the last): the drag goes on.
        nodes.Remove(2);
        tree.Refresh();
        rig.Layout();
        rig.Send(Motion(first), Button(first, false));
        await Assert.That(string.Join(",", drops)).IsEqualTo("4 on 1");
        // The node itself goes: nothing's dropped, and nothing's left dragging.
        last = Center(tree.RowOf(4)!.Parent!);
        rig.Send(Motion(last), Button(last, true), Motion(first));
        await Assert.That(tree.ShowsDrop).IsTrue();
        nodes.Remove(4);
        tree.Refresh();
        rig.Layout();
        rig.Send(Motion(first + Vector2.One));
        await Assert.That(tree.ShowsDrop).IsFalse();
        rig.Send(Button(first, false), Motion(first));
        await Assert.That(tree.ShowsDrop).IsFalse();
        // Gone between the press and the drag, its button released elsewhere.
        last = Center(tree.RowOf(3)!.Parent!);
        rig.Send(Motion(last), Button(last, true));
        nodes.Remove(1);
        tree.Refresh();
        rig.Layout();
        rig.Send(Motion(_corner), Button(_corner, false), Motion(last), Motion(first));
        await Assert.That(tree.ShowsDrop).IsFalse();
        await Assert.That(drops.Count).IsEqualTo(1);
    }

    // ---- Popups whose control goes away ----

    [Test]
    public async Task APopupClosesWithTheControlItOpenedBeside()
    {
        using Rig rig = new();
        ComboBox combo = new() { Options = ["A", "B"] };
        Button help = new("Help"), next = new("Next");
        StackPanel group = Stack(combo, help);
        rig.Add(group);
        rig.Add(next);
        Click(rig, combo);
        await Assert.That(combo.IsOpen).IsTrue();
        rig.Panel.Remove(group);
        rig.Layout();
        await Assert.That(combo.IsOpen).IsFalse();
        await Assert.That(rig.Root.Popups.Count).IsEqualTo(0);

        // A game's own popup, and what was opened from inside it.
        rig.Add(group);
        ComboBox inside = new() { Options = ["C", "D"] };
        Popup popup = new() { Anchor = help, Content = inside };
        int closed = 0;
        popup.Closed += _ => ++closed;
        popup.Open();
        rig.Layout();
        Click(rig, inside);
        await Assert.That(rig.Root.Popups.Count).IsEqualTo(2);
        rig.Panel.Remove(group);
        rig.Layout();
        await Assert.That(rig.Root.Popups.Count).IsEqualTo(0);
        await Assert.That(closed).IsEqualTo(1);
        rig.Send(Key(Down));
        await Assert.That(rig.Root.FocusedElement).IsSameReferenceAs(next);

        // Replacing the page does the same.
        rig.Add(group);
        popup.Open();
        rig.Root.Content = null;
        rig.Layout();
        await Assert.That(popup.IsOpen).IsFalse();
    }

    // ---- Tooltips ----

    [Test]
    public async Task ARowsTooltipIsItsOwnAfterScrolling()
    {
        using Rig rig = new();
        double time = 0;
        rig.Root.TestClock = () => time;
        ListBox list = rig.Add(Items(200));
        void Rest(Vector2 at)
        {
            rig.Send(Motion(at));
            time += 1;
            rig.Layout();
        }
        Vector2 at = new(25, 50);
        int shown = 0;
        for (int i = 0; i < 12; ++i)
        {
            Rest(at + new Vector2(i % 2, 0));
            // Between two rows' labels there's none, their tooltip being the labels'.
            if (rig.Root.HitTest(at) is Label under)
            {
                await Assert.That(rig.Root.ShownToolTip).IsEqualTo(under.Text.Replace("Item", "About")).Because($"scroll {i}");
                ++shown;
            }
            rig.Send(Wheel(at, -1));
            await Assert.That(rig.Root.ShownToolTip).IsNull();
        }
        await Assert.That(shown).IsGreaterThan(5);
    }

    [Test]
    public async Task TooltipsShowInDialogsAndGoWithThem()
    {
        using Rig rig = new();
        double time = 0;
        rig.Root.TestClock = () => time;
        rig.Add(new Button("Behind") { ToolTip = "Behind" });
        Button equip = new("Equip") { ToolTip = "Wear it now" };
        Popup dialog = Modal(rig, equip);
        rig.Send(Motion(Center(equip)));
        time += 1;
        rig.Layout();
        await Assert.That(rig.Root.ShownToolTip).IsEqualTo("Wear it now");
        rig.Send(Key(Escape));
        await Assert.That(dialog.IsOpen).IsFalse();
        await Assert.That(rig.Root.ShownToolTip).IsNull();
    }
}
