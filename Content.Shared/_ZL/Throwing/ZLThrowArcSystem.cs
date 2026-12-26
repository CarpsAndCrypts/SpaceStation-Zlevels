using System.Numerics;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Throwing;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.Physics.Components;

namespace Content.Shared.ZL.Throwing;

/// <summary>
/// Throws 3D bodies in an arc. How far and how long they fly is stock's: the arc has a gravity of its own, which brings
/// the body down to where it is to be at the moment stock ends the throw.
/// </summary>
public sealed partial class ZLThrowArcSystem : EntitySystem
{
    /// <summary>How high a hand is, in metres.</summary>
    private const float Hand = 1f;

    /// <summary>How far an arc rises over its start, in levels.</summary>
    private const float Rise = 0.3f;

    /// <summary>The least it does, so that the sum for it has an answer.</summary>
    private const float LeastRise = 0.02f;

    /// <summary>The underside of the floor above, in metres, with some room.</summary>
    private const float Ceiling = 2.25f;

    /// <summary>What flies shorter than this does so level, a spent casing say. In seconds.</summary>
    private const float ShortestFlight = 0.1f;

    /// <summary>What a thrower throws from closer than this comes from their hand, in metres.</summary>
    private const float ArmsLength = 0.5f;

    /// <summary>Somebody this near to where a throw comes down is who it is thrown at, in metres.</summary>
    private const float AimRange = 1f;

    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _xforms = default!;
    [Dependency] private ZLPhysics3DSystem _physics3D = default!;
    [Dependency] private ZLSharedZLevelsSystem _levels = default!;
    [Dependency] private ZLZGravitySystem _gravity = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<ThrownItemComponent> _thrownQuery = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<ZLZMapComponent> _zMapQuery = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;

    private readonly HashSet<Entity<MobStateComponent>> _near = new();

    /// <summary>Sends a body that was just thrown up. False for one that flies level, as stock has it.</summary>
    public bool TryStart(Entity<ZLZPhysicsComponent> ent)
    {
        // A throw in the middle of another starts anew.
        RemComp<ZLThrowArcComponent>(ent);

        if (!_physics3D.Enabled
            || !_bodyQuery.TryComp(ent, out var body)
            || ent.Comp is not { Fallable: true, VelocityGravity: true }
            || !_zMapQuery.HasComp(Transform(ent).MapUid)
            || _gravity.IsWeightless(ent)
            || !_thrownQuery.TryComp(ent, out var thrown)
            || (thrown.LandTime - thrown.ThrownTime)?.TotalSeconds is not { } seconds
            || seconds < ShortestFlight)
            return false;

        var time = (float) seconds;
        var start = ent.Comp.LocalPosition;
        var end = start;

        if (thrown.Thrower is { } thrower && LeftHand(ent, thrower))
        {
            end = _zPhysicsQuery.CompOrNull(thrower)?.LocalPosition ?? start;
            var highest = (Ceiling - _physics3D.HeightOf((ent, body))) / ZLPhysics3DSystem.LevelHeight;
            start = MathF.Max(end, MathF.Min(end + Hand / ZLPhysics3DSystem.LevelHeight, highest - LeastRise));
            end = FindTarget(ent, thrower, time) ?? end;
        }

        var room = (Ceiling - _physics3D.HeightOf((ent, body))) / ZLPhysics3DSystem.LevelHeight - start;
        var drop = start - end;
        var rise = MathF.Min(MathF.Min(Rise, room), ZLSharedZLevelsSystem.ZGravityForce * time * time / 8f);
        rise = MathF.Max(rise, MathF.Max(LeastRise, LeastRise - drop));

        // Up to the top and down to the end in the time there is.
        var speed = 2f * (rise + MathF.Sqrt(rise * (rise + drop))) / time;
        var arc = AddComp<ZLThrowArcComponent>(ent);
        arc.Gravity = speed * speed / (2f * rise);
        arc.Thrower = thrown.Thrower;
        arc.PlayLandSound = thrown.PlayLandSound;
        Dirty(ent, arc);

        ent.Comp.Disabled = false;
        DirtyField(ent, ent.Comp, nameof(ZLZPhysicsComponent.Disabled));
        _levels.SetZPosition(ent.Owner, start);
        _levels.SetZVelocity(ent.Owner, speed);
        _levels.RefreshVelocityRaiseEvent(ent.AsNullable());
        return true;
    }

    /// <summary>The throw is over. What is not on the floor yet falls the rest of the way.</summary>
    public void Stop(Entity<ZLZPhysicsComponent> ent)
    {
        if (!TryComp<ZLThrowArcComponent>(ent, out var arc) || arc.Falling)
            return;

        if (!_levels.LandsLater(ent) || _gravity.IsWeightless(ent))
        {
            // Its speed is the arc's and not that of a fall.
            _levels.SetZVelocity(ent.Owner, 0f);
            End(ent);
            return;
        }

        arc.Falling = true;
        Dirty(ent, arc);
        _levels.RefreshVelocityRaiseEvent(ent.AsNullable());
    }

    private void End(EntityUid uid)
    {
        RemComp<ZLThrowArcComponent>(uid);
        _levels.RefreshVelocityRaiseEvent(uid);
    }

    /// <summary>Whether this was in the thrower's hand, and is not shoved, blown or leaping.</summary>
    private bool LeftHand(EntityUid uid, EntityUid thrower)
    {
        return thrower != uid
               && _itemQuery.HasComp(uid)
               && (_xforms.GetWorldPosition(thrower) - _xforms.GetWorldPosition(uid)).LengthSquared() < ArmsLength * ArmsLength;
    }

    /// <summary>The height of the middle of somebody up on something where the throw comes down, in levels.</summary>
    private float? FindTarget(EntityUid uid, EntityUid thrower, float time)
    {
        if (!_physicsQuery.TryComp(uid, out var physics))
            return null;

        var xform = Transform(uid);
        var end = _xforms.GetWorldPosition(xform) + physics.LinearVelocity * time;
        _near.Clear();
        _lookup.GetEntitiesInRange(xform.MapID, end, AimRange, _near);

        float? height = null;
        var nearest = float.MaxValue;
        foreach (var mob in _near)
        {
            if (mob.Owner == thrower
                || mob.Owner == uid
                || !_bodyQuery.TryComp(mob, out var body)
                || !_zPhysicsQuery.TryComp(mob, out var level)
                || level.LocalPosition <= ZLSharedZLevelsSystem.AirborneHeightThreshold)
                continue;

            var distance = (_xforms.GetWorldPosition(mob.Owner) - end).LengthSquared();
            if (distance >= nearest)
                continue;

            nearest = distance;
            height = level.LocalPosition + _physics3D.HeightOf((mob, body)) / 2f / ZLPhysics3DSystem.LevelHeight;
        }

        return height;
    }

    [SubscribeLocalEvent]
    private void OnRefreshVelocityRaise(Entity<ZLThrowArcComponent> ent, ref ZLRefreshVelocityRaiseEvent args)
    {
        if (!ent.Comp.Falling && ent.Comp.LifeStage < ComponentLifeStage.Stopping)
            args.Raise = true;
    }

    [SubscribeLocalEvent]
    private void OnGetZVelocity(Entity<ZLThrowArcComponent> ent, ref ZLGetZVelocityEvent args)
    {
        // Instead of the gravity everything has, and none where there is none.
        if (!ent.Comp.Falling)
            args.VelocityDelta += (ZLSharedZLevelsSystem.ZGravityForce - ent.Comp.Gravity) * args.Target.Comp.GravityMultiplier;
    }

    /// <summary>Caught, put away or stuck in something, it is not on its way down any more.</summary>
    [SubscribeLocalEvent]
    private void OnParentChanged(Entity<ZLThrowArcComponent> ent, ref EntParentChangedMessage args)
    {
        if (!ZLSharedZLevelsSystem.IsLoose(args.Transform) && !TerminatingOrDeleted(ent))
            End(ent);
    }
}
