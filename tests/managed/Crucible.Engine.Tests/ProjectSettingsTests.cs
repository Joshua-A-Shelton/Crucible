using System.Text.Json;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Serialization;

namespace Crucible.Tests.Engine;

[ProjectSettings("Test")]
public partial struct TestSettings
{
    [Range(8, 128)]
    public float Distance = 32;

    public int Count = 64;

    public TestSettings()
    {
    }
}

[ProjectSettings("Versioned"), Serialized(Version = 2)]
public partial struct VersionedSettings
{
    public float Meters = 1;

    public VersionedSettings()
    {
    }

    private static void Migrate(JsonObject data, int fromVersion)
    {
        if (data["Meters"] is { } feet)
        {
            data["Meters"] = feet.GetValue<float>() / 2;
        }
    }
}

/// <summary>What plugins' and the game's code declare in Project Settings (ADR 0186).</summary>
[NotInParallel("runtime-settings")]
public class ProjectSettingsTests
{
    [After(Test)]
    public void PutBack() => RuntimeSettings.Install(new RuntimeSettings());

    private static void Install(string settings) =>
        RuntimeSettings.Install(RuntimeSettings.FromJson(System.Text.Encoding.UTF8.GetBytes($$"""{"Name": "A Game", "Settings": {{settings}}}""")));

    [Test]
    public async Task ValuesAreTheProjectsWhereItSetsThemAndTheStartingOnesElsewhere()
    {
        await Assert.That(ProjectSettings.Get<TestSettings>().Distance).IsEqualTo(32);
        Install("""{"Test": {"Distance": 48}, "Gone": {"Anything": [1, 2]}}""");
        TestSettings settings = ProjectSettings.Get<TestSettings>();
        await Assert.That(settings.Distance).IsEqualTo(48);
        await Assert.That(settings.Count).IsEqualTo(64);
        Install("{}");
        await Assert.That(ProjectSettings.Get<TestSettings>().Distance).IsEqualTo(32);
    }

    [Test]
    public async Task AValueOfTheWrongKindLeavesTheStartingOnes()
    {
        Install("""{"Test": {"Count": 3, "Distance": true}}""");
        TestSettings settings = ProjectSettings.Get<TestSettings>();
        await Assert.That(settings.Count).IsEqualTo(64);
        await Assert.That(settings.Distance).IsEqualTo(32);
        JsonException problem = Assert.Throws<JsonException>(() => SettingsValues.Full<TestSettings>(RuntimeSettings.Current.Settings.Of("Test")));
        await Assert.That(ProjectSettings.Problem(problem)).IsEqualTo("Distance: expected a number");
    }

    [Test]
    public async Task OnlyWhatDiffersIsKeptWithTheVersion()
    {
        JsonObject starting = SettingsValues.Full<TestSettings>(null);
        await Assert.That(SettingsValues.Differing(starting, SettingsValues.Full<TestSettings>(null))).IsNull();
        JsonObject changed = SettingsValues.Full<TestSettings>(new JsonObject { ["Count"] = 5 });
        await Assert.That(SettingsValues.Differing(starting, changed)!.ToJsonString()).IsEqualTo("""{"Count":5}""");

        // Kept with its version, so it isn't upgraded again.
        JsonObject versioned = SettingsValues.Full<VersionedSettings>(new JsonObject { ["Meters"] = 8 });
        await Assert.That(versioned["Meters"]!.GetValue<float>()).IsEqualTo(4);
        JsonObject kept = SettingsValues.Differing(SettingsValues.Full<VersionedSettings>(null), versioned)!;
        await Assert.That(kept.ToJsonString()).IsEqualTo("""{"$version":2,"Meters":4}""");
        await Assert.That(SettingsValues.Full<VersionedSettings>(kept)["Meters"]!.GetValue<float>()).IsEqualTo(4);
    }

    [Test]
    [Arguments("""{"Foliage": 5}""", "expected the settings of Foliage")]
    [Arguments("5", "expected an object of settings")]
    public async Task SectionsThatArentValuesCantBeRead(string settings, string says) =>
        await Assert.That(() => Install(settings)).Throws<JsonException>().WithMessageContaining(says);

    [Test]
    public async Task SectionsKeepWhatNothingDeclares()
    {
        RuntimeSettings settings = RuntimeSettings.FromJson("""{"Settings": {"Gone": {"A": 1}, "Test": {"Count": 2}}}"""u8);
        settings.Settings = settings.Settings.With("Test", null).With("New", new JsonObject { ["B"] = true });
        JsonNode written = JsonNode.Parse(Json.Serialize(settings))!["Settings"]!;
        await Assert.That(written.ToJsonString()).IsEqualTo("""{"Gone":{"A":1},"New":{"B":true}}""");
    }
}
