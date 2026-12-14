using System.Diagnostics.CodeAnalysis;

namespace Crucible.UI;

/// <summary>An assembly's UI element types, registered for layouts (ADR 0167); the generator implements it.</summary>
public interface IUIElementRegistration
{
    void Register();
}

/// <summary>Names an assembly's <see cref="IUIElementRegistration"/>, for the game loader (ADR 0167).</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class UIElementRegistrationAttribute(
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type registrationType)
    : Attribute
{
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type RegistrationType { get; } = registrationType;
}
