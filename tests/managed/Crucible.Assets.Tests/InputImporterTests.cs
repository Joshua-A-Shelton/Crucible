using System.Text;
using System.Text.Json;
using Crucible.Assets.Importers;
using Crucible.Binary;
using Crucible.Input;
using Crucible.Platform;
using InputApi = Crucible.Input.Api;

namespace Crucible.Tests.Assets;

// Input assets (ADR 0141): a .crinput's JSON imported into the INPT file the
// core loads, its mistakes said with where, and a player's bindings saved
// and read back over the asset's.
[NotInParallel("input actions")] // the core has one set of actions
public class InputImporterTests
{
    private const string Game = """
        {
          "$guid": "0b4f7f8e-56a1-4d2c-9a43-1f00c0ffee01",
          "Sets": [
            { "Name": "Gameplay", "Actions": [
              { "Name": "Move", "Kind": "Vector", "Bindings": [
                { "Key": "W", "Part": "Up" }, { "Key": "S", "Part": "Down" },
                { "Key": "A", "Part": "Left" }, { "Key": "D", "Part": "Right" },
                { "Stick": "Left", "DeadZone": 0.2 } ] },
              { "Name": "Jump", "Bindings": [ { "Key": "Space" }, { "Button": "South" } ] },
              { "Name": "Save", "Bindings": [ { "Key": "S", "Modifiers": [ "Ctrl" ] } ] } ] },
            { "Name": "Menu", "Enabled": false, "Actions": [
              { "Name": "Back", "Bindings": [ { "Key": "Escape" }, { "Button": "East" } ] } ] }
          ]
        }
        """;

    // The INPT file's bytes, as the import writes them.
    private static byte[] Imported(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        string path = Path.Combine(Path.GetTempPath(), "crucible-input-" + Guid.NewGuid().ToString("N") + ".crinp");
        try
        {
            using (ImportedFileWriter writer = new(InputImporter.Kind, InputImporter.KindVersion))
            {
                foreach ((string tag, byte[] bytes) in InputImporter.Build(document.RootElement))
                {
                    writer.Add(Tag.Of(tag), 1, bytes);
                }
                writer.Write(path, Compression.None);
            }
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string? Problem(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            InputImporter.Build(document.RootElement);
            return null;
        }
        catch (InvalidDataException exception)
        {
            return exception.Message;
        }
    }

    [Test]
    public async Task AnImportedAssetLoadsWithItsSetsActionsAndBindings()
    {
        InputApi.LoadActions(Imported(Game));
        await Assert.That(InputApi.ActionCount()).IsEqualTo(4u);
        InputAction move = InputApi.Action("Move"), save = InputApi.Action("Save");
        await Assert.That(InputApi.ActionKind(move)).IsEqualTo(ActionKind.Vector);
        await Assert.That(InputApi.BindingCount(move)).IsEqualTo(5u);
        Binding stick = InputApi.Binding(move, 4);
        await Assert.That(stick.Source).IsEqualTo(BindingSource.GamepadStick);
        await Assert.That(stick.DeadZone).IsEqualTo(0.2f);
        await Assert.That(InputApi.Binding(move, 0).Code).IsEqualTo(26); // W, by where it is
        await Assert.That(InputApi.Binding(save, 0).Modifiers).IsEqualTo((uint)KeyModifiers.Ctrl);
        await Assert.That(InputApi.Binding(InputApi.Action("Jump"), 1).Code).IsEqualTo((int)GamepadButton.South);
        await Assert.That(InputApi.IsActionSetEnabled(InputApi.ActionSet("Gameplay"))).IsTrue();
        await Assert.That(InputApi.IsActionSetEnabled(InputApi.ActionSet("Menu"))).IsFalse();
        InputApi.LoadActions([]);
    }

    [Test]
    public async Task MistakesAreSaidWithWhere()
    {
        await Assert.That(Problem("""{ "Sets": [ { "Name": "G", "Actions": [ { "Name": "Jump", "Bindings": [ { "Key": "Spcae" } ] } ] } ] }"""))
            .IsEqualTo("the action Jump (the set G), binding 1: there's no key Spcae");
        await Assert.That(Problem("""{ "Sets": [ { "Name": "G", "Actions": [ { "Name": "Jump", "Bindings": [ { "Key": "A", "Button": "South" } ] } ] } ] }"""))
            .Contains("reads one of Key, MouseButton, Mouse, Wheel, Button, Axis, or Stick (2 given)");
        await Assert.That(Problem("""{ "Sets": [ { "Name": "G", "Actions": [ { "Name": "A" }, { "Name": "A" } ] } ] }"""))
            .Contains("is named twice");
        await Assert.That(Problem("""{ "Sets": [ { "Name": "G", "Actions": [ { "Name": "M", "Kind": "Joystick" } ] } ] }"""))
            .Contains("Kind is Digital, Axis, or Vector");
        await Assert.That(Problem("""{ "Sets": [ { "Name": "G", "Actions": [ { "Name": "M", "Bindings": [ { "Stick": "Left", "DeadZone": 0.5, "OuterZone": 0.4 } ] } ] } ] }"""))
            .Contains("OuterZone is past DeadZone");
    }

    [Test]
    public async Task APlayersBindingsSaveAndReadBackOverTheAssets()
    {
        InputApi.LoadActions(Imported(Game));
        InputAction jump = InputApi.Action("Jump");
        Binding rebound = InputApi.Binding(jump, 0);
        rebound.Code = 13; // J
        InputApi.SetBinding(jump, 0, rebound);
        byte[] saved = InputBindings.ToJson();
        await Assert.That(Encoding.UTF8.GetString(saved)).Contains("\"Jump\"");

        // Loaded again: the asset's; then the player's over them.
        InputApi.LoadActions(Imported(Game));
        await Assert.That(InputApi.Binding(jump, 0).Code).IsEqualTo(44); // Space
        await Assert.That(InputBindings.FromJson(saved)).IsTrue();
        await Assert.That(InputApi.Binding(jump, 0).Code).IsEqualTo(13);
        await Assert.That(InputApi.Binding(jump, 1).Source).IsEqualTo(BindingSource.GamepadButton);
        await Assert.That(InputBindings.FromJson("not json"u8)).IsFalse();
        InputApi.LoadActions([]);
    }
}
