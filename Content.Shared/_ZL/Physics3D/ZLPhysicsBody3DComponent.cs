using Robust.Shared.GameStates;

namespace Content.Shared.ZL.Physics3D;

/// <summary>
/// An entity whose motion BEPUphysics owns. Box2D keeps its fixtures and reports its hits.
/// Its hard shapes must be circles centred on it; the largest gives the cylinder's radius.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ZLPhysicsBody3DComponent : Component
{
    [DataField, AutoNetworkedField]
    public float Mass = 10f;

    /// <summary>Height of the cylinder, in metres. A level is 2.5.</summary>
    [DataField, AutoNetworkedField]
    public float Height = 1f;

    [DataField, AutoNetworkedField]
    public float Restitution;

    [DataField, AutoNetworkedField]
    public float Friction = 0.5f;
}
