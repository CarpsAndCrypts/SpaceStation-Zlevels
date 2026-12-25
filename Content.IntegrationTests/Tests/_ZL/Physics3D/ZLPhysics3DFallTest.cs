using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Gravity;
using Content.Server.ZL.Core;
using Content.Shared.Gravity;
using Content.Shared.Maps;
using Content.Shared.Throwing;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>Bodies that fall, land, rest on things and hit ceilings, on two levels with floors and gravity.</summary>
[TestFixture]
public sealed class ZLPhysics3DFallTest : ZLPhysics3DLevelsTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: ZLPhysics3DTestCrate
  id: ZLTestFallingCrate
  components:
  - type: ZLTestFall
";

    public override PoolSettings PoolSettings => new() { Connected = false };

    [Test]
    public async Task AFallThroughAHoleMatchesTheOldStep()
    {
        var landed = new int[2];
        var speeds = new float[2];

        for (var run = 0; run < 2; run++)
        {
            await Start(physics3D: run == 1);
            EntityUid body = default;
            await Server.WaitPost(() =>
            {
                Open(1, 0, 0);
                body = Spawn("ZLTestFallingCrate", 1, 0, 0);
            });

            for (var tick = 0; tick < 60 && landed[run] == 0; tick++)
            {
                await RunTicksSync(1);
                await Server.WaitPost(() =>
                {
                    if (Log(body).Hits.Count == 0)
                        return;

                    landed[run] = tick;
                    speeds[run] = Log(body).Hits[0];
                });
            }

            await Server.WaitAssertion(() =>
            {
                Assert.That(Worlds.IsSimulated(body), Is.EqualTo(run == 1));
                Assert.That(Log(body).Falls, Is.EqualTo(1));
                Assert.That(Log(body).Hits, Has.Count.EqualTo(1));
                Assert.That(LevelOf(body), Is.Zero);
            });
        }

        Assert.That(speeds[1], Is.EqualTo(speeds[0]).Within(0.2f));
        Assert.That(landed[1], Is.EqualTo(landed[0]).Within(3));
    }

    /// <summary>Most crates come to a hole from the side, not from above its middle.</summary>
    [TestCase(2f)]
    [TestCase(3f)]
    [TestCase(5f)]
    public async Task ACratePushedIntoAHoleMatchesTheOldStep(float speed)
    {
        var landed = new int[2];
        var hits = new List<float>[2];

        for (var run = 0; run < 2; run++)
        {
            await Start(physics3D: run == 1);
            EntityUid body = default;
            await Server.WaitPost(() =>
            {
                Open(1, 1, 0);
                body = Spawn("ZLTestFallingCrate", 1, 0, 0);
                Transforms.SetWorldPosition(body, new Vector2(0.95f, 0.5f));
                Physics.SetLinearVelocity(body, new Vector2(speed, 0f));
            });

            for (var tick = 0; tick < 90; tick++)
            {
                await RunTicksSync(1);
                await Server.WaitPost(() =>
                {
                    if (landed[run] == 0 && LevelOf(body) == 0 && Z(body).LocalPosition < 0.06f)
                        landed[run] = tick;
                });
            }

            await Server.WaitAssertion(() =>
            {
                Assert.That(Worlds.IsSimulated(body), Is.EqualTo(run == 1));
                Assert.That(Log(body).Falls, Is.EqualTo(1));
                hits[run] = Log(body).Hits;
            });
        }

        Assert.That(hits[0], Has.Count.EqualTo(1));
        Assert.That(hits[1], Has.Count.EqualTo(1));
        Assert.That(hits[1][0], Is.EqualTo(hits[0][0]).Within(0.3f));
        Assert.That(landed[1], Is.EqualTo(landed[0]).Within(3));
    }

    [Test]
    public async Task BodiesAtRestStayAtRestOnAMovingShip()
    {
        await Start();
        EntityUid lower = default, upper = default, pusher = default;
        var loads = 0;
        await Server.WaitPost(() =>
        {
            lower = Spawn("ZLTestFallingCrate", 0, 0, 0);
            upper = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.45f);
            pusher = Spawn("ZLTestFallingCrate", 0, -1, 0);
        });
        await RunTicksSync(200);
        await Server.WaitPost(() =>
        {
            var grid = Decks[0].Grid.Owner;
            var body = SEntMan.GetComponent<PhysicsComponent>(grid);
            Physics.SetBodyType(grid, BodyType.Dynamic, body: body);
            Physics.SetLinearDamping(grid, body, 0f);
            Physics.SetAngularDamping(grid, body, 0f);
            Physics.SetLinearVelocity(grid, new Vector2(10f, 0f), body: body);
            Physics.SetAngularVelocity(grid, 0.3f, body: body);
        });

        // Whatever setting off wakes has gone back to sleep.
        await RunTicksSync(150);
        await Server.WaitPost(() => loads = Worlds.LoadCount);
        await RunTicksSync(30);

        var before = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            Assert.That(X(Decks[0].Grid), Is.GreaterThan(5f), "The ship flew.");
            Assert.That(Worlds.LoadCount - loads, Is.Zero);
            Assert.That(Levels.IsAwake(upper), Is.False);
            Assert.That(Height(upper), Is.EqualTo(1f).Within(0.05f));

            before = SEntMan.GetComponent<TransformComponent>(lower).LocalPosition;
            Physics.SetLinearVelocity(pusher, Transforms.GetWorldRotation(Decks[0].Grid).RotateVec(new Vector2(12f, 0f)));
        });
        await RunTicksSync(20);

        await Server.WaitAssertion(() =>
        {
            var moved = SEntMan.GetComponent<TransformComponent>(lower).LocalPosition - before;
            Assert.That(moved.X, Is.GreaterThan(0.1f), "It is still where BEPU has it, and is hit there.");
        });
    }

    /// <summary>Box2D says nothing of a landing on top, so this is only right if BEPU has the sleeper where the ship is.</summary>
    [Test]
    public async Task ACrateLandsOnASleepingOneOnAMovingShip()
    {
        await Start();
        EntityUid lower = default, upper = default;
        await Server.WaitPost(() =>
        {
            lower = Spawn("ZLTestFallingCrate", 0, 0, 0);
            var grid = Decks[0].Grid.Owner;
            var body = SEntMan.GetComponent<PhysicsComponent>(grid);
            Physics.SetBodyType(grid, BodyType.Dynamic, body: body);
            Physics.SetLinearDamping(grid, body, 0f);
            Physics.SetLinearVelocity(grid, new Vector2(5f, 0f), body: body);
        });
        await RunTicksSync(150);
        await Server.WaitPost(() =>
        {
            Assert.That(Levels.IsAwake(lower), Is.False);
            upper = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.8f);
        });
        await RunTicksSync(60);

        await Server.WaitAssertion(() => Assert.That(Height(upper), Is.EqualTo(1f).Within(0.05f)));
    }

    [Test]
    public async Task PushingOutTheLowestOfAStackDropsTheRest()
    {
        await Start();
        EntityUid low = default, middle = default, top = default;
        await Server.WaitPost(() =>
        {
            Open(1, 0, 0);
            low = Spawn("ZLTestFallingCrate", 0, 0, 0);
            middle = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.45f);
        });
        await RunTicksSync(30);
        await Server.WaitPost(() => top = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.9f));
        await RunTicksSync(200);
        await Server.WaitPost(() =>
        {
            Assert.That(Height(top), Is.EqualTo(2f).Within(0.05f));
            Assert.That(Levels.IsAwake(top), Is.False);
            Physics.SetLinearVelocity(low, new Vector2(25f, 0f));
        });
        await RunTicksSync(120);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Height(middle), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Height(top), Is.EqualTo(1f).Within(0.05f));
        });
    }

    [Test]
    public async Task ASleepingBodyPutElsewhereIsSolidThere()
    {
        await Start();
        EntityUid lower = default, upper = default;
        await Server.WaitPost(() => lower = Spawn("ZLTestFallingCrate", 0, 0, 0));
        await RunTicksSync(200);
        await Server.WaitPost(() =>
        {
            Assert.That(Levels.IsAwake(lower), Is.False);
            Transforms.SetWorldPosition(lower, new Vector2(4.5f, 0.5f));
            upper = Spawn("ZLTestFallingCrate", 0, 4, 0, 0.8f);
        });
        await RunTicksSync(60);

        await Server.WaitAssertion(() => Assert.That(Height(upper), Is.EqualTo(1f).Within(0.05f)));
    }

    [Test]
    public async Task AChangeFarAwayWakesNothing()
    {
        await Start();
        EntityUid body = default;
        await Server.WaitPost(() => body = Spawn("ZLTestFallingCrate", 0, 0, 0));
        await RunTicksSync(200);
        await Server.WaitPost(() =>
        {
            Assert.That(Levels.IsAwake(body), Is.False);
            Open(0, 4, 0);
        });
        await RunTicksSync(1);

        await Server.WaitAssertion(() => Assert.That(Levels.IsAwake(body), Is.False));
    }

    [Test]
    public async Task TurningItOffLeavesNothingInTheAir()
    {
        await Start();
        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, 0, 0);
            body = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.5f);
        });
        await RunTicksSync(200);
        await Server.WaitPost(() =>
        {
            Assert.That(Levels.IsAwake(body), Is.False);
            Assert.That(Height(body), Is.EqualTo(1f).Within(0.05f));
        });
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, false);
        await RunTicksSync(60);

        await Server.WaitAssertion(() => Assert.That(Height(body), Is.EqualTo(0f).Within(0.05f)));
    }

    [Test]
    public async Task ABodyLandsOnATableAndSlidesThere()
    {
        await Start();
        EntityUid body = default;
        var from = 0f;

        await Server.WaitPost(() =>
        {
            for (var x = 0; x <= 4; x++)
            {
                Spawn("Table", 0, x, 0);
            }

            body = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.5f);
        });
        await RunTicksSync(90);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Height(body), Is.EqualTo(1f).Within(0.05f));
            Assert.That(Log(body).Falls, Is.Zero);
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(body).BodyStatus, Is.EqualTo(BodyStatus.OnGround));
            from = X(body);
            Physics.SetLinearVelocity(body, new Vector2(2f, 0f));
        });
        await RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(X(body) - from, Is.GreaterThan(0.1f));
            Assert.That(Velocity(body).Length(), Is.LessThan(0.1f), "Friction stops it.");
            Assert.That(Height(body), Is.EqualTo(1f).Within(0.05f));
        });
        await RunTicksSync(70);
        await Server.WaitAssertion(() => Assert.That(Levels.IsAwake(body), Is.False, "It comes to rest."));
    }

    [Test]
    public async Task ABallBouncesOffTheFloorAndOffAWall()
    {
        await Start();
        EntityUid dropped = default, rolled = default;
        await Server.WaitPost(() =>
        {
            dropped = Spawn("ZLPhysics3DTestBall", 0, -3, 0, 0.5f);
            Spawn("WallSolid", 0, 3, 0);
            rolled = Spawn("ZLPhysics3DTestBall", 0, 2, 0);
            Physics.SetLinearVelocity(rolled, new Vector2(8f, 0f));
        });

        var landed = false;
        var highest = 0f;
        var back = 0f;
        for (var i = 0; i < 40; i++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                landed |= Height(dropped) < 0.1f;
                highest = landed ? MathF.Max(highest, Height(dropped)) : 0f;
                back = MathF.Min(back, Velocity(rolled).X);
            });
        }

        Assert.That(highest, Is.GreaterThan(0.5f), "It came up again.");
        Assert.That(back, Is.LessThan(-2f), "It came back.");
    }

    [Test]
    public async Task ABodyPushedOffATableFalls()
    {
        await Start();
        EntityUid body = default;

        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, 0, 0);
            body = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.5f);
        });
        await RunTicksSync(200);
        await Server.WaitPost(() =>
        {
            Assert.That(Height(body), Is.EqualTo(1f).Within(0.05f));
            Physics.SetLinearVelocity(body, new Vector2(14f, 0f));
        });
        await RunTicksSync(60);

        await Server.WaitAssertion(() => Assert.That(Height(body), Is.EqualTo(0f).Within(0.05f)));
    }

    [Test]
    public async Task ABodyLandsOnAnotherBody()
    {
        await Start();
        EntityUid lower = default, upper = default;

        await Server.WaitPost(() =>
        {
            lower = Spawn("ZLTestFallingCrate", 0, 0, 0);
            upper = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.5f);
        });
        await RunTicksSync(120);

        await Server.WaitAssertion(() =>
        {
            var top = SEntMan.GetComponent<ZLPhysicsBody3DComponent>(lower).Height;
            Assert.That(Height(upper), Is.EqualTo(top).Within(0.06f));
            Assert.That(Height(lower), Is.EqualTo(0f).Within(0.05f));
        });
    }

    /// <summary>One falls onto another that is itself falling, down a hole from the level above.</summary>
    [Test]
    public async Task MeetingInTheAirIsNotALanding()
    {
        await Start();
        EntityUid lower = default, upper = default;
        await Server.WaitPost(() =>
        {
            Open(1, 0, 0);
            lower = Spawn("ZLTestFallingCrate", 1, 0, 0, 0.3f);
            upper = Spawn("ZLTestFallingCrate", 1, 0, 0, 0.8f);
            Levels.SetZVelocity(lower, -1f);
            Levels.SetZVelocity(upper, -6f);
        });

        var met = false;
        for (var tick = 0; tick < 120; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                var gap = Height(upper) - Height(lower) - 1f;
                if (Log(lower).Hits.Count > 0)
                    return;

                met |= gap < 0.1f;
                Assert.That(Log(upper).Hits, Is.Empty, $"Tick {tick}: it is {Height(upper)} up, on one that has not landed.");
                Assert.That(Log(lower).Ceilings + Log(upper).Ceilings, Is.Zero);
            });
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(met, "They met on the way.");
            Assert.That(Log(lower).Hits, Has.Count.EqualTo(1));
            Assert.That(Log(upper).Hits, Has.Count.EqualTo(1));
            Assert.That(Height(lower), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Height(upper), Is.EqualTo(1f).Within(0.06f));
        });
    }

    [Test]
    public async Task AFallingStackLandsOnce()
    {
        await Start();
        EntityUid lower = default, upper = default;
        await Server.WaitPost(() =>
        {
            Open(1, 0, 0);
            lower = Spawn("ZLTestFallingCrate", 1, 0, 0, 0.1f);
            upper = Spawn("ZLTestFallingCrate", 1, 0, 0, 0.5f);
        });
        await RunTicksSync(200);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Log(lower).Hits, Has.Count.EqualTo(1));
            Assert.That(Log(upper).Hits, Has.Count.EqualTo(1));
            Assert.That(Log(lower).Ceilings + Log(upper).Ceilings, Is.Zero);
            Assert.That(Height(lower), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Height(upper), Is.EqualTo(1f).Within(0.06f));
            Assert.That(Levels.IsAwake(lower) || Levels.IsAwake(upper), Is.False, "Both are at rest.");
        });
    }

    [TestCase("tile")]
    [TestCase("table")]
    [TestCase("crate")]
    public async Task RemovingWhatHoldsItMakesItFall(string support)
    {
        await Start();
        EntityUid holder = default, body = default;
        var level = support == "tile" ? 1 : 0;

        await Server.WaitPost(() =>
        {
            if (support != "tile")
                holder = Spawn(support == "table" ? "Table" : "ZLTestFallingCrate", 0, 0, 0);

            body = Spawn("ZLTestFallingCrate", level, 0, 0, support == "tile" ? 0f : 0.5f);
        });

        // Long enough to be asleep, and for the colliders round it to be put away.
        await RunTicksSync(640);
        await Server.WaitPost(() =>
        {
            Assert.That(Levels.IsAwake(body), Is.False, "It is at rest.");
            Assert.That(Height(body), Is.GreaterThan(0.8f));

            if (support == "tile")
                Open(1, 0, 0);
            else
                SEntMan.DeleteEntity(holder);
        });
        await RunTicksSync(60);

        await Server.WaitAssertion(() => Assert.That(Height(body), Is.EqualTo(0f).Within(0.05f)));
    }

    [Test]
    public async Task TheFastestFallDoesNotPassAFloor()
    {
        await Start();
        EntityUid body = default;

        await Server.WaitPost(() =>
        {
            body = Spawn("ZLTestFallingCrate", 1, 0, 0, 0.9f);
            Levels.SetZVelocity(body, -20f);
        });
        await RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(body), Is.EqualTo(1));
            Assert.That(Log(body).Falls, Is.Zero);
        });
    }

    [Test]
    public async Task ABodyThrownUpHitsTheCeiling()
    {
        await Start();
        EntityUid body = default;

        await Server.WaitPost(() =>
        {
            body = Spawn("ZLTestFallingCrate", 0, 0, 0);
            Levels.SetZVelocity(body, 10f);
        });
        var highest = 0f;
        for (var i = 0; i < 60; i++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => highest = MathF.Max(highest, Height(body)));
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(Log(body).Ceilings, Is.EqualTo(1));
            Assert.That(LevelOf(body), Is.Zero);
            Assert.That(highest, Is.LessThan(1.75f), "Its top, not its bottom, meets the ceiling.");
        });
    }

    [Test]
    public async Task ABodyPutInsideTheCeilingDropsOutOfIt()
    {
        await Start();
        EntityUid body = default;
        await Server.WaitPost(() => body = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.8f));
        await RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(body), Is.Zero);
            Assert.That(Height(body), Is.EqualTo(0f).Within(0.05f));
        });
    }

    [Test]
    public async Task NothingFallsWithoutGravity()
    {
        await Start(gravity: false);
        EntityUid body = default;
        await Server.WaitPost(() => body = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.5f));
        await RunTicksSync(60);
        await Server.WaitAssertion(() => Assert.That(Z(body).LocalPosition, Is.EqualTo(0.5f).Within(0.001f)));
    }

    [Test]
    public async Task NothingFallsUnderTheLowestLevel()
    {
        await Start();
        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            Open(0, 0, 0);
            body = Spawn("ZLTestFallingCrate", 0, 0, 0);
        });
        await RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(body), Is.Zero);
            Assert.That(Height(body), Is.EqualTo(0f).Within(0.05f));
        });
    }

    [Test]
    public async Task AStairStillCarriesABody()
    {
        await Start();
        EntityUid body = default;

        await Server.WaitPost(() =>
        {
            Open(1, 0, 0);
            Spawn("ZLZLevelStairsSteel", 0, 0, 0);
            body = Spawn("ZLTestFallingCrate", 0, 0, -1);
        });

        for (var i = 0; i < 90; i++)
        {
            await Server.WaitPost(() => Physics.SetLinearVelocity(body, new Vector2(0f, 2f)));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(body), Is.EqualTo(1));
            Assert.That(Transforms.GetWorldPosition(body).Y, Is.GreaterThan(1.5f), "It walked off the top.");
        });

        // Slowly: its top passes the edge of the upper floor on the way.
        await Server.WaitPost(() => Transforms.SetWorldPosition(body, new Vector2(0.5f, 1.3f)));
        for (var i = 0; i < 260; i++)
        {
            await Server.WaitPost(() => Physics.SetLinearVelocity(body, new Vector2(0f, -0.5f)));
            await RunTicksSync(1);
            await Server.WaitAssertion(() => Assert.That(Velocity(body).Y, Is.LessThan(-0.2f), "Nothing holds it."));
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(body), Is.Zero);
            Assert.That(Transforms.GetWorldPosition(body).Y, Is.LessThan(-0.5f), "It walked down and off the foot.");
        });
    }

    [Test]
    public async Task Without3DAThrownItemKeepsItsHeight()
    {
        await Start(physics3D: false);
        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            body = Spawn("ZLTestFallingCrate", 0, 0, 0, 0.3f);
            SEntMan.System<ThrowingSystem>().TryThrow(body, new Vector2(5f, 0f), 8f);
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Z(body).Disabled);
            Assert.That(Z(body).LocalPosition, Is.EqualTo(0.3f).Within(0.001f));
        });
    }

    [Test]
    public async Task ACrateFallsBetweenDecksOfAMovingShip()
    {
        await Start();
        EntityUid crate = default, jumper = default;

        await Server.WaitPost(() =>
        {
            Open(1, 0, 0);
            var connector = Spawn("ZLZGridConnector", 0, 5, 5);
            Assert.That(Transforms.AnchorEntity(connector));
        });
        await RunTicksSync(3);
        await Server.WaitPost(() =>
        {
            Assert.That(Levels.TryGetGridNetwork(Decks[0].Grid, out _));
            foreach (var (_, _, grid) in Decks)
            {
                var body = SEntMan.GetComponent<PhysicsComponent>(grid);
                Physics.SetBodyType(grid, BodyType.Dynamic, body: body);
                Physics.SetLinearDamping(grid, body, 0f);
                Physics.SetLinearVelocity(grid, new Vector2(10f, 0f), body: body);
            }
        });
        await RunTicksSync(3);
        await Server.WaitPost(() =>
        {
            crate = Spawn("ZLTestFallingCrate", 1, 0, 0);
            jumper = Spawn("ZLTestFallingCrate", 0, 3, 0);
            Levels.SetZVelocity(jumper, 10f);
        });

        var highest = 0f;
        for (var i = 0; i < 60; i++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => highest = MathF.Max(highest, Height(jumper)));
        }

        Assert.That(highest, Is.InRange(1f, 1.75f), "The deck above is its ceiling.");

        await Server.WaitAssertion(() =>
        {
            var deck = Decks[0].Grid;
            Assert.That(Transforms.GetWorldPosition(deck).X, Is.GreaterThan(10f), "The ship flew.");
            Assert.That(SEntMan.GetComponent<TransformComponent>(crate).ParentUid, Is.EqualTo(deck.Owner));
            Assert.That(Log(crate).Hits, Is.Not.Empty);
            var place = SEntMan.GetComponent<TransformComponent>(crate).LocalPosition;
            Assert.That((place - new Vector2(0.5f, 0.5f)).Length(), Is.LessThan(0.2f));
        });
    }

    [Test]
    public async Task ACrateSlidesSmoothlyAcrossTiles()
    {
        await Start();
        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            // Holes along one side, so that it crosses the joints between slabs.
            for (var x = -4; x <= 8; x += 2)
            {
                Open(1, x, 1);
            }

            body = Spawn("ZLTestBody3D", 1, -4, 0);
            Physics.SetLinearVelocity(body, new Vector2(4f, 0f));
        });

        for (var i = 0; i < 45; i++)
        {
            await RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                Assert.That(Velocity(body).X, Is.EqualTo(4f).Within(0.2f));
                Assert.That(LevelOf(body), Is.EqualTo(1));
            });
        }
    }
}

[RegisterComponent]
public sealed partial class ZLTestFallComponent : Component
{
    /// <summary>The speed of each landing.</summary>
    public readonly List<float> Hits = new();
    public int Falls;
    public int Ceilings;
}

public sealed partial class ZLTestFallSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ZLTestFallComponent, ZLZLevelHitEvent>(OnHit);
        SubscribeLocalEvent<ZLTestFallComponent, ZLZLevelFallMapEvent>(OnFall);
        SubscribeLocalEvent<ZLTestFallComponent, ZLZLevelCeilingHitEvent>(OnCeiling);
    }

    private void OnHit(Entity<ZLTestFallComponent> ent, ref ZLZLevelHitEvent args) => ent.Comp.Hits.Add(args.ImpactPower);

    private void OnFall(Entity<ZLTestFallComponent> ent, ref ZLZLevelFallMapEvent args) => ent.Comp.Falls++;

    private void OnCeiling(Entity<ZLTestFallComponent> ent, ref ZLZLevelCeilingHitEvent args) => ent.Comp.Ceilings++;
}
