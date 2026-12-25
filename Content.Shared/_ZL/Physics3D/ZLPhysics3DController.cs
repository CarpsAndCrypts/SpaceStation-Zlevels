using System.Numerics;
using Content.Shared.Friction;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities.Prefabs;
using Robust.Shared.Containers;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Controllers;
using Robust.Shared.Physics.Systems;
using BepuMath = Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;

namespace Content.Shared.ZL.Physics3D;

/// <summary>
/// Lets BEPU own the motion of 3D bodies while Box2D goes on finding and reporting their hits.
/// Before Box2D's step the velocity the game wants is read; after it, BEPU steps and overwrites Box2D's result.
/// </summary>
public sealed partial class ZLPhysics3DController : VirtualController
{
    /// <summary>BEPU's shapes are this much thinner, so bodies it holds apart still overlap for Box2D.</summary>
    private const float Shrink = 0.02f;

    /// <summary>A velocity change smaller than this is solver noise, not a hit handler's doing.</summary>
    private const float Noise = 0.05f;

    [Dependency] private ZLPhysics3DSystem _worlds = default!;
    [Dependency] private SharedPhysicsSystem _bodies = default!;
    [Dependency] private SharedBroadphaseSystem _broadphase = default!;
    [Dependency] private SharedTransformSystem _xforms = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _body3DQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;

    private readonly List<EntityUid> _gone = new();
    private readonly HashSet<EntityUid> _seen = new();

    public override void Initialize()
    {
        // The movement controllers run before tile friction, so this is after every wanted velocity is set.
        UpdatesAfter.Add(typeof(TileFrictionController));
        base.Initialize();
    }

    public override void UpdateBeforeSolve(bool prediction, float frameTime)
    {
        base.UpdateBeforeSolve(prediction, frameTime);

        _seen.Clear();

        if (_worlds.Enabled)
        {
            var query = EntityQueryEnumerator<ZLPhysicsBody3DComponent, PhysicsComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var body3D, out var physics, out var xform))
            {
                if (!physics.CanCollide || _containers.IsEntityOrParentInContainer(uid))
                    continue;

                _seen.Add(uid);
                Load((uid, body3D), physics, xform, prediction);
            }
        }

        // Whatever is off, gone, paused or put away leaves the world.
        _gone.Clear();
        foreach (var uid in _worlds.Bodies.Keys)
        {
            if (!_seen.Contains(uid))
                _gone.Add(uid);
        }

        foreach (var uid in _gone)
        {
            _worlds.Remove(uid);
        }
    }

    private void Load(Entity<ZLPhysicsBody3DComponent> ent, PhysicsComponent physics, TransformComponent xform, bool prediction)
    {
        var position = _xforms.GetWorldPosition(xform);

        if (!_worlds.Bodies.TryGetValue(ent, out var state))
        {
            state = Create(ent.Comp);
            _worlds.Bodies.Add(ent, state);
            state.Entity.Position = new BepuMath.Vector3(position.X, position.Y, 0f);
            _worlds.World.Add(state.Entity);
        }

        state.Map = xform.MapID;
        state.BodyType = physics.BodyType;
        state.Height = ent.Comp.Height;
        state.Bottom = _worlds.BottomOf(ent);
        ReadFixtures(ent, state);

        var band = (int) MathF.Floor(state.Bottom * 10f);
        if (state.HeightBand != band)
        {
            if (state.HeightBand != int.MinValue)
                _broadphase.RegenerateContacts((ent.Owner, physics));

            state.HeightBand = band;
        }

        var movable = physics.BodyType is BodyType.Dynamic or BodyType.KinematicController;
        var dynamic = movable && (!prediction || physics.Predict);

        if (dynamic != state.Dynamic)
        {
            state.Dynamic = dynamic;

            if (dynamic)
            {
                state.Entity.BecomeDynamic(ent.Comp.Mass);
                state.Entity.LocalInertiaTensorInverse = new BepuMath.Matrix3x3();
            }
            else
            {
                state.Entity.BecomeKinematic();
            }
        }

        var centre = new BepuMath.Vector3(position.X, position.Y, state.Bottom + state.Height / 2f);
        if ((state.Entity.Position - centre).LengthSquared() > 1e-8f)
            state.Entity.Position = centre;

        state.Wanted = physics.LinearVelocity;

        state.NewContact = false;
        state.Resting.Clear();
        var contacts = _bodies.GetContacts(ent.Owner);
        while (contacts.MoveNext(out var contact))
        {
            if (contact.IsTouching)
                state.Resting.Add(contact);
        }
    }

    private ZLBody3DState Create(ZLPhysicsBody3DComponent body)
    {
        var radius = MathF.Max(body.Radius - Shrink, 0.05f);
        var entity = new Cylinder(new BepuMath.Vector3(), body.Height, radius)
        {
            // BEPU's cylinders stand along Y; up is Z here.
            Orientation = BepuMath.Quaternion.CreateFromAxisAngle(BepuMath.Vector3.UnitX, MathF.PI / 2f),
        };
        entity.Material.Bounciness = body.Restitution;
        entity.Material.KineticFriction = body.Friction;
        entity.Material.StaticFriction = body.Friction;
        entity.ActivityInformation.IsAlwaysActive = true;

        var state = new ZLBody3DState { Entity = entity };
        entity.CollisionInformation.Tag = state;
        return state;
    }

    private void ReadFixtures(EntityUid uid, ZLBody3DState state)
    {
        state.Layer = 0;
        state.Mask = 0;
        state.Hard = false;

        if (!_fixturesQuery.TryComp(uid, out var fixtures))
            return;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            state.Hard = true;
            state.Layer |= fixture.CollisionLayer;
            state.Mask |= fixture.CollisionMask;
        }
    }

    public override void UpdateAfterSolve(bool prediction, float frameTime)
    {
        base.UpdateAfterSolve(prediction, frameTime);

        foreach (var contact in _worlds.Unsolved)
        {
            contact.Enabled = true;
        }

        _worlds.Unsolved.Clear();

        if (_worlds.Bodies.Count == 0 || frameTime <= 0f)
            return;

        foreach (var (uid, state) in _worlds.Bodies)
        {
            if (!state.Dynamic || !_physicsQuery.TryComp(uid, out var physics))
                continue;

            var velocity = WithHandlerChanges(uid, state, physics, frameTime);
            state.Wanted = velocity;
            state.Entity.LinearVelocity = new BepuMath.Vector3(velocity.X, velocity.Y, 0f);
        }

        _worlds.World.TimeStepSettings.TimeStepDuration = frameTime;
        _worlds.World.Update();

        foreach (var (uid, state) in _worlds.Bodies)
        {
            if (!state.Dynamic || TerminatingOrDeleted(uid) || !_physicsQuery.TryComp(uid, out var physics))
                continue;

            var velocity = new Vector2(state.Entity.LinearVelocity.X, state.Entity.LinearVelocity.Y);

            // Against anything BEPU does not have yet, Box2D's result stands.
            if (TouchesHard(uid, outsidersOnly: true))
                continue;

            var position = new Vector2(state.Entity.Position.X, state.Entity.Position.Y);
            _xforms.SetWorldPosition(uid, position);
            _bodies.SetLinearVelocity(uid, velocity, body: physics);
        }
    }

    /// <summary>
    /// The velocity to hand BEPU: what the game wanted, unless a hit handler changed it, when it is what the handler
    /// left. That can only be told apart where Box2D's solver has not written to the velocity: on a tick with a new hit,
    /// whose contacts it did not solve, or for a body touching nothing, which a hit elsewhere may have pushed.
    /// </summary>
    private Vector2 WithHandlerChanges(EntityUid uid, ZLBody3DState state, PhysicsComponent physics, float frameTime)
    {
        if (!state.NewContact && TouchesHard(uid, outsidersOnly: false))
            return state.Wanted;

        var damping = 1f / (1f + frameTime * physics.LinearDamping);
        var shown = physics.LinearVelocity / damping;

        return (shown - state.Wanted).Length() > Noise ? shown : state.Wanted;
    }

    private bool TouchesHard(EntityUid uid, bool outsidersOnly)
    {
        var contacts = _bodies.GetContacts(uid);

        while (contacts.MoveNext(out var contact))
        {
            if (contact.IsTouching
                && contact.FixtureA?.Hard == true && contact.FixtureB?.Hard == true
                && (!outsidersOnly || !_body3DQuery.HasComp(contact.EntityA == uid ? contact.EntityB : contact.EntityA)))
                return true;
        }

        return false;
    }
}
