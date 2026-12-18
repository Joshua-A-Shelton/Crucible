namespace Crucible.Loop;

/// <summary>
/// Changes the frame a game runs (ADR 0179): its phases, the fixed tick's
/// rate and step cap, and the systems already added, the engine's and
/// plugins' included. Mark the class with <see cref="ScheduleSetupAttribute"/>;
/// the generated registration calls <see cref="Configure"/> once every
/// assembly's systems are in the builder, plugins' in the order they load,
/// then the game's.
/// </summary>
/// <remarks>
/// In the editor's Play, the game's phases and fixed tick are honored, but
/// the engine's systems are the editor's: replacing or removing one changes
/// only the packaged game (ADR 0179).
/// </remarks>
public interface IScheduleSetup
{
    void Configure(ScheduleBuilder builder);
}

/// <summary>
/// Marks an assembly's <see cref="IScheduleSetup"/> (ADR 0179). At most one
/// per assembly; the class needs a public or internal parameterless
/// constructor. Misuse is a compile error.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ScheduleSetupAttribute : Attribute;
