using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Assets.Importers;

namespace Crucible.Tests;

// An animation state machine as the editor reads and writes it (ADR 0165),
// and the editor's data about it kept in its sidecar.
public class AnimationStateMachineDefinitionTests
{
    private const string Idle = "5b2d9abd-9735-4e60-a088-9e28ed3d37ea";
    private const string Walk = "10880ff6-b22a-451e-a23a-d6729d1f813d";
    private const string Forward = "9c157526-fac4-4ead-a5f6-ad6bd1cf1e93";

    private const string Machine = $$"""
        {
          "Parameters": [
            { "Name": "Speed", "Type": "Float", "Default": 1.5 },
            { "Name": "Hit", "Type": "Trigger" },
            { "Name": "Ready", "Type": "Bool", "Default": true }
          ],
          "States": [
            { "Name": "Idle", "Clip": "{{Idle}}" },
            { "Name": "Move", "Speed": 2, "Loop": false,
              "Blend": { "Parameters": ["Speed"],
                         "Clips": [ { "Clip": "{{Walk}}", "At": [0] }, { "Clip": "{{Forward}}", "At": [1.7] } ] } }
          ],
          "Start": "Move",
          "Transitions": [
            { "From": "Idle", "To": "Move", "Blend": 0.25,
              "Conditions": [ { "Parameter": "Speed", "Op": ">", "Value": 0.1 },
                              { "Parameter": "Ready", "Op": "==", "Value": true } ] },
            { "Any": true, "To": "Idle", "Conditions": [ { "Parameter": "Hit" } ] },
            { "From": "Move", "To": "Idle", "ExitTime": 0.9 }
          ]
        }
        """;

    [Test]
    public async Task AStateMachineReadsAndWritesAsTheImporterReadsIt()
    {
        AnimationStateMachineDefinition machine = AnimationStateMachineDefinition.Parse(Machine);
        await Assert.That(string.Join(", ", machine.Parameters.Select(parameter => $"{parameter.Name} {parameter.Type} {parameter.Default}")))
            .IsEqualTo("Speed Float 1.5, Hit Trigger 0, Ready Bool 1");
        AnimationStateMachineDefinition.State move = machine.FindState("Move")!;
        await Assert.That(move.IsBlend && move.BlendParameter == "Speed" && move.BlendClips.Count == 2 && move.Speed == 2 && !move.Loop).IsTrue();
        await Assert.That(machine.Transitions[1].From).IsNull();
        await Assert.That(machine.Transitions[2].ExitTime).IsEqualTo(0.9f);
        await Assert.That(machine.Transitions[0].Conditions[1].Value).IsEqualTo(1f);
        await Assert.That(machine.Problem()).IsNull();

        // Written and read again, it's the same; defaults are left out.
        string written = machine.ToJson();
        await Assert.That(written).Contains("\"Op\": \">\"");
        await Assert.That(AnimationStateMachineDefinition.Parse(written).ToJson()).IsEqualTo(written);
        JsonObject json = JsonNode.Parse(written)!.AsObject();
        await Assert.That(json["States"]![0]!.AsObject().ContainsKey("Speed")).IsFalse();
        await Assert.That(json["Transitions"]![1]!["Any"]!.GetValue<bool>()).IsTrue();
        await Assert.That(json["Transitions"]![1]!["Conditions"]![0]!.AsObject().ContainsKey("Op")).IsFalse();
        await Assert.That(json["Transitions"]![0]!["Conditions"]![1]!["Value"]!.GetValue<bool>()).IsTrue();
    }

    [Test]
    public async Task RenamingAStateOrParameterRenamesItsUses()
    {
        AnimationStateMachineDefinition machine = AnimationStateMachineDefinition.Parse(Machine);
        await Assert.That(machine.RenameState("Move", "Idle")).IsFalse();
        await Assert.That(machine.RenameState("Move", "Locomotion")).IsTrue();
        await Assert.That(machine.Start).IsEqualTo("Locomotion");
        await Assert.That(string.Join(" ", machine.Transitions.Select(transition => $"{transition.From}>{transition.To}")))
            .IsEqualTo("Idle>Locomotion >Idle Locomotion>Idle");
        await Assert.That(machine.RenameParameter("Speed", "Pace")).IsTrue();
        await Assert.That(machine.FindState("Locomotion")!.BlendParameter).IsEqualTo("Pace");
        await Assert.That(machine.Transitions[0].Conditions[0].Parameter).IsEqualTo("Pace");
        await Assert.That(machine.Problem()).IsNull();
        // Removing a state takes its transitions, and the start goes back to the first.
        machine.RemoveState("Locomotion");
        await Assert.That(machine.Transitions.Count).IsEqualTo(1);
        await Assert.That(machine.StartState).IsEqualTo("Idle");
    }

    [Test]
    public async Task AnUnfinishedStateMachineIsKeptAndSaysWhatTheImportWould()
    {
        AnimationStateMachineDefinition machine = AnimationStateMachineDefinition.Parse("""{ "States": [ { "Name": "New State" } ] }""");
        await Assert.That(machine.States.Single().Clip.IsNone).IsTrue();
        await Assert.That(machine.Problem()!).Contains("state New State: a clip is given by its asset ID");
        await Assert.That(AnimationStateMachineDefinition.Unused("New State", name => machine.FindState(name) is not null)).IsEqualTo("New State 2");
    }

    [Test]
    public async Task TheEditorsDataIsKeptInTheSidecarAndImportsNothingAgain()
    {
        Project project = Project.Create(Path.Combine(Path.GetTempPath(), "crucible-machine-" + Guid.NewGuid().ToString("N")), "Game");
        try
        {
            File.WriteAllText(Path.Combine(project.AssetsFolder, "Walker.cranimstates"), Machine);
            AssetDatabase database = AssetDatabase.Open(project, [new AnimationStateMachineImporter()]);
            await Assert.That(database.ImportAll().Single().Error).IsNull();
            AssetId id = database.Find("Walker.cranimstates")!.Id;
            await Assert.That(database.EditorData(id)!.Count).IsEqualTo(0);
            database.SetEditorData(id, new JsonObject { ["Layout"] = new JsonObject { ["Idle"] = new JsonArray(10, 20) } });

            AssetDatabase again = AssetDatabase.Open(project, [new AnimationStateMachineImporter()]);
            await Assert.That(again.Find(id)?.Path).IsEqualTo("Walker.cranimstates");
            await Assert.That(again.EditorData(id)!["Layout"]!["Idle"]![1]!.GetValue<int>()).IsEqualTo(20);
            await Assert.That(again.ImportAll().All(result => result.Outcome == ImportOutcome.UpToDate)).IsTrue();
        }
        finally
        {
            Directory.Delete(project.Root, recursive: true);
        }
    }
}
