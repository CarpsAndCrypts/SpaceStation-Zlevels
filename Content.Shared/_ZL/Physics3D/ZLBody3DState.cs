using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics.Contacts;
using System.Numerics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities.Prefabs;

namespace Content.Shared.ZL.Physics3D;

/// <summary>One 3D body's BEPU entity and what was carried over from the last tick. Never networked.</summary>
public sealed class ZLBody3DState
{
    public required Cylinder Entity;

    /// <summary>The world <see cref="Entity"/> is in.</summary>
    public Space? World;

    public MapId Map;

    /// <summary>Box2D's collision bits over the body's hard fixtures. BEPU collides the pairs Box2D would.</summary>
    public int Layer;
    public int Mask;
    public bool Hard;
    public BodyType BodyType;

    /// <summary>Height of the bottom above the floor of depth 0, in metres. Not a number until first loaded.</summary>
    public float Bottom = float.NaN;
    public float Height;

    /// <summary>What <see cref="Entity"/> was last given, to notice a change on the component.</summary>
    public float Mass;

    /// <summary>BEPU owns this body's motion on this side.</summary>
    public bool Dynamic;

    /// <summary>The velocity the game wants this tick.</summary>
    public Vector2 Wanted;

    /// <summary>The velocity BEPU was given for this step.</summary>
    public Bepu.BEPUutilities.Vector3 Given;

    /// <summary>
    /// Where the body was when it was loaded this tick, in its parent's terms, so that a parent that moves meanwhile
    /// takes it along.
    /// </summary>
    public EntityUid Parent;
    public Vector2 LoadedLocal;
    public Vector2 LoadedWorld;

    /// <summary>What it rides on, as in <see cref="ZLStaticChunk.Frame"/>, and whether that is not moving.</summary>
    public EntityUid Frame;
    public bool FrameStill;

    /// <summary>A hit was reported to this body this tick, so a handler may have changed its velocity.</summary>
    public bool NewContact;

    /// <summary>Contacts already touching before this tick. They report nothing new.</summary>
    public readonly HashSet<Contact> Resting = new();
}
