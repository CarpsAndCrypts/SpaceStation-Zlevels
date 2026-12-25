using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.ZL.Core;
using Content.Shared.Throwing;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>Which worlds there are, who is in them, and how a body gets in and out.</summary>
[TestFixture]
public sealed class ZLPhysics3DWorldTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: ZLTestBody3D
  id: ZLTestWideBody3D
  components:
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.5
        density: 100
        mask: [ MobMask ]
        layer: [ MobLayer, Impassable ]

- type: entity
  parent: ZLTestWallBody3D
  id: ZLTestBoxBody3D
  components:
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: ""-0.35,-0.35,0.35,0.35""
        mask: [ MobMask ]
        layer: [ MobLayer, Impassable ]
";

    public override PoolSettings PoolSettings => new() { Connected = true };

    private ZLPhysics3DSystem Worlds => SEntMan.System<ZLPhysics3DSystem>();
    private SharedMapSystem Maps => SEntMan.System<SharedMapSystem>();
    private SharedPhysicsSystem Physics => SEntMan.System<SharedPhysicsSystem>();
    private SharedTransformSystem Transforms => SEntMan.System<SharedTransformSystem>();

    private async Task Start()
    {
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, true);
        await CreateTestMap();
        await Server.WaitPost(() => Floor(TestMap!.Grid));
    }

    private void Floor(EntityUid grid)
    {
        var tile = Maps.GetTileRef(TestMap!.Grid, Vector2i.Zero).Tile;
        var component = SEntMan.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(grid);
        for (var x = -3; x <= 12; x++)
        {
            for (var y = -3; y <= 3; y++)
            {
                Maps.SetTile(grid, component, new Vector2i(x, y), tile);
            }
        }
    }

    /// <summary>A second map with a floor, not yet in any stack.</summary>
    private (EntityUid Map, MapId Id) SecondMap()
    {
        var map = Maps.CreateMap(out var id);
        Floor(Maps.CreateGridEntity(id));
        return (map, id);
    }

    /// <summary>Puts the test map at depth 0 and <paramref name="upper"/> above it.</summary>
    private void Stack(EntityUid upper)
    {
        var levels = SEntMan.System<ZLZLevelsSystem>();
        var network = levels.CreateMapNetwork();
        Assert.That(levels.TryAddMapsIntoNetwork(network,
            new Dictionary<EntityUid, int> { [TestMap!.MapUid] = 0, [upper] = 1 }));
    }

    private EntityUid Spawn(string id, float x, MapId? map = null)
    {
        return SEntMan.SpawnEntity(id, new MapCoordinates(new Vector2(x, 0f), map ?? TestMap!.MapId));
    }

    private void Push(EntityUid uid, float x) => Physics.SetLinearVelocity(uid, new Vector2(x, 0f));

    private float X(EntityUid uid) => Transforms.GetWorldPosition(uid).X;

    private float Speed(EntityUid uid) => SEntMan.GetComponent<PhysicsComponent>(uid).LinearVelocity.X;

    [Test]
    public async Task LevelsOfOneStackShareAWorld()
    {
        await Start();
        await Server.WaitAssertion(() =>
        {
            var upper = SecondMap().Map;
            Stack(upper);
            Assert.That(Worlds.GetWorld(upper), Is.SameAs(Worlds.GetWorld(TestMap!.MapUid)));
        });
    }

    [Test]
    public async Task SeparateMapsDoNot()
    {
        await Start();
        await Server.WaitAssertion(() =>
        {
            var other = SecondMap().Map;
            Assert.That(Worlds.GetWorld(other), Is.Not.SameAs(Worlds.GetWorld(TestMap!.MapUid)));
        });
    }

    [Test]
    public async Task ABodyThatChangesLevelStaysInItsWorld()
    {
        await Start();
        EntityUid body = default;
        (EntityUid Map, MapId Id) upper = default;

        await Server.WaitPost(() =>
        {
            upper = SecondMap();
            Stack(upper.Map);
            body = Spawn("ZLTestBody3D", 0f);
        });
        await RunTicksSync(2);

        object world = null;
        var bottom = 0f;
        await Server.WaitAssertion(() =>
        {
            world = Worlds.WorldOf(body);
            Assert.That(world, Is.Not.Null);
            bottom = Worlds.SimulatedBottom(body)!.Value;
            Transforms.SetMapCoordinates(body, new MapCoordinates(Vector2.Zero, upper.Id));
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.WorldOf(body), Is.SameAs(world));
            Assert.That(Worlds.SimulatedBottom(body), Is.EqualTo(bottom + 2.5f).Within(0.01f));
        });
    }

    [Test]
    public async Task AMapJoiningAStackMovesItsBodiesToThatWorld()
    {
        await Start();
        EntityUid body = default;
        (EntityUid Map, MapId Id) upper = default;

        await Server.WaitPost(() =>
        {
            upper = SecondMap();
            body = Spawn("ZLTestBody3D", 0f, upper.Id);
        });
        await RunTicksSync(2);
        await Server.WaitPost(() => Stack(upper.Map));
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.WorldOf(body), Is.SameAs(Worlds.GetWorld(TestMap!.MapUid)));
            Assert.That(Worlds.WorldCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ADeletedMapDropsItsWorld()
    {
        await Start();
        (EntityUid Map, MapId Id) other = default;

        await Server.WaitPost(() =>
        {
            other = SecondMap();
            Spawn("ZLTestBody3D", 0f, other.Id);
        });
        await RunTicksSync(2);

        await Server.WaitPost(() =>
        {
            Assert.That(Worlds.WorldCount, Is.EqualTo(1));
            SEntMan.DeleteEntity(other.Map);
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() => Assert.That(Worlds.WorldCount, Is.Zero));
    }

    [Test]
    public async Task ABodyDeletedByItsOwnHitHandlerLeavesTheWorld()
    {
        await Start();
        EntityUid body = default;

        await Server.WaitPost(() =>
        {
            Spawn("ZLTestWallBody3D", 2f);
            body = Spawn("ZLTestBody3D", 0f);
            SEntMan.GetComponent<ZLTestHitComponent>(body).DeleteOnHit = true;
            Push(body, 5f);
        });
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(body), "It hit the post.");
            Assert.That(Worlds.IsSimulated(body), Is.False);
        });
    }

    [Test]
    public async Task ABodyInAContainerLeavesTheWorldAndReturnsAtRest()
    {
        await Start();
        EntityUid body = default, box = default;
        var containers = SEntMan.System<SharedContainerSystem>();

        await Server.WaitPost(() =>
        {
            box = SEntMan.SpawnEntity(null, new MapCoordinates(new Vector2(6f, 0f), TestMap!.MapId));
            body = Spawn("ZLTestBody3D", 0f);
            Push(body, 5f);
        });
        await RunTicksSync(2);

        await Server.WaitPost(() =>
        {
            var slot = containers.EnsureContainer<Container>(box, "test");
            Assert.That(containers.Insert(body, slot));
        });
        await RunTicksSync(2);

        await Server.WaitPost(() =>
        {
            Assert.That(Worlds.IsSimulated(body), Is.False);
            Assert.That(containers.TryRemoveFromContainer(body));
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(body));
            Assert.That(MathF.Abs(Speed(body)), Is.LessThan(0.1f));
            Assert.That(X(body), Is.EqualTo(6f).Within(0.5f));
        });
    }

    [Test]
    public async Task ATeleportedBodyIsNotDraggedBack()
    {
        await Start();
        EntityUid body = default;

        await Server.WaitPost(() =>
        {
            body = Spawn("ZLTestBody3D", 0f);
            Push(body, 1f);
        });
        await RunTicksSync(5);
        await Server.WaitPost(() => Transforms.SetWorldPosition(body, new Vector2(8f, 0f)));
        await RunTicksSync(5);

        await Server.WaitAssertion(() => Assert.That(X(body), Is.InRange(8f, 9f)));
    }

    [Test]
    public async Task NothingMovesOnAPausedMap()
    {
        await Start();
        EntityUid body = default;
        var before = 0f;

        await Server.WaitPost(() =>
        {
            body = Spawn("ZLTestBody3D", 0f);
            Push(body, 2f);
        });
        await RunTicksSync(5);
        await Server.WaitPost(() =>
        {
            Maps.SetPaused(TestMap!.MapId, true);
            before = X(body);
        });
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(body), Is.EqualTo(before).Within(0.001f));
            Maps.SetPaused(TestMap!.MapId, false);
        });
        await RunTicksSync(10);

        await Server.WaitAssertion(() => Assert.That(X(body), Is.GreaterThan(before + 0.2f)));
    }

    [Test]
    public async Task TurningTheCvarOffMidRoundLeavesBodiesToBox2D()
    {
        await Start();
        EntityUid body = default;
        var before = 0f;

        await Server.WaitPost(() =>
        {
            body = Spawn("ZLTestBody3D", 0f);
            Push(body, 2f);
        });
        await RunTicksSync(5);
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, false);
        await RunTicksSync(1);
        await Server.WaitPost(() => before = X(body));
        await RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(body), Is.False);
            Assert.That(Speed(body), Is.EqualTo(2f).Within(0.2f));
            Assert.That(X(body), Is.GreaterThan(before + 0.2f));
        });
    }

    [Test]
    public async Task PositionReadsTheLevelAndHeight()
    {
        await Start();
        await Server.WaitAssertion(() =>
        {
            var upper = SecondMap();
            Stack(upper.Map);
            var body = Spawn("ZLTestBody3D", 4f, upper.Id);
            SEntMan.GetComponent<ZLZPhysicsComponent>(body).LocalPosition = 0.5f;

            var position = Worlds.GetPosition(body);

            Assert.Multiple(() =>
            {
                Assert.That(position.X, Is.EqualTo(4f).Within(0.001f));
                Assert.That(position.Y, Is.EqualTo(0f).Within(0.001f));
                Assert.That(position.Z, Is.EqualTo(3.75f).Within(0.001f));
            });

            var transform = SEntMan.AddComponent<ZLTransform3DComponent>(body);
            Assert.That(transform.Scale, Is.EqualTo(Vector3.One));
            Assert.That(transform.Rotation, Is.EqualTo(Quaternion.Identity));
        });
    }

    [Test]
    public async Task TheTestCrateCanBeThrownIntoAnother()
    {
        await Start();
        EntityUid thrown = default, target = default;

        await Server.WaitPost(() =>
        {
            thrown = Spawn("ZLPhysics3DTestCrate", 0f);
            target = Spawn("ZLPhysics3DTestCrate", 3f);
            SEntMan.System<ThrowingSystem>().TryThrow(thrown, new Vector2(3f, 0f), 10f);
        });
        await RunTicksSync(1);

        await Server.WaitAssertion(() => Assert.That(Worlds.IsSimulated(thrown) && Worlds.IsSimulated(target)));
        await RunTicksSync(40);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(target), Is.GreaterThan(3.1f), "It was knocked on.");
            Assert.That(X(thrown), Is.LessThan(X(target)), "They did not pass through each other.");
        });
    }

    [Test]
    public async Task ASlidingCrateStopsWhereBox2DWouldStopIt()
    {
        await Start();
        var distances = new float[2];

        for (var i = 0; i < 2; i++)
        {
            await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, i == 1);
            EntityUid crate = default;
            await Server.WaitPost(() =>
            {
                crate = Spawn("ZLPhysics3DTestCrate", 0f);
                Push(crate, 8f);
            });
            await RunTicksSync(90);
            await Server.WaitPost(() =>
            {
                Assert.That(Worlds.IsSimulated(crate), Is.EqualTo(i == 1));
                Assert.That(SEntMan.GetComponent<PhysicsComponent>(crate).Awake, Is.False, "It came to rest.");
                distances[i] = X(crate);
                SEntMan.DeleteEntity(crate);
            });
        }

        Assert.That(distances[0], Is.GreaterThan(0.2f));
        Assert.That(distances[1], Is.EqualTo(distances[0]).Within(0.05f));
    }

    [Test]
    public async Task TwoTouchingCratesComeToRest()
    {
        await Start();
        EntityUid a = default, b = default;

        await Server.WaitPost(() =>
        {
            a = Spawn("ZLPhysics3DTestCrate", 0f);
            b = Spawn("ZLPhysics3DTestCrate", 0.68f);
            Push(a, 5f);
            Push(b, 5f);
        });
        await RunTicksSync(120);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MathF.Abs(Speed(a)), Is.LessThan(0.01f));
            Assert.That(MathF.Abs(Speed(b)), Is.LessThan(0.01f));
            Assert.That(X(b), Is.LessThan(5f));
        });
    }

    [Test]
    public async Task ABodyTeleportedByAHitHandlerStaysThere([Values] bool sameMap)
    {
        await Start();
        EntityUid body = default;
        (EntityUid Map, MapId Id) other = default;

        await Server.WaitPost(() =>
        {
            other = sameMap ? (TestMap!.MapUid, TestMap.MapId) : SecondMap();
            Spawn("ZLTestPlainPad", 2f);
            body = Spawn("ZLTestBody3D", 0f);
            SEntMan.GetComponent<ZLTestHitComponent>(body).OnHit = () =>
            {
                Transforms.SetMapCoordinates(body, new MapCoordinates(new Vector2(8f, 0f), other.Id));
                Push(body, 0f);
            };
            Push(body, 5f);
        });
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(body).MapUid, Is.EqualTo(other.Map));
            Assert.That(X(body), Is.EqualTo(8f).Within(0.3f));
        });
    }

    [Test]
    public async Task ABodyPutAwayByAHitHandlerStaysInside()
    {
        await Start();
        EntityUid body = default, box = default;
        var containers = SEntMan.System<SharedContainerSystem>();

        await Server.WaitPost(() =>
        {
            box = Spawn("ZLTestPlainPad", 2f);
            var slot = containers.EnsureContainer<Container>(box, "test");
            body = Spawn("ZLTestBody3D", 0f);
            SEntMan.GetComponent<ZLTestHitComponent>(body).OnHit = () => containers.Insert(body, slot);
            Push(body, 5f);
        });
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(containers.IsEntityInContainer(body));
            Assert.That(Worlds.IsSimulated(body), Is.False);
        });
    }

    [Test]
    public async Task ABodyAttachedToSomethingStaysAttached()
    {
        await Start();
        EntityUid body = default, seat = default;

        await Server.WaitPost(() =>
        {
            seat = SEntMan.SpawnEntity(null, new MapCoordinates(new Vector2(4f, 0f), TestMap!.MapId));
            body = Spawn("ZLTestBody3D", 0f);
        });
        await RunTicksSync(2);

        // What buckling does.
        await Server.WaitPost(() => Transforms.SetCoordinates(body, new EntityCoordinates(seat, Vector2.Zero)));
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(body).ParentUid, Is.EqualTo(seat));
            Assert.That(Worlds.IsSimulated(body), Is.False);
        });
    }

    [Test]
    public async Task AMovingTurningGridCarriesItsBodies()
    {
        await Start();
        EntityUid body = default, grid = default;
        var before = Vector2.Zero;

        await Server.WaitPost(() =>
        {
            var map = Maps.CreateMap(out var id);
            grid = Maps.CreateGridEntity(id);
            Floor(grid);
            Transforms.SetWorldRotation(grid, Angle.FromDegrees(90));
            Physics.SetBodyType(grid, Robust.Shared.Physics.BodyType.Dynamic);
            body = SEntMan.SpawnEntity("ZLPhysics3DTestCrate", new EntityCoordinates(grid, new Vector2(5f, 0f)));
            Physics.SetLinearVelocity(grid, new Vector2(10f, 0f));
            Physics.SetAngularVelocity(grid, 0.5f);
            before = SEntMan.GetComponent<TransformComponent>(body).LocalPosition;
        });
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(body);
            Assert.That(Transforms.GetWorldPosition(grid).X, Is.GreaterThan(3f), "The grid moved.");
            Assert.That(Worlds.IsSimulated(body));
            Assert.That(xform.ParentUid, Is.EqualTo(grid));
            Assert.That(Vector2.Distance(xform.LocalPosition, before), Is.LessThan(0.1f));
        });
    }

    [Test]
    public async Task ABodyRestingAgainstAnotherCanBePulledAway()
    {
        await Start();
        EntityUid pulled = default, puller = default;

        await Server.WaitPost(() =>
        {
            pulled = Spawn("ZLTestBody3D", 5f);
            Spawn("ZLTestBody3D", 5.68f);
            puller = Spawn("ZLTestBody3D", 3.5f);
        });
        await RunTicksSync(5);
        await Server.WaitPost(() =>
        {
            var joint = SEntMan.System<SharedJointSystem>().CreateDistanceJoint(pulled, puller);
            joint.MaxLength = joint.Length;
        });
        for (var i = 0; i < 30; i++)
        {
            await Server.WaitPost(() => Push(puller, -3f));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(pulled), Is.LessThan(4f));
            Assert.That(Worlds.IsSimulated(pulled), Is.False, "Box2D solves the joint, so Box2D has to move it.");
        });
    }

    private void SetHeight(EntityUid uid, float height)
    {
        SEntMan.System<ZLZLevelsSystem>().SetZPosition(uid, height);
    }

    /// <summary>A height change beside something else must not repeat that thing's hit.</summary>
    [Test]
    public async Task PassingOverSomethingRaisesOneHitOnly()
    {
        await Start();
        EntityUid body = default;
        var hits = SEntMan.System<ZLTestHitSystem>();

        await Server.WaitPost(() =>
        {
            Spawn("ZLTestPlainPad", 0.3f);
            body = Spawn("ZLTestBody3D", 0f);
            SEntMan.GetComponent<ZLZPhysicsComponent>(body).Disabled = true;
        });
        await RunTicksSync(3);

        for (var height = 0.9f; height > 0f; height -= 0.02f)
        {
            var now = height;
            await Server.WaitPost(() => SetHeight(body, now));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() => Assert.That(hits.Count(body), Is.EqualTo(1)));
    }

    [Test]
    public async Task ABodySwitchedOnAtAnotherHeightIsFiltered()
    {
        await Start();
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, false);
        EntityUid body = default;

        await Server.WaitPost(() =>
        {
            Spawn("ZLTestWallBody3D", 0.68f);
            body = Spawn("ZLTestBody3D", 0f);
            SEntMan.GetComponent<ZLZPhysicsComponent>(body).Disabled = true;
            SetHeight(body, 0.8f);
        });
        await RunTicksSync(3);
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, true);
        for (var i = 0; i < 20; i++)
        {
            await Server.WaitPost(() => Push(body, 5f));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() => Assert.That(X(body), Is.GreaterThan(2f)));
    }

    [Test]
    public async Task ChangingMassAndHeightTakesEffect()
    {
        await Start();
        EntityUid heavy = default, tall = default, over = default;

        await Server.WaitPost(() =>
        {
            heavy = Spawn("ZLTestBody3D", 2f);
            tall = Spawn("ZLTestWallBody3D", 8f);
            over = Spawn("ZLTestBody3D", 6f);
            SEntMan.GetComponent<ZLZPhysicsComponent>(over).Disabled = true;
            SetHeight(over, 0.6f);
        });
        await RunTicksSync(3);
        await Server.WaitPost(() =>
        {
            SEntMan.GetComponent<ZLPhysicsBody3DComponent>(heavy).Mass = 1000f;
            SEntMan.GetComponent<ZLPhysicsBody3DComponent>(tall).Height = 2.4f;
            Push(Spawn("ZLTestBody3D", 0f), 5f);
            Push(over, 5f);
        });
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Speed(heavy), Is.LessThan(0.5f));
            Assert.That(X(over), Is.LessThan(8f), "The other one grew into its way.");
        });
    }

    [Test]
    public async Task ANonFiniteVelocityIsReset()
    {
        await Start();
        EntityUid body = default;

        await Server.WaitPost(() => body = Spawn("ZLTestBody3D", 1f));
        await RunTicksSync(3);
        await Server.WaitPost(() => Push(body, float.NaN));
        await RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(body), Is.EqualTo(1f).Within(0.01f));
            Assert.That(Speed(body), Is.Zero);
            Assert.That(Worlds.IsSimulated(body));
        });
    }

    [Test]
    public async Task TheShapeSetsTheSize()
    {
        await Start();
        EntityUid a = default, b = default;

        await Server.WaitPost(() =>
        {
            a = Spawn("ZLTestWideBody3D", 0f);
            b = Spawn("ZLTestWideBody3D", 1.5f);
        });
        await RunTicksSync(1);
        for (var i = 0; i < 60; i++)
        {
            await Server.WaitPost(() => Push(a, 2f));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(a));
            Assert.That(X(b) - X(a), Is.GreaterThan(0.9f));
        });
    }

    [Test]
    public async Task ABoxShapedBodyIsLeftToBox2D()
    {
        await Start();
        EntityUid a = default, box = default;

        await Server.WaitPost(() =>
        {
            box = Spawn("ZLTestBoxBody3D", 2f);
            a = Spawn("ZLTestBody3D", 0f);
        });
        await RunTicksSync(1);
        for (var i = 0; i < 40; i++)
        {
            await Server.WaitPost(() => Push(a, 5f));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(box), Is.False);
            Assert.That(X(a), Is.InRange(1f, 1.5f));
        });
    }
}
