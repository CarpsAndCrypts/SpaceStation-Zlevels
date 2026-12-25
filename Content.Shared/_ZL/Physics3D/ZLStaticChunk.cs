using System.Numerics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities.Prefabs;
using BepuVector3 = Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.Vector3;

namespace Content.Shared.ZL.Physics3D;

/// <summary>The colliders of one 16 by 16 piece of a grid: its floor and what is anchored on it. Never networked.</summary>
public sealed class ZLStaticChunk
{
    public const int Size = 16;

    public required EntityUid Grid;
    public required Vector2i Index;

    /// <summary>Null for a piece with nothing solid in it.</summary>
    public CompoundBody? Entity;

    /// <summary>The world <see cref="Entity"/> is in.</summary>
    public Space? World;

    /// <summary>BEPU puts a compound's origin at its centre. This is where that is on the grid.</summary>
    public BepuVector3 Centre;

    /// <summary>The anchored entities that have a collider here, with their height in metres above their level's floor.</summary>
    public readonly Dictionary<EntityUid, float> Entities = new();

    public readonly HashSet<Vector2i> Floors = new();

    public bool Dirty = true;
    public TimeSpan LastNear;

    /// <summary>The grid's pose that <see cref="Entity"/> was last put at.</summary>
    public Vector2 GridPosition;
    public Angle GridRotation;
    public float LevelBottom;
}

/// <summary>One shape in a <see cref="ZLStaticChunk"/>: a floor slab, or a fixture of an anchored entity.</summary>
public sealed class ZLStaticPiece
{
    /// <summary>Invalid for a floor, which everything solid collides with.</summary>
    public EntityUid Owner;
    public int Layer;
    public int Mask;
}
