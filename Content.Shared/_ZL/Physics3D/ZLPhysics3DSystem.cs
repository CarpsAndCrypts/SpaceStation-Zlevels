using System.Numerics;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionRuleManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Physics;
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

    private const float Slack = 0.05f;

    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<ZLZMapComponent> _zMapQuery = default!;

    public bool Enabled { get; private set; }

    /// <summary>One world per z-level stack, or per map that is in none. Keyed by the stack's network or the map.</summary>
    private readonly Dictionary<EntityUid, Space> _worlds = new();

    private readonly List<EntityUid> _emptied = new();

    internal readonly Dictionary<EntityUid, ZLBody3DState> Bodies = new();

    /// <summary>Contacts Box2D was told not to resolve this tick. Switched back on after its solve.</summary>
    internal readonly List<Contact> Unsolved = new();

    /// <summary>
    /// Between the two halves of the controller. A client's state reset raises hits outside it, and no solve follows
    /// those, so their contacts are left alone.
    /// </summary>
    internal bool Solving;

    [Dependency] private SharedPhysicsSystem _physics = default!;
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

    /// <summary>Whether BEPU currently has a body for this entity.</summary>
    public bool IsSimulated(EntityUid uid) => Bodies.ContainsKey(uid);

    /// <summary>The world that bodies on this map belong to.</summary>
    public Space GetWorld(EntityUid map)
    {
        var key = _zMapQuery.TryComp(map, out var level)
                  && level.NetworkUid.IsValid()
                  && !TerminatingOrDeleted(level.NetworkUid)
            ? level.NetworkUid
            : map;

        if (!_worlds.TryGetValue(key, out var world))
            _worlds.Add(key, world = new Space());

        return world;
    }

    /// <summary>The world this entity's body is in, if BEPU has one for it.</summary>
    public Space? WorldOf(EntityUid uid) => Bodies.GetValueOrDefault(uid)?.World;

    /// <summary>The bottom of this entity's body above the floor of depth 0, in metres.</summary>
    public float? SimulatedBottom(EntityUid uid)
    {
        return Bodies.TryGetValue(uid, out var state) ? state.Entity.Position.Z - state.Height / 2f : null;
    }

    public int WorldCount => _worlds.Count;

    internal void Step(float frameTime)
    {
        foreach (var world in _worlds.Values)
        {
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

    /// <summary>Two 3D bodies whose heights do not overlap pass each other.</summary>
    private void OnPreventCollide(Entity<ZLPhysicsBody3DComponent> ent, ref PreventCollideEvent args)
    {
        if (!Enabled || !_bodyQuery.TryComp(args.OtherEntity, out var other))
            return;

        if (!HeightsOverlap(BottomOf(ent), ent.Comp.Height, BottomOf(args.OtherEntity), other.Height))
            args.Cancelled = true;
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
            if (!Bodies.ContainsKey(other))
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
        // Until the next task, bodies do not meet what is static.
        if (a is BroadPhaseEntry { Tag: ZLStaticChunk or ZLStaticPiece } || b is BroadPhaseEntry { Tag: ZLStaticChunk or ZLStaticPiece })
            return CollisionRule.NoBroadPhase;

        if (a is not BroadPhaseEntry { Tag: ZLBody3DState first } || b is not BroadPhaseEntry { Tag: ZLBody3DState second })
            return CollisionRules.GetCollisionRuleDefault(a, b);

        var collide = first.Map == second.Map
            && first.Hard && second.Hard
            && ((first.Mask & second.Layer) != 0 || (second.Mask & first.Layer) != 0)
            && !(first.BodyType == BodyType.KinematicController && second.BodyType == BodyType.KinematicController);

        return collide ? CollisionRule.Normal : CollisionRule.NoBroadPhase;
    }
}
