using System.Diagnostics.CodeAnalysis;

namespace Crucible.Hosting;

/// <summary>
/// What a game assembly runs under <c>--no-gpu</c> (ADR 0146), instead of
/// frames: the renderer isn't started, so it may do anything but draw. The
/// editor's is a package build, for machines without a GPU Slag can use.
/// </summary>
public interface INoGpuEntry
{
    /// <summary>Runs with the game arguments (<c>--build</c>'s <c>build=</c>, <c>--project</c>'s <c>project=</c>…); returns the exit code.</summary>
    int Run(IReadOnlyDictionary<string, string> arguments);
}

/// <summary>Names a game assembly's <see cref="INoGpuEntry"/> (ADR 0146), made with its parameterless constructor.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class NoGpuEntryAttribute(
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type entryType) : Attribute
{
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type EntryType { get; } = entryType;
}
