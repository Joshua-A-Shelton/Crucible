using System.Numerics;
using System.Text;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Render;
using Crucible.Scenes;

namespace Crucible.Tests;

// Transforms and cameras (ADR 0050) from C#: the C++-declared components
// work like C# ones, scenes save them, and world matrices update on demand.

public class TransformTests
{
    private static readonly AssetId _sceneId = AssetId.Parse("0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d");

    [Test]
    public async Task UpdatingPlacesChildrenUnderTheirParents()
    {
        using World world = new();
        Entity parent = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<WorldTransform>());
        world.Set(parent, LocalTransform.Identity with { Position = new Vector3(0, 10, 0), Scale = new Vector3(2) });
        Entity child = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<WorldTransform>());
        world.Set(child, LocalTransform.Identity with { Position = new Vector3(1, 0, 0) });
        world.SetParent(child, parent);

        world.UpdateWorldTransforms();

        // System.Numerics uses row vectors too: the translation is row 4.
        Matrix4x4 placed = world.Read<WorldTransform>(child).Matrix;
        await Assert.That(placed.Translation).IsEqualTo(new Vector3(2, 10, 0));
        await Assert.That(placed.M11).IsEqualTo(2f);

        // Fresh on demand, without storing it.
        world.Get<LocalTransform>(parent).Position = new Vector3(0, 20, 0);
        await Assert.That(world.ComputeWorldTransform(child).Translation).IsEqualTo(new Vector3(2, 20, 0));
        await Assert.That(world.Read<WorldTransform>(child).Matrix.Translation).IsEqualTo(new Vector3(2, 10, 0));
    }

    [Test]
    public async Task TeleportsPutEntitiesInTheWorld()
    {
        using World world = new();
        Entity parent = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<WorldTransform>());
        world.Set(parent, LocalTransform.Identity with { Position = new Vector3(0, 10, 0), Scale = new Vector3(2) });
        Entity child = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<WorldTransform>());
        world.Set(child, LocalTransform.Identity);
        world.SetParent(child, parent);
        Entity flat = world.CreateEntity(Components.Of<Transform2D>(), Components.Of<WorldTransform>());
        world.Set(flat, new Transform2D { Scale = Vector2.One, Depth = 4, Angle = 1 });

        Transforms.Teleport(world, child, new Vector3(4, 0, 0));
        await Assert.That(world.Read<LocalTransform>(child).Position).IsEqualTo(new Vector3(2, -5, 0));
        Quaternion back = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        Transforms.Teleport(world, child, Vector3.Zero, back);
        await Assert.That(MathF.Abs(Quaternion.Dot(world.Read<LocalTransform>(child).Rotation, back))).IsGreaterThan(0.9999f);
        Transforms.Teleport(world, flat, new Vector2(3, 5));
        await Assert.That(world.Read<Transform2D>(flat)).IsEqualTo(new Transform2D { Position = new(3, 5), Scale = Vector2.One, Depth = 4, Angle = 1 });
        Transforms.Teleport(world, flat, Vector2.Zero, 0.5f);
        await Assert.That(world.Read<Transform2D>(flat).Angle).IsEqualTo(0.5f).Within(0.0001f);

        await Assert.That(() => Transforms.Teleport(world, flat, Vector3.Zero)).Throws<InvalidOperationException>();
        await Assert.That(() => Transforms.Teleport(world, child, Vector2.Zero)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task WorldTimePassesOnlyWhileTheGamePlays()
    {
        // The wind and materials' time go by it (ADR 0183): the game's schedule has it, the editor's own hasn't.
        EngineComponents.Register();
        ScheduleBuilder game = ScheduleBuilder.CreateDefault(), editor = ScheduleBuilder.CreateDefault();
        game.IncludeGameplaySystems = true;
        await Assert.That(game.Build().Systems.Any(system => system.Name == "Render.WorldTime")).IsTrue();
        await Assert.That(editor.Build().Systems.Any(system => system.Name == "Render.WorldTime")).IsFalse();
    }

    [Test]
    public async Task ScenesSaveTransformsAndCamerasButNotWorldMatrices()
    {
        using World world = new();
        Entity camera = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<WorldTransform>(),
            Components.Of<Camera>());
        world.Set(camera, LocalTransform.Identity with { Position = new Vector3(0, 2, -5) });
        world.Set(camera, new Camera
        {
            Projection = CameraProjection.Orthographic,
            FieldOfViewY = 1,
            OrthographicHeight = 12,
            NearPlane = 0.5f,
            FarPlane = 50,
            Priority = 3,
        });
        world.UpdateWorldTransforms();

        byte[] json = Scene.Save(world, _sceneId);
        string text = Encoding.UTF8.GetString(json);
        await Assert.That(text).Contains("Crucible.Render.Camera");
        await Assert.That(text).DoesNotContain("WorldTransform");

        using World loaded = new();
        SceneLoad load = Scene.Load(loaded, json);
        Entity root = load.Roots.Single();
        await Assert.That(loaded.Read<LocalTransform>(root).Position).IsEqualTo(new Vector3(0, 2, -5));
        Camera read = loaded.Read<Camera>(root);
        await Assert.That(read.Projection).IsEqualTo(CameraProjection.Orthographic);
        await Assert.That(read.OrthographicHeight).IsEqualTo(12f);
        await Assert.That(read.Priority).IsEqualTo(3);
    }

    [Test]
    public async Task ScenesSaveLights()
    {
        using World world = new();
        Entity lamp = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<SpotLight>());
        world.Set(lamp, LocalTransform.Identity);
        world.Set(lamp, new SpotLight
        {
            Color = new Vector3(1, 0.5f, 0.25f),
            Intensity = 4,
            Range = 6,
            InnerConeAngle = 0.3f,
            OuterConeAngle = 0.6f,
            CastsShadows = true,
        });
        Entity sun = world.CreateEntity(Components.Of<LocalTransform>(), Components.Of<DirectionalLight>());
        world.Set(sun, LocalTransform.Identity);
        world.Set(sun, new DirectionalLight { Color = Vector3.One, Intensity = 1, CastsShadows = true, ShadowDistance = 60 });
        Entity sky = world.CreateEntity(Components.Of<AmbientLight>());
        world.Set(sky, new AmbientLight { SkyColor = new Vector3(0.4f, 0.5f, 0.7f), GroundColor = new Vector3(0.2f), Intensity = 1 });
        Entity backdrop = world.CreateEntity(Components.Of<Sky>());
        world.Set(backdrop, new Sky { ZenithColor = new Vector3(0, 0, 1), HorizonColor = new Vector3(0.8f), Intensity = 1, SunSize = 0.05f, SunIntensity = 8 });

        using World loaded = new();
        SceneLoad load = Scene.Load(loaded, Scene.Save(world, _sceneId));
        Entity spot = load.Roots.Single(root => loaded.Has(root, Components.Of<SpotLight>()));
        await Assert.That(loaded.Read<SpotLight>(spot).OuterConeAngle).IsEqualTo(0.6f);
        await Assert.That(loaded.Read<SpotLight>(spot).CastsShadows).IsTrue();
        Entity directional = load.Roots.Single(root => loaded.Has(root, Components.Of<DirectionalLight>()));
        await Assert.That(loaded.Read<DirectionalLight>(directional).CastsShadows).IsTrue();
        await Assert.That(loaded.Read<DirectionalLight>(directional).ShadowDistance).IsEqualTo(60f);
        Entity ambient = load.Roots.Single(root => loaded.Has(root, Components.Of<AmbientLight>()));
        await Assert.That(loaded.Read<AmbientLight>(ambient).SkyColor).IsEqualTo(new Vector3(0.4f, 0.5f, 0.7f));
        Entity drawn = load.Roots.Single(root => loaded.Has(root, Components.Of<Sky>()));
        await Assert.That(loaded.Read<Sky>(drawn).SunIntensity).IsEqualTo(8f);
    }
}
