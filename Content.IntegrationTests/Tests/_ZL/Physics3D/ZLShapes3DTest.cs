using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Physics;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>3D bodies that are not round.</summary>
[TestFixture]
public sealed class ZLShapes3DTest : ZLPhysics3DLevelsTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: ZLPhysics3DTestBox
  id: ZLTestOffCentreBox
  components:
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: ""-0.1,-0.2,0.6,0.2""
        density: 40
        mask: [ MachineMask ]
        layer: [ MachineLayer ]

- type: entity
  parent: ZLPhysics3DTestBox
  id: ZLTestTwoBoxes
  components:
  - type: Fixtures
    fixtures:
      one:
        shape: !type:PhysShapeAabb
          bounds: ""-0.1,-0.1,0.1,0.1""
        density: 40
        mask: [ MachineMask ]
        layer: [ MachineLayer ]
      two:
        shape: !type:PhysShapeCircle
          position: ""0.3,0""
          radius: 0.1
        density: 40
        mask: [ MachineMask ]
        layer: [ MachineLayer ]

- type: entity
  parent: ZLPhysics3DTestBox
  id: ZLTestDiamond
  components:
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PolygonShape
          vertices: [ ""0.4,0"", ""0,0.4"", ""-0.4,0"", ""0,-0.4"" ]
        density: 40
        mask: [ MachineMask ]
        layer: [ MachineLayer ]
";

    public override PoolSettings PoolSettings => new() { Connected = false };

    /// <summary>The middle of each ends as far from the wall's side as the body reaches that way.</summary>
    [TestCase("ZLPhysics3DTestBox", 0f, 0.45f)]
    [TestCase("ZLPhysics3DTestBox", 45f, 0.636f)]
    [TestCase("ZLTestOffCentreBox", 0f, 0.6f)]
    [TestCase("ZLTestOffCentreBox", 180f, 0.1f)]
    [TestCase("ZLTestTwoBoxes", 0f, 0.4f)]
    [TestCase("ZLTestTwoBoxes", 180f, 0.1f)]
    [TestCase("ZLTestDiamond", 0f, 0.4f)]
    public async Task AShapeStopsAtAWallByItsSide(string id, float turn, float reach)
    {
        await Start();
        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            Spawn("WallSolid", 0, 3, 0);
            body = Spawn(id, 0, 1, 0);
            Transforms.SetWorldRotation(body, Angle.FromDegrees(turn));
        });
        await Slide(body, 40);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.OwnsMotion(body));
            Assert.That(3f - X(body), Is.EqualTo(reach).Within(0.05f));
            Assert.That(Transforms.GetWorldPosition(body).Y, Is.EqualTo(0.5f).Within(0.03f));
            Assert.That(Transforms.GetWorldRotation(body).EqualsApprox(Angle.FromDegrees(turn), 0.01), "It keeps the way it faces.");
        });
    }

    [TestCase("ZLPhysics3DTestCrate", 0.35f)]
    [TestCase("ZLPhysics3DTestBox", 0.45f)]
    public async Task ABodySlidesAlongAWall(string id, float reach)
    {
        await Start();
        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            for (var x = -1; x <= 8; x++)
            {
                Spawn("WallSolid", 0, x, 1);
            }

            body = Spawn(id, 0, 0, 0);
        });

        for (var i = 0; i < 60; i++)
        {
            await Server.WaitPost(() => Physics.SetLinearVelocity(body, new Vector2(3f, 2f)));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(body), Is.GreaterThan(4.4f), "The joints between the walls do not hold it up.");
            Assert.That(1f - Transforms.GetWorldPosition(body).Y, Is.EqualTo(reach).Within(0.05f));
        });
    }

    [Test]
    public async Task ATurnedBoxIsReadAgain()
    {
        await Start();
        EntityUid box = default, crate = default;
        await Server.WaitPost(() =>
        {
            Spawn("WallSolid", 0, 4, 0);
            box = Spawn("ZLPhysics3DTestBox", 0, 3, 0);
            crate = Spawn("ZLPhysics3DTestCrate", 0, 0, 0);
        });
        await RunTicksSync(200);
        await Server.WaitPost(() =>
        {
            Assert.That(Levels.IsAwake(box), Is.False);
            Transforms.SetWorldPosition(box, new Vector2(3.3f, 0.5f));
        });
        await RunTicksSync(200);
        var loads = 0;
        await Server.WaitPost(() =>
        {
            loads = Worlds.LoadCount;
            Transforms.SetWorldRotation(box, Angle.FromDegrees(45));
        });
        await RunTicksSync(1);
        await Server.WaitAssertion(() => Assert.That(Worlds.LoadCount, Is.GreaterThan(loads), "Turning it is noticed at once."));
        await Slide(crate, 60);

        // The corner touches the wall and the other faces the crate.
        await Server.WaitAssertion(() =>
            Assert.That(X(box) - X(crate), Is.EqualTo(0.636f + 0.35f).Within(0.1f)));
    }

    [Test]
    public async Task ABodyThatGrowsIsReadAgain()
    {
        await Start();
        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            Spawn("WallSolid", 0, 3, 0);
            body = Spawn("ZLPhysics3DTestCrate", 0, 1, 0);
        });
        await RunTicksSync(3);
        await Server.WaitPost(() =>
        {
            var fixture = SEntMan.GetComponent<FixturesComponent>(body).Fixtures["fix1"];
            Physics.SetRadius(body, "fix1", fixture, fixture.Shape, 0.48f);
        });
        await Slide(body, 40);

        await Server.WaitAssertion(() => Assert.That(3f - X(body), Is.EqualTo(0.48f).Within(0.05f)));
    }

    [Test]
    public async Task ABoxStacksOnABoxAndDoesNotTumble()
    {
        await Start();
        EntityUid lower = default, upper = default, crate = default;
        await Server.WaitPost(() =>
        {
            lower = Spawn("ZLPhysics3DTestBox", 0, 2, 0);
            upper = Spawn("ZLPhysics3DTestBox", 0, 2, 0, 0.5f);
            crate = Spawn("ZLPhysics3DTestCrate", 0, 0, 0);
            Transforms.SetWorldPosition(upper, new Vector2(2.7f, 0.5f));
        });
        await RunTicksSync(120);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Height(upper), Is.EqualTo(1f).Within(0.06f), "By its corner, where round ones would not meet.");
            Transforms.SetWorldPosition(crate, new Vector2(1.4f, 0.9f));
            Physics.SetLinearVelocity(crate, new Vector2(16f, 0f));
        });
        await RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(lower), Is.GreaterThan(2.55f), "It was hit.");
            Assert.That(Transforms.GetWorldRotation(lower).EqualsApprox(Angle.Zero, 0.01));
        });
    }

    /// <summary>A push that ends with its middle still over the table leaves it there.</summary>
    [TestCase("ZLPhysics3DTestCrate")]
    [TestCase("ZLPhysics3DTestBox")]
    public async Task ABodyDoesNotCreepOffAnEdge(string id)
    {
        await Start();
        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, 0, 0);
            body = Spawn(id, 0, 0, 0, 0.5f);
        });
        await RunTicksSync(60);
        await Server.WaitPost(() => Physics.SetLinearVelocity(body, new Vector2(6f, 0f)));
        await RunTicksSync(120);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(body), Is.InRange(0.85f, 0.99f));
            Assert.That(Height(body), Is.EqualTo(1f).Within(0.05f));
        });
    }

    private async Task Slide(EntityUid body, int ticks)
    {
        for (var i = 0; i < ticks; i++)
        {
            await Server.WaitPost(() => Physics.SetLinearVelocity(body, new Vector2(3f, 0f)));
            await RunTicksSync(1);
        }
    }
}
