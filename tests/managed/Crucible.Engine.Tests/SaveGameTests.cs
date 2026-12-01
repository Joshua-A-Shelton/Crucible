using System.Text;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Loop;
using Crucible.Saves;
using Crucible.Scenes;
using Crucible.Serialization;

namespace Crucible.Tests;

// Save games (ADR 0142), under JIT and NativeAOT: a save keeps the game's
// services and its Saved entities over the scenes as they ship, what's gone
// of them, entities made at run time, and data the game no longer has; the
// game's own migration runs on old saves; the file holds a header readable
// alone.

[Component, Serialized]
public partial struct SaveHealth
{
    public int Value;
    public Entity Friend;
}

// A saved service, added by hand here (not [Service]: the generated
// registration would add it to every test's services).
[Serialized]
public sealed partial class SaveWallet
{
    public int Coins;
}

[NotInParallel("save games")] // save games' kept data is the process's
public class SaveGameTests
{
    private static readonly AssetId _sceneId = AssetId.Parse("7a2b3c4d-5e6f-4a1b-8c2d-3e4f5a6b7c8d");

    // A scene: the chest (Saved, its health 10), the door (Saved), and a tree
    // (not saved, 1).
    private static readonly string _scene = $$"""
        {
          "$guid": "{{_sceneId}}",
          "Entities": [
            { "Id": "000000000000c4e5", "Components": { "Crucible.Saves.Saved": null, "Crucible.Tests.SaveHealth": { "Value": 10, "Friend": null } } },
            { "Id": "000000000000d002", "Components": { "Crucible.Saves.Saved": null, "Crucible.Tests.SaveHealth": { "Value": 5, "Friend": null } } },
            { "Id": "0000000000007ee5", "Components": { "Crucible.Tests.SaveHealth": { "Value": 1, "Friend": null } } }
          ]
        }
        """;

    [Before(Class)]
    public static void Register() => new Crucible.Generated.ComponentRegistration().Register();

    // The scene file, as the asset source would give it.
    private static byte[]? Read(AssetId id) => id == _sceneId ? Encoding.UTF8.GetBytes(_scene) : null;

    private static Entity ById(World world, ulong id)
    {
        foreach ((Entity entity, ComponentId[] components) in world.Contents())
        {
            if (components.Contains(Components.Of<SceneEntityId>()) && world.Read<SceneEntityId>(entity).Value == id)
            {
                return entity;
            }
        }
        return Entity.Null;
    }

    private static Services NewServices()
    {
        Services services = new();
        services.Add(new SaveWallet());
        services.AddSaved<SaveWallet>();
        return services;
    }

    [Test]
    public async Task ASaveKeepsMarkedEntitiesServicesWhatsGoneAndWhatWasMade()
    {
        byte[] scene = Encoding.UTF8.GetBytes(_scene);
        {
            using World world = new();
            Scene.Load(world, scene);
            Entity chest = ById(world, 0xc4e5), door = ById(world, 0xd002), tree = ById(world, 0x7ee5);
            await Assert.That(world.Read<SceneOrigin>(chest).Scene).IsEqualTo(_sceneId);

            // Played: the chest damaged, the door destroyed, the tree too (not saved),
            // a coin made at run time under the chest, pointing at it, and money earned.
            world.Set(chest, new SaveHealth { Value = 7 });
            world.Destroy(door);
            world.Set(tree, new SaveHealth { Value = 99 });
            Entity coin = world.CreateEntity();
            world.Set(coin, new SaveHealth { Value = 3, Friend = chest });
            world.Add(coin, Components.Of<Saved>());
            world.SetParent(coin, chest);
            Services services = NewServices();
            services.Get<SaveWallet>().Coins = 42;

            SaveHeader header = new() { SaveVersion = 1, Summary = "Chapter 2" };
            byte[] file = SaveGames.Encode(header, SaveGames.Capture(world, services, Read));
            await Assert.That(SaveGames.ReadHeader(file).Summary).IsEqualTo("Chapter 2");
            (SaveHeader read, JsonObject data) = SaveGames.Decode(file);
            await Assert.That(read.Encoding).IsEqualTo(SaveEncoding.JsonZstd);
            await Assert.That(SaveGames.ScenesOf(data).Single()).IsEqualTo(_sceneId);

            // Loaded: the scene as it ships, then the save over it.
            using World loaded = new();
            Scene.Load(loaded, scene);
            Services fresh = NewServices();
            SaveGames.Apply(loaded, fresh, data);
            Entity chestAgain = ById(loaded, 0xc4e5);
            await Assert.That(loaded.Read<SaveHealth>(chestAgain).Value).IsEqualTo(7);
            await Assert.That(ById(loaded, 0xd002).IsNull).IsTrue(); // the door stays gone
            await Assert.That(loaded.Read<SaveHealth>(ById(loaded, 0x7ee5)).Value).IsEqualTo(1); // the tree as the scene has it
            Entity coinAgain = ById(loaded, world.Read<SceneEntityId>(coin).Value);
            await Assert.That(coinAgain.IsNull).IsFalse();
            await Assert.That(loaded.Read<SaveHealth>(coinAgain).Value).IsEqualTo(3);
            await Assert.That(loaded.Read<SaveHealth>(coinAgain).Friend.Value).IsEqualTo(chestAgain.Value);
            await Assert.That(loaded.ParentOf(coinAgain).Value).IsEqualTo(chestAgain.Value);
            await Assert.That(fresh.Get<SaveWallet>().Coins).IsEqualTo(42);
        }
    }

    [Test]
    public async Task DataTheGameNoLongerHasIsKeptAndWrittenBack()
    {
        byte[] scene = Encoding.UTF8.GetBytes(_scene);
        {
            using World world = new();
            Scene.Load(world, scene);
            JsonObject data = SaveGames.Capture(world, NewServices(), Read);
            data["Services"]!["Game.OldQuests"] = new JsonObject { ["Open"] = 2 };
            JsonObject chest = (JsonObject)((JsonArray)data["Entities"]!).First(e => e!["Id"]!.GetValue<string>() == "000000000000c4e5")!;
            chest["Components"]!["Game.Locked"] = new JsonObject { ["Key"] = "brass" };

            using World loaded = new();
            Scene.Load(loaded, scene);
            Services services = NewServices();
            SaveGames.Apply(loaded, services, data);
            JsonObject again = SaveGames.Capture(loaded, services, Read);
            await Assert.That(again["Services"]!["Game.OldQuests"]!["Open"]!.GetValue<int>()).IsEqualTo(2);
            JsonObject chestAgain = (JsonObject)((JsonArray)again["Entities"]!).First(e => e!["Id"]!.GetValue<string>() == "000000000000c4e5")!;
            await Assert.That(chestAgain["Components"]!["Game.Locked"]!["Key"]!.GetValue<string>()).IsEqualTo("brass");
        }
    }

    private sealed class RenameCoins : SaveMigration
    {
        public override int Version => 2;

        // Version 1 kept the coins as "Gold" in a service since renamed.
        public override void Migrate(JsonObject save, int fromVersion)
        {
            if (fromVersion < 2 && save["Services"] is JsonObject services && services["Game.Purse"] is JsonObject purse)
            {
                services.Remove("Game.Purse");
                services["Crucible.Tests.SaveWallet"] = new JsonObject { ["Coins"] = purse["Gold"]!.GetValue<int>() };
            }
        }
    }

    [Test]
    public async Task TheGamesMigrationBringsAnOldSaveUpAndANewerSaveIsRefused()
    {
        JsonObject data = new()
        {
            ["Scenes"] = new JsonArray(),
            ["Services"] = new JsonObject { ["Game.Purse"] = new JsonObject { ["Gold"] = 17 } },
            ["Entities"] = new JsonArray(),
            ["Destroyed"] = new JsonArray(),
        };
        SaveGames.Migrate(new SaveHeader { SaveVersion = 1 }, data, new RenameCoins());
        using World world = new();
        Services services = NewServices();
        SaveGames.Apply(world, services, data);
        await Assert.That(services.Get<SaveWallet>().Coins).IsEqualTo(17);
        await Assert.That(() => SaveGames.Migrate(new SaveHeader { SaveVersion = 3 }, data, new RenameCoins()))
            .Throws<CrucibleException>();
    }

    [Test]
    public async Task SlotsAreNamesInTheSaveFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "crucible-saves-" + Guid.NewGuid().ToString("N"));
        string? before = SaveGames.Folder;
        SaveGames.Folder = folder;
        try
        {
            await Assert.That(SaveGames.PathOf("slot 1")).IsEqualTo(Path.Combine(folder, "slot 1.crsave"));
            await Assert.That(SaveGames.PathOf("../escape")).IsNull();
            await Assert.That(SaveGames.PathOf("")).IsNull();
            await Assert.That(SaveGames.List()).IsEmpty();
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "auto.crsave"),
                SaveGames.Encode(new SaveHeader { SavedAt = "2026-12-01T10:00:00Z", Summary = "Harbor" }, []));
            await Assert.That(SaveGames.List().Single().Header.Summary).IsEqualTo("Harbor");
            await Assert.That(SaveGames.Exists("auto")).IsTrue();
            await Assert.That(SaveGames.Delete("auto")).IsTrue();
            await Assert.That(SaveGames.Exists("auto")).IsFalse();
        }
        finally
        {
            SaveGames.Folder = before;
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
