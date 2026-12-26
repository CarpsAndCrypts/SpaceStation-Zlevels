// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Shared.Movement.Components;
using Content.Shared.Throwing;
using Content.Shared.ZL.Throwing;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared.ZL.Core;

public abstract partial class ZLSharedZLevelsSystem
{
    [Dependency] private SharedBroadphaseSystem _broadphase = default!;
    [Dependency] private ZLPhysics3DSystem _physics3D = default!;
    [Dependency] private EntityQuery<ZLThrowArcComponent> _arcQuery = default!;
    [Dependency] private EntityQuery<JetpackUserComponent> _jetpackUserQuery = default!;

    /// <summary>The awake bodies of one step. Holds nothing between steps.</summary>
    private readonly List<EntityUid> _stepScratch = new();

    /// <summary>
    /// SpaceStation-Zlevels: one step of vertical physics, run by <see cref="ZLZPhysicsController"/> after each physics solve.
    /// With <paramref name="prediction"/> (the client) only predicted bodies are stepped, a body never changes level
    /// (the server does that, and the height below 0 or above 1 waits for it), and events with side effects are
    /// raised only the first time a tick is predicted.
    /// </summary>
    public void StepBodies(bool prediction, float frameTime)
    {
        UpdateDirtyMovement();

        // SpaceStation-Zlevels: an entity query over the awake marker skips paused maps. It is gathered first, because stepping
        // a body can wake or put to sleep others (a level change re-parents it), which adds or removes the marker.
        _stepScratch.Clear();
        var query = EntityQueryEnumerator<ZLZActiveComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            _stepScratch.Add(uid);
        }

        foreach (var uid in _stepScratch)
        {
            if (!ZPhysicsQuery.TryComp(uid, out var zPhysicsComponent) ||
                !_transformQuery.TryComp(uid, out var xform) ||
                !_physicsQuery.TryComp(uid, out var physics) ||
                !_activeQuery.HasComp(uid))
                continue;

            // SpaceStation-Zlevels: the server steps every body and a client only those it predicts. One the client does not
            // predict is the server's to move, so a stray marker on it is dropped.
            if (!Simulated(uid))
            {
                SleepBody(uid);
                continue;
            }

            if (!_zMapQuery.HasComp(xform.MapUid) || !IsLoose(xform))
            {
                if (IsLoose(xform))
                    SetDown((uid, zPhysicsComponent, physics), !prediction || _timing.IsFirstTimePredicted);

                SleepBody(uid);
                continue;
            }

            ProcessZPhysics((uid, zPhysicsComponent, physics), frameTime, prediction);
            OnHeightStepped((uid, zPhysicsComponent));
        }

        _stepScratch.Clear();
    }

    /// <summary>
    /// SpaceStation-Zlevels: a shuttle can leave the levels, for the space between two stations say, with somebody aboard in
    /// the air. There are no heights there and nothing would bring them down, and in the air nobody can walk.
    /// </summary>
    private void SetDown(Entity<ZLZPhysicsComponent, PhysicsComponent> ent, bool raise)
    {
        _arcQuery.TryComp(ent, out var arc);
        if (ent.Comp1.Disabled || ent.Comp1.LocalPosition == 0f && ent.Comp1.Velocity == 0f && arc == null)
            return;

        ResetZState((ent, ent.Comp1));

        var thrown = HasComp<ThrownItemComponent>(ent);
        if (arc != null)
        {
            // Stock lands what is still being thrown.
            thrown = !arc.Falling;
            var land = new LandEvent(arc.Thrower, arc.PlayLandSound);
            RemComp(ent, arc);
            RefreshVelocityRaiseEvent(ent.Owner);
            if (raise && !thrown)
                RaiseLocalEvent(ent, ref land);
        }

        if (ent.Comp1.VelocityGravity && !thrown && !TerminatingOrDeleted(ent))
            SetBodyStatus((ent, ent.Comp1, ent.Comp2), BodyStatus.OnGround, raise);
    }

    private void SetBodyStatus(Entity<ZLZPhysicsComponent, PhysicsComponent> ent, BodyStatus status, bool raise)
    {
        if (ent.Comp2.BodyStatus == status)
            return;

        _physicsSystem.SetBodyStatus(ent, ent.Comp2, status);
        if (!raise)
            return;

        // What lies on the floor there, lava or a puddle, was touched in the air already, which did not count. As stock does
        // for what is thrown.
        if (status == BodyStatus.OnGround)
            _broadphase.RegenerateContacts((ent, ent.Comp2));

        var statusEv = new ZLZBodyStatusChangedEvent(status);
        RaiseLocalEvent(ent, ref statusEv);
    }

    /// <summary>
    /// SpaceStation-Zlevels: the vertical speed a body has after one step of gravity and whatever else moves it up or down,
    /// before it meets anything.
    /// </summary>
    public float StepVelocity(Entity<ZLZPhysicsComponent> ent, float frameTime)
    {
        var velocity = ent.Comp.Velocity;

        if (ent.Comp.VelocityGravity)
            velocity -= ZGravityForce * ent.Comp.GravityMultiplier * frameTime;

        if (ent.Comp.VelocityRaiseEvent)
        {
            var velocityEvent = new ZLGetZVelocityEvent(ent, frameTime);
            RaiseLocalEvent(ent, ref velocityEvent);

            velocity += velocityEvent.VelocityDelta * frameTime;
        }

        return velocity;
    }

    private void ProcessZPhysics(Entity<ZLZPhysicsComponent, PhysicsComponent> entity, float frameTime, bool prediction)
    {
        var zPhysicsComponent = entity.Comp1;
        var raise = !prediction || _timing.IsFirstTimePredicted;

        if (zPhysicsComponent.Disabled)
            return;

        var oldVelocity = zPhysicsComponent.Velocity;
        var oldHeight = zPhysicsComponent.LocalPosition;

        // SpaceStation-Zlevels: a 3D body has been moved by BEPU already. What follows is the same for both. Not if its gravity
        // has changed since: a mob that hangs over the hole it has just come to would be a little below its floor.
        if (_physics3D.TryGetVertical(entity, out var vertical) && vertical.Gravity != zPhysicsComponent.GravityMultiplier)
            vertical = default;
        else if (vertical != default)
        {
            zPhysicsComponent.Velocity = vertical.Velocity;
            zPhysicsComponent.LocalPosition = vertical.Height;
        }
        else
        {
            zPhysicsComponent.Velocity = StepVelocity((entity, zPhysicsComponent), frameTime);
            zPhysicsComponent.LocalPosition += zPhysicsComponent.Velocity * frameTime;
        }

        var distanceToGround = zPhysicsComponent.LocalPosition - zPhysicsComponent.CachedGroundHeight;

        if (zPhysicsComponent.AutoStep && distanceToGround < 0)
            zPhysicsComponent.LocalPosition -= distanceToGround;

        if (zPhysicsComponent.CachedStickyGround)
            zPhysicsComponent.LocalPosition -= distanceToGround;

        if (vertical.Supported)
            distanceToGround = 0f;

        // What is thrown in an arc lands when stock says so, however fast it comes down, unless it falls further than that.
        _arcQuery.TryComp(entity, out var arc);
        var flying = arc is { Falling: false };

        if (zPhysicsComponent is { Velocity: < 0, Fallable: true })
        {
            if (distanceToGround <= 0.05f)
            {
                var hard = float.Abs(zPhysicsComponent.Velocity) >= ImpactVelocityLimit;
                if (arc is { Falling: true })
                    RemComp<ZLThrowArcComponent>(entity);

                if (raise && !flying)
                {
                    if (hard)
                    {
                        var hitEv = new ZLZLevelHitEvent(-zPhysicsComponent.Velocity);
                        RaiseLocalEvent(entity, ref hitEv);
                    }

                    if (hard || arc != null)
                    {
                        var land = new LandEvent(arc?.Thrower, arc?.PlayLandSound ?? true);
                        RaiseLocalEvent(entity, ref land);
                    }
                }

                if (flying || float.Abs(zPhysicsComponent.Velocity) < zPhysicsComponent.SleepThreshold)
                {
                    zPhysicsComponent.Velocity = 0;
                    if (!vertical.Supported)
                        zPhysicsComponent.LocalPosition = zPhysicsComponent.CachedGroundHeight;
                }
                else
                {
                    zPhysicsComponent.Velocity = -zPhysicsComponent.Velocity * zPhysicsComponent.Bounciness;
                }
            }
        }

        // Level changes are the server's alone, prediction or not: with prediction off a client also steps unpredicted.
        if (_net.IsServer && zPhysicsComponent.LocalPosition < 0 && CanAutomaticallyDescend(entity))
        {
            if (TryMoveDown(entity))
            {
                zPhysicsComponent.LocalPosition += 1;
                if (zPhysicsComponent is { CachedStickyGround: false, Fallable: true })
                {
                    var fallEv = new ZLZLevelFallMapEvent();
                    RaiseLocalEvent(entity, ref fallEv);
                }
            }
        }

        if (vertical.HitCeiling)
        {
            HitCeiling((entity, zPhysicsComponent), raise);
        }
        else if (zPhysicsComponent.LocalPosition >= 1)
        {
            if (HasTileAbove(entity))
            {
                zPhysicsComponent.LocalPosition = 1;
                HitCeiling((entity, zPhysicsComponent), raise);
            }
            else if (_net.IsServer && TryMoveUp(entity))
            {
                zPhysicsComponent.LocalPosition -= 1;
            }
        }

        if (float.Abs(zPhysicsComponent.Velocity) > ZVelocityLimit)
            zPhysicsComponent.Velocity = float.Sign(zPhysicsComponent.Velocity) * ZVelocityLimit;

        if (float.Abs(oldVelocity - zPhysicsComponent.Velocity) > 0.001f)
            DirtyField(entity, zPhysicsComponent, nameof(ZLZPhysicsComponent.Velocity));

        if (float.Abs(oldHeight - zPhysicsComponent.LocalPosition) > 0.001f)
            DirtyField(entity, zPhysicsComponent, nameof(ZLZPhysicsComponent.LocalPosition));

        // Stock keeps what is thrown in the air to the end, so that the floor does not slow it.
        if (zPhysicsComponent.VelocityGravity && !flying)
        {
            var targetStatus = distanceToGround > AirborneHeightThreshold ? BodyStatus.InAir : BodyStatus.OnGround;
            SetBodyStatus(entity, targetStatus, raise);
        }

        SleepUpdate((entity, entity.Comp1), frameTime, raise, vertical.Supported);
    }

    /// <summary>
    /// SpaceStation-Zlevels: meeting a ceiling is not a landing, so it raises its own event and deals no fall damage.
    /// </summary>
    private void HitCeiling(Entity<ZLZPhysicsComponent> ent, bool raise)
    {
        if (raise && float.Abs(ent.Comp.Velocity) >= ImpactVelocityLimit)
        {
            var ceilingEv = new ZLZLevelCeilingHitEvent(ent.Comp.Velocity);
            RaiseLocalEvent(ent, ref ceilingEv);
        }

        ent.Comp.Velocity = -ent.Comp.Velocity * ent.Comp.Bounciness;
    }

    /// <param name="counts">False on a re-run of a predicted tick, which must not add to the rest time again.</param>
    /// <param name="supported">It rests on a 3D body or a table, say, and not on its level's ground.</param>
    private void SleepUpdate(Entity<ZLZPhysicsComponent> entity, float frameTime, bool counts, bool supported)
    {
        var distanceToGround = supported ? 0f : entity.Comp.LocalPosition - entity.Comp.CachedGroundHeight;
        var almostStopped = float.Abs(entity.Comp.Velocity) < entity.Comp.SleepThreshold && float.Abs(distanceToGround) <= 0.01f;

        if (!almostStopped)
        {
            entity.Comp.SleepTimer = 0f;
            return;
        }

        if (counts)
            entity.Comp.SleepTimer += frameTime;

        if (entity.Comp.SleepTimer < entity.Comp.TimeToSleep)
            return;

        // SpaceStation-Zlevels: changes under 0.001 are not sent, so the resting height is sent as it is. Otherwise the client
        // could keep a sliver of height and draw the body off its floor for good.
        DirtyField(entity, entity.Comp, nameof(ZLZPhysicsComponent.LocalPosition));
        DirtyField(entity, entity.Comp, nameof(ZLZPhysicsComponent.Velocity));
        SleepBody((entity, entity));
    }
}

/// <summary>
/// Raised directed on an entity when its BodyStatus changes due to Z-physics height sync.
/// </summary>
[ByRefEvent]
public readonly record struct ZLZBodyStatusChangedEvent(BodyStatus NewStatus);
