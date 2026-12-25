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
/// Owns the 3D physics world and the bodies in it. <see cref="ZLPhysics3DController"/> steps it.
/// </summary>
public sealed partial class ZLPhysics3DSystem : EntitySystem
{
    /// <summary>A level's height in metres. Local height 0..1 spans it.</summary>
    public const float LevelHeight = 2.5f;

    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _bodyQuery = default!;

    public bool Enabled { get; private set; }

    /// <summary>The world. Becomes one per z-level stack in the next phase.</summary>
    public Space World { get; private set; } = default!;

    internal readonly Dictionary<EntityUid, ZLBody3DState> Bodies = new();

    /// <summary>Contacts Box2D was told not to resolve this tick. Switched back on after its solve.</summary>
    internal readonly List<Contact> Unsolved = new();

    [Dependency] private SharedPhysicsSystem _physics = default!;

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
        World = new Space();
        World.Update();
        Log.Info("BEPU world ready");
    }

    /// <summary>Whether BEPU currently has a body for this entity.</summary>
    public bool IsSimulated(EntityUid uid) => Bodies.ContainsKey(uid);

    internal void Remove(EntityUid uid)
    {
        if (Bodies.Remove(uid, out var state))
            World.Remove(state.Entity);
    }

    /// <summary>Bottom of a body above its level's floor, in metres.</summary>
    internal float BottomOf(EntityUid uid)
    {
        return _zPhysicsQuery.TryComp(uid, out var height) ? height.LocalPosition * LevelHeight : 0f;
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

        var bottom = BottomOf(ent);
        var otherBottom = BottomOf(args.OtherEntity);

        if (bottom >= otherBottom + other.Height || otherBottom >= bottom + ent.Comp.Height)
            args.Cancelled = true;
    }

    /// <summary>
    /// Box2D is about to solve a hit that BEPU resolves. Its solver writes to the same velocity the hit handlers do, and
    /// nothing runs between the two, so it is told not to solve this body's contacts this tick. What is then left on the
    /// body after the step is what the handlers set.
    /// </summary>
    private void OnStartCollide(Entity<ZLPhysicsBody3DComponent> ent, ref StartCollideEvent args)
    {
        // Whatever the other side is: its handler may push this body too.
        if (!Bodies.TryGetValue(ent, out var state))
            return;

        state.NewContact = true;

        var contacts = _physics.GetContacts(ent.Owner);
        while (contacts.MoveNext(out var contact))
        {
            var other = contact.EntityA == ent.Owner ? contact.EntityB : contact.EntityA;
            if (!_bodyQuery.HasComp(other))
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
        if (a is not BroadPhaseEntry { Tag: ZLBody3DState first } || b is not BroadPhaseEntry { Tag: ZLBody3DState second })
            return CollisionRules.GetCollisionRuleDefault(a, b);

        var collide = first.Map == second.Map
            && first.Hard && second.Hard
            && ((first.Mask & second.Layer) != 0 || (second.Mask & first.Layer) != 0)
            && !(first.BodyType == BodyType.KinematicController && second.BodyType == BodyType.KinematicController)
            && first.Bottom < second.Bottom + second.Height
            && second.Bottom < first.Bottom + first.Height;

        return collide ? CollisionRule.Normal : CollisionRule.NoBroadPhase;
    }
}
