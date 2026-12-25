namespace Content.Shared.ZL.Physics3D;

/// <summary>
/// An entity whose motion BEPUphysics owns. Box2D keeps its fixtures and reports its hits.
/// Its hard fixtures give it its shape. Never sent: both sides have it from the prototype, and thousands of items do.
/// </summary>
[RegisterComponent]
public sealed partial class ZLPhysicsBody3DComponent : Component
{
    /// <summary>In kilograms. Null: what its fixtures weigh, as for Box2D.</summary>
    [DataField]
    public float? Mass;

    /// <summary>
    /// In metres. A level is 2.5. Read it with <see cref="ZLPhysics3DSystem.HeightOf"/>, since a body can be lower for
    /// a while.
    /// </summary>
    [DataField]
    public float Height = 1f;

    /// <summary>
    /// How high it is for what is thrown and shot, if it looks higher than its body is. In metres, while it stands.
    /// </summary>
    [DataField]
    public float? LookHeight;

    [DataField]
    public float Restitution;

    [DataField]
    public float Friction = 0.5f;
}
