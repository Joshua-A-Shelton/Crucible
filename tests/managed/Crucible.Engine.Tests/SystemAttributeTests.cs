using System.Reflection;
using Crucible.Loop;

namespace Crucible.Tests;

// Systems registered through [System] and the source generator (ADR 0036).
// Under NativeAOT too: the generated registration is plain code.

[System(Phases.Input, After = [typeof(InputSystem)])]
public sealed class ReadInputSystem : GameSystem
{
    public override void Run(FrameContext context)
    {
    }
}

[System(Phases.Update, After = [typeof(GeneratedSystems.Plan)], BeforeNames = ["test.HandWritten"])]
public sealed class MoveSystem : GameSystem
{
    public override void Run(FrameContext context)
    {
    }
}

public static class GeneratedSystems
{
    // Nested, so its name has a '+', as Type.FullName writes it.
    [System(Phases.Update)]
    internal sealed class Plan : GameSystem
    {
        public override void Run(FrameContext context)
        {
        }
    }
}

// This assembly's schedule setup (ADR 0179): run by the generated
// registration after every assembly's systems.
[ScheduleSetup]
internal sealed class TestScheduleSetup : IScheduleSetup
{
    public void Configure(ScheduleBuilder builder)
    {
        builder.FixedTickRate = 30;
        builder.MaxFixedSteps = 2;
        builder.InsertPhaseAfter(Phases.Update, "Tests.Turns");
        builder.RemoveSystem("Crucible.Tests.GeneratedSystems+Plan");
    }
}

[NotInParallel("schedule")]
public class SystemAttributeTests
{
    private sealed class HandWritten : GameSystem
    {
        public override string Name => "test.HandWritten";

        public override void Run(FrameContext context)
        {
        }
    }

    [Test]
    public async Task GeneratedRegistrationAddsMarkedSystemsInOrder()
    {
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeNativeSystems = false;
        builder.AddSystem(Phases.Update, new HandWritten());
        new Crucible.Generated.SystemRegistration().Register(builder);
        Schedule schedule = builder.Build();

        string Order(string phase) =>
            string.Join(" ", schedule.Phases.Single(candidate => candidate.Name == phase).Systems.Select(system => system.Name));
        await Assert.That(Order(Phases.Input)).IsEqualTo(
            "Crucible.Loop.InputSystem Crucible.Tests.ReadInputSystem Crucible.UI.GameUISystem Crucible.UI.UIInputSystem Crucible.Input.InputActionsSystem");
        await Assert.That(Order(Phases.Update)).IsEqualTo(
            "Crucible.Tests.GeneratedSystems+Plan Crucible.Tests.MoveSystem test.HandWritten");
    }

    [Test]
    public async Task TheScheduleSetupChangesTheFrameAfterEverySystemIsAdded()
    {
        ScheduleBuilder builder = ScheduleBuilder.CreateDefault();
        builder.IncludeNativeSystems = false;
        builder.AddSystem(Phases.Update, new HandWritten());
        ISystemRegistration registration = new Crucible.Generated.SystemRegistration();
        registration.Register(builder);
        registration.ConfigureSchedule(builder);
        Schedule schedule = builder.Build();

        string[] phases = [.. schedule.Phases.Select(phase => phase.Name)];
        await Assert.That(Array.IndexOf(phases, "Tests.Turns")).IsEqualTo(Array.IndexOf(phases, Phases.Update) + 1);
        await Assert.That(schedule.FixedStepNs).IsEqualTo(33_333_333ul);
        await Assert.That(schedule.MaxFixedSteps).IsEqualTo(2);
        // Removed by the setup, after its [System] registered it.
        await Assert.That(string.Join(" ", schedule.Phases.Single(phase => phase.Name == Phases.Update).Systems
            .Select(system => system.Name))).IsEqualTo("Crucible.Tests.MoveSystem test.HandWritten");
    }

    [Test]
    public async Task AssemblyAttributeNamesTheRegistration()
    {
        // What the game loader looks up in JIT and editor builds (ADR 0011).
        SystemRegistrationAttribute? attribute =
            typeof(SystemAttributeTests).Assembly.GetCustomAttribute<SystemRegistrationAttribute>();
        await Assert.That(attribute?.RegistrationType).IsEqualTo(typeof(Crucible.Generated.SystemRegistration));
    }
}
