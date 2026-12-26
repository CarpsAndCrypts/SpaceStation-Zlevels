// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using System.Numerics;
using Robust.Shared.Analyzers;
using Content.Shared.Gravity;
using Content.Shared.Inventory;
using JetBrains.Annotations;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared.ZL.Core;

public abstract partial class ZLSharedZLevelsSystem
{
    /// <summary>Bodies that moved since the last step. Holds nothing between steps.</summary>
    private readonly HashSet<EntityUid> _dirtyMovementBodies = new();

    private readonly List<EntityUid> _dirtyScratch = new();

    /// <summary>
    /// Returns the last cached distance to the floor.
    /// </summary>
    /// <param name="target">The entity, the distance to the floor which we calculate</param>
    /// <returns></returns>
    [PublicAPI]
    public float DistanceToGround(Entity<ZLZPhysicsComponent?> target)
    {
        if (!Resolve(target, ref target.Comp, false))
            return 0;

        return target.Comp.LocalPosition - target.Comp.CachedGroundHeight;
    }

    /// <summary>
    /// SpaceStation-Zlevels: whether something whose throw is over is still in the air, so that its landing is for vertical
    /// physics to report.
    /// </summary>
    public bool LandsLater(EntityUid uid)
    {
        return DistanceToGround(uid) > (_arcQuery.HasComp(uid) ? AirborneHeightThreshold : 0.5f);
    }

    /// <summary>Scratch for <see cref="OnTileChanged"/>. Holds nothing between calls.</summary>
    private readonly HashSet<EntityUid> _onChangedTile = new();

    /// <summary>
    /// SpaceStation-Zlevels: a broadcast, because a level that is a map holding grids changes its tiles on a grid, never on the
    /// map. Only a tile that became floor or stopped being floor changes the ground. Each body on it has its ground
    /// worked out again and hears <see cref="ZLZTileEnteredEvent"/>, which is how the void learns of a floor taken
    /// up under something.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnTileChanged(ref TileChangedEvent args)
    {
        var grid = args.Entity;

        // Stock's dungeon job keeps writing tiles to a planet grid while the planet is being deleted.
        if (TerminatingOrDeleted(grid.Owner) || !TryComp(grid.Owner, out TransformComponent? gridXform))
            return;

        var mapId = gridXform.MapID;
        if (mapId == MapId.Nullspace)
            return;

        foreach (var change in args.Changes)
        {
            if (change.NewTile.IsEmpty == change.OldTile.IsEmpty)
                continue;

            // A map-wide box: what stood on a tile that was taken up is no longer in the grid's own lookup.
            _onChangedTile.Clear();
            var centre = _map.GridTileToWorldPos(grid.Owner, grid.Comp, change.GridIndices);
            var box = Box2.CenteredAround(centre, grid.Comp.TileSizeVector);
            _lookup.GetEntitiesIntersecting(mapId, box, _onChangedTile, LookupFlags.Uncontained);
            foreach (var uid in _onChangedTile)
            {
                if (!ZPhysicsQuery.TryComp(uid, out var zComp))
                    continue;

                RequestCacheMovement((uid, zComp), groundChanged: true);
                RefreshBody((uid, zComp));
            }
        }
    }

    /// <param name="groundChanged">
    /// SpaceStation-Zlevels: the floor under the body may be different although it is on the same tile: the tile was changed,
    /// the body changed level, or it has only just appeared.
    /// </param>
    private void RequestCacheMovement(Entity<ZLZPhysicsComponent> entity, bool force = true, bool groundChanged = false)
    {
        var tile = _transform.GetGridOrMapTilePosition(entity);

        if (tile == entity.Comp.CachedTile && !force)
            return;

        var moved = tile != entity.Comp.CachedTile;
        entity.Comp.CachedTile = tile;
        var groundHeight = ComputeGroundHeightInternal((entity, entity), out var sticky);
        if (entity.Comp.CachedGroundHeight != groundHeight)
        {
            entity.Comp.CachedGroundHeight = groundHeight;
            DirtyField(entity.Owner, entity.Comp, nameof(ZLZPhysicsComponent.CachedGroundHeight));
        }

        if (entity.Comp.CachedStickyGround != sticky)
        {
            entity.Comp.CachedStickyGround = sticky;
            DirtyField(entity.Owner, entity.Comp, nameof(ZLZPhysicsComponent.CachedStickyGround));
        }

        // SpaceStation-Zlevels: told only when the body comes over a new tile or its ground changes, not every tick.
        if (moved || groundChanged)
        {
            var ev = new ZLZTileEnteredEvent();
            RaiseLocalEvent(entity, ref ev);
        }
    }

    [SubscribeLocalEvent]
    private void OnMoveEvent(Entity<ZLZPhysicsComponent> entity, ref MoveEvent args)
    {
        _dirtyMovementBodies.Add(entity);
    }

    [SubscribeLocalEvent]
    private void OnZLevelMapMove(Entity<ZLZPhysicsComponent> ent, ref ZLZLevelMapMoveEvent args)
    {
        RequestCacheMovement(ent, groundChanged: true);
    }

    /// <summary>
    /// SpaceStation-Zlevels: works out the ground under a body again where it stands. For when what counts as ground changed
    /// though the body did not move: it came into a stairwell, or left one.
    /// </summary>
    [PublicAPI]
    public void RecacheGround(Entity<ZLZPhysicsComponent> entity)
    {
        RequestCacheMovement(entity);
        RefreshBody(entity);
    }

    [SubscribeLocalEvent]
    private void OnGravityChanged(ref GravityChangedEvent args)
    {
        // The server decides, and sends the ground and the gravity it finds. A client may not have the level below.
        if (_net.IsClient)
            return;

        var changed = args.ChangedGridIndex;
        var changedIsMap = _mapQuery.HasComp(changed);
        if (!changedIsMap && !_gridQuery.HasComp(changed))
            return;

        var mapUid = changedIsMap ? changed : Transform(changed).MapUid;
        if (mapUid is not { } map || !_zMapQuery.TryComp(map, out var mapComp) ||
            !TryMapUp((map, mapComp), out var above))
            return;

        var query = EntityQueryEnumerator<ZLZPhysicsComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var physics, out var xform))
        {
            if (xform.MapUid != above.Owner)
                continue;

            // A body over the changed grid, its holes included. Asking one that is not costs nothing but the asking.
            var worldPos = _transform.GetWorldPosition(uid);
            if (!changedIsMap && !GridCovers(changed, worldPos))
                continue;

            var entity = (uid, physics);
            RequestCacheMovement(entity, groundChanged: true);
            RefreshBody(entity);
            UpdateGravityState(entity);
        }
    }

    /// <summary>
    /// Whether the corresponding position on the immediately lower Z-level is on a grid with vanilla gravity.
    /// </summary>
    [PublicAPI]
    public bool HasGravityBelow(Entity<ZLZPhysicsComponent> target)
    {
        if (TerminatingOrDeleted(target.Owner))
            return false;

        var xform = Transform(target);
        if (xform.MapUid is not { } map || !_zMapQuery.TryComp(map, out var mapComp) ||
            !TryMapDown((map, mapComp), out var below))
            return false;

        return GravityReaches(below, _transform.GetWorldPosition(target));
    }

    /// <summary>Scratch for <see cref="GravityReaches"/>. Holds nothing between calls.</summary>
    private List<Entity<MapGridComponent>> _gravityGrids = new();

    /// <summary>
    /// SpaceStation-Zlevels: whether vanilla gravity pulls at a point of a level. Over a floor it is that floor's grid that
    /// says. Over no floor, a map with gravity of its own pulls everywhere, and a grid with gravity pulls through its
    /// own holes: anywhere inside the box its tiles span. Open space with no grid round it pulls on nothing.
    /// </summary>
    [PublicAPI]
    public bool GravityReaches(EntityUid map, Vector2 worldPos)
    {
        if (_map.TryFindGridAt(map, worldPos, out var gridUid, out _))
            return _gravity.EntityGridOrMapHaveGravity(gridUid);

        if (_gravity.EntityGridOrMapHaveGravity(map))
            return true;

        _gravityGrids.Clear();
        var box = Box2.CenteredAround(worldPos, new Vector2(0.4f, 0.4f));
        _map.FindGridsIntersecting(map, box, ref _gravityGrids, approx: true, includeMap: false);

        var reaches = false;
        foreach (var grid in _gravityGrids)
        {
            if (!GridCovers(grid.Owner, worldPos, grid.Comp) || !_gravity.EntityGridOrMapHaveGravity(grid.Owner))
                continue;

            reaches = true;
            break;
        }

        _gravityGrids.Clear();
        return reaches;
    }

    /// <summary>
    /// SpaceStation-Zlevels: whether a point lies inside the box a grid's tiles span, floor there or not.
    /// </summary>
    private bool GridCovers(EntityUid gridUid, Vector2 worldPos, MapGridComponent? grid = null)
    {
        if (!_gridQuery.Resolve(gridUid, ref grid, false))
            return false;

        var local = Vector2.Transform(worldPos, _transform.GetInvWorldMatrix(gridUid));
        return grid.LocalAABB.Contains(local);
    }

    /// <summary>
    /// Computes the "ground height" relative to the entity's current Z-level.
    /// Returns values where 0 means ground on the same level, -1 means ground one level below,
    /// and intermediate values are possible for high ground entities (stairs).
    /// </summary>
    private float ComputeGroundHeightInternal(Entity<ZLZPhysicsComponent?> target, out bool stickyGround, int maxFloors = 1)
    {
        stickyGround = false;

        if (!Resolve(target, ref target.Comp, false))
            return 0;

        var xform = Transform(target);
        if (!_zMapQuery.TryComp(xform.MapUid, out var zMapComp))
            return 0;

        var worldPos = _transform.GetWorldPosition(target);

        //Select current map by default
        Entity<ZLZMapComponent> checkingMap = (xform.MapUid.Value, zMapComp);

        for (var floor = 0; floor <= maxFloors; floor++)
        {
            if (floor != 0) //Select map below
            {
                // SpaceStation-Zlevels: a planet's ground (a map with a biome) empties tiles of its own wherever a chunk far from
                // players is unloaded, and the earth round a village's basements lies under the whole planet. On such
                // a map an empty tile is a way down only where the site dug a hole on purpose, over a basement's stair
                // or ladder; anywhere else the body stands at this level's height, as on ground.
                if (_biomeQuery.HasComp(checkingMap) && !IsDugHole(checkingMap, worldPos))
                    return -(floor - 1);

                // SpaceStation-Zlevels: with no level below, the body stands at this level's height. What happens over
                // nothing is not a fall that is tried every tick: under the lowest level of a station is open space.
                if (!TryMapOffset((checkingMap.Owner, checkingMap.Comp), -floor, out var tempCheckingMap))
                    return -(floor - 1);

                checkingMap = tempCheckingMap;
            }

            // Find whichever grid (structure or planet) provides the floor here. With no floor on the level below,
            // the body falls on only where gravity reaches that spot: a hole in a deck under a hole in a deck, or
            // the air over a planet. Open space, and a hole in a weightless grid, hold it at the level above.
            if (!_map.TryFindGridAt(checkingMap, worldPos, out var gridUid, out var grid))
            {
                if (floor == 0)
                    continue;

                return GravityReaches(checkingMap, worldPos) || Steers(target) ? -floor : -(floor - 1);
            }

            var gridTile = _map.WorldToTile(gridUid, grid, worldPos);

            // SpaceStation-Zlevels: the highest piece of high ground on the tile counts, not whichever is found first.
            var gridLocal = _map.WorldToLocal(gridUid, grid, worldPos) / grid.TileSize;
            var local = new Vector2((gridLocal.X % 1 + 1) % 1, (gridLocal.Y % 1 + 1) % 1);
            float? best = null;
            var bestSticky = false;

            var query = _map.GetAnchoredEntities(gridUid, grid, gridTile);
            while (query.MoveNext(out var uid))
            {
                if (!_zHighGroundQuery.TryComp(uid, out var heightComp) || heightComp.HeightCurve.Count == 0)
                    continue;

                var height = HighGroundHeight(heightComp, Transform(uid.Value).LocalRotation.GetCardinalDir(), local);
                if (best != null && height <= best)
                    continue;

                best = height;
                bestSticky = heightComp.Stick && target.Comp.Velocity < 0 && target.Comp.Velocity > -2f;
            }

            // Lower-level ground only catches an automatic fall when its grid has gravity. A sticky ramp or a
            // railed stairwell remains a deliberate way between levels when that grid is weightless.
            if (floor != 0 && !_gravity.EntityGridOrMapHaveGravity(gridUid) &&
                !target.Comp.InStairwell && !bestSticky && !Steers(target))
                return -(floor - 1);

            if (best is { } ground)
            {
                stickyGround = bestSticky;
                return -floor + ground;
            }

            //No ZEntities found, check floor tiles
            if (_map.TryGetTileRef(gridUid, grid, gridTile, out var tileRef) &&
                !tileRef.Tile.IsEmpty)
                return -floor; // tile ground has groundY == 0 -> -floor
        }

        // SpaceStation-Zlevels: a hole dug through a planet's ground with nothing under it holds the body at this level's height.
        if (_biomeQuery.HasComp(xform.MapUid))
            return 0;

        return -maxFloors;
    }

    /// <summary>SpaceStation-Zlevels: whether a site dug the tile of <paramref name="map"/> at a point on purpose, as a way down.</summary>
    private bool IsDugHole(EntityUid map, Vector2 worldPos)
    {
        if (!_dugHolesQuery.TryComp(map, out var dug) || dug.Holes.Count == 0 || !_gridQuery.TryComp(map, out var grid))
            return false;

        return dug.Holes.Contains(_map.WorldToTile(map, grid, worldPos));
    }

    private bool CanAutomaticallyDescend(Entity<ZLZPhysicsComponent> ent)
    {
        return ent.Comp.InStairwell || ent.Comp.CachedStickyGround || HasGravityBelow(ent) || Steers(ent);
    }

    /// <summary>
    /// SpaceStation-Zlevels: whether somebody has a jetpack on, which takes them up and down by themselves. Where nothing pulls
    /// at anybody else, the level they are on does not hold them.
    /// </summary>
    private bool Steers(EntityUid uid)
    {
        return _physics3D.Enabled
               && _jetpackUserQuery.TryComp(uid, out var user)
               && user.LifeStage < ComponentLifeStage.Stopping;
    }

    /// <summary>The height of a piece of high ground (stairs, a ramp) at a point inside its tile, 0 to 1 each way.</summary>
    private static float HighGroundHeight(ZLZLevelHighGroundComponent heightComp, Direction dir, Vector2 local)
    {
        var curve = heightComp.HeightCurve;
        if (curve.Count == 1)
            return curve[0];

        var t = dir switch
        {
            Direction.East => heightComp.Corner ? (local.X + 1f - local.Y) / 2f : local.X,
            Direction.West => heightComp.Corner ? (1f - local.X + local.Y) / 2f : 1f - local.X,
            Direction.North => heightComp.Corner ? (local.X + local.Y) / 2f : local.Y,
            Direction.South => heightComp.Corner ? (1f - local.X + 1f - local.Y) / 2f : 1f - local.Y,
            _ => 0.5f,
        };

        t = float.Clamp(t, 0f, 1f);

        var step = 1f / (curve.Count - 1);
        var index = (int)(t / step);
        var frac = (t - index * step) / step;

        var y0 = curve[Math.Clamp(index, 0, curve.Count - 1)];
        var y1 = curve[Math.Clamp(index + 1, 0, curve.Count - 1)];

        return MathHelper.Lerp(y0, y1, frac);
    }

    /// <summary>
    /// Checks whether there is a ceiling above the specified entity (tiles on the layer above).
    /// If there are no Z-levels above, false will be returned.
    /// </summary>
    [PublicAPI]
    public bool HasTileAbove(EntityUid ent, Entity<ZLZMapComponent?>? currentMapUid = null)
    {
        currentMapUid ??= Transform(ent).MapUid;

        if (currentMapUid is null)
            return false;

        if (!TryMapUp(currentMapUid.Value, out var mapAboveUid))
            return false;

        var worldPos = _transform.GetWorldPosition(ent);
        if (!_map.TryFindGridAt(mapAboveUid, worldPos, out var gridUid, out var grid))
            return false;

        if (_map.TryGetTileRef(gridUid, grid, worldPos, out var tileRef) &&
            !tileRef.Tile.IsEmpty)
            return true;

        return false;
    }

    /// <summary>
    /// Checks whether any grid on the map above has a non-empty tile at the given world position.
    /// World-position overload of <see cref="HasTileAbove(EntityUid, Entity{ZLZMapComponent?}?)"/>.
    /// </summary>
    [PublicAPI]
    public bool HasTileAbove(Vector2 worldPos, Entity<ZLZMapComponent?> currentMap)
    {
        if (!TryMapUp(currentMap, out var mapAboveUid))
            return false;

        if (!_map.TryFindGridAt(mapAboveUid, worldPos, out var gridUid, out var grid))
            return false;

        return _map.TryGetTileRef(gridUid, grid, worldPos, out var tileRef) && !tileRef.Tile.IsEmpty;
    }

    [PublicAPI]
    public void SetZPosition(Entity<ZLZPhysicsComponent?> ent, float newPosition)
    {
        if (!Resolve(ent.Owner, ref ent.Comp))
            return;

        ent.Comp.LocalPosition = newPosition;
        DirtyField(ent, ent.Comp, nameof(ZLZPhysicsComponent.LocalPosition));
        WakeBody(ent);
    }

    [PublicAPI]
    public void UpdateGravityState(Entity<ZLZPhysicsComponent?> ent)
    {
        if (!Resolve(ent.Owner, ref ent.Comp))
            return;

        var ev = new ZLCheckGravityEvent();
        RaiseLocalEvent(ent.Owner, ev);

        SetZGravity(ent, ev.Gravity);
    }

    /// <summary>
    /// Recomputes <see cref="ZLZPhysicsComponent.VelocityRaiseEvent"/> by asking subscribers of
    /// <see cref="ZLRefreshVelocityRaiseEvent"/> whether they need <see cref="ZLGetZVelocityEvent"/>.
    /// Call it whenever such a subscriber may have started or stopped needing it.
    /// </summary>
    [PublicAPI]
    public void RefreshVelocityRaiseEvent(Entity<ZLZPhysicsComponent?> ent)
    {
        if (!Resolve(ent.Owner, ref ent.Comp, false))
            return;

        var ev = new ZLRefreshVelocityRaiseEvent();
        RaiseLocalEvent(ent.Owner, ref ev);

        if (ent.Comp.VelocityRaiseEvent == ev.Raise)
            return;

        ent.Comp.VelocityRaiseEvent = ev.Raise;
        DirtyField(ent, ent.Comp, nameof(ZLZPhysicsComponent.VelocityRaiseEvent));
        WakeBody(ent);
    }

    private void SetZGravity(Entity<ZLZPhysicsComponent?> ent, float newGravityMultiplier)
    {
        if (!Resolve(ent.Owner, ref ent.Comp))
            return;

        ent.Comp.GravityMultiplier = newGravityMultiplier;
        DirtyField(ent, ent.Comp, nameof(ZLZPhysicsComponent.GravityMultiplier));
        WakeBody(ent);
    }

    /// <summary>
    /// Sets the vertical velocity for the entity. Positive values make the entity fly upward. Negative values make it fly downward.
    /// </summary>
    [PublicAPI]
    public void SetZVelocity(Entity<ZLZPhysicsComponent?> ent, float newVelocity)
    {
        if (!Resolve(ent.Owner, ref ent.Comp))
            return;

        ent.Comp.Velocity = newVelocity;
        DirtyField(ent, ent.Comp, nameof(ZLZPhysicsComponent.Velocity));
        WakeBody(ent);
    }

    /// <summary>
    /// Add the vertical velocity for the entity. Positive values make the entity fly upward. Negative values make it fly downward.
    /// </summary>
    [PublicAPI]
    public void AddZVelocity(Entity<ZLZPhysicsComponent?> ent, float newVelocity)
    {
        if (!Resolve(ent.Owner, ref ent.Comp, false))
            return;

        ent.Comp.Velocity += newVelocity;
        DirtyField(ent, ent.Comp, nameof(ZLZPhysicsComponent.Velocity));
        WakeBody(ent);
    }

    [PublicAPI]
    public bool TryMove(EntityUid ent, int offset, Entity<ZLZMapComponent?>? map = null)
    {
        var xform = Transform(ent);

        // Nested entities (containers, buckled, vehicles) travel with their parent
        if (!IsLoose(xform))
            return false;

        map ??= xform.MapUid;

        if (map is null)
            return false;

        if (!TryMapOffset(map.Value, offset, out var targetMap))
            return false;

        if (!_mapQuery.TryComp(targetMap, out var targetMapComp))
            return false;

        var worldRot = _transform.GetWorldRotation(ent);

        var beforeEv = new ZLZLevelBeforeMapMoveEvent(offset, targetMap.Comp.Depth);
        RaiseLocalEvent(ent, ref beforeEv);

        _transform.SetMapCoordinates(ent, new MapCoordinates(_transform.GetWorldPosition(ent), targetMapComp.MapId));
        _transform.SetWorldRotation(ent, worldRot);

        var ev = new ZLZLevelMapMoveEvent(offset, targetMap.Comp.Depth);
        RaiseLocalEvent(ent, ref ev);

        return true;
    }

    [PublicAPI]
    public bool TryMoveUp(EntityUid ent) => TryMove(ent, 1);

    [PublicAPI]
    public bool TryMoveDown(EntityUid ent)
    {
        return TryMove(ent, -1);
    }

    private void UpdateDirtyMovement()
    {
        // Copied first: what the tile-entered event sets off may move a body, which would add to the set.
        _dirtyScratch.Clear();
        _dirtyScratch.AddRange(_dirtyMovementBodies);
        _dirtyMovementBodies.Clear();

        foreach (var uid in _dirtyScratch)
        {
            if (!Simulated(uid) || !ZPhysicsQuery.TryComp(uid, out var component))
                continue;

            var entity = (uid, component);
            RequestCacheMovement(entity);
            RefreshBody(entity);
        }

        _dirtyScratch.Clear();
    }
}

/// <summary>
/// Is called on an entity right before it moves between z-levels.
/// </summary>
/// <param name="offset">How many levels were crossed. If negative, it means there was a downward movement. If positive, it means an upward movement.</param>
[ByRefEvent]
public struct ZLZLevelBeforeMapMoveEvent(int offset, int level)
{
    /// <summary>
    /// How many levels were crossed. If negative, it means there was a downward movement. If positive, it means an upward movement.
    /// </summary>
    public int Offset = offset;

    /// <summary>The level being moved to.</summary>
    public int CurrentZLevel = level;
}

/// <summary>
/// Is called on an entity when it moves between z-levels.
/// </summary>
/// <param name="offset">How many levels were crossed. If negative, it means there was a downward movement. If positive, it means an upward movement.</param>
[ByRefEvent]
public struct ZLZLevelMapMoveEvent(int offset, int level)
{
    /// <summary>
    /// How many levels were crossed. If negative, it means there was a downward movement. If positive, it means an upward movement.
    /// </summary>
    public int Offset = offset;

    public int CurrentZLevel = level;
}

/// <summary>
/// SpaceStation-Zlevels: raised on a body with <see cref="ZLZPhysicsComponent"/> when it comes over a new tile, or when the floor
/// under it may have changed (the tile was changed, it moved level, it was just spawned). Raised wherever vertical
/// physics runs, which is the server unless client simulation is on.
/// </summary>
[ByRefEvent]
public struct ZLZTileEnteredEvent;

/// <summary>
/// Is triggered when an entity falls to the lower z-levels under the force of gravity
/// </summary>
[ByRefEvent]
public struct ZLZLevelFallMapEvent;

/// <summary>
/// It is called on an entity when it lands on the floor with force.
/// </summary>
/// <param name="impactPower">The speed at the moment of impact. Always positive</param>
[ByRefEvent]
public struct ZLZLevelHitEvent(float impactPower)
{
    /// <summary>
    /// The speed at the moment of impact. Always positive
    /// </summary>
    public float ImpactPower = impactPower;
}

/// <summary>
/// SpaceStation-Zlevels: raised on an entity that rises into a ceiling with force. Unlike <see cref="ZLZLevelHitEvent"/> it is
/// not a fall, so nothing deals fall damage for it.
/// </summary>
/// <param name="impactPower">The speed at the moment of impact. Always positive</param>
[ByRefEvent]
public struct ZLZLevelCeilingHitEvent(float impactPower)
{
    public float ImpactPower = impactPower;
}

/// <summary>
/// Is called every frame to calculate the current vertical velocity of the active zphysics entities.
/// </summary>
[ByRefEvent]
public struct ZLGetZVelocityEvent(Entity<ZLZPhysicsComponent> target, float frameTime) : IInventoryRelayEvent
{
    public SlotFlags TargetSlots => SlotFlags.All;

    public Entity<ZLZPhysicsComponent> Target = target;

    public float FrameTime = frameTime;

    public float VelocityDelta = 0;
}

/// <summary>
/// Raised by <see cref="ZLSharedZLevelsSystem.RefreshVelocityRaiseEvent"/>. Set <see cref="Raise"/> to true if this
/// entity currently needs <see cref="ZLGetZVelocityEvent"/> every z-physics step.
/// </summary>
[ByRefEvent]
public struct ZLRefreshVelocityRaiseEvent : IInventoryRelayEvent
{
    public SlotFlags TargetSlots => SlotFlags.All;

    public bool Raise;
}

/// <summary>
/// Called when UpdateGravityState is used to update the current strength of the active z-level gravity. Various systems can subscribe to this to disable gravity.
/// </summary>
public sealed class ZLCheckGravityEvent : EntityEventArgs
{
    public float Gravity = 1f;
}
