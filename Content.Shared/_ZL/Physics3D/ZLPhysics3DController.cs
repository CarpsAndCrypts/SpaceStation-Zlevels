using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared.Friction;
using Content.Shared.Physics.Controllers;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities.Prefabs;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.PositionUpdating;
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

    /// <summary>What a body touches carries it, or is over it, when the contact points this much up or down.</summary>
    private const float Upright = 0.7f;

    /// <summary>How much a body's height changes before Box2D is asked again what it meets, in metres.</summary>
    private const float HeightStep = 0.01f;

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
    [Dependency] private ZLSharedZLevelsSystem _levels = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;
    [Dependency] private EntityQuery<ZLZMapComponent> _zMapQuery = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<JointComponent> _jointQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;

    /// <summary>How far round a moving body what is solid is kept loaded, in metres.</summary>
    private const float Reach = 2.5f;

    /// <summary>How far round what it predicts a client loads other bodies, in metres.</summary>
    private const float PredictedReach = 5f;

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

        if (_worlds.Enabled)
        {
            if (prediction)
                FindPredicted();

            var query = EntityQueryEnumerator<ZLPhysicsBody3DComponent, PhysicsComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var body3D, out var physics, out var xform))
            {
                if (!CanTake(uid, physics, xform) || prediction && !IsNearPredicted(uid, physics, xform))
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
        if (_predicted.Count == 0 || xform.MapUid is not { } map)
            return false;

        if (IsOurs(physics, true))
            return true;

        var world = _worlds.WorldKey(map);
        var position = _worlds.GetPosition(uid);
        foreach (var (otherWorld, other) in _predicted)
        {
            if (otherWorld == world && (other - position).LengthSquared() < PredictedReach * PredictedReach)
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
            || _worlds.BottomOf(ent) != state.Bottom
            || physics.BodyType != state.BodyType
            || physics.CollisionLayer != state.AllLayers
            || physics.CollisionMask != state.AllMasks
            || ent.Comp.Height != state.Height
            || state.Dynamic && ent.Comp.Mass != state.Mass)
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

        var position = _xforms.GetWorldPosition(xform);
        if (position != state.LoadedWorld)
        {
            state.LoadedWorld = position;
            state.Entity.Position = new BepuMath.Vector3(position.X, position.Y, state.Bottom + state.Height / 2f);
        }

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
        if (xform.MapUid is not { } map || !TryGetRadius(ent, out var radius))
            return false;

        _worlds.LoadCount++;
        var position = _xforms.GetWorldPosition(xform);

        if (!_worlds.Bodies.TryGetValue(ent, out var state))
        {
            state = Create(ent, radius);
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
        state.AllLayers = physics.CollisionLayer;
        state.AllMasks = physics.CollisionMask;
        ReadFixtures(ent, state);

        var bottom = _worlds.BottomOf(ent);
        if (state.Height != ent.Comp.Height)
            state.FilteredBottom = float.NaN;

        if (state.Bottom != bottom || state.Height != ent.Comp.Height)
        {
            state.Bottom = bottom;
            state.Height = ent.Comp.Height;
            state.Entity.Height = ent.Comp.Height;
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
        if (dynamic != state.Dynamic || state.AtRest || dynamic && state.Mass != ent.Comp.Mass)
        {
            state.Dynamic = dynamic;
            state.Mass = ent.Comp.Mass;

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

    private ZLBody3DState Create(Entity<ZLPhysicsBody3DComponent> body, float radius)
    {
        var entity = new Cylinder(new BepuMath.Vector3(), body.Comp.Height, radius)
        {
            // BEPU's cylinders stand along Y; up is Z here.
            Orientation = BepuMath.Quaternion.CreateFromAxisAngle(BepuMath.Vector3.UnitX, MathF.PI / 2f),
        };
        entity.ActivityInformation.IsAlwaysActive = true;

        // The game's floor friction is damping on PhysicsComponent; see GetVelocity. BEPU adds none of its own.
        entity.LinearDamping = 0f;

        // A fast fall moves a body most of its own height in a step.
        entity.PositionUpdateMode = PositionUpdateMode.Continuous;

        var state = new ZLBody3DState { Owner = body, Entity = entity };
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
                rise = Math.Clamp(_levels.StepVelocity((uid, height), frameTime), -ZLSharedZLevelsSystem.ZVelocityLimit, ZLSharedZLevelsSystem.ZVelocityLimit);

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

            var moved = new Vector2(state.Entity.Position.X, state.Entity.Position.Y) - state.LoadedWorld;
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

        // The ground puts the lowest of a stack back each step after BEPU pressed it down, which BEPU knows nothing of, so
        // the ones on it would sink into it. They stay just deep enough to go on touching.
        if (supported && state.Supporter != null)
            moved = MathF.Max(moved, state.SupporterTop - HeightStep - state.Bottom);

        var local = height.LocalPosition + moved / ZLPhysics3DSystem.LevelHeight;

        var velocity = (supported || hitCeiling ? state.Given.Z : rise) / ZLPhysics3DSystem.LevelHeight;
        return new ZLVerticalResult(velocity, local, supported, hitCeiling);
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
