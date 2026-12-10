using System.Text.Json.Nodes;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Serialization;

namespace Crucible.Editor.Tests;

// Required components and held fields (ADR 0157), on components of the
// test's own: the inspector's side runs in launcher.jit.character-controller.

public enum RequiredTestMode
{
    Free,
    Held,
}

[Component, Serialized]
public partial struct RequiredTestBody
{
    public RequiredTestMode Mode;
    [ShownWhen("Mode", RequiredTestMode.Free)] public float Weight;
}

[Component, Serialized]
public partial struct RequiredTestShape
{
    public float Size;
}

[Component, Serialized]
[RequiresComponents(typeof(RequiredTestBody), typeof(RequiredTestShape))]
[HoldsField(typeof(RequiredTestBody), "Mode", RequiredTestMode.Held)]
public partial struct RequiredTestDriver
{
    public float Speed;
}

// A shell each, so not beside DockingTests' shells (one render schedule).
[NotInParallel("text")]
public class RequiredComponentsTests
{
    private const string Body = "Crucible.Editor.Tests.RequiredTestBody";
    private const string Shape = "Crucible.Editor.Tests.RequiredTestShape";
    private const string Driver = "Crucible.Editor.Tests.RequiredTestDriver";

    [Before(Class)]
    public static void Register() => new Crucible.Generated.ComponentRegistration().Register();

    private sealed class Rig : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "crucible-required-" + Guid.NewGuid().ToString("N"));
        public readonly World World = new();
        public readonly Shell Shell;

        public Rig()
        {
            Directory.CreateDirectory(_folder);
            Shell = new Shell(new FrameContext { World = World }, Path.Combine(_folder, "editor.json"));
        }

        public void Dispose()
        {
            Shell.Shutdown();
            World.Dispose();
            Directory.Delete(_folder, true);
        }
    }

    [Test]
    public async Task RequiredComponentsAreAddedAndCantBeRemoved()
    {
        using Rig rig = new();
        Entity entity = rig.Shell.CreateEmpty(Entity.Null);
        int steps = rig.Shell.History.UndoCount;
        rig.Shell.AddComponent(entity, Driver);
        await Assert.That(rig.World.Has(entity, Components.Of<RequiredTestBody>())).IsTrue();
        await Assert.That(rig.World.Has(entity, Components.Of<RequiredTestShape>())).IsTrue();
        await Assert.That(rig.Shell.History.UndoCount).IsEqualTo(steps + 1);
        await Assert.That(string.Join(",", rig.Shell.RequirersOf(entity, typeof(RequiredTestShape)))).IsEqualTo("RequiredTestDriver");
        await Assert.That(rig.Shell.RequirersOf(entity, typeof(RequiredTestDriver)).Count).IsEqualTo(0);
        await Assert.That(rig.Shell.WarningsOf(entity, typeof(RequiredTestDriver)).Count).IsEqualTo(0);

        // Removed anyway (by code; the inspector's menu won't): the driver says what it misses.
        rig.World.Remove(entity, Components.Of<RequiredTestShape>());
        await Assert.That(string.Join(",", rig.Shell.WarningsOf(entity, typeof(RequiredTestDriver))))
            .IsEqualTo("Needs a RequiredTestShape, which it requires");

        // Undone in one step, all three go.
        rig.Shell.AddComponent(entity, Shape);
        rig.Shell.Undo();
        rig.Shell.Undo();
        await Assert.That(rig.World.Has(entity, Components.Of<RequiredTestDriver>())).IsFalse();
        await Assert.That(rig.World.Has(entity, Components.Of<RequiredTestBody>())).IsFalse();
    }

    [Test]
    public async Task AHeldFieldStaysAtItsValue()
    {
        using Rig rig = new();
        Entity entity = rig.Shell.CreateEmpty(Entity.Null);
        // A body of its own, Free, is set to the held value when the driver comes.
        rig.Shell.SetComponent(entity, Body, new JsonObject { ["Mode"] = "Free", ["Weight"] = 3 }, "Add Component");
        rig.Shell.AddComponent(entity, Driver);
        await Assert.That(rig.World.Get<RequiredTestBody>(entity).Mode).IsEqualTo(RequiredTestMode.Held);
        await Assert.That(rig.World.Get<RequiredTestBody>(entity).Weight).IsEqualTo(3f);
        (string Field, JsonNode? Value, string Holder) held = rig.Shell.HeldOf(entity, typeof(RequiredTestBody)).Single();
        await Assert.That($"{held.Field}={held.Value?.ToJsonString()} by {held.Holder}").IsEqualTo("Mode=\"Held\" by RequiredTestDriver");
        // Its Weight is shown only while Free.
        SerializedField weight = RequiredTestBody.SerializedFields.Single(field => field.Name == "Weight");
        await Assert.That(weight.ShownFor(JsonValue.Create("Held"))).IsFalse();
        await Assert.That(weight.ShownFor(JsonValue.Create("Free"))).IsTrue();
    }
}
