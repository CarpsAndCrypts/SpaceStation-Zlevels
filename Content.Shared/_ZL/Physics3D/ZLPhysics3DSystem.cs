using System.Numerics;
using Content.Shared.Standing;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Throwing;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionRuleManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics.Contacts;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Physics.Events;

namespace Content.Shared.ZL.Physics3D;

/// <summary>
/// Owns the 3D physics worlds and the bodies in them. <see cref="ZLPhysics3DController"/> steps it.
/// </summary>
public sealed partial class ZLPhysics3DSystem : EntitySystem
{
    /// <summary>A level's height in metres. Local height 0..1 spans it.</summary>
    public const float LevelHeight = 2.5f;

    /// <summary>How high somebody lying down is, in metres.</summary>
    private const float LyingHeight = 0.5f;

    private const float Slack = 0.05f;

    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<StandingStateComponent> _standingQuery = default!;
    [Dependency] private EntityQuery<ZLZMapComponent> _zMapQuery = default!;
    [Dependency] private EntityQuery<ZLThrowArcComponent> _arcQuery = default!;
    [Dependency] private EntityQuery<ZLShotHeightComponent> _shotQuery = default!;
    [Dependency] private ZLShotHeightSystem _shots = default!;

    public bool Enabled { get; private set; }

    /// <summary>One world per z-level stack, or per map that is in none. Keyed by the stack's network or the map.</summary>
    private readonly Dictionary<EntityUid, Space> _worlds = new();

    private readonly List<EntityUid> _emptied = new();
    private readonly HashSet<Space> _moving = new();

    internal readonly Dictionary<EntityUid, ZLBody3DState> Bodies = new();

    /// <summary>Contacts Box2D was told not to resolve this tick. Switched back on after its solve.</summary>
    internal readonly List<Contact> Unsolved = new();

    /// <summary>
    /// Between the two halves of the controller. A client's state reset raises hits outside it, and no solve follows
    /// those, so their contacts are left alone.
    /// </summary>
    internal bool Solving;

    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private ZLStaticGeometrySystem _geometry = default!;
    [Dependency] private SharedTransformSystem _xforms = default!;

    static ZLPhysics3DSystem()
    {
        // BEPU's settings are shared by every world in the process, server's and client's alike: set here and nowhere else.
        CollisionRules.CollisionRuleCalculator = CalculateRule;
    }

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, ZLCVars.Physics3DEnabled, value => Enabled = value, true);
        SubscribeLocalEvent<ZLPhysicsBody3DComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<ZLPhysicsBody3DComponent, PreventCollideEvent>(OnPreventCollide);
        SubscribeLocalEvent<ZLPhysicsBody3DComponent, StartCollideEvent>(OnStartCollide);

        // Stepped once even when the cvar is off, so a client that cannot run the library fails at startup.
        new Space().Update();
        Log.Info("BEPU world ready");
    }

    /// <summary>
    /// Where an entity is in 3D, in metres, with Z up from the floor of depth 0. Read from its transform, level and
    /// height each time, so nothing extra is stored or sent.
    /// </summary>
    public Vector3 GetPosition(EntityUid uid)
    {
        var position = _xforms.GetWorldPosition(uid);
        return new Vector3(position.X, position.Y, BottomOf(uid));
    }

    /// <summary>How high a 3D body is now, in metres.</summary>
    public float HeightOf(Entity<ZLPhysicsBody3DComponent> ent)
    {
        return _standingQuery.TryComp(ent, out var standing) && !standing.Standing
            ? MathF.Min(ent.Comp.Height, LyingHeight)
            : ent.Comp.Height;
    }

    /// <summary>What a 3D body weighs, in kilograms.</summary>
    public float MassOf(Entity<ZLPhysicsBody3DComponent> ent)
    {
        return MathF.Max(ent.Comp.Mass ?? _physicsQuery.CompOrNull(ent)?.Mass ?? 0f, 0.1f);
    }

    /// <summary>Whether BEPU currently has a body for this entity.</summary>
    public bool IsSimulated(EntityUid uid) => Bodies.ContainsKey(uid);

    /// <summary>The world that bodies on this map belong to.</summary>
    public Space GetWorld(EntityUid map)
    {
        var key = WorldKey(map);
        if (!_worlds.TryGetValue(key, out var world))
            _worlds.Add(key, world = new Space());

        return world;
    }

    /// <summary>The same, without making one.</summary>
    internal Space? FindWorld(EntityUid map) => _worlds.GetValueOrDefault(WorldKey(map));

    /// <summary>What a map's world goes by: its stack's network, or the map itself.</summary>
    internal EntityUid WorldKey(EntityUid map)
    {
        return _zMapQuery.TryComp(map, out var level)
               && level.NetworkUid.IsValid()
               && !TerminatingOrDeleted(level.NetworkUid)
            ? level.NetworkUid
            : map;
    }

    /// <summary>The world this entity's body is in, if BEPU has one for it.</summary>
    public Space? WorldOf(EntityUid uid) => Bodies.GetValueOrDefault(uid)?.World;

    /// <summary>The bottom of this entity's body above the floor of depth 0, in metres.</summary>
    public float? SimulatedBottom(EntityUid uid)
    {
        return Bodies.TryGetValue(uid, out var state) ? state.Entity.Position.Z - state.Height / 2f : null;
    }

    public int WorldCount => _worlds.Count;

    public int BodyCount => Bodies.Count;

    /// <summary>How many times a body was read from the game into BEPU. One at rest is not.</summary>
    public int LoadCount { get; internal set; }

    /// <summary>How many times a world was stepped.</summary>
    public int StepCount { get; private set; }

    /// <summary>Steps the worlds in which something moves.</summary>
    internal void Step(float frameTime)
    {
        _moving.Clear();
        foreach (var state in Bodies.Values)
        {
            if (state is { Dynamic: true, AtRest: false, World: { } world })
                _moving.Add(world);
        }

        foreach (var world in _moving)
        {
            StepCount++;
            world.TimeStepSettings.TimeStepDuration = frameTime;
            world.Update();
        }
    }

    /// <summary>Drops the worlds nobody is in, which covers those whose stack or map is gone.</summary>
    internal void DropEmptyWorlds()
    {
        _emptied.Clear();
        foreach (var (key, world) in _worlds)
        {
            if (world.Entities.Count == 0)
                _emptied.Add(key);
        }

        foreach (var key in _emptied)
        {
            _worlds.Remove(key);
        }
    }

    /// <summary>Whether BEPU moves this entity on this side, rather than only colliding others with it.</summary>
    public bool OwnsMotion(EntityUid uid) => Bodies.TryGetValue(uid, out var state) && state.Dynamic;

    /// <summary>
    /// What BEPU did to this body's height in the step just made. Can be had once. False for a body it did not move up or
    /// down, which vertical physics then steps itself.
    /// </summary>
    public bool TryGetVertical(EntityUid uid, out ZLVerticalResult result)
    {
        result = default;
        if (!Bodies.TryGetValue(uid, out var state) || state.Vertical is not { } vertical)
            return false;

        state.Vertical = null;
        result = vertical;
        return true;
    }

    internal void Remove(EntityUid uid)
    {
        if (Bodies.Remove(uid, out var state))
            state.World?.Remove(state.Entity);
    }

    /// <summary>Bottom of a body above the floor of depth 0, in metres.</summary>
    internal float BottomOf(EntityUid uid)
    {
        var level = _zMapQuery.TryComp(Transform(uid).MapUid, out var map) ? map.Depth : 0;
        var local = _zPhysicsQuery.TryComp(uid, out var height) ? height.LocalPosition : 0f;
        return (level + local) * LevelHeight;
    }

    private void OnShutdown(Entity<ZLPhysicsBody3DComponent> ent, ref ComponentShutdown args)
    {
        Remove(ent);
    }

    /// <summary>Whether BEPU keeps these two apart, so that Box2D need not.</summary>
    internal bool Holds(ZLBody3DState state, EntityUid other)
    {
        return Bodies.ContainsKey(other) || _geometry.Holds(state, other);
    }

    /// <summary>A 3D body passes over and under 3D bodies and anchored things that are not at its height.</summary>
    private void OnPreventCollide(Entity<ZLPhysicsBody3DComponent> ent, ref PreventCollideEvent args)
    {
        if (Enabled && !HeightsOverlap(ent, args.OtherEntity))
            args.Cancelled = true;
    }

    /// <summary>Whether two things are at the same height. True for whatever has no height, which meets everything.</summary>
    public bool HeightsOverlap(EntityUid a, EntityUid b)
    {
        if (!TryGetHeights(a, out var bottom, out var top) || !TryGetHeights(b, out var otherBottom, out var otherTop))
            return true;

        // Bodies are low so that people can stand on things, but nothing thrown or shot is to pass over the head they are drawn with.
        if (_arcQuery.HasComp(a) || _shotQuery.HasComp(a))
            otherTop = MathF.Max(otherTop, otherBottom + LookHeightOf(b));

        if (_arcQuery.HasComp(b) || _shotQuery.HasComp(b))
            top = MathF.Max(top, bottom + LookHeightOf(a));

        return HeightsOverlap(bottom, top - bottom, otherBottom, otherTop - otherBottom);
    }

    private float LookHeightOf(EntityUid uid)
    {
        return _bodyQuery.TryComp(uid, out var body)
               && body.LookHeight is { } height
               && !(_standingQuery.TryComp(uid, out var standing) && !standing.Standing)
            ? height
            : 0f;
    }

    /// <summary>The bottom and top of a 3D body, a shot or an anchored thing, in metres above the floor of depth 0.</summary>
    public bool TryGetHeights(EntityUid uid, out float bottom, out float top)
    {
        if (_shotQuery.TryComp(uid, out var shot))
        {
            bottom = _shots.HeightAt((uid, shot));
            top = bottom + ZLShotHeightSystem.Height;
            return true;
        }

        // What is bolted down is part of the level, whatever it is once loose.
        if (!_bodyQuery.TryComp(uid, out var body) || Transform(uid).Anchored)
            return _geometry.TryGetSolidHeights(uid, out bottom, out top);

        bottom = BottomOf(uid);
        top = bottom + HeightOf((uid, body));
        return true;
    }

    /// <summary>Things resting on each other do not overlap, though BEPU lets them sink in a little.</summary>
    private static bool HeightsOverlap(float bottom, float height, float otherBottom, float otherHeight)
    {
        return bottom < otherBottom + otherHeight - Slack && otherBottom < bottom + height - Slack;
    }

    /// <summary>
    /// Box2D is about to solve a hit that BEPU resolves. Its solver writes to the same velocity the hit handlers do, and
    /// nothing runs between the two, so it is told not to solve this body's contacts this tick. What is then left on the
    /// body after the step is what the handlers set.
    /// </summary>
    private void OnStartCollide(Entity<ZLPhysicsBody3DComponent> ent, ref StartCollideEvent args)
    {
        // Whatever the other side is: its handler may push this body too.
        if (!Solving || !Bodies.TryGetValue(ent, out var state))
            return;

        state.NewContact = true;

        var contacts = _physics.GetContacts(ent.Owner);
        while (contacts.MoveNext(out var contact))
        {
            var other = contact.EntityA == ent.Owner ? contact.EntityB : contact.EntityA;
            if (!Holds(state, other))
                continue;

            var reported = contact.FixtureA == args.OurFixture && contact.FixtureB == args.OtherFixture
                || contact.FixtureB == args.OurFixture && contact.FixtureA == args.OtherFixture;

            // Only contacts with no event still to come may be switched off: Box2D skips the events of those that are.
            if (!reported && !(contact.IsTouching && state.Resting.Contains(contact)))
                continue;

            contact.Enabled = false;
            Unsolved.Add(contact);
        }
    }

    /// <summary>The pairs BEPU collides are the ones Box2D would, so a shot's sensor does not shove its target.</summary>
    private static CollisionRule CalculateRule(ICollisionRulesOwner a, ICollisionRulesOwner b)
    {
        if (CalculateStaticRule(a, b) is { } rule)
            return rule;

        if (a is not BroadPhaseEntry { Tag: ZLBody3DState first } || b is not BroadPhaseEntry { Tag: ZLBody3DState second })
            return CollisionRules.GetCollisionRuleDefault(a, b);

        var collide = first.Map == second.Map
            && !(first.AtRest && second.AtRest)
            && first.Hard && second.Hard
            && ((first.Mask & second.Layer) != 0 || (second.Mask & first.Layer) != 0)
            && !(first.BodyType == BodyType.KinematicController && second.BodyType == BodyType.KinematicController);

        return collide ? CollisionRule.Normal : CollisionRule.NoBroadPhase;
    }

    /// <summary>For a pair with a chunk or one of its pieces: BEPU asks about the whole first and then about each piece.</summary>
    private static CollisionRule? CalculateStaticRule(ICollisionRulesOwner a, ICollisionRulesOwner b)
    {
        var first = (a as BroadPhaseEntry)?.Tag;
        var second = (b as BroadPhaseEntry)?.Tag;

        if (first is not (ZLStaticChunk or ZLStaticPiece) && second is not (ZLStaticChunk or ZLStaticPiece))
            return null;

        var collide = (first as ZLBody3DState ?? second as ZLBody3DState) is { Hard: true, Dynamic: true, AtRest: false } body
                      && (first is ZLBody3DState ? second : first) switch
                      {
                          ZLStaticChunk chunk => ZLStaticGeometrySystem.SharesFrame(body, chunk),
                          ZLStaticPiece { Owner.Valid: false } slab => IsCeiling(body, slab),
                          ZLStaticPiece piece => (body.Mask & piece.Layer) != 0
                                                   || (piece.Mask & body.Layer) != 0
                                                   || piece.Chunk.Entities.TryGetValue(piece.Owner, out var structure)
                                                   && Carries(body, piece.Layer, piece.Chunk.LevelBottom + structure.Height),
                          _ => false,
                      };

        return collide ? CollisionRule.Normal : CollisionRule.NoBroadPhase;
    }

    /// <summary>Whether something of these layers, with its top there, is under a body that is on it or over it.</summary>
    private static bool Carries(ZLBody3DState body, int layer, float top)
    {
        return (body.CarryMask & layer) != 0 && body.Bottom >= top - Slack;
    }

    /// <summary>
    /// Whether a floor is over a body on its way up. The z-levels' own ground holds what stands on a floor, and a body
    /// whose middle is over a hole falls past the edge of it.
    /// </summary>
    private static bool IsCeiling(ZLBody3DState body, ZLStaticPiece slab)
    {
        return body.Given.Z > 0f && slab.Chunk.LevelBottom > body.Bottom + body.Height / 2f;
    }
}
