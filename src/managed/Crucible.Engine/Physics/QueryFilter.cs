namespace Crucible.Physics;

/// <summary>What a query hits (ADR 0090): colliders on its layers, except one entity's and, unless asked for, triggers.</summary>
public partial struct QueryFilter
{
    /// <summary>All layers, nothing left out, no triggers.</summary>
    public static QueryFilter Default => new() { Layers = uint.MaxValue };
}
