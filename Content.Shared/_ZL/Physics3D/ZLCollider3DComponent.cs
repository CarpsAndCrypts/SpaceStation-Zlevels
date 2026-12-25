using Robust.Shared.GameStates;

namespace Content.Shared.ZL.Physics3D;

/// <summary>
/// Sets how tall an anchored entity is to 3D bodies. Without it the height follows from its collision layer: see
/// <see cref="ZLStaticGeometrySystem"/>.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ZLCollider3DComponent : Component
{
    /// <summary>In metres. A level is 2.5.</summary>
    [DataField]
    public float? Height;
}
