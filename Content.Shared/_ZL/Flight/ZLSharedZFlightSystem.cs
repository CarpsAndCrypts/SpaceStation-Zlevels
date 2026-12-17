// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Shared.ZL.Core;
using Content.Shared.Actions;
using Content.Shared.Audio;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Gravity;
using Content.Shared.Mobs;
using Content.Shared.Stunnable;
using JetBrains.Annotations;
using Robust.Shared.Analyzers;
using Robust.Shared.Serialization;

namespace Content.Shared.ZL.Flight;

public abstract partial class ZLSharedZFlightSystem : EntitySystem
{
    [Dependency] private ZLSharedZLevelsSystem _zLevel = default!;
    [Dependency] private SharedAmbientSoundSystem _ambient = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedGravitySystem _gravity = default!;

    protected EntityQuery<ZLZPhysicsComponent> ZPhyzQuery;

    public override void Initialize()
    {
        base.Initialize();

        ZPhyzQuery = GetEntityQuery<ZLZPhysicsComponent>();
    }

    [SubscribeLocalEvent]
    private void CheckWeightless(Entity<ZLZFlyerComponent> ent, ref IsWeightlessEvent args)
    {
        if (!ent.Comp.Active || args.Handled)
            return;

        args.IsWeightless = true;
        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnDamageDealt(Entity<ZLZFlyerComponent> ent, ref DamageDealtEvent args)
    {
        if (!args.InterruptsDoAfters)
            return;

        var damageIncreased = false;
        foreach (var amount in args.Damage.DamageDict.Values)
        {
            if (amount <= 0)
                continue;

            damageIncreased = true;
            break;
        }

        if (!damageIncreased)
            return;

        DeactivateFlight((ent, ent));
    }

    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<ZLZFlyerComponent> ent, ref MobStateChangedEvent args)
    {
        DeactivateFlight((ent, ent));
    }

    [SubscribeLocalEvent]
    private void OnKnockDowned(Entity<ZLZFlyerComponent> ent, ref KnockedDownEvent args)
    {
        DeactivateFlight((ent, ent));
    }

    [SubscribeLocalEvent]
    private void OnStunned(Entity<ZLZFlyerComponent> ent, ref StunnedEvent args)
    {
        DeactivateFlight((ent, ent));
    }

    [SubscribeLocalEvent]
    private void OnStartFlight(Entity<ZLZPhysicsComponent> ent, ref ZLFlightStartedEvent args)
    {
        SetTargetHeight(ent.Owner, ent.Comp.CurrentZLevel);
        StartFlightVisuals(ent.Owner);
    }

    [SubscribeLocalEvent]
    private void OnStopFlight(Entity<ZLZPhysicsComponent> ent, ref ZLFlightStoppedEvent args)
    {
        StopFlightVisuals(ent.Owner);
    }

    [SubscribeLocalEvent]
    private void OnGetZVelocity(Entity<ZLZFlyerComponent> ent, ref ZLGetZVelocityEvent args)
    {
        if (!ent.Comp.Active)
            return;

        var zPhys = args.Target.Comp;
        var currentPos = zPhys.CurrentZLevel + zPhys.LocalPosition;
        var targetPos = ent.Comp.TargetMapHeight + 0.2f;
        var currentVelocity = zPhys.Velocity;

        var distanceToTarget = targetPos - currentPos;

        var targetVelocity = Math.Clamp(distanceToTarget * ent.Comp.FlightSpeed, -ent.Comp.FlightSpeed, ent.Comp.FlightSpeed);
        var velocityDelta = targetVelocity - currentVelocity;

        var upperBound = ent.Comp.TargetMapHeight + 0.9f;
        var lowerBound = ent.Comp.TargetMapHeight + 0.1f;

        var newVelocity = currentVelocity + velocityDelta;
        var nextPos = currentPos + newVelocity;

        if (nextPos > upperBound)
        {
            var maxAllowedVelocity = upperBound - currentPos;
            velocityDelta = maxAllowedVelocity - currentVelocity;
        }
        else if (nextPos < lowerBound)
        {
            var maxAllowedVelocity = lowerBound - currentPos;
            velocityDelta = maxAllowedVelocity - currentVelocity;
        }

        args.VelocityDelta = velocityDelta;
    }

    [SubscribeLocalEvent]
    private void OnRefreshVelocityRaise(Entity<ZLZFlyerComponent> ent, ref ZLRefreshVelocityRaiseEvent args)
    {
        if (ent.Comp.Active)
            args.Raise = true;
    }

    [SubscribeLocalEvent]
    private void OnGetGravity(Entity<ZLZFlyerComponent> ent, ref ZLCheckGravityEvent args)
    {
        if (ent.Comp.Active)
            args.Gravity *= 0;
    }

    [PublicAPI]
    public bool TryActivateFlight(Entity<ZLZFlyerComponent?> ent, ZLZPhysicsComponent? zPhys = null)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return false;

        if (!Resolve(ent, ref zPhys, false))
            return false;

        if (ent.Comp.Active)
            return false;

        var ev = new ZLStartFlightAttemptEvent();
        RaiseLocalEvent(ent, ref ev);

        if (ev.Cancelled)
            return false;

        ent.Comp.Active = true;
        DirtyField(ent, ent.Comp, nameof(ZLZFlyerComponent.Active));

        _zLevel.RefreshVelocityRaiseEvent((ent, zPhys));
        _zLevel.UpdateGravityState((ent, zPhys));
        _zLevel.WakeBody((ent, zPhys));
        _gravity.RefreshWeightless(ent.Owner);

        RaiseLocalEvent(ent, new ZLFlightStartedEvent());
        return true;
    }

    [PublicAPI]
    public void DeactivateFlight(Entity<ZLZFlyerComponent?> ent, ZLZPhysicsComponent? zPhys = null)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        if (!Resolve(ent, ref zPhys, false))
            return;

        if (!ent.Comp.Active)
            return;

        ent.Comp.Active = false;
        DirtyField(ent, ent.Comp, nameof(ZLZFlyerComponent.Active));

        _zLevel.RefreshVelocityRaiseEvent((ent, zPhys));
        _zLevel.UpdateGravityState((ent, zPhys));
        _gravity.RefreshWeightless(ent.Owner);

        RaiseLocalEvent(ent, new ZLFlightStoppedEvent());
    }

    [PublicAPI]
    public void SetTargetHeight(Entity<ZLZFlyerComponent?> ent, int targetHeight)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        ent.Comp.TargetMapHeight = targetHeight;
        DirtyField(ent, ent.Comp, nameof(ZLZFlyerComponent.TargetMapHeight));
    }

    private void StartFlightVisuals(Entity<ZLZFlyerComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        _appearance.SetData(ent, ZLFlightVisuals.Active, true);
        _ambient.SetAmbience(ent, true);
    }

    private void StopFlightVisuals(Entity<ZLZFlyerComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        _appearance.SetData(ent, ZLFlightVisuals.Active, false);
        _ambient.SetAmbience(ent, false);
    }
}

/// <summary>
/// Called on an entity when it attempts to start flight mode. Subscribe and cancel this event if you want to cancel your flight for any reason.
/// </summary>
[ByRefEvent]
public record struct ZLStartFlightAttemptEvent : ICancellableEvent
{
    public bool Cancelled { get; set; }
}

/// <summary>
/// Called on an entity when it enters flight mode
/// </summary>
public sealed partial class ZLFlightStartedEvent : EntityEventArgs;

/// <summary>
/// Called on an entity when it exits flight mode
/// </summary>
public sealed partial class ZLFlightStoppedEvent : EntityEventArgs;


/// <summary>
/// Instant Action, raising the target flight level by 1
/// </summary>
public sealed partial class ZLZFlightActionUp : InstantActionEvent
{
}

/// <summary>
/// Instant Action, lowering the target flight level by 1
/// </summary>
public sealed partial class ZLZFlightActionDown : InstantActionEvent
{
}


[Serializable, NetSerializable]
public enum ZLFlightVisuals
{
    Active,
}

/// <summary>
/// DoAfter event for starting flight with a delay
/// </summary>
[Serializable, NetSerializable]
public sealed partial class ZLStartFlightDoAfterEvent : SimpleDoAfterEvent
{
}
