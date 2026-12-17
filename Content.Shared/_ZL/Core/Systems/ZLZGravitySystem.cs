using System.Numerics;
using Content.Shared.Gravity;
using Content.Shared.ZL.Flight;
using Robust.Shared.Map;
using Robust.Shared.Network;

namespace Content.Shared.ZL.Core;

/// <summary>
/// Makes vertical physics follow the game's own gravity, including gravity on the level below an open tile.
/// </summary>
/// <remarks>
/// The answer is kept in <see cref="ZLZPhysicsComponent.GravityMultiplier"/>, which the step reads, so nothing is
/// asked every tick. A mob or an item has <see cref="GravityAffectedComponent"/> and is told by
/// <see cref="SharedGravitySystem"/> when its weightlessness changes (magboots and the like included). A body over
/// an opening also falls when the matching grid on the next level down has gravity. Gravity changes refresh bodies
/// above that grid. Every body is asked when it spawns or comes over a new tile, which is the only time a loose
/// crate is asked: it has no <see cref="GravityAffectedComponent"/> and goes by its grid or map.
/// <para>
/// A railed stairwell is the exception (<see cref="ZLStairRailComponent"/>): a body in one has weight whatever the
/// gravity round it, or nobody could walk down a stair on a station with its gravity off. The server works out
/// whether a body is in one as it comes over a new tile, and keeps the answer in
/// <see cref="ZLZPhysicsComponent.InStairwell"/>, which clients are sent.
/// </para>
/// </remarks>
public sealed partial class ZLZGravitySystem : EntitySystem
{
    [Dependency] private SharedGravitySystem _gravity = default!;
    [Dependency] private ZLSharedZLevelsSystem _zLevels = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private EntityQuery<GravityAffectedComponent> _affectedQuery = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;
    [Dependency] private EntityQuery<ZLZFlyerComponent> _flyerQuery = default!;

    /// <summary>How far round a body rails are looked for. A rail's stairwell reaches a tile and a half from it.</summary>
    private const float RailSearchRange = 2.5f;

    /// <summary>Scratch for <see cref="RailAt"/>. Holds nothing between calls.</summary>
    private readonly HashSet<Entity<ZLStairRailComponent>> _rails = new();

    /// <summary>Scratch for <see cref="RefreshBodiesIn"/>. Holds nothing between calls.</summary>
    private readonly HashSet<EntityUid> _bodies = new();

    [SubscribeLocalEvent]
    private void OnCheckGravity(Entity<ZLZPhysicsComponent> ent, ref ZLCheckGravityEvent args)
    {
        if (IsWeightless(ent) &&
            (HasExplicitWeightlessness(ent) || ent.Comp.CachedGroundHeight >= 0 || !_zLevels.HasGravityBelow(ent)))
            args.Gravity = 0f;
    }

    private bool HasExplicitWeightlessness(Entity<ZLZPhysicsComponent> ent)
    {
        return _affectedQuery.TryComp(ent, out var affected) && !affected.GridWeightlessStatus;
    }

    [SubscribeLocalEvent]
    private void OnWeightlessnessChanged(Entity<ZLZPhysicsComponent> ent, ref WeightlessnessChangedEvent args)
    {
        _zLevels.UpdateGravityState((ent, ent));
    }

    /// <summary>
    /// A body in a railed stairwell is not weightless, as one in magboots is not: it walks, and it falls.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnIsWeightless(Entity<ZLZPhysicsComponent> ent, ref IsWeightlessEvent args)
    {
        if (args.Handled || !ent.Comp.InStairwell)
            return;

        // A flyer keeps itself up, in a stairwell as anywhere.
        if (_flyerQuery.TryComp(ent, out var flyer) && flyer.Active)
            return;

        args.IsWeightless = false;
        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnTileEntered(Entity<ZLZPhysicsComponent> ent, ref ZLZTileEnteredEvent args)
    {
        RefreshStairwell(ent);

        // A body is also asked here as it spawns: the gravity system raises its event only on a change, and a body
        // spawned weightless has not changed. Only when the answer differs, since asking wakes the body and sends
        // the component.
        var falls = ent.Comp.GravityMultiplier > 0f;
        if (falls == !IsWeightless(ent))
            return;

        _zLevels.UpdateGravityState((ent, ent));
    }

    /// <summary>
    /// Whether vertical physics should leave this body floating where it is.
    /// </summary>
    public bool IsWeightless(EntityUid uid)
    {
        // Stock's answer already has the stairwell in it, through OnIsWeightless.
        if (_affectedQuery.TryComp(uid, out var affected))
            return affected.Weightless;

        if (_zPhysicsQuery.TryComp(uid, out var zPhysics) && zPhysics.InStairwell)
            return false;

        return !_gravity.EntityGridOrMapHaveGravity(uid);
    }

    /// <summary>
    /// Works out again whether a body is in a railed stairwell, and gives it or takes from it the weight that
    /// goes with it. Only the server decides.
    /// </summary>
    /// <param name="ignore">A rail that is being taken down, which no longer counts.</param>
    public void RefreshStairwell(Entity<ZLZPhysicsComponent> ent, EntityUid? ignore = null)
    {
        if (_net.IsClient)
            return;

        var inside = InStairwell(ent, ignore);
        if (inside == ent.Comp.InStairwell)
            return;

        ent.Comp.InStairwell = inside;
        DirtyField(ent.Owner, ent.Comp, nameof(ZLZPhysicsComponent.InStairwell));

        // A mob or an item hears it from stock, which tells vertical physics in turn. A loose crate is asked here.
        if (_affectedQuery.HasComp(ent))
            _gravity.RefreshWeightless(ent.Owner);
        else
            _zLevels.UpdateGravityState((ent, ent));
    }

    /// <summary>
    /// Whether a body stands in the stairwell of a rail: on the rail's own level, or on the level below it, which
    /// is the stair and the tile before its foot.
    /// </summary>
    public bool InStairwell(EntityUid uid, EntityUid? ignore = null)
    {
        var xform = Transform(uid);
        if (xform.MapUid is not { } map)
            return false;

        var pos = _transform.GetWorldPosition(xform);
        if (RailAt(xform.MapID, pos, ignore))
            return true;

        return _zLevels.TryMapUp(map, out var above) && RailAt(Transform(above).MapID, pos, ignore);
    }

    private bool RailAt(MapId mapId, Vector2 worldPos, EntityUid? ignore)
    {
        _rails.Clear();
        _lookup.GetEntitiesInRange(new MapCoordinates(worldPos, mapId), RailSearchRange, _rails, LookupFlags.Static | LookupFlags.Approximate);

        foreach (var rail in _rails)
        {
            if (rail.Owner == ignore || !rail.Comp.GivesWeight)
                continue;

            var local = Vector2.Transform(worldPos, _transform.GetInvWorldMatrix(rail.Owner));
            if (rail.Comp.Zone.Contains(local))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Asks every body in a rail's stairwell again, on its level and the one below. For a rail that has just been
    /// put up, or is being taken down: a body standing there has not come over a new tile.
    /// </summary>
    /// <param name="ignore">The rail itself while it is being taken down, since it can still be found.</param>
    public void RefreshBodiesAt(Entity<ZLStairRailComponent> rail, EntityUid? ignore = null)
    {
        if (_net.IsClient)
            return;

        var xform = Transform(rail);
        if (xform.MapUid is not { } map || TerminatingOrDeleted(map))
            return;

        var box = _transform.GetWorldMatrix(xform).TransformBox(rail.Comp.Zone);
        RefreshBodiesIn(xform.MapID, box, ignore);

        if (_zLevels.TryMapDown(map, out var below) && !TerminatingOrDeleted(below))
            RefreshBodiesIn(Transform(below).MapID, box, ignore);
    }

    private void RefreshBodiesIn(MapId mapId, Box2 box, EntityUid? ignore)
    {
        _bodies.Clear();
        _lookup.GetEntitiesIntersecting(mapId, box, _bodies, LookupFlags.Uncontained);

        foreach (var uid in _bodies)
        {
            if (_zPhysicsQuery.TryComp(uid, out var zPhysics))
                RefreshStairwell((uid, zPhysics), ignore);
        }
    }
}
