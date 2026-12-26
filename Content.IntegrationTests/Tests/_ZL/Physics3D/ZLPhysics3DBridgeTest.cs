using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.ZL.Core;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Client.Physics;
using Robust.Shared.Player;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>
/// The experiment: BEPU moves 3D bodies while Box2D goes on reporting what hit what.
/// </summary>
[TestFixture]
public sealed class ZLPhysics3DBridgeTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: ZLTestBody3D
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.35
        density: 100
        mask: [ MobMask ]
        layer: [ MobLayer, Impassable ]
  - type: TileFrictionModifier
    modifier: 0
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
  - type: ZLZPhysics
  - type: ZLPhysicsBody3D
  - type: ZLTestHit

- type: entity
  parent: ZLTestBody3D
  id: ZLTestWallBody3D
  components:
  - type: Physics
    bodyType: Static

- type: entity
  parent: ZLTestBody3D
  id: ZLTestHeavyBody3D
  components:
  - type: ZLPhysicsBody3D
    mass: 1000

- type: entity
  id: ZLTestPlainPad
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.35
        hard: false
        mask: [ MobMask ]
        layer: [ MobLayer, Impassable ]
  - type: ZLTestHit
    pushOther: 0, 5

- type: entity
  id: ZLTestPlainWall
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.35
        mask: [ MobMask ]
        layer: [ MobLayer, Impassable ]

- type: entity
  parent: ZLTestBody3D
  id: ZLTestPushedBody3D
  components:
  - type: ZLTestHit
    push: 0, 5

- type: entity
  parent: ZLTestBody3D
  id: ZLTestImpactBody3D
  components:
  - type: DamageOnHighSpeedImpact
    minimumSpeed: 5
    speedDamageFactor: 1
    stunChance: 0
    soundHit:
      path: /Audio/Effects/hit_kick.ogg
    damage:
      types:
        Blunt: 5

- type: entity
  id: ZLTestItem3D
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.2
        density: 20
        mask: [ ItemMask ]
  - type: TileFrictionModifier
    modifier: 0
  - type: ZLZPhysics
  - type: ZLPhysicsBody3D
    height: 0.4
  - type: ZLTestHit

- type: entity
  id: ZLTestShot3D
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      projectile:
        shape: !type:PhysShapeCircle
          radius: 0.1
        hard: false
        mask: [ Impassable, BulletImpassable ]
  - type: TileFrictionModifier
    modifier: 0
  - type: Projectile
    damage:
      types:
        Blunt: 10
  - type: ZLZPhysics
  - type: ZLPhysicsBody3D
    height: 0.2
    mass: 1
";

    public override PoolSettings PoolSettings => new() { Connected = true };

    private ZLTestHitSystem Hits => SEntMan.System<ZLTestHitSystem>();
    private SharedPhysicsSystem Physics => SEntMan.System<SharedPhysicsSystem>();
    private SharedTransformSystem Transforms => SEntMan.System<SharedTransformSystem>();

    private async Task Start()
    {
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, true);
        await CreateTestMap();

        // A floor under the whole experiment, so every body is on the one grid.
        await Server.WaitPost(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var tile = maps.GetTileRef(TestMap!.Grid, Vector2i.Zero).Tile;
            for (var x = -3; x <= 12; x++)
            {
                for (var y = -3; y <= 9; y++)
                {
                    maps.SetTile(TestMap.Grid, new Vector2i(x, y), tile);
                }
            }
        });
    }

    private EntityUid Spawn(string id, float x, float y = 0f)
    {
        return SEntMan.SpawnEntity(id, new MapCoordinates(new Vector2(x, y), TestMap!.MapId));
    }

    private void Push(EntityUid uid, float x, float y = 0f)
    {
        Physics.SetLinearVelocity(uid, new Vector2(x, y));
    }

    private Vector2 Position(EntityUid uid) => Transforms.GetWorldPosition(uid);

    /// <summary>So that no test can pass on Box2D alone.</summary>
    private async Task AssertSimulated(params EntityUid[] uids)
    {
        await Server.WaitAssertion(() =>
        {
            foreach (var uid in uids)
            {
                Assert.That(SEntMan.System<ZLPhysics3DSystem>().IsSimulated(uid), $"{uid} is in the 3D world.");
            }
        });
    }

    private float Damage(EntityUid uid)
    {
        return SEntMan.System<DamageableSystem>().GetTotalDamage(uid).Float();
    }

    [Test]
    public async Task AThrownItemAndAShotStillHit()
    {
        await Start();
        EntityUid target = default, other = default, item = default;

        await Server.WaitPost(() =>
        {
            target = Spawn("ZLTestBody3D", 3f);
            other = Spawn("ZLTestBody3D", 3f, 6f);
            item = Spawn("ZLTestItem3D", 0f);
            var shot = Spawn("ZLTestShot3D", 0f, 6f);

            SEntMan.System<ThrowingSystem>().TryThrow(item, new Vector2(3f, 0f), 10f);
            SEntMan.System<SharedGunSystem>().ShootProjectile(shot, new Vector2(1f, 0f), Vector2.Zero, null, speed: 10f);
        });
        await RunTicksSync(1);
        await AssertSimulated(target, other, item);
        await RunTicksSync(40);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Hits.ThrowHits.Contains((item, target)), "The thrown item hit its target.");
                Assert.That(Damage(other), Is.GreaterThan(0f), "The shot did damage.");
            });
        });
    }

    [Test]
    public async Task AHeightChangeChangesWhatCollides()
    {
        await Start();
        EntityUid mover = default, post = default;

        await Server.WaitPost(() =>
        {
            // Only a level has heights.
            var levels = SEntMan.System<ZLZLevelsSystem>();
            Assert.That(levels.TryAddMapsIntoNetwork(levels.CreateMapNetwork(), new Dictionary<EntityUid, int> { [TestMap!.MapUid] = 0 }));
            post = Spawn("ZLTestWallBody3D", 2f);
            mover = Spawn("ZLTestBody3D", 0f);
            SEntMan.GetComponent<ZLZPhysicsComponent>(mover).LocalPosition = 0.8f;
            Push(mover, 5f);
        });
        await RunTicksSync(1);
        await AssertSimulated(mover, post);
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Position(mover).X, Is.GreaterThan(3f), "Two metres up, it passes over.");
            Assert.That(Hits.Count(mover), Is.Zero);
        });

        await Server.WaitPost(() =>
        {
            Transforms.SetWorldPosition(mover, Vector2.Zero);
            SEntMan.GetComponent<ZLZPhysicsComponent>(mover).LocalPosition = 0f;
            Push(mover, 5f);
        });
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Position(mover).X, Is.LessThan(2f), "On the floor, it is stopped.");
            Assert.That(Hits.Count(mover), Is.GreaterThan(0));
        });
    }

    /// <summary>With floor friction, or the one in front would glide off and they would not be pressed together.</summary>
    [Test]
    public async Task APushedBodyRestsWithoutJitter()
    {
        await Start();
        EntityUid a = default, b = default;

        await Server.WaitPost(() =>
        {
            a = Spawn("ZLPhysics3DTestCrate", 0f);
            b = Spawn("ZLPhysics3DTestCrate", 1f);
        });

        await RunTicksSync(1);
        await AssertSimulated(a, b);
        var gaps = new List<float>();
        for (var i = 0; i < 90; i++)
        {
            await Server.WaitPost(() => Push(a, 2f));
            await RunTicksSync(1);
            await Server.WaitPost(() => gaps.Add(Position(b).X - Position(a).X));
        }

        var last = gaps.GetRange(60, 30);
        var min = float.MaxValue;
        var max = float.MinValue;
        foreach (var gap in last)
        {
            min = MathF.Min(min, gap);
            max = MathF.Max(max, gap);
        }

        Assert.That(max - min, Is.LessThan(0.01f), $"Gap went from {min} to {max}.");
        Assert.That(min, Is.GreaterThan(0.6f), "They do not sink into each other.");
    }

    [Test]
    public async Task AClientLeavesBodiesAtRestAlone()
    {
        await Start();
        EntityUid body = default, other = default;
        await Server.WaitPost(() =>
        {
            body = Spawn("ZLTestBody3D", 0f);
            other = Spawn("ZLTestBody3D", 2f);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, body);
        });
        await RunUntilSynced();
        await RunTicksSync(200);

        var loads = 0;
        await Client.WaitPost(() => loads = CEntMan.System<ZLPhysics3DSystem>().LoadCount);
        await RunTicksSync(30);
        await Client.WaitAssertion(() =>
        {
            var worlds = CEntMan.System<ZLPhysics3DSystem>();
            Assert.That(worlds.BodyCount, Is.EqualTo(2));
            Assert.That(worlds.LoadCount - loads, Is.Zero);
        });

        await Server.WaitPost(() => Push(other, 3f));
        await RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var client = CEntMan.GetEntity(SEntMan.GetNetEntity(other));
            var world = CEntMan.System<ZLPhysics3DSystem>().WorldOf(client)!;
            Assert.That(CEntMan.GetComponent<PhysicsComponent>(client).LinearVelocity.X, Is.GreaterThan(1f));
            foreach (var entity in world.Entities)
            {
                Assert.That(entity.IsDynamic, Is.False, "The client does not take over what it does not predict.");
            }
        });
    }

    [Test]
    public async Task ThePredictedClientAgreesWithTheServer()
    {
        await Start();
        EntityUid player = default;

        await Server.WaitPost(() =>
        {
            Spawn("ZLTestWallBody3D", 2f);
            player = Spawn("ZLTestBody3D", 0f);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, player);
        });
        await RunUntilSynced();

        await Server.WaitPost(() => Push(player, 3f));
        await RunTicksSync(1);
        await AssertSimulated(player);
        await RunTicksSync(5);

        // While it is still moving: at rest against a post, Box2D alone would agree too.
        var client = CEntMan.GetEntity(SEntMan.GetNetEntity(player));
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.System<ZLPhysics3DSystem>().OwnsMotion(client), "BEPU moves it on the client.");
            Assert.That(CEntMan.GetComponent<PhysicsComponent>(client).LinearVelocity.X, Is.EqualTo(3f).Within(0.1f));
        });
        await RunTicksSync(55);

        var serverPosition = Vector2.Zero;
        var clientPosition = Vector2.Zero;
        var predicted = false;
        await Server.WaitPost(() => serverPosition = Position(player));
        await Client.WaitPost(() =>
        {
            clientPosition = CEntMan.System<SharedTransformSystem>().GetWorldPosition(client);
            predicted = CEntMan.GetComponent<PhysicsComponent>(client).Predict;
        });

        Assert.Multiple(() =>
        {
            Assert.That(predicted, "The client predicts its own body.");
            Assert.That(serverPosition.X, Is.InRange(1f, 1.5f), "It came to rest against the post.");
            Assert.That(Vector2.Distance(serverPosition, clientPosition), Is.LessThan(0.1f));
        });
    }

    [Test]
    public async Task AHitHandlersVelocityChangeSurvives()
    {
        await Start();
        EntityUid a = default;

        await Server.WaitPost(() =>
        {
            Spawn("ZLTestWallBody3D", 1.5f);
            a = Spawn("ZLTestPushedBody3D", 0f);
            Push(a, 5f);
        });
        await RunTicksSync(1);
        await AssertSimulated(a);
        await RunTicksSync(15);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Hits.Count(a), Is.GreaterThan(0));
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(a).LinearVelocity.Y, Is.GreaterThan(3f));
        });
    }

    /// <summary>
    /// Several starting distances, because which of BEPU and Box2D sees the wall first depends on where a tick lands.
    /// </summary>
    [Test]
    public async Task HighSpeedImpactStillDamages()
    {
        await Start();
        var movers = new EntityUid[5];

        await Server.WaitPost(() =>
        {
            for (var i = 0; i < movers.Length; i++)
            {
                Spawn("ZLTestWallBody3D", 3f, i * 2f - 2f);
                movers[i] = Spawn("ZLTestImpactBody3D", -0.04f * i, i * 2f - 2f);
                Push(movers[i], 10f);
            }
        });
        await RunTicksSync(1);
        await AssertSimulated(movers);
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                for (var i = 0; i < movers.Length; i++)
                {
                    Assert.That(Damage(movers[i]), Is.GreaterThan(0f), $"Mover {i} was hurt.");
                }
            });
        });
    }

    /// <summary>The two are equal to Box2D, so only BEPU's masses can keep the heavy one nearly still.</summary>
    [Test]
    public async Task BepuAloneDecidesHowBodiesBounce()
    {
        await Start();
        var movers = new EntityUid[5];
        var heavy = new EntityUid[5];

        await Server.WaitPost(() =>
        {
            for (var i = 0; i < movers.Length; i++)
            {
                heavy[i] = Spawn("ZLTestHeavyBody3D", 2f, i * 2f - 2f);
                movers[i] = Spawn("ZLTestBody3D", -0.04f * i, i * 2f - 2f);
                Push(movers[i], 5f);
            }
        });
        await RunTicksSync(1);
        await AssertSimulated(movers);
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                for (var i = 0; i < heavy.Length; i++)
                {
                    var speed = SEntMan.GetComponent<PhysicsComponent>(heavy[i]).LinearVelocity.X;
                    Assert.That(speed, Is.LessThan(0.5f), $"Heavy body {i} barely moves.");
                    Assert.That(Hits.Count(movers[i]), Is.GreaterThan(0), $"Mover {i} hit it.");
                }
            });
        });
    }

    [Test]
    public async Task APushFromSomethingBepuDoesNotHaveSurvives()
    {
        await Start();
        EntityUid a = default;

        await Server.WaitPost(() =>
        {
            Spawn("ZLTestPlainPad", 1.5f);
            a = Spawn("ZLTestBody3D", 0f);
            Push(a, 5f);
        });
        await RunTicksSync(1);
        await AssertSimulated(a);
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(a).LinearVelocity.Y, Is.GreaterThan(3f)));
    }

    [Test]
    public async Task APushToABystanderSurvives()
    {
        await Start();
        EntityUid a = default, bystander = default;

        await Server.WaitPost(() =>
        {
            var pad = Spawn("ZLTestPlainPad", 1.5f);
            bystander = Spawn("ZLTestBody3D", 0f, 4f);
            SEntMan.GetComponent<ZLTestHitComponent>(pad).Bystander = bystander;
            a = Spawn("ZLTestBody3D", 0f);
            Push(a, 5f);
        });
        await RunTicksSync(1);
        await AssertSimulated(a, bystander);
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(bystander).LinearVelocity.Y, Is.GreaterThan(3f)));
    }

    [Test]
    public async Task SomethingBepuDoesNotHaveStillStops()
    {
        await Start();
        EntityUid a = default;

        await Server.WaitPost(() =>
        {
            Spawn("ZLTestPlainWall", 2f);
            a = Spawn("ZLTestBody3D", 0f);
        });
        await RunTicksSync(1);
        await AssertSimulated(a);

        // Pushed every tick, as a walking player is.
        for (var i = 0; i < 40; i++)
        {
            await Server.WaitPost(() => Push(a, 5f));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() => Assert.That(Position(a).X, Is.InRange(1f, 1.5f)));
    }
}

/// <summary>Records hits, and pushes its owner on one when asked to.</summary>
[RegisterComponent]
public sealed partial class ZLTestHitComponent : Component
{
    [DataField]
    public Vector2 Push;

    [DataField]
    public Vector2 PushOther;

    /// <summary>Gets <see cref="PushOther"/> instead of the entity that was hit.</summary>
    public EntityUid? Bystander;

    public bool DeleteOnHit;

    /// <summary>Run from inside the hit handler.</summary>
    public Action OnHit;
}

public sealed partial class ZLTestHitSystem : EntitySystem
{
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private ISharedPlayerManager _players = default!;

    public readonly List<EntityUid> Collisions = new();
    public readonly List<(EntityUid Thrown, EntityUid Target)> ThrowHits = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ZLTestHitComponent, StartCollideEvent>(OnCollide);
        SubscribeLocalEvent<ZLTestHitComponent, ThrowDoHitEvent>(OnThrowHit);

        // Raised only on a client: predict the test body the local player is attached to, as the mover would.
        SubscribeLocalEvent<ZLTestHitComponent, UpdateIsPredictedEvent>(OnUpdatePredicted);
    }

    private void OnUpdatePredicted(Entity<ZLTestHitComponent> ent, ref UpdateIsPredictedEvent args)
    {
        if (_players.LocalEntity == ent.Owner)
            args.IsPredicted = true;
    }

    public int Count(EntityUid uid) => Collisions.FindAll(other => other == uid).Count;

    private void OnCollide(Entity<ZLTestHitComponent> ent, ref StartCollideEvent args)
    {
        Collisions.Add(ent);

        ent.Comp.OnHit?.Invoke();

        if (ent.Comp.DeleteOnHit)
        {
            Del(ent);
            return;
        }

        if (ent.Comp.Push != Vector2.Zero)
            _physics.SetLinearVelocity(ent, ent.Comp.Push, body: args.OurBody);

        if (ent.Comp.PushOther != Vector2.Zero)
        {
            if (ent.Comp.Bystander is { } bystander)
                _physics.SetLinearVelocity(bystander, ent.Comp.PushOther);
            else
                _physics.SetLinearVelocity(args.OtherEntity, ent.Comp.PushOther, body: args.OtherBody);
        }
    }

    private void OnThrowHit(Entity<ZLTestHitComponent> ent, ref ThrowDoHitEvent args)
    {
        ThrowHits.Add((args.Thrown, args.Target));
    }
}
