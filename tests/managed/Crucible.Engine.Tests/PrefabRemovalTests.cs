using System.Text;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Scenes;

namespace Crucible.Tests;

// Instances that remove their prefab's entities, and nested instances'
// marks (ADR 0150), under JIT and NativeAOT.
public class PrefabRemovalTests
{
    private static readonly AssetId _sceneId = AssetId.Parse("1c4d1a3e-5f6b-4a7c-8d9e-0f1a2b3c4d5e");
    private static readonly AssetId _door = AssetId.Parse("d1000000-0000-4000-8000-000000000001");
    private static readonly AssetId _house = AssetId.Parse("41000000-0000-4000-8000-000000000002");

    [Before(Class)]
    public static void Register() => new Crucible.Generated.ComponentRegistration().Register();

    private static string Text(byte[] json) => Encoding.UTF8.GetString(json);

    private static Entity[] Children(World world, Entity entity)
    {
        Entity[] children = new Entity[16];
        return children[..world.ChildrenOf(entity, children)];
    }

    private static PrefabLibrary Library(Dictionary<AssetId, byte[]> files) => new(id => files.GetValueOrDefault(id));

    // A door: a frame with a handle that follows it; without the handle if asked.
    private static byte[] DoorPrefab(bool handle = true)
    {
        using World world = new();
        Entity frame = world.CreateEntity();
        world.Set(frame, new SceneHealth { Value = 10 });
        world.Set(frame, new SceneEntityId { Value = 0x0d00 });
        if (handle)
        {
            Entity knob = world.CreateEntity();
            world.Set(knob, new SceneFollow { Target = frame, Distance = 0.5f });
            world.Set(knob, new SceneEntityId { Value = 0x0d01 });
            world.SetParent(knob, frame);
        }
        return Prefab.Save(world, frame, _door);
    }

    // A house: a root holding two doors.
    private static byte[] HousePrefab(Dictionary<AssetId, byte[]> files)
    {
        using World world = new();
        Entity house = world.CreateEntity();
        world.Set(house, new SceneEntityId { Value = 0x4000 });
        Prefab.Instantiate(world, _door, Library(files), house);
        Prefab.Instantiate(world, _door, Library(files), house);
        return Prefab.Save(world, house, _house, Library(files));
    }

    private static Dictionary<AssetId, byte[]> Sample()
    {
        Dictionary<AssetId, byte[]> files = new() { [_door] = DoorPrefab() };
        files[_house] = HousePrefab(files);
        return files;
    }

    [Test]
    public async Task AnInstanceSavesThePrefabsEntitiesItRemoved()
    {
        Dictionary<AssetId, byte[]> files = Sample();
        PrefabLibrary library = Library(files);
        using World world = new();
        Entity door = Prefab.Instantiate(world, _door, library);
        Entity handle = Children(world, door)[0];
        ulong handleId = world.Read<SceneEntityId>(handle).Value;
        world.Destroy(handle);
        byte[] scene = Scene.Save(world, _sceneId, library);
        await Assert.That(Text(scene)).Contains($"\"Removed\": [\n        \"{handleId:x16}\"");

        using World loaded = new();
        Entity root = Scene.Load(loaded, scene, prefabs: library).Roots.Single();
        await Assert.That(Children(loaded, root).Length).IsEqualTo(0);
        await Assert.That(Text(Scene.Save(loaded, _sceneId, library))).IsEqualTo(Text(scene));
    }

    [Test]
    public async Task ARemovedEntityTakesWhatIsUnderIt()
    {
        Dictionary<AssetId, byte[]> files = Sample();
        PrefabLibrary library = Library(files);
        using World world = new();
        Entity house = Prefab.Instantiate(world, _house, library);
        Entity front = Children(world, house)[0];
        ulong frontId = world.Read<SceneEntityId>(front).Value;
        ulong handleId = world.Read<SceneEntityId>(Children(world, front)[0]).Value;
        world.Destroy(front);
        string json = Text(Scene.Save(world, _sceneId, library));
        await Assert.That(json).Contains(frontId.ToString("x16"));
        await Assert.That(json).DoesNotContain(handleId.ToString("x16")); // gone with the door

        using World loaded = new();
        Entity root = Scene.Load(loaded, Encoding.UTF8.GetBytes(json), prefabs: library).Roots.Single();
        Entity[] doors = Children(loaded, root);
        await Assert.That(doors.Length).IsEqualTo(1);
        await Assert.That(Children(loaded, doors[0]).Length).IsEqualTo(1);
    }

    [Test]
    public async Task WhatThePrefabNoLongerHasIsDroppedOrMovedToTheRoot()
    {
        Dictionary<AssetId, byte[]> files = Sample();
        using World world = new();
        Entity door = Prefab.Instantiate(world, _door, Library(files));
        Entity handle = Children(world, door)[0];
        world.Get<SceneFollow>(handle).Distance = 2;
        Entity knocker = world.CreateEntity();
        world.Set(knocker, new SceneHealth { Value = 5 });
        world.SetParent(knocker, handle);
        byte[] scene = Scene.Save(world, _sceneId, Library(files));

        // The door loses its handle: the override goes, the knocker moves to the door.
        files[_door] = DoorPrefab(handle: false);
        using World loaded = new();
        Entity root = Scene.Load(loaded, scene, prefabs: Library(files)).Roots.Single();
        Entity[] children = Children(loaded, root);
        await Assert.That(children.Length).IsEqualTo(1);
        await Assert.That(loaded.Read<SceneHealth>(children[0]).Value).IsEqualTo(5);
        string json = Text(Scene.Save(loaded, _sceneId, Library(files)));
        await Assert.That(json).DoesNotContain("Overrides");
        await Assert.That(json).Contains("AddedChildren");

        // A removal of the handle goes too.
        files[_door] = DoorPrefab();
        using World removing = new();
        Entity again = Prefab.Instantiate(removing, _door, Library(files));
        removing.Destroy(Children(removing, again)[0]);
        byte[] removed = Scene.Save(removing, _sceneId, Library(files));
        files[_door] = DoorPrefab(handle: false);
        using World reloaded = new();
        Scene.Load(reloaded, removed, prefabs: Library(files));
        await Assert.That(Text(Scene.Save(reloaded, _sceneId, Library(files)))).DoesNotContain("Removed");
    }

    [Test]
    public async Task NestedInstancesAreMarkedInsideTheirOuterOne()
    {
        Dictionary<AssetId, byte[]> files = Sample();
        using World world = new();
        Entity house = Prefab.Instantiate(world, _house, Library(files));
        await Assert.That(world.Read<PrefabInstance>(house).Outer).IsEqualTo(Entity.Null);
        foreach (Entity door in Children(world, house))
        {
            await Assert.That(world.Read<PrefabInstance>(door).Prefab).IsEqualTo(_door);
            await Assert.That(world.Read<PrefabInstance>(door).Outer).IsEqualTo(house);
        }
        // Only an outermost instance is written as one: a door alone is plain.
        string door0 = Text(Prefab.Save(world, Children(world, house)[0], AssetId.None, Library(files)));
        await Assert.That(door0).DoesNotContain("\"Prefab\"");
        await Assert.That(door0).Contains("\"Children\"");
    }
}
