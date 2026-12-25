using System.Linq;
using System.Numerics;
using Content.Shared.Physics;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries.MobileCollidables;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionShapes;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionShapes.ConvexShapes;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities.Prefabs;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Materials;
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;
using MathHelper = Robust.Shared.Maths.MathHelper;
using Quaternion = Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.Quaternion;
using Vector2 = System.Numerics.Vector2;
using Vector3 = Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.Vector3;

namespace Content.Shared.ZL.Physics3D;

/// <summary>
/// Gives BEPU the floors, and the walls and other anchored things, near 3D bodies. Server and client each build them from
/// the tiles and entities they have, so they are never entities, never sent and never saved.
/// </summary>
public sealed partial class ZLStaticGeometrySystem : EntitySystem
{
    /// <summary>What blocks tall things (walls, windows, doors) fills its level. The rest (tables, railings) is this high.</summary>
    private const float LowHeight = 1f;

    private const int TallLayers = (int) (CollisionGroup.Impassable | CollisionGroup.HighImpassable);

    private const float SlabThickness = 0.2f;

    /// <summary>
    /// How far a slab's top is under its level. The z-levels' own ground holds a body whose middle is over a floor, so it
    /// does not catch on the seams between slabs. The slab is only a ceiling.
    /// </summary>
    private const float SlabDrop = 0.01f;

    /// <summary>A grid slower than this counts as standing, in m/s and in radians per second.</summary>
    private const float StillSpeed = 0.01f;

    private static readonly TimeSpan IdleTime = TimeSpan.FromSeconds(10);

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _xforms = default!;
    [Dependency] private ZLPhysics3DSystem _worlds = default!;
    [Dependency] private ZLSharedZLevelsSystem _levels = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;
    [Dependency] private EntityQuery<ZLCollider3DComponent> _colliderQuery = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<ZLZLevelHighGroundComponent> _highGroundQuery = default!;
    [Dependency] private EntityQuery<ZLZMapComponent> _zMapQuery = default!;

    private readonly Dictionary<(EntityUid Grid, Vector2i Index), ZLStaticChunk> _chunks = new();
    private readonly Dictionary<EntityUid, ZLStaticChunk> _owners = new();

    /// <summary>
    /// Where something changed since the last step, in the grid's terms. One area for each chunk, as an explosion or a
    /// grid that loads changes thousands of tiles at once.
    /// </summary>
    private readonly Dictionary<(EntityUid Grid, Vector2i Index), Box2> _changed = new();

    private readonly List<(Space World, Box2 Bounds)> _areas = new();

    private readonly List<ZLStaticChunk> _scratch = new();
    private List<Entity<MapGridComponent>> _grids = new();

    /// <summary>Raised at most once a step, with the places where colliders changed.</summary>
    public event Action<IReadOnlyList<(Space World, Box2 Bounds)>>? Rebuilt;

    public int ChunkCount => _chunks.Count;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<TileChangedEvent>(OnTileChanged);
        SubscribeLocalEvent<AnchorStateChangedEvent>(OnAnchorChanged);
        SubscribeLocalEvent<CollisionChangeEvent>(OnCollisionChanged);
        SubscribeLocalEvent<CollisionLayerChangeEvent>(OnLayerChanged);
        SubscribeLocalEvent<PhysicsBodyTypeChangedEvent>(OnBodyTypeChanged);
    }

    /// <summary>Whether this anchored entity is in BEPU's world.</summary>
    public bool HasCollider(EntityUid uid) => _owners.ContainsKey(uid);

    /// <summary>The grid whose colliders this anchored entity's are among.</summary>
    public EntityUid? GridOf(EntityUid uid) => _owners.GetValueOrDefault(uid)?.Grid;

    public bool HasFloor(EntityUid grid, Vector2i tile)
    {
        return _chunks.TryGetValue((grid, ChunkOf(tile)), out var chunk) && chunk.Floors.Contains(tile);
    }

    /// <summary>The bottom and top of an anchored entity's collider, in metres above the floor of depth 0.</summary>
    public bool TryGetHeights(EntityUid uid, out float bottom, out float top)
    {
        bottom = 0f;
        top = 0f;
        if (!_owners.TryGetValue(uid, out var chunk))
            return false;

        bottom = LevelBottom(chunk.Grid);
        top = bottom + chunk.Entities[uid].Height;
        return true;
    }

    /// <summary>
    /// The bottom and top an anchored entity's collider has or would have, loaded or not, in metres above the floor of
    /// depth 0. False for what 3D bodies do not collide with in BEPU.
    /// </summary>
    public bool TryGetSolidHeights(EntityUid uid, out float bottom, out float top)
    {
        bottom = 0f;
        top = 0f;
        if (!_xformQuery.TryComp(uid, out var xform)
            || xform.GridUid is not { } grid
            || !_fixturesQuery.TryComp(uid, out var fixtures)
            || !TryGetHeight(uid, xform, fixtures, out var height))
            return false;

        bottom = LevelBottom(grid);
        top = bottom + height;
        return true;
    }

    /// <summary>Whether BEPU, rather than Box2D, keeps a body and an anchored entity apart.</summary>
    internal bool Holds(ZLBody3DState body, EntityUid structure)
    {
        return _owners.TryGetValue(structure, out var chunk) && SharesFrame(body, chunk);
    }

    /// <summary>
    /// A body's velocity is relative to what it rides on, and a chunk has none of its own. That is only right for what
    /// moves together, or not at all.
    /// </summary>
    internal static bool SharesFrame(ZLBody3DState body, ZLStaticChunk chunk)
    {
        return body.Frame == chunk.Frame || body.FrameStill && chunk.Still;
    }

    /// <summary>The ship that a grid is a deck of, or the grid itself, and whether it is standing still.</summary>
    internal (EntityUid Frame, bool Still) GetFrame(EntityUid grid)
    {
        var frame = _levels.TryGetGridNetwork(grid, out var network) ? network.Owner : grid;
        var still = !_physicsQuery.TryComp(grid, out var physics)
                    || physics.LinearVelocity.Length() < StillSpeed && MathF.Abs(physics.AngularVelocity) < StillSpeed;
        return (frame, still);
    }

    /// <summary>Sees to it that what is solid in this area is loaded, on this level and those above and below.</summary>
    public void EnsureNear(EntityUid map, Box2 worldBounds)
    {
        EnsureLevel(map, worldBounds);

        if (!_zMapQuery.TryComp(map, out var level))
            return;

        if (_levels.TryMapUp((map, level), out var above))
            EnsureLevel(above, worldBounds);

        if (_levels.TryMapDown((map, level), out var below))
            EnsureLevel(below, worldBounds);
    }

    private void EnsureLevel(EntityUid map, Box2 worldBounds)
    {
        _grids.Clear();
        _maps.FindGridsIntersecting(map, worldBounds, ref _grids, approx: true, includeMap: true);

        foreach (var grid in _grids)
        {
            var local = _xforms.GetInvWorldMatrix(grid.Owner).TransformBox(worldBounds);
            var size = ZLStaticChunk.Size * grid.Comp.TileSize;

            for (var x = (int) MathF.Floor(local.Left / size); x <= (int) MathF.Floor(local.Right / size); x++)
            {
                for (var y = (int) MathF.Floor(local.Bottom / size); y <= (int) MathF.Floor(local.Top / size); y++)
                {
                    var index = new Vector2i(x, y);
                    if (!_chunks.TryGetValue((grid.Owner, index), out var chunk))
                    {
                        chunk = new ZLStaticChunk { Grid = grid.Owner, Index = index };
                        _chunks.Add((grid.Owner, index), chunk);
                    }

                    chunk.LastNear = _timing.CurTime;
                    if (chunk.Dirty)
                        Build(chunk, grid.Comp);
                }
            }
        }

        _grids.Clear();
    }

    /// <summary>Once a step: drops what nobody is near, rebuilds what changed, and keeps up with grids that moved.</summary>
    internal void Maintain()
    {
        _scratch.Clear();
        _scratch.AddRange(_chunks.Values);

        foreach (var chunk in _scratch)
        {
            if (TerminatingOrDeleted(chunk.Grid)
                || !_gridQuery.TryComp(chunk.Grid, out var grid)
                || _xformQuery.Comp(chunk.Grid).MapUid is not { } map
                || !_worlds.Enabled
                || _timing.CurTime - chunk.LastNear > IdleTime)
            {
                Drop(chunk);
                continue;
            }

            if (chunk.Dirty)
                Build(chunk, grid);
            else
                Place(chunk, map);
        }

        _scratch.Clear();

        if (_changed.Count == 0)
            return;

        _areas.Clear();
        foreach (var ((grid, _), bounds) in _changed)
        {
            if (!TerminatingOrDeleted(grid)
                && _xformQuery.Comp(grid).MapUid is { } map
                && _worlds.FindWorld(map) is { } world)
                _areas.Add((world, _xforms.GetWorldMatrix(grid).TransformBox(bounds)));
        }

        _changed.Clear();

        if (_areas.Count > 0)
            Rebuilt?.Invoke(_areas);
    }

    public void Unload()
    {
        foreach (var chunk in _chunks.Values.ToArray())
        {
            Drop(chunk);
        }
    }

    private void Drop(ZLStaticChunk chunk)
    {
        Clear(chunk);
        _chunks.Remove((chunk.Grid, chunk.Index));
    }

    private void Clear(ZLStaticChunk chunk)
    {
        if (chunk.Entity != null)
            chunk.World?.Remove(chunk.Entity);

        chunk.Entity = null;
        chunk.World = null;
        chunk.Floors.Clear();

        foreach (var uid in chunk.Entities.Keys)
        {
            // A split grid's walls may already be in another chunk.
            if (_owners.GetValueOrDefault(uid) == chunk)
                _owners.Remove(uid);
        }

        chunk.Entities.Clear();
    }

    private void Build(ZLStaticChunk chunk, MapGridComponent grid)
    {
        Clear(chunk);
        chunk.Dirty = false;

        if (_xformQuery.Comp(chunk.Grid).MapUid is not { } map)
            return;

        var pieces = new List<CompoundChildData>();
        AddFloors(chunk, grid, pieces);
        AddStructures(chunk, grid, pieces);

        if (pieces.Count == 0)
            return;

        // On the whole too: BEPU falls back on it whenever the material of the body it meets changes.
        var body = new CompoundBody(pieces) { Material = Smooth() };
        chunk.Centre = body.Position;
        chunk.Entity = body;
        body.CollisionInformation.Tag = chunk;
        Place(chunk, map);
    }

    /// <summary>Puts a chunk where its grid is now, in the world its map belongs to now.</summary>
    private void Place(ZLStaticChunk chunk, EntityUid map)
    {
        if (chunk.Entity is not { } body)
            return;

        (chunk.Frame, chunk.Still) = GetFrame(chunk.Grid);

        var (position, rotation) = _xforms.GetWorldPositionRotation(chunk.Grid);
        var bottom = LevelBottom(chunk.Grid);
        var world = _worlds.GetWorld(map);

        if (chunk.World == world
            && chunk.GridPosition == position
            && chunk.GridRotation == rotation
            && chunk.LevelBottom == bottom)
            return;

        chunk.GridPosition = position;
        chunk.GridRotation = rotation;
        chunk.LevelBottom = bottom;

        var centre = rotation.RotateVec(new Vector2(chunk.Centre.X, chunk.Centre.Y)) + position;
        body.Position = new Vector3(centre.X, centre.Y, chunk.Centre.Z + bottom);
        body.Orientation = Turn(rotation);

        if (chunk.World == world)
            return;

        chunk.World?.Remove(body);
        chunk.World = world;
        world.Add(body);
    }

    private float LevelBottom(EntityUid grid)
    {
        return _zMapQuery.TryComp(_xformQuery.Comp(grid).MapUid, out var level)
            ? level.Depth * ZLPhysics3DSystem.LevelHeight
            : 0f;
    }

    private void AddFloors(ZLStaticChunk chunk, MapGridComponent grid, List<CompoundChildData> pieces)
    {
        var first = chunk.Index * ZLStaticChunk.Size;
        var open = new List<(int Left, int Right, int Bottom)>();

        // Runs of floor along each row, carried up through the rows above that have the same run.
        for (var y = 0; y <= ZLStaticChunk.Size; y++)
        {
            var runs = new List<(int Left, int Right)>();
            for (var x = 0; y < ZLStaticChunk.Size && x < ZLStaticChunk.Size; x++)
            {
                var tile = first + new Vector2i(x, y);
                if (!_maps.TryGetTileRef(chunk.Grid, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty)
                    continue;

                chunk.Floors.Add(tile);
                if (runs.Count > 0 && runs[^1].Right == x)
                    runs[^1] = (runs[^1].Left, x + 1);
                else
                    runs.Add((x, x + 1));
            }

            for (var i = open.Count - 1; i >= 0; i--)
            {
                var box = open[i];
                if (runs.Remove((box.Left, box.Right)))
                    continue;

                open.RemoveAt(i);
                var min = (Vector2) (first + new Vector2i(box.Left, box.Bottom)) * grid.TileSize;
                var max = (Vector2) (first + new Vector2i(box.Right, y)) * grid.TileSize;
                pieces.Add(Piece(
                    new BoxShape(max.X - min.X, max.Y - min.Y, SlabThickness),
                    new RigidTransform(new Vector3(
                        (min.X + max.X) / 2f,
                        (min.Y + max.Y) / 2f,
                        -SlabDrop - SlabThickness / 2f)),
                    new ZLStaticPiece { Chunk = chunk }));
            }

            foreach (var (left, right) in runs)
            {
                open.Add((left, right, y));
            }
        }
    }

    private void AddStructures(ZLStaticChunk chunk, MapGridComponent grid, List<CompoundChildData> pieces)
    {
        var first = chunk.Index * ZLStaticChunk.Size;

        for (var x = 0; x < ZLStaticChunk.Size; x++)
        {
            for (var y = 0; y < ZLStaticChunk.Size; y++)
            {
                var tile = first + new Vector2i(x, y);
                var anchored = _maps.GetAnchoredEntitiesEnumerator(chunk.Grid, grid, tile);
                while (anchored.MoveNext(out var uid))
                {
                    AddStructure(chunk, uid.Value, tile, pieces);
                }
            }
        }
    }

    private void AddStructure(ZLStaticChunk chunk, EntityUid uid, Vector2i tile, List<CompoundChildData> pieces)
    {
        var xform = _xformQuery.Comp(uid);
        if (!_fixturesQuery.TryComp(uid, out var fixtures) || !TryGetHeight(uid, xform, fixtures, out var height))
            return;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            var (shape, centre, turn) = Extrude(fixture.Shape, height);
            var place = xform.LocalRotation.RotateVec(new Vector2(centre.X, centre.Y)) + xform.LocalPosition;

            pieces.Add(Piece(
                shape,
                new RigidTransform(
                    new Vector3(place.X, place.Y, centre.Z),
                    Quaternion.Concatenate(turn, Turn(xform.LocalRotation))),
                new ZLStaticPiece { Chunk = chunk, Owner = uid, Layer = fixture.CollisionLayer, Mask = fixture.CollisionMask }));

            chunk.Entities[uid] = (tile, height);
            _owners[uid] = chunk;
        }
    }

    private bool TryGetHeight(EntityUid uid, TransformComponent xform, FixturesComponent fixtures, out float height)
    {
        height = 0f;

        // Stairs and ramps are the z-levels' own ground.
        if (TerminatingOrDeleted(uid)
            || !xform.Anchored
            || !_physicsQuery.TryComp(uid, out var physics)
            || !physics.CanCollide
            || physics.BodyType != BodyType.Static
            || _highGroundQuery.HasComp(uid)
            || _bodyQuery.HasComp(uid))
            return false;

        var layers = 0;
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (fixture.Hard)
                layers |= fixture.CollisionLayer;
        }

        height = _colliderQuery.CompOrNull(uid)?.Height
                 ?? ((layers & TallLayers) != 0 ? ZLPhysics3DSystem.LevelHeight : LowHeight);
        return true;
    }

    /// <summary>A flat shape stood up from the floor, with where its middle is and how BEPU's version has to be turned.</summary>
    private static (ConvexShape Shape, Vector3 Centre, Quaternion Turn) Extrude(IPhysShape flat, float height)
    {
        if (flat is PhysShapeCircle circle)
        {
            // BEPU's cylinders stand along Y.
            return (new CylinderShape(height, circle.Radius),
                new Vector3(circle.Position.X, circle.Position.Y, height / 2f),
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f));
        }

        Box2 bounds;
        if (flat is PolygonShape polygon && polygon.VertexCount > 0)
        {
            bounds = Box2.FromTwoPoints(polygon.Vertices[0], polygon.Vertices[0]);
            for (var i = 0; i < polygon.VertexCount; i++)
            {
                bounds = bounds.ExtendToContain(polygon.Vertices[i]);
            }

            var box = true;
            for (var i = 0; i < polygon.VertexCount; i++)
            {
                var corner = polygon.Vertices[i];
                box &= (MathHelper.CloseTo(corner.X, bounds.Left) || MathHelper.CloseTo(corner.X, bounds.Right))
                       && (MathHelper.CloseTo(corner.Y, bounds.Bottom) || MathHelper.CloseTo(corner.Y, bounds.Top));
            }

            // Diagonal walls and the like.
            if (!box || polygon.VertexCount != 4)
            {
                var corners = new List<Vector3>();
                for (var i = 0; i < polygon.VertexCount; i++)
                {
                    var corner = polygon.Vertices[i];
                    corners.Add(new Vector3(corner.X, corner.Y, 0f));
                    corners.Add(new Vector3(corner.X, corner.Y, height));
                }

                var hull = new ConvexHullShape(corners, out var middle);
                return (hull, middle, Quaternion.Identity);
            }
        }
        else
        {
            bounds = flat.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0);
        }

        return (new BoxShape(bounds.Width, bounds.Height, height),
            new Vector3(bounds.Center.X, bounds.Center.Y, height / 2f),
            Quaternion.Identity);
    }

    /// <remarks>
    /// No friction: the game's own floor friction is already in a body's velocity. No bounce either: the controller works
    /// that out.
    /// </remarks>
    private static CompoundChildData Piece(ConvexShape shape, RigidTransform place, ZLStaticPiece piece)
    {
        return new CompoundChildData
        {
            Entry = new CompoundShapeEntry(shape, place),
            Tag = piece,
            Material = Smooth(),
        };
    }

    private static Material Smooth() => new(0f, 0f, 0f);

    private static Quaternion Turn(Angle angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float) angle.Theta);

    private static Vector2i ChunkOf(Vector2i tile)
    {
        return new Vector2i(
            (int) MathF.Floor(tile.X / (float) ZLStaticChunk.Size),
            (int) MathF.Floor(tile.Y / (float) ZLStaticChunk.Size));
    }

    private void OnTileChanged(ref TileChangedEvent args)
    {
        if (_worlds.BodyCount == 0 && _chunks.Count == 0)
            return;

        foreach (var change in args.Changes)
        {
            if (change.NewTile.IsEmpty != change.OldTile.IsEmpty)
                Changed(args.Entity.Owner, args.Entity.Comp, change.GridIndices);
        }
    }

    private void OnAnchorChanged(ref AnchorStateChangedEvent args)
    {
        if (_worlds.BodyCount == 0 && _chunks.Count == 0)
            return;

        StructureChanged(args.Entity);

        // One that comes loose is no longer found as anchored, and may be in no chunk that is loaded.
        if (!args.Transform.Anchored && _gridQuery.TryComp(args.Transform.GridUid, out var grid))
            NoteChange(args.Transform.GridUid.Value, grid, args.Transform.LocalPosition);
    }

    private void OnCollisionChanged(ref CollisionChangeEvent args) => StructureChanged(args.BodyUid);

    private void OnLayerChanged(ref CollisionLayerChangeEvent args) => StructureChanged(args.Body.Owner);

    private void OnBodyTypeChanged(ref PhysicsBodyTypeChangedEvent args) => StructureChanged(args.Entity);

    private void StructureChanged(EntityUid uid)
    {
        if (_worlds.BodyCount == 0 && _chunks.Count == 0)
            return;

        // Where its collider is, and where it is now: a grid that splits changes the one before the other.
        if (_owners.TryGetValue(uid, out var chunk))
        {
            if (_gridQuery.TryComp(chunk.Grid, out var oldGrid))
                Changed(chunk.Grid, oldGrid, chunk.Entities[uid].Tile);
        }

        if (!_xformQuery.TryComp(uid, out var xform)
            || !xform.Anchored
            || xform.GridUid is not { } gridUid
            || !_gridQuery.TryComp(gridUid, out var grid))
            return;

        Changed(gridUid, grid, _maps.LocalToTile(gridUid, grid, xform.Coordinates));
    }

    private void Changed(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        // Without a chunk too: a body at rest does not keep one loaded, and may stand on what changed.
        if (_chunks.TryGetValue((gridUid, ChunkOf(tile)), out var chunk))
            chunk.Dirty = true;

        NoteChange(gridUid, grid, ((Vector2) tile + new Vector2(0.5f, 0.5f)) * grid.TileSize);
    }

    private void NoteChange(EntityUid gridUid, MapGridComponent grid, Vector2 place)
    {
        var key = (gridUid, ChunkOf(new Vector2i((int) MathF.Floor(place.X / grid.TileSize), (int) MathF.Floor(place.Y / grid.TileSize))));
        var bounds = Box2.CenteredAround(place, grid.TileSizeVector * 3f);
        _changed[key] = _changed.TryGetValue(key, out var known) ? known.Union(bounds) : bounds;
    }
}
