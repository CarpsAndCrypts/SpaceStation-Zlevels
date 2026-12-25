using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics.Contacts;
using System.Numerics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities.Prefabs;

namespace Content.Shared.ZL.Physics3D;

/// <summary>What a BEPU step did to a body's height.</summary>
/// <param name="Velocity">
/// In levels per second. For a body that something stopped, the speed it arrived with, which vertical physics makes a
/// landing or a bounce of.
/// </param>
/// <param name="Height">Its new height on its level, 0 to 1.</param>
/// <param name="Supported">It stands on something, which need not be its level's floor.</param>
/// <param name="HitCeiling">Its top met something.</param>
public readonly record struct ZLVerticalResult(float Velocity, float Height, bool Supported, bool HitCeiling);

/// <summary>One 3D body's BEPU entity and what was carried over from the last tick. Never networked.</summary>
public sealed class ZLBody3DState
{
    public required EntityUid Owner;
    public required Cylinder Entity;

    /// <summary>The world <see cref="Entity"/> is in.</summary>
    public Space? World;

    public MapId Map;

    /// <summary>Box2D's collision bits over the body's hard fixtures. BEPU collides the pairs Box2D would.</summary>
    public int Layer;
    public int Mask;
    public bool Hard;
    public BodyType BodyType;

    /// <summary>The bits over all its fixtures, as <c>PhysicsComponent</c> has them, to notice a change.</summary>
    public int AllLayers;
    public int AllMasks;

    /// <summary>Height of the bottom above the floor of depth 0, in metres. Not a number until first loaded.</summary>
    public float Bottom = float.NaN;
    public float Height;

    /// <summary>The height Box2D last chose its contacts by.</summary>
    public float FilteredBottom = float.NaN;

    /// <summary>In a stairwell or on a slope, where the z-levels' own ground carries it through the floor above.</summary>
    public bool OnSlope;

    /// <summary>
    /// Something put the body where its top is inside the floor above. BEPU would push it out through that floor, so it
    /// meets none until it is clear.
    /// </summary>
    public bool InCeiling;

    /// <summary>The height the last step left it at, to notice it being put somewhere else.</summary>
    public float LeftAt = float.NaN;

    /// <summary>
    /// Over a hole and level with the floor round it, which may hold it by its edge. BEPU sees only what overlaps, so the
    /// body is loaded a little lower than it is.
    /// </summary>
    public bool OnEdge;

    /// <summary>What this step did to the body's height, until vertical physics takes it.</summary>
    public ZLVerticalResult? Vertical;

    /// <summary>The 3D body it stands on and where that was, to notice it leave.</summary>
    public EntityUid? Supporter;
    public Bepu.BEPUutilities.Vector3 SupporterPosition;

    /// <summary>What <see cref="Entity"/> was last given, to notice a change on the component.</summary>
    public float Mass;

    /// <summary>BEPU owns this body's motion on this side.</summary>
    public bool Dynamic;

    /// <summary>
    /// Asleep in Box2D and in vertical physics, and just where it was. BEPU holds it still and it is not read again until
    /// something wakes it.
    /// </summary>
    public bool AtRest;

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
