using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.Friction;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Physics.Controllers;
using Content.Shared.Standing;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.PositionUpdating;
using Robust.Shared.Containers;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Controllers;
using Robust.Shared.Physics.Systems;
using BepuEntity = Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities.Entity;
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

    /// <summary>What a body touches carries it, or is over it, when the contact points this much up or down.</summary>
    private const float Upright = 0.7f;

    /// <summary>How much a body's height changes before Box2D is asked again what it meets, in metres.</summary>
    private const float HeightStep = 0.01f;

    /// <summary>What hits a wall slower than this does not bounce, in m/s.</summary>
    private const float BounceSpeed = 1f;

    /// <summary>A change of height smaller than this is the arithmetic's, in metres.</summary>
    private const float Rounding = 0.0001f;

    /// <summary>A body Box2D has put to sleep is not woken for less than this, in m/s and in metres.</summary>
    private const float Rest = 0.01f;

    [Dependency] private ZLPhysics3DSystem _worlds = default!;
    [Dependency] private ZLStaticGeometrySystem _geometry = default!;
    [Dependency] private SharedPhysicsSystem _bodies = default!;
    [Dependency] private SharedBroadphaseSystem _broadphase = default!;
    [Dependency] private SharedTransformSystem _xforms = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private ZLSharedZLevelsSystem _levels = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;
    [Dependency] private EntityQuery<ZLZMapComponent> _zMapQuery = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<JointComponent> _jointQuery = default!;
    [Dependency] private EntityQuery<PullerComponent> _pullerQuery = default!;
    [Dependency] private EntityQuery<PullableComponent> _pullableQuery = default!;
    [Dependency] private EntityQuery<ClimbingComponent> _climbingQuery = default!;
    [Dependency] private EntityQuery<StandingStateComponent> _standingQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;

    /// <summary>How far round a moving body what is solid is kept loaded, in metres.</summary>
    private const float Reach = 2.5f;

    /// <summary>How far round what it predicts a client loads other bodies, in metres.</summary>
    private const float PredictedReach = 5f;

    /// <summary>How far off it keeps one it has loaded, so that one at the edge is not made anew each tick.</summary>
    private const float KeptReach = 6.5f;

    private readonly List<EntityUid> _gone = new();
    private readonly List<ZLBody3DState> _stepped = new();
    private readonly HashSet<EntityUid> _seen = new();
    private readonly List<EntityUid> _refilter = new();

    /// <summary>Where the bodies are that this client predicts: which world, and the place of their bottom.</summary>
    private readonly List<(EntityUid World, System.Numerics.Vector3 Position)> _predicted = new();
    private bool _wasEnabled;

    public override void Initialize()
    {
        // The movement controllers run before tile friction, so this is after every wanted velocity is set.
        UpdatesAfter.Add(typeof(TileFrictionController));
        UpdatesAfter.Add(typeof(SharedConveyorController));

        // It carries a climber over to what they climb.
        UpdatesAfter.Add(typeof(ClimbSystem));

        // Vertical physics takes the heights from here.
        UpdatesBefore.Add(typeof(ZLZPhysicsController));
        base.Initialize();

        _geometry.Rebuilt += OnRebuilt;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _geometry.Rebuilt -= OnRebuilt;
    }

    /// <summary>What a body stood on may be gone.</summary>
    private void OnRebuilt(IReadOnlyList<(Space World, Box2 Bounds)> areas)
    {
        foreach (var (uid, state) in _worlds.Bodies)
        {
            if (_levels.IsAwake(uid))
                continue;

            var position = new Vector2(state.Entity.Position.X, state.Entity.Position.Y);
            foreach (var (world, bounds) in areas)
            {
                if (state.World != world || !bounds.Contains(position))
                    continue;

                _levels.WakeBody(uid);
                break;
            }
        }
    }

    /// <summary>Wakes a body at rest on another that has moved or gone.</summary>
    private void CheckSupporter(EntityUid uid, ZLBody3DState state)
    {
        if (state.Supporter is not { } supporter || _levels.IsAwake(uid))
            return;

        if (_worlds.Bodies.TryGetValue(supporter, out var other)
            && other.World == state.World
            && other.Parent == state.SupporterParent
            && (other.LoadedLocal - state.SupporterLocal).Length() < HeightStep
            && MathF.Abs(other.Bottom + other.Height - state.SupporterTop) < HeightStep)
            return;

        state.Supporter = null;
        _levels.WakeBody(uid);
    }

    public override void UpdateBeforeSolve(bool prediction, float frameTime)
    {
        base.UpdateBeforeSolve(prediction, frameTime);

        _seen.Clear();
        _worlds.Solving = true;

        // Heights and what stands on what count only while this is on, so all of it is looked at again when that changes.
        if (_wasEnabled != _worlds.Enabled)
        {
            _wasEnabled = _worlds.Enabled;
            var all = EntityQueryEnumerator<ZLPhysicsBody3DComponent>();
            while (all.MoveNext(out var uid, out _))
            {
                _refilter.Add(uid);
                _levels.WakeBody(uid);
            }
        }

        _geometry.Maintain();

        if (prediction && _worlds.Enabled)
            FindPredicted();

        // A client that predicts nothing has nothing to load.
        if (_worlds.Enabled && !(prediction && _predicted.Count == 0))
        {
            var query = EntityQueryEnumerator<ZLPhysicsBody3DComponent, PhysicsComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var body3D, out var physics, out var xform))
            {
                if (prediction && !IsNearPredicted(uid, physics, xform) || !CanTake(uid, physics, xform))
                    continue;

                if (_worlds.Bodies.TryGetValue(uid, out var known) && StaysAtRest((uid, body3D), known, physics, xform, prediction))
                {
                    _seen.Add(uid);
                    continue;
                }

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

        foreach (var (uid, state) in _worlds.Bodies)
        {
            CheckSupporter(uid, state);
        }

        _worlds.DropEmptyWorlds();

        foreach (var uid in _refilter)
        {
            Refilter(uid);
        }

        _refilter.Clear();
    }

    private void FindPredicted()
    {
        _predicted.Clear();
        var query = EntityQueryEnumerator<ZLPhysicsBody3DComponent, PhysicsComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var physics, out var xform))
        {
            if (IsOurs(physics, true) && xform.MapUid is { } map && CanTake(uid, physics, xform))
                _predicted.Add((_worlds.WorldKey(map), _worlds.GetPosition(uid)));
        }
    }

    /// <summary>Whether a client predicts a body or may have one that it predicts run into it. It draws the rest as sent.</summary>
    private bool IsNearPredicted(EntityUid uid, PhysicsComponent physics, TransformComponent xform)
    {
        if (xform.MapUid is not { } map)
            return false;

        if (IsOurs(physics, true))
            return true;

        var world = _worlds.WorldKey(map);
        var position = _worlds.GetPosition(uid);
        var reach = _worlds.Bodies.ContainsKey(uid) ? KeptReach : PredictedReach;
        foreach (var (otherWorld, other) in _predicted)
        {
            if (otherWorld == world && (other - position).LengthSquared() < reach * reach)
                return true;
        }

        return false;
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
    /// Whether a body is loose. One that is bolted down is part of the level, one that is put away or attached to something
    /// (buckled, embedded) goes where that goes, and one on a joint (pulled) is moved by Box2D's joint solver, which BEPU
    /// knows nothing of.
    /// </summary>
    private bool CanTake(EntityUid uid, PhysicsComponent physics, TransformComponent xform)
    {
        return physics.CanCollide
               && !xform.Anchored
               && (xform.ParentUid == xform.GridUid || xform.ParentUid == xform.MapUid)
               && (!_jointQuery.TryComp(uid, out var joints) || joints.JointCount == 0 || OnlyPulls(uid, joints))
               && !_containers.IsEntityOrParentInContainer(uid);
    }

    /// <summary>
    /// Whether the only joint a body is on is the one to what it pulls. One who pulls walks as they would without; the joint
    /// still holds them back, since the velocity Box2D leaves them with is where BEPU starts from.
    /// </summary>
    private bool OnlyPulls(EntityUid uid, JointComponent joints)
    {
        return joints.JointCount == 1
               && _pullerQuery.TryComp(uid, out var puller)
               && _pullableQuery.TryComp(puller.Pulling, out var pulled)
               && pulled.PullJointId != null
               && joints.GetJoints.ContainsKey(pulled.PullJointId);
    }

    /// <summary>Whether BEPU moves a body on this side. A client moves only what it predicts.</summary>
    private static bool IsOurs(PhysicsComponent physics, bool prediction)
    {
        return physics.BodyType is BodyType.Dynamic or BodyType.KinematicController && (!prediction || physics.Predict);
    }

    /// <summary>
    /// Whether a body is asleep and nothing about it has changed since it was last read. A grid that moves takes it along.
    /// </summary>
    private bool StaysAtRest(
        Entity<ZLPhysicsBody3DComponent> ent,
        ZLBody3DState state,
        PhysicsComponent physics,
        TransformComponent xform,
        bool prediction)
    {
        if (state.Dynamic != IsOurs(physics, prediction)
            || physics.Awake
            || _levels.IsAwake(ent)
            || xform.MapUid is not { } map
            || xform.ParentUid != state.Parent
            || state.World != _worlds.GetWorld(map)
            || xform.LocalPosition != state.LoadedLocal
            || xform.LocalRotation != state.LoadedRotation && !state.Round
            || _worlds.BottomOf(ent) != state.Bottom
            || physics.BodyType != state.BodyType
            || physics.CollisionLayer != state.AllLayers
            || physics.CollisionMask != state.AllMasks
            || _worlds.HeightOf(ent) != state.Height
            || state.Dynamic && _worlds.MassOf(ent) != state.Mass)
            return false;

        if (!state.AtRest)
        {
            state.AtRest = true;
            state.Carried = true;
            state.Vertical = null;
            if (state.Dynamic)
                state.Entity.BecomeKinematic();

            state.Entity.LinearVelocity = new BepuMath.Vector3();
        }

        var (position, rotation) = _xforms.GetWorldPositionRotation(xform);
        if (position != state.LoadedWorld || rotation != state.LoadedWorldRotation && !state.Round)
            Place(state, position, rotation);

        state.NewContact = false;
        return true;
    }

    private static void SetDynamic(ZLBody3DState state)
    {
        state.AtRest = false;
        state.Entity.BecomeDynamic(state.Mass);

        // It stays upright.
        state.Entity.LocalInertiaTensorInverse = new BepuMath.Matrix3x3();
    }

    /// <returns>False for a body BEPU cannot take, which stays with Box2D.</returns>
    private bool Load(Entity<ZLPhysicsBody3DComponent> ent, PhysicsComponent physics, TransformComponent xform, bool prediction)
    {
        if (xform.MapUid is not { } map || !TryGetShapeKey(ent, out var key))
            return false;

        _worlds.LoadCount++;
        var (position, rotation) = _xforms.GetWorldPositionRotation(xform);

        if (!_worlds.Bodies.TryGetValue(ent, out var state))
        {
            state = new ZLBody3DState { Owner = ent };
            _worlds.Bodies.Add(ent, state);
        }

        if (state.ShapeKey != key)
        {
            state.World?.Remove(state.Entity);
            state.World = null;
            state.ShapeKey = key;
            Shape(ent, state);
        }

        var world = _worlds.GetWorld(map);
        var moved = state.World != world;
        if (moved)
        {
            state.World?.Remove(state.Entity);
            state.World = world;
        }

        state.Map = xform.MapID;
        state.BodyType = physics.BodyType;
        state.AllLayers = physics.CollisionLayer;
        state.AllMasks = physics.CollisionMask;
        ReadFixtures(ent, state);

        var bottom = _worlds.BottomOf(ent);
        if (state.Height != _worlds.HeightOf(ent))
            state.FilteredBottom = float.NaN;

        if (state.Bottom != bottom || state.Height != _worlds.HeightOf(ent))
        {
            state.Bottom = bottom;
            state.Height = _worlds.HeightOf(ent);
        }

        if (!(MathF.Abs(state.FilteredBottom - bottom) < HeightStep))
        {
            state.FilteredBottom = bottom;
            _refilter.Add(ent);
        }

        state.Entity.Material.Bounciness = ent.Comp.Restitution;
        state.Entity.Material.KineticFriction = ent.Comp.Friction;
        state.Entity.Material.StaticFriction = ent.Comp.Friction;

        var dynamic = IsOurs(physics, prediction);
        if (moved || dynamic != state.Dynamic || state.AtRest || dynamic && state.Mass != _worlds.MassOf(ent))
        {
            state.Dynamic = dynamic;
            state.Mass = _worlds.MassOf(ent);

            if (dynamic)
            {
                SetDynamic(state);
            }
            else
            {
                state.AtRest = false;
                state.Entity.BecomeKinematic();
            }
        }

        Place(state, position, rotation);

        // Added only once it is where it belongs, so it does not collide on the way there.
        if (moved)
            world.Add(state.Entity);

        state.Parent = xform.ParentUid;
        (state.Frame, state.FrameStill) = _geometry.GetFrame(xform.ParentUid);
        state.LoadedLocal = xform.LocalPosition;
        state.LoadedRotation = xform.LocalRotation;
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

    /// <summary>Puts BEPU's body where the game has it.</summary>
    private static void Place(ZLBody3DState state, Vector2 position, Angle rotation)
    {
        state.LoadedWorld = position;
        state.LoadedWorldRotation = rotation;
        state.LoadedCentre = rotation.RotateVec(state.Centre);

        var middle = position + state.LoadedCentre;
        var centre = new BepuMath.Vector3(middle.X, middle.Y, state.Bottom + state.Height / 2f);
        if (!((state.Entity.Position - centre).LengthSquared() <= 1e-8f))
            state.Entity.Position = centre;

        if (!state.Round)
            state.Entity.Orientation = BepuMath.Quaternion.Concatenate(state.Turn, ZLShapes3D.Turn(rotation));
    }

    /// <summary>
    /// What a body's shape goes by. False for one that has none: it takes its hard fixtures, or those that are not if it
    /// has no other, as a shot has.
    /// </summary>
    private bool TryGetShapeKey(Entity<ZLPhysicsBody3DComponent> ent, out int key)
    {
        key = 0;
        if (!_fixturesQuery.TryComp(ent, out var fixtures))
            return false;

        var hash = new HashCode();
        hash.Add(_worlds.HeightOf(ent));
        var hard = HasHard(fixtures);
        var any = false;
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (fixture.Hard != hard)
                continue;

            any = true;
            if (fixture.Shape is PhysShapeCircle circle)
            {
                hash.Add(circle.Position);
                hash.Add(circle.Radius);
            }
            else if (fixture.Shape is PolygonShape polygon)
            {
                for (var i = 0; i < polygon.VertexCount; i++)
                {
                    hash.Add(polygon.Vertices[i]);
                }
            }
            else
            {
                hash.Add(ZLShapes3D.Bounds(fixture.Shape));
            }
        }

        key = hash.ToHashCode();
        return any;
    }

    private static bool HasHard(FixturesComponent fixtures)
    {
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (fixture.Hard)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Makes BEPU's body from the fixtures, a little smaller so that Box2D always reports a hit first. One with several
    /// gets the box round them all.
    /// </summary>
    private void Shape(Entity<ZLPhysicsBody3DComponent> body, ZLBody3DState state)
    {
        var fixtures = _fixturesQuery.Comp(body);
        var hard = HasHard(fixtures);
        IPhysShape? only = null;
        Box2? bounds = null;
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (fixture.Hard != hard)
                continue;

            only = bounds == null ? fixture.Shape : null;
            var more = ZLShapes3D.Bounds(fixture.Shape);
            bounds = bounds?.Union(more) ?? more;
        }

        var (shape, centre, turn) = only != null
            ? ZLShapes3D.Extrude(only, _worlds.HeightOf(body), Shrink)
            : ZLShapes3D.Box(bounds!.Value, _worlds.HeightOf(body), Shrink);

        state.Centre = new Vector2(centre.X, centre.Y);
        state.Turn = turn;
        state.Round = only is PhysShapeCircle && state.Centre == Vector2.Zero;

        var entity = new BepuEntity(shape) { Orientation = turn };
        entity.ActivityInformation.IsAlwaysActive = true;

        // The game's floor friction is damping on PhysicsComponent; see GetVelocity. BEPU adds none of its own.
        entity.LinearDamping = 0f;

        // A fast fall moves a body most of its own height in a step.
        entity.PositionUpdateMode = PositionUpdateMode.Continuous;
        entity.CollisionInformation.Tag = state;
        state.Entity = entity;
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

        state.CarryMask = state.Mask;
        if (_standingQuery.TryComp(uid, out var standing) && standing.ChangedFixtures.Count > 0)
            state.CarryMask |= StandingStateSystem.StandingCollisionLayer;

        if (_climbingQuery.TryComp(uid, out var climbing))
        {
            foreach (var mask in climbing.DisabledFixtureMasks.Values)
            {
                state.CarryMask |= mask;
            }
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

            if (state.AtRest)
            {
                // Box2D wakes what is hit before BEPU is stepped, so it takes the hit as a loose body.
                if (!physics.Awake && !_levels.IsAwake(uid))
                    continue;

                if (state.Dynamic)
                    SetDynamic(state);
                else
                    state.AtRest = false;
            }

            var velocity = state.Dynamic ? GetVelocity(uid, state, physics, frameTime) : physics.LinearVelocity;
            if (!IsFinite(velocity))
            {
                Log.Warning($"{ToPrettyString(uid)} had a velocity of {velocity} and was stopped.");
                velocity = Vector2.Zero;
                _bodies.SetLinearVelocity(uid, velocity, body: physics);
            }

            state.Vertical = null;
            var rise = 0f;
            if (state.Dynamic && FallsHere(uid, state, out var height))
            {
                state.Gravity = height.GravityMultiplier;
                rise = Math.Clamp(_levels.StepVelocity((uid, height), frameTime), -ZLSharedZLevelsSystem.ZVelocityLimit, ZLSharedZLevelsSystem.ZVelocityLimit);
            }

            state.Given = new BepuMath.Vector3(velocity.X, velocity.Y, rise * ZLPhysics3DSystem.LevelHeight);
            state.Entity.LinearVelocity = state.Given;
        }

        _worlds.Step(frameTime);

        // From the lowest up, so that what a body stands on is known to be carried before the body is asked about.
        _stepped.Clear();
        foreach (var state in _worlds.Bodies.Values)
        {
            if (state is { Dynamic: true, AtRest: false })
                _stepped.Add(state);
            else
                state.Carried = true;
        }

        _stepped.Sort(static (a, b) => a.Bottom.CompareTo(b.Bottom));

        foreach (var state in _stepped)
        {
            var uid = state.Owner;
            if (TerminatingOrDeleted(uid) || !_physicsQuery.TryComp(uid, out var physics))
                continue;

            var result = Rebound(uid, state, out var supported, out var hitCeiling);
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

            if (!TryGetCarriedPosition(uid, state, physics, frameTime, out var carried))
                continue;

            if (FallsHere(uid, state, out var height))
                state.Vertical = GetVertical(state, height, result.Z, supported, hitCeiling);

            // Against anything BEPU does not have, a player say, Box2D's result stands.
            if (TouchesHard(uid, state, outsidersOnly: true))
                continue;

            var moved = new Vector2(state.Entity.Position.X, state.Entity.Position.Y) - state.LoadedCentre - state.LoadedWorld;
            if (!physics.Awake && velocity.Length() < Rest && moved.Length() < Rest)
                continue;

            _xforms.SetWorldPosition(uid, carried + moved);
            _bodies.SetLinearVelocity(uid, velocity, body: physics);
        }
    }

    /// <summary>Whether BEPU moves this body up and down now. Not one at rest, nor one in the air on a throw.</summary>
    private bool FallsHere(EntityUid uid, ZLBody3DState state, [NotNullWhen(true)] out ZLZPhysicsComponent? height)
    {
        return _zPhysicsQuery.TryComp(uid, out height)
               && !height.Disabled
               && _levels.IsAwake(uid)
               && _zMapQuery.HasComp(Transform(uid).MapUid);
    }

    private static ZLVerticalResult GetVertical(
        ZLBody3DState state,
        ZLZPhysicsComponent height,
        float rise,
        bool supported,
        bool hitCeiling)
    {
        // By how much it moved, so that a height a hit handler gave it stands.
        var moved = state.Entity.Position.Z - state.Height / 2f - state.Bottom;

        // One that hangs at floor height over a hole would be on the level below if it were but a rounding error lower.
        if (MathF.Abs(moved) < Rounding)
            moved = 0f;

        // The ground puts the lowest of a stack back each step after BEPU pressed it down, which BEPU knows nothing of, so
        // the ones on it would sink into it. They stay just deep enough to go on touching.
        if (supported && state.Supporter != null)
            moved = MathF.Max(moved, state.SupporterTop - HeightStep - state.Bottom);

        var local = height.LocalPosition + moved / ZLPhysics3DSystem.LevelHeight;

        var velocity = (supported || hitCeiling ? state.Given.Z : rise) / ZLPhysics3DSystem.LevelHeight;
        return new ZLVerticalResult(velocity, local, supported, hitCeiling, state.Gravity);
    }

    /// <summary>
    /// A body's velocity after what it hit of the level itself. BEPU parts things that overlap by giving them speed, which
    /// would stay on the body, and lets one that it stops just short of a wall lose its bounce. So the speed away from each
    /// wall is worked out here, from the speed the body came with.
    /// </summary>
    /// <param name="supported">Something under the body carries it, other than its level's floor.</param>
    /// <param name="hitCeiling">Something over the body stopped it.</param>
    private BepuMath.Vector3 Rebound(EntityUid uid, ZLBody3DState state, out bool supported, out bool hitCeiling)
    {
        supported = false;
        hitCeiling = false;
        state.Supporter = _levels.IsAwake(uid) ? null : state.Supporter;

        var velocity = state.Entity.LinearVelocity;
        var own = state.Entity.CollisionInformation;
        var restitution = _bodyQuery.CompOrNull(uid)?.Restitution ?? 0f;

        foreach (var pair in own.Pairs)
        {
            var other = (pair.CollidableA == own ? pair.CollidableB : pair.CollidableA)?.Tag;

            foreach (var info in pair.Contacts)
            {
                if (info.NormalImpulse == 0f)
                    continue;

                // BEPU's normals point at the second of the pair, so this one is away from the wall.
                var normal = info.Pair.EntityA == state.Entity ? -info.Contact.Normal : info.Contact.Normal;

                // Vertical physics makes the landing or the bounce of these.
                if (MathF.Abs(normal.Z) > Upright)
                {
                    // Of two that meet in the air BEPU says how each goes on.
                    if (other is ZLBody3DState { Carried: false })
                        continue;

                    supported |= normal.Z > 0f && state.Given.Z <= 0f;
                    hitCeiling |= normal.Z < 0f && state.Given.Z > 0f;

                    if (normal.Z > 0f && other is ZLBody3DState under)
                    {
                        state.Supporter = under.Owner;
                        state.SupporterParent = under.Parent;
                        state.SupporterLocal = under.LoadedLocal;
                        state.SupporterTop = under.Bottom + under.Height;
                    }

                    continue;
                }

                if (other is not ZLStaticChunk)
                    continue;

                var before = BepuMath.Vector3.Dot(state.Given, normal);
                var after = BepuMath.Vector3.Dot(velocity, normal);
                var bounce = before < -BounceSpeed ? -before * restitution : 0f;

                var wanted = MathF.Min(after, MathF.Max(bounce, before));
                if (bounce > 0f)
                    wanted = MathF.Max(wanted, bounce);

                velocity += normal * (wanted - after);
            }
        }

        state.Carried = supported || IsOnGround(uid, state);
        return velocity;
    }

    /// <summary>Whether the step took a body down to the ground vertical physics has for it.</summary>
    private bool IsOnGround(EntityUid uid, ZLBody3DState state)
    {
        if (!_zPhysicsQuery.TryComp(uid, out var height))
            return true;

        var moved = state.Entity.Position.Z - state.Height / 2f - state.Bottom;
        return height.LocalPosition - height.CachedGroundHeight + moved / ZLPhysics3DSystem.LevelHeight < HeightStep;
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
