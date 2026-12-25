using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared.ZL.Physics3D;

/// <summary>
/// What a 3D entity has that the flat transform does not. Its position is not here: see
/// <see cref="ZLPhysics3DSystem.GetPosition"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ZLTransform3DComponent : Component
{
    [DataField, AutoNetworkedField]
    public Quaternion Rotation = Quaternion.Identity;

    [DataField]
    public Vector3 Scale = Vector3.One;
}
