using Robust.Shared.GameStates;

namespace Content.Shared.ZL.Physics3D;

/// <summary>
/// An entity whose motion BEPUphysics owns. Box2D keeps its fixtures and reports its hits.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ZLPhysicsBody3DComponent : Component
{
    [DataField, AutoNetworkedField]
    public float Mass = 10f;

    /// <summary>Radius of the upright cylinder, in metres.</summary>
    [DataField, AutoNetworkedField]
    public float Radius = 0.35f;

    /// <summary>Height of the cylinder, in metres. A level is 2.5.</summary>
    [DataField, AutoNetworkedField]
    public float Height = 1f;

    [DataField, AutoNetworkedField]
    public float Restitution;

    [DataField, AutoNetworkedField]
    public float Friction = 0.5f;
}
