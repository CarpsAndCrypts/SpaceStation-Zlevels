using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Throwing;
using Content.Shared.ZL.Core;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.ZL.Ledge;

/// <summary>
/// The moment a mob has over an opening before it falls: for <c>zl.ledge_grace</c> seconds it stays at floor height,
/// so one that comes at a gap with speed gets across it. Stock movement gives no steering to a body that is off
/// the ground under gravity, so it carries on the way it was going, as a jump does. After CarpFinder's ledge grace
/// (birdie412): the wait alone, with none of its saves.
/// </summary>
/// <remarks>
/// One wait for one gap: it starts as the mob leaves floor and is not started again until it has stood on floor.
/// None on a stair or in a stair rail's reach, which are walked down, none for a mob that cannot act or one that
/// was thrown, and none for an item or a crate. The server decides; clients are sent the marker.
/// </remarks>
public sealed partial class ZLLedgeGraceSystem : EntitySystem
{
    /// <summary>Ground this far below the level's floor, in levels, is an opening. Above it is rounding.</summary>
    private const float OpeningDepth = -0.01f;

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private ZLSharedZLevelsSystem _zLevels = default!;
    [Dependency] private ZLZGravitySystem _zGravity = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;
    [Dependency] private EntityQuery<ZLLedgeGraceComponent> _graceQuery = default!;
    [Dependency] private EntityQuery<ThrownItemComponent> _thrownQuery = default!;

    [SubscribeLocalEvent]
    private void OnTileEntered(Entity<MobStateComponent> ent, ref ZLZTileEnteredEvent args)
    {
        if (_net.IsClient || !_zPhysicsQuery.TryComp(ent, out var zPhysics))
            return;

        if (!OverOpening(ent, zPhysics))
        {
            Release(ent, zPhysics);
            return;
        }

        // Still over the gap it left floor for, waiting or falling.
        if (_graceQuery.HasComp(ent))
            return;

        // One in the air has left its floor already. Held up now it would go on rising.
        if (zPhysics.Velocity > 0f || zPhysics.LocalPosition > ZLSharedZLevelsSystem.AirborneHeightThreshold)
            return;

        var seconds = _cfg.GetCVar(ZLCVars.LedgeGrace);
        if (seconds <= 0f || _thrownQuery.HasComp(ent) || _mobState.IsIncapacitated(ent, ent.Comp))
            return;

        var grace = EnsureComp<ZLLedgeGraceComponent>(ent);
        grace.Ends = _timing.CurTime + TimeSpan.FromSeconds(seconds);
        grace.Expired = false;
        Dirty(ent, grace);
        _zLevels.UpdateGravityState((ent, zPhysics));
    }

    [SubscribeLocalEvent]
    private void OnCheckGravity(Entity<ZLLedgeGraceComponent> ent, ref ZLCheckGravityEvent args)
    {
        if (!ent.Comp.Expired)
            args.Gravity = 0f;
    }

    /// <summary>
    /// Whether a body is over an opening it would fall into. A stair is no such opening: the ground under a body in
    /// a stairwell is its slope. The stairwell is asked for here, since the gravity system may not have looked yet.
    /// </summary>
    private bool OverOpening(EntityUid uid, ZLZPhysicsComponent zPhysics)
    {
        return zPhysics is { Fallable: true, VelocityGravity: true, CachedStickyGround: false } &&
               zPhysics.CachedGroundHeight < OpeningDepth &&
               !_zGravity.InStairwell(uid);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_net.IsClient)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<ZLLedgeGraceComponent, ZLZPhysicsComponent>();
        while (query.MoveNext(out var uid, out var grace, out var zPhysics))
        {
            if (grace.Expired)
                continue;

            // Out cold it holds nothing up.
            if (now < grace.Ends && !_mobState.IsIncapacitated(uid))
                continue;

            grace.Expired = true;
            Dirty(uid, grace);
            _zLevels.UpdateGravityState((uid, zPhysics));
        }
    }

    /// <summary>Over floor again: the marker goes and gravity is as it was.</summary>
    private void Release(EntityUid uid, ZLZPhysicsComponent zPhysics)
    {
        if (!_graceQuery.TryComp(uid, out var grace))
            return;

        // The gravity check below still sees the component until the removal is done, so it has to read as over.
        grace.Expired = true;
        RemComp<ZLLedgeGraceComponent>(uid);
        _zLevels.UpdateGravityState((uid, zPhysics));
    }
}
