using System.Numerics;
using Content.Shared.Friction;
using Content.Shared.Physics.Controllers;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities.Prefabs;
using Robust.Shared.Containers;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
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

    /// <summary>Box2D's own step lands a body this close to where its velocity says. Further off, something moved it.</summary>
    private const float MovedAway = 0.25f;

    /// <summary>What hits a wall slower than this does not bounce, in m/s.</summary>
    private const float BounceSpeed = 1f;

    /// <summary>A body Box2D has put to sleep is not woken for less than this, in m/s and in metres.</summary>
    private const float Rest = 0.01f;

    [Dependency] private ZLPhysics3DSystem _worlds = default!;
    [Dependency] private ZLStaticGeometrySystem _geometry = default!;
    [Dependency] private SharedPhysicsSystem _bodies = default!;
    [Dependency] private SharedBroadphaseSystem _broadphase = default!;
    [Dependency] private SharedTransformSystem _xforms = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<JointComponent> _jointQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;

    /// <summary>How far round a moving body what is solid is kept loaded, in metres.</summary>
    private const float Reach = 2.5f;

    private readonly List<EntityUid> _gone = new();
    private readonly HashSet<EntityUid> _seen = new();
    private readonly List<EntityUid> _refilter = new();
    private bool _wasEnabled;

    public override void Initialize()
    {
        // The movement controllers run before tile friction, so this is after every wanted velocity is set.
        UpdatesAfter.Add(typeof(TileFrictionController));
        UpdatesAfter.Add(typeof(SharedConveyorController));
        base.Initialize();
    }

    public override void UpdateBeforeSolve(bool prediction, float frameTime)
    {
        base.UpdateBeforeSolve(prediction, frameTime);

        _seen.Clear();
        _worlds.Solving = true;

        // Heights count only while this is on, so every pair is looked at again when that changes.
        if (_wasEnabled != _worlds.Enabled)
        {
            _wasEnabled = _worlds.Enabled;
            var all = EntityQueryEnumerator<ZLPhysicsBody3DComponent>();
            while (all.MoveNext(out var uid, out _))
            {
                _refilter.Add(uid);
            }
        }

        _geometry.Maintain();

        if (_worlds.Enabled)
        {
            var query = EntityQueryEnumerator<ZLPhysicsBody3DComponent, PhysicsComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var body3D, out var physics, out var xform))
            {
                if (!CanTake(uid, physics, xform))
                    continue;

                if (!Load((uid, body3D), physics, xform, prediction))
                    continue;

                _seen.Add(uid);

                if (_worlds.OwnsMotion(uid))
                {
                    var reach = Reach + physics.LinearVelocity.Length() * frameTime;
                    _geometry.EnsureNear(xform.MapUid!.Value, Box2.CenteredAround(_xforms.GetWorldPosition(xform), new Vector2(reach * 2f)));
                }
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

        _worlds.DropEmptyWorlds();

        foreach (var uid in _refilter)
        {
            Refilter(uid);
        }

        _refilter.Clear();
    }

    /// <summary>Has Box2D ask again which of the things around a body it collides with.</summary>
    private void Refilter(EntityUid uid)
    {
        if (!_physicsQuery.TryComp(uid, out var physics) || !physics.CanCollide || !_fixturesQuery.TryComp(uid, out var fixtures))
            return;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            _broadphase.Refilter(uid, fixture);
        }
    }

    /// <summary>
    /// Whether a body is loose. One that is put away or attached to something (buckled, embedded) goes where that goes,
    /// and one on a joint (pulled) is moved by Box2D's joint solver, which BEPU knows nothing of.
    /// </summary>
    private bool CanTake(EntityUid uid, PhysicsComponent physics, TransformComponent xform)
    {
        return physics.CanCollide
               && (xform.ParentUid == xform.GridUid || xform.ParentUid == xform.MapUid)
               && !(_jointQuery.TryComp(uid, out var joints) && joints.JointCount > 0)
               && !_containers.IsEntityOrParentInContainer(uid);
    }

    /// <returns>False for a body BEPU cannot take, which stays with Box2D.</returns>
    private bool Load(Entity<ZLPhysicsBody3DComponent> ent, PhysicsComponent physics, TransformComponent xform, bool prediction)
    {
        if (xform.MapUid is not { } map || !TryGetRadius(ent, out var radius))
            return false;

        var position = _xforms.GetWorldPosition(xform);

        if (!_worlds.Bodies.TryGetValue(ent, out var state))
        {
            state = Create(ent.Comp, radius);
            _worlds.Bodies.Add(ent, state);
        }

        var world = _worlds.GetWorld(map);
        var moved = state.World != world;
        if (moved)
        {
            state.World?.Remove(state.Entity);
            state.World = world;
        }

        if (state.Entity.Radius != radius)
            state.Entity.Radius = radius;

        state.Map = xform.MapID;
        state.BodyType = physics.BodyType;
        ReadFixtures(ent, state);

        var bottom = _worlds.BottomOf(ent);
        if (state.Bottom != bottom || state.Height != ent.Comp.Height)
        {
            state.Bottom = bottom;
            state.Height = ent.Comp.Height;
            state.Entity.Height = ent.Comp.Height;
            _refilter.Add(ent);
        }

        state.Entity.Material.Bounciness = ent.Comp.Restitution;
        state.Entity.Material.KineticFriction = ent.Comp.Friction;
        state.Entity.Material.StaticFriction = ent.Comp.Friction;

        var movable = physics.BodyType is BodyType.Dynamic or BodyType.KinematicController;
        var dynamic = movable && (!prediction || physics.Predict);

        if (dynamic != state.Dynamic || dynamic && state.Mass != ent.Comp.Mass)
        {
            state.Dynamic = dynamic;
            state.Mass = ent.Comp.Mass;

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
        if (moved || !((state.Entity.Position - centre).LengthSquared() <= 1e-8f))
            state.Entity.Position = centre;

        // Added only once it is where it belongs, so it does not collide on the way there.
        if (moved)
            world.Add(state.Entity);

        state.Parent = xform.ParentUid;
        (state.Frame, state.FrameStill) = _geometry.GetFrame(xform.ParentUid);
        state.LoadedLocal = xform.LocalPosition;
        state.LoadedWorld = position;
        state.Wanted = physics.LinearVelocity;

        state.NewContact = false;
        state.Resting.Clear();
        var contacts = _bodies.GetContacts(ent.Owner);
        while (contacts.MoveNext(out var contact))
        {
            if (contact.IsTouching)
                state.Resting.Add(contact);
        }

        return true;
    }

    /// <summary>
    /// BEPU's cylinder takes its size from the body's round shape, a little smaller so that Box2D always reports a hit
    /// first. A body with any other hard shape is not taken: its corners would pass through things.
    /// </summary>
    private bool TryGetRadius(EntityUid uid, out float radius)
    {
        radius = 0f;
        if (!_fixturesQuery.TryComp(uid, out var fixtures))
            return false;

        var hard = 0f;
        var any = 0f;
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (fixture.Shape is not PhysShapeCircle circle || circle.Position != Vector2.Zero)
            {
                if (fixture.Hard)
                    return false;

                continue;
            }

            any = MathF.Max(any, circle.Radius);
            if (fixture.Hard)
                hard = MathF.Max(hard, circle.Radius);
        }

        var largest = hard > 0f ? hard : any;
        radius = MathF.Max(largest - Shrink, 0.05f);
        return largest > 0f;
    }

    private ZLBody3DState Create(ZLPhysicsBody3DComponent body, float radius)
    {
        var entity = new Cylinder(new BepuMath.Vector3(), body.Height, radius)
        {
            // BEPU's cylinders stand along Y; up is Z here.
            Orientation = BepuMath.Quaternion.CreateFromAxisAngle(BepuMath.Vector3.UnitX, MathF.PI / 2f),
        };
        entity.ActivityInformation.IsAlwaysActive = true;

        // The game's floor friction is damping on PhysicsComponent; see GetVelocity. BEPU adds none of its own.
        entity.LinearDamping = 0f;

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
        _worlds.Solving = false;

        if (_worlds.Bodies.Count == 0 || frameTime <= 0f)
            return;

        foreach (var (uid, state) in _worlds.Bodies)
        {
            if (!_physicsQuery.TryComp(uid, out var physics))
                continue;

            var velocity = state.Dynamic ? GetVelocity(uid, state, physics, frameTime) : physics.LinearVelocity;
            if (!IsFinite(velocity))
            {
                Log.Warning($"{ToPrettyString(uid)} had a velocity of {velocity} and was stopped.");
                velocity = Vector2.Zero;
                _bodies.SetLinearVelocity(uid, velocity, body: physics);
            }

            state.Given = new BepuMath.Vector3(velocity.X, velocity.Y, 0f);
            state.Entity.LinearVelocity = state.Given;
        }

        _worlds.Step(frameTime);

        foreach (var (uid, state) in _worlds.Bodies)
        {
            if (!state.Dynamic || TerminatingOrDeleted(uid) || !_physicsQuery.TryComp(uid, out var physics))
                continue;

            var result = Rebound(uid, state);
            var velocity = new Vector2(result.X, result.Y);
            var end = state.Entity.Position;

            // It keeps the place Box2D has it at, and starts again with a new BEPU body.
            if (!IsFinite(velocity) || !float.IsFinite(end.X + end.Y + end.Z))
            {
                Log.Warning($"BEPU lost {ToPrettyString(uid)}; it was put back.");
                _bodies.SetLinearVelocity(uid, Vector2.Zero, body: physics);
                _worlds.Remove(uid);
                continue;
            }

            // Against anything BEPU does not have, a player say, Box2D's result stands.
            if (TouchesHard(uid, state, outsidersOnly: true))
                continue;

            if (!TryGetCarriedPosition(uid, state, physics, frameTime, out var carried))
                continue;

            var moved = new Vector2(state.Entity.Position.X, state.Entity.Position.Y) - state.LoadedWorld;
            if (!physics.Awake && velocity.Length() < Rest && moved.Length() < Rest)
                continue;

            _xforms.SetWorldPosition(uid, carried + moved);
            _bodies.SetLinearVelocity(uid, velocity, body: physics);
        }
    }

    /// <summary>
    /// A body's velocity after what it hit of the level itself. BEPU parts things that overlap by giving them speed, which
    /// would stay on the body, and lets one that it stops just short of a wall lose its bounce. So the speed away from each
    /// wall is worked out here, from the speed the body came with.
    /// </summary>
    private BepuMath.Vector3 Rebound(EntityUid uid, ZLBody3DState state)
    {
        var velocity = state.Entity.LinearVelocity;
        var own = state.Entity.CollisionInformation;
        var restitution = _bodyQuery.CompOrNull(uid)?.Restitution ?? 0f;

        foreach (var pair in own.Pairs)
        {
            if ((pair.CollidableA == own ? pair.CollidableB : pair.CollidableA)?.Tag is not ZLStaticChunk)
                continue;

            foreach (var info in pair.Contacts)
            {
                if (info.NormalImpulse == 0f)
                    continue;

                // BEPU's normals point at the second of the pair, so this one is away from the wall.
                var normal = info.Pair.EntityA == state.Entity ? -info.Contact.Normal : info.Contact.Normal;

                var before = BepuMath.Vector3.Dot(state.Given, normal);
                var after = BepuMath.Vector3.Dot(velocity, normal);
                var bounce = before < -BounceSpeed ? -before * restitution : 0f;

                var wanted = MathF.Min(after, MathF.Max(bounce, before));
                if (bounce > 0f)
                    wanted = MathF.Max(wanted, bounce);

                velocity += normal * (wanted - after);
            }
        }

        return velocity;
    }

    /// <summary>
    /// Where the body would be had it only been carried along by its grid since it was loaded. False when BEPU's result
    /// is out of date, because a hit handler teleported it, put it away, attached it or changed what it is.
    /// </summary>
    private bool TryGetCarriedPosition(
        EntityUid uid,
        ZLBody3DState state,
        PhysicsComponent physics,
        float frameTime,
        out Vector2 carried)
    {
        carried = default;
        var xform = Transform(uid);

        if (xform.MapID != state.Map
            || physics.BodyType != state.BodyType
            || !CanTake(uid, physics, xform)
            || !_xformQuery.TryComp(state.Parent, out var parent)
            || parent.MapID != state.Map)
            return false;

        carried = Vector2.Transform(state.LoadedLocal, _xforms.GetWorldMatrix(parent));
        var expected = carried + physics.LinearVelocity * frameTime;
        return (_xforms.GetWorldPosition(xform) - expected).Length() < MovedAway;
    }

    /// <summary>
    /// The velocity to hand BEPU. Where Box2D's solver resolved no contact of the body's, on a tick with a new hit or for
    /// a body touching nothing, that is simply what is on the body: the game's wish, a hit handler's changes, forces and
    /// friction. Elsewhere the solver has written over it, so it is worked out from the wish.
    /// </summary>
    private Vector2 GetVelocity(EntityUid uid, ZLBody3DState state, PhysicsComponent physics, float frameTime)
    {
        // Box2D stops a body when it puts it to sleep.
        if (!physics.Awake || state.NewContact || !TouchesHard(uid, state, outsidersOnly: false))
            return physics.LinearVelocity;

        if (physics.BodyType != BodyType.Dynamic)
            return state.Wanted;

        return state.Wanted * Math.Clamp(1f - frameTime * physics.LinearDamping, 0f, 1f);
    }

    private static bool IsFinite(Vector2 vector) => float.IsFinite(vector.X) && float.IsFinite(vector.Y);

    private bool TouchesHard(EntityUid uid, ZLBody3DState state, bool outsidersOnly)
    {
        var contacts = _bodies.GetContacts(uid);

        while (contacts.MoveNext(out var contact))
        {
            if (contact.IsTouching
                && contact.FixtureA?.Hard == true && contact.FixtureB?.Hard == true
                && (!outsidersOnly || !_worlds.Holds(state, contact.EntityA == uid ? contact.EntityB : contact.EntityA)))
                return true;
        }

        return false;
    }
}
