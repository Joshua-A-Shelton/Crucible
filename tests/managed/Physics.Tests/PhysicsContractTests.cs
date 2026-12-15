using System.Numerics;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Physics;

namespace Crucible.Tests.PhysicsPlugin;

// The Physics plugin from C# (ADR 0075, 0156): its gameplay systems join a
// schedule only when asked, its queries answer through the bindings, and
// its components save.
public class PhysicsContractTests
{
    [Before(Class)]
    public static void Register() => PluginSetup.Start();

    private static string[] Names(ScheduleBuilder builder) => [.. builder.Build().Systems.Select(system => system.Name)];

    [Test]
    public async Task GameplaySystemsJoinOnlyWhenAsked()
    {
        ScheduleBuilder editor = ScheduleBuilder.CreateDefault();
        await Assert.That(Names(editor)).DoesNotContain("Physics.Step");
        ScheduleBuilder game = ScheduleBuilder.CreateDefault();
        game.IncludeGameplaySystems = true;
        string[] names = Names(game);
        await Assert.That(names).Contains("Physics.Sync");
        await Assert.That(names).Contains("Physics.Step");
        await Assert.That(names).Contains("Physics.WriteBack");
        await Assert.That(names).Contains("Audio.Update");
    }

    [Test]
    public async Task ItsQueriesAnswerThroughTheBindings()
    {
        using World world = new();
        RayHit hit = Crucible.Physics.Api.Raycast(world.Handle, Vector3.Zero, Vector3.UnitZ, 100, QueryFilter.Default);
        await Assert.That(hit.Hit).IsFalse();
    }

    [Test]
    public async Task ABodyStartsOnTheDefaultLayerCollidingWithEverything()
    {
        RigidBody body = new();
        await Assert.That(body.Kind).IsEqualTo(BodyKind.Dynamic);
        await Assert.That(body.Layers).IsEqualTo(1u);
        await Assert.That(body.Mask).IsEqualTo(uint.MaxValue);
        // Added in the editor (an empty object read), it gets the same.
        RigidBody added = Crucible.Serialization.Json.Deserialize<RigidBody>("{}");
        await Assert.That(added.Mask).IsEqualTo(uint.MaxValue);
    }

    [Test]
    public async Task LayerMasksAreMarkedForTheInspector()
    {
        Crucible.Serialization.SerializedField[] fields = [.. RigidBody.SerializedFields];
        await Assert.That(fields.Single(field => field.Name == "Layers").IsLayers).IsTrue();
        await Assert.That(fields.Single(field => field.Name == "Mask").IsLayers).IsTrue();
        await Assert.That(fields.Single(field => field.Name == "Mass").IsLayers).IsFalse();
    }

    [Test]
    public async Task ItsComponentsSave()
    {
        await Assert.That(SavedComponents.Find("Crucible.Physics.RigidBody")).IsNotNull();
        foreach (string kind in (string[])["Box", "Sphere", "Capsule", "Convex", "Mesh"])
        {
            await Assert.That(SavedComponents.Find($"Crucible.Physics.{kind}Collider")).IsNotNull();
        }
        await Assert.That(SavedComponents.Find("Crucible.Physics.Joint")).IsNotNull();
        await Assert.That(SavedComponents.Find("Crucible.Physics.CharacterController")).IsNotNull();
    }

    [Test]
    public async Task ItsComponentsCarryPickerHintsFromItsHeader()
    {
        // The binding generator's CRUCIBLE_HINT_ASSET and friends, through the C# mirrors.
        Crucible.Serialization.SerializedField[] collider = [.. MeshCollider.SerializedFields];
        await Assert.That(string.Join(",", collider.Single(field => field.Name == "Mesh").AssetKinds)).IsEqualTo(".crmesh");
        await Assert.That(collider.Single(field => field.Name == "MeshIndex").MeshOf).IsEqualTo("Mesh");
        Crucible.Serialization.SerializedField other = Joint.SerializedFields.Single(field => field.Name == "Other");
        await Assert.That(string.Join(",", other.EntityComponents)).IsEqualTo("Crucible.Physics.RigidBody");
        // ADR 0157's: a RigidBody's mass shown only when it's Dynamic; a
        // controller requiring its body and capsule, holding the body Kinematic.
        Crucible.Serialization.SerializedField mass = RigidBody.SerializedFields.Single(field => field.Name == "Mass");
        await Assert.That(mass.ShownWhen).IsEqualTo("Kind");
        await Assert.That(string.Join(",", mass.ShownWhenValues)).IsEqualTo("Dynamic");
        await Assert.That(mass.ShownFor(System.Text.Json.Nodes.JsonValue.Create("Kinematic"))).IsFalse();
        // A trigger makes no contacts, so its friction and restitution are hidden (the owner, 2026-12-12).
        foreach (Crucible.Serialization.SerializedField[] fields in (Crucible.Serialization.SerializedField[][])
                 [[.. BoxCollider.SerializedFields], [.. SphereCollider.SerializedFields], [.. CapsuleCollider.SerializedFields],
                  [.. ConvexCollider.SerializedFields], [.. MeshCollider.SerializedFields]])
        {
            foreach (string name in (string[])["Friction", "Restitution"])
            {
                Crucible.Serialization.SerializedField field = fields.Single(each => each.Name == name);
                await Assert.That(field.ShownWhen).IsEqualTo("IsTrigger");
                await Assert.That(field.ShownFor(System.Text.Json.Nodes.JsonValue.Create(true))).IsFalse();
                await Assert.That(field.ShownFor(System.Text.Json.Nodes.JsonValue.Create(false))).IsTrue();
            }
        }
        // A C++ bool's comment reaches its C# property, the member that's saved and inspected.
        await Assert.That(BoxCollider.SerializedFields.Single(field => field.Name == "IsTrigger").Tooltip)
            .IsEqualTo("Reports contacts but doesn't collide");
        await Assert.That(Joint.SerializedFields.Single(field => field.Name == "Broken").Tooltip)
            .IsEqualTo("Set when it broke; clear it to join again");
        Type[] required = [.. typeof(CharacterController).GetCustomAttributes(typeof(RequiresComponentsAttribute), false)
            .Cast<RequiresComponentsAttribute>().Single().Components];
        await Assert.That(required.SequenceEqual([typeof(RigidBody), typeof(CapsuleCollider)])).IsTrue();
        HoldsFieldAttribute holds = typeof(CharacterController).GetCustomAttributes(typeof(HoldsFieldAttribute), false)
            .Cast<HoldsFieldAttribute>().Single();
        await Assert.That($"{holds.Component.Name}.{holds.Field}={holds.Value}").IsEqualTo("RigidBody.Kind=Kinematic");
    }
}
