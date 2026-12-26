using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Client.Input;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>What a connected client does itself with 3D bodies, with the client up to 200 ms ahead of the server.</summary>
[TestFixture]
public sealed class ZLPhysics3DPredictionTest : ZLPhysics3DLevelsTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: ZLTestBody3D
  id: ZLTestPlayer3D
  components:
  - type: ZLTestFall
";

    public override PoolSettings PoolSettings => new() { Connected = true };

    private ZLPhysics3DSystem ClientWorlds => CEntMan.System<ZLPhysics3DSystem>();

    /// <summary>How many ticks the client really is ahead of the server.</summary>
    private int _lead;

    /// <param name="lead">How many ticks the client is ahead of the server, at least. 6 is 200 ms.</param>
    private async Task<EntityUid> Start(int lead, string id = "ZLTestPlayer3D", int level = 0)
    {
        await Start();
        EntityUid player = default;
        await Server.WaitPost(() =>
        {
            player = Spawn(id, level, 0, 0);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, player);
        });
        await RunUntilSynced();
        await OverrideCVar(Side.Client, CVars.NetPredictTickBias, lead + 1);
        await RunTicksSync(10);

        // The server has not run its current tick yet; the client has.
        _lead = (int) Client.Timing.CurTick.Value - (int) Server.Timing.CurTick.Value - 1;
        Assert.That(_lead, Is.GreaterThanOrEqualTo(lead));
        return player;
    }

    private EntityUid OnClient(EntityUid server) => CEntMan.GetEntity(SEntMan.GetNetEntity(server));

    /// <summary>Position, with the height in metres above the lower level's floor.</summary>
    private Vector3 ClientPosition(EntityUid client)
    {
        var xform = CEntMan.GetComponent<TransformComponent>(client);
        var position = CEntMan.System<SharedTransformSystem>().GetWorldPosition(xform);
        var level = CEntMan.GetComponent<ZLZMapComponent>(xform.MapUid!.Value).Depth;
        var height = CEntMan.GetComponent<ZLZPhysicsComponent>(client).LocalPosition;
        return new Vector3(position.X, position.Y, (level + height) * ZLPhysics3DSystem.LevelHeight);
    }

    private Vector3 ServerPosition(EntityUid uid)
    {
        var position = Transforms.GetWorldPosition(uid);
        return new Vector3(position.X, position.Y, Height(uid));
    }

    /// <summary>Where the client had the body after each tick.</summary>
    private async Task<List<Vector3>> Watch(EntityUid uid, int ticks)
    {
        var client = OnClient(uid);
        var seen = new List<Vector3>();
        for (var tick = 0; tick < ticks; tick++)
        {
            await RunTicksSync(1);
            await Client.WaitPost(() => seen.Add(ClientPosition(client)));
        }

        return seen;
    }

    private async Task AssertAgree(EntityUid uid, float within = 0.05f)
    {
        var server = Vector3.Zero;
        var client = Vector3.Zero;
        await Server.WaitPost(() => server = ServerPosition(uid));
        await Client.WaitPost(() =>
        {
            client = ClientPosition(OnClient(uid));
            Assert.That(ClientWorlds.OwnsMotion(OnClient(uid)), "BEPU moves it on the client.");
        });
        Assert.That(Vector3.Distance(server, client), Is.LessThan(within), $"Server {server}, client {client}");
    }

    private static float LargestStep(List<Vector3> seen, Func<Vector3, float> of, float sign)
    {
        var largest = 0f;
        for (var i = 1; i < seen.Count; i++)
        {
            largest = MathF.Max(largest, (of(seen[i]) - of(seen[i - 1])) * sign);
        }

        return largest;
    }

    [TestCase(1)]
    [TestCase(6)]
    public async Task APredictedBodyStopsAtAWall(int lead)
    {
        var player = await Start(lead);
        await Server.WaitPost(() =>
        {
            Spawn("WallSolid", 0, 3, 0);
            Physics.SetLinearVelocity(player, new Vector2(4f, 0f));
        });
        var seen = await Watch(player, 60);

        await AssertAgree(player);
        Assert.That(seen[^1].X, Is.EqualTo(2.68f).Within(0.05f), "It is against the wall.");
        Assert.That(LargestStep(seen, p => p.X, -1f), Is.LessThan(0.05f), "It is not thrown back.");
    }

    [TestCase(1)]
    [TestCase(6)]
    public async Task APredictedBodyLandsOnATable(int lead)
    {
        var player = await Start(lead);
        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, 0, 0);
            Levels.SetZPosition(player, 0.8f);
        });
        var seen = await Watch(player, 60);

        await AssertAgree(player);
        Assert.That(seen[^1].Z, Is.EqualTo(1f).Within(0.05f));
        Assert.That(seen.GetRange(10, 50).TrueForAll(p => p.Z > 0.9f), "It does not sink into the table.");
    }

    [TestCase(1)]
    [TestCase(6)]
    public async Task APredictedBodyFallsThroughAHole(int lead)
    {
        var player = await Start(lead, level: 1);
        var hits = 0;
        await Client.WaitPost(() => hits = CEntMan.GetComponent<ZLTestFallComponent>(OnClient(player)).Hits.Count);
        await Server.WaitPost(() => Open(1, 0, 0));
        var seen = await Watch(player, 90);

        await AssertAgree(player);
        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(player), Is.Zero);
            Assert.That(Log(player).Hits, Has.Count.EqualTo(1));
        });
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<ZLTestFallComponent>(OnClient(player)).Hits.Count - hits, Is.EqualTo(1)));

        var landing = seen.FindIndex(p => p.Z < 0.2f);
        Assert.That(landing, Is.GreaterThan(0));
        Assert.That(LargestStep(seen.GetRange(0, landing + 1), p => p.Z, 1f), Is.LessThan(0.05f), "It does not snap back up.");
    }

    [Test]
    public async Task APushedPredictedBodyIsCorrected()
    {
        var player = await Start(6);
        await Server.WaitPost(() => Physics.SetLinearVelocity(player, new Vector2(3f, 0f)));
        await RunTicksSync(16);

        // The client is that much further on.
        var server = Vector3.Zero;
        var client = Vector3.Zero;
        await Server.WaitPost(() => server = ServerPosition(player));
        await Client.WaitPost(() => client = ClientPosition(OnClient(player)));
        Assert.That(client.X, Is.EqualTo(server.X + 3f * _lead / 30f).Within(0.15f));

        await Server.WaitPost(() => Physics.SetLinearVelocity(player, Vector2.Zero));
        await RunTicksSync(16);
        await AssertAgree(player);
    }

    [Test]
    public async Task RemovingTheTableUnderAPredictedBody()
    {
        var player = await Start(6);
        EntityUid table = default;
        await Server.WaitPost(() =>
        {
            table = Spawn("Table", 0, 0, 0);
            Levels.SetZPosition(player, 0.5f);
        });
        await RunTicksSync(200);
        await AssertAgree(player);
        await Server.WaitPost(() => SEntMan.DeleteEntity(table));
        await RunTicksSync(40);

        await AssertAgree(player);
        await Server.WaitAssertion(() => Assert.That(Height(player), Is.EqualTo(0f).Within(0.05f)));
    }

    [Test]
    public async Task LeavingABodyInTheAirCleansUp()
    {
        var player = await Start(6, level: 1);
        await Server.WaitPost(() => Open(1, 0, 0));
        await RunTicksSync(10);
        await Server.WaitPost(() =>
        {
            Assert.That(Height(player), Is.InRange(0.3f, 2.4f), "It is in the air.");
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, Spawn("MobHuman", 0, 2, 2));
        });
        await RunTicksSync(90);

        var server = Vector3.Zero;
        await Server.WaitPost(() => server = ServerPosition(player));
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientWorlds.OwnsMotion(OnClient(player)), Is.False);
            Assert.That(Vector3.Distance(ClientPosition(OnClient(player)), server), Is.LessThan(0.05f));
        });
    }

    /// <summary>A replay starts from the same state each time, so whatever it starts with must be all there is.</summary>
    [Test]
    public async Task ReplayingATickGivesTheSameResult()
    {
        var player = await Start(6);
        await Server.WaitPost(() =>
        {
            for (var x = -1; x < 9; x++)
            {
                Spawn("WallSolid", 0, x, 1);
            }

            Physics.SetLinearVelocity(player, new Vector2(3f, 1f));
        });
        var client = OnClient(player);
        var foreseen = new List<Vector3>();
        var actual = new List<Vector3>();
        for (var tick = 0; tick < 50; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => actual.Add(ServerPosition(player)));
            await Client.WaitPost(() => foreseen.Add(ClientPosition(client)));
        }

        // Once the client knows of the push, what it foresaw is what the server comes to later.
        var worst = 0f;
        for (var tick = 20; tick + _lead < 50; tick++)
        {
            worst = MathF.Max(worst, Vector3.Distance(foreseen[tick], actual[tick + _lead]));
        }

        Assert.That(worst, Is.LessThan(0.01f), $"With a lead of {_lead}.");
    }

    [Test]
    public async Task AClientThatPredictsNothingStepsNothing()
    {
        await Start(1, "MobObserver");
        var crates = new EntityUid[5];
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < crates.Length; i++)
            {
                crates[i] = Spawn("ZLTestBody3D", 0, -3, i - 2);
                Physics.SetLinearVelocity(crates[i], new Vector2(1f, 0f));
            }
        });
        await RunTicksSync(10);

        var steps = 0;
        await Client.WaitPost(() => steps = ClientWorlds.StepCount);
        await RunTicksSync(30);

        await Server.WaitAssertion(() => Assert.That(Worlds.BodyCount, Is.EqualTo(5)));
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.EntityExists(CEntMan.GetEntity(SEntMan.GetNetEntity(crates[0]))), "It was sent the crates.");
            Assert.That(ClientWorlds.BodyCount, Is.Zero);
            Assert.That(ClientWorlds.StepCount, Is.EqualTo(steps));
        });
    }

    [Test]
    public async Task AClientLoadsOnlyWhatIsNear()
    {
        await Start(1);
        EntityUid far = default;
        await Server.WaitPost(() =>
        {
            Spawn("ZLTestBody3D", 0, 3, 0);
            far = Spawn("ZLTestBody3D", 0, 9, 1);
        });
        await RunTicksSync(10);
        await Client.WaitAssertion(() => Assert.That(ClientWorlds.BodyCount, Is.EqualTo(2)));

        await Server.WaitPost(() => Physics.SetLinearVelocity(far, new Vector2(-7f, 0f)));
        await RunTicksSync(30);
        await Client.WaitAssertion(() => Assert.That(ClientWorlds.BodyCount, Is.EqualTo(3)));
    }

    /// <summary>Otherwise one at the edge would be made anew each time it swayed over it.</summary>
    [Test]
    public async Task AClientKeepsABodyLongerThanItTakesToLoadIt()
    {
        await Start(1);
        EntityUid crate = default;
        await Server.WaitPost(() => crate = Spawn("ZLTestBody3D", 0, 4, 0));

        foreach (var (distance, count) in new[] { (4f, 2), (6f, 2), (7f, 1), (6f, 1), (4.8f, 2) })
        {
            await Server.WaitPost(() => Transforms.SetWorldPosition(crate, new Vector2(0.5f + distance, 0.5f)));
            await RunTicksSync(5);
            await Client.WaitAssertion(() => Assert.That(ClientWorlds.BodyCount, Is.EqualTo(count), $"At {distance} m."));
        }
    }

    [Test]
    public async Task AClientFollowsTheHeightOfABodyItDoesNotPredict()
    {
        await Start(1);
        EntityUid crate = default;
        await Server.WaitPost(() => crate = Spawn("ZLTestBody3D", 0, 2, 0));
        await RunTicksSync(200);
        await Server.WaitPost(() => Levels.SetZPosition(crate, 0.8f));
        await RunTicksSync(3);

        await Client.WaitAssertion(() =>
            Assert.That(ClientWorlds.SimulatedBottom(OnClient(crate)), Is.InRange(1f, 2f)));
    }

    [TestCase(1)]
    [TestCase(6)]
    public async Task TheRunnerCanBeSteered(int lead)
    {
        var player = await Start(lead, "ZLPhysics3DTestRunner");
        var client = OnClient(player);
        var start = Vector3.Zero;
        await Server.WaitPost(() => start = ServerPosition(player));

        await Client.WaitPost(() => Hold(client, BoundKeyState.Down));
        await RunTicksSync(4);
        await Server.WaitPost(() => start = ServerPosition(player));
        await Client.WaitAssertion(() =>
            Assert.That(ClientPosition(client).X - start.X, Is.GreaterThan(0.05f), "It does not wait for the server."));
        var seen = await Watch(player, 30);
        await Client.WaitPost(() => Hold(client, BoundKeyState.Up));
        seen.AddRange(await Watch(player, 40));

        await AssertAgree(player);
        await Server.WaitAssertion(() => Assert.That(ServerPosition(player).X - start.X, Is.GreaterThan(1f)));
        Assert.That(LargestStep(seen, p => p.X, -1f), Is.LessThan(0.01f), "It is never pulled back.");
    }

    /// <summary>Run by hand, in Release: <c>dotnet test -c Release --filter MeasureAClient</c>.</summary>
    [Test]
    [Explicit]
    public async Task MeasureAClient()
    {
        var player = await Start(6, "ZLPhysics3DTestRunner");
        var client = OnClient(player);
        var random = new Random(1);
        var crates = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < 200; i++)
            {
                crates.Add(Spawn("ZLPhysics3DTestCrate", 0, random.Next(-5, 11), random.Next(-5, 6)));
            }
        });

        for (var round = 0; round < 4; round++)
        {
            await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, round % 2 == 1);
            await RunTicksSync(300);
            var times = new List<double>();
            var bodies = 0;
            for (var tick = 0; tick < 300; tick++)
            {
                // Back into the thick of it, and shove the crates about, so that every round is the same work.
                if (tick % 60 == 0)
                {
                    await Server.WaitPost(() =>
                    {
                        Transforms.SetWorldPosition(player, new Vector2(1.5f, 0.5f));
                        foreach (var crate in crates)
                        {
                            Physics.SetLinearVelocity(crate, new Angle(random.NextDouble() * Math.Tau).ToVec() * 3f);
                        }
                    });
                }

                if (tick % 30 == 0)
                {
                    var state = tick % 60 == 0 ? BoundKeyState.Down : BoundKeyState.Up;
                    await Client.WaitPost(() => Hold(client, state));
                }

                await Server.WaitRunTicks(1);
                var watch = Stopwatch.StartNew();
                await Client.WaitRunTicks(1);
                times.Add(watch.Elapsed.TotalMilliseconds);
                await Client.WaitPost(() => bodies += ClientWorlds.BodyCount);
            }

            times.Sort();
            TestContext.Out.WriteLine(
                $"MEASURED client 3D {(round % 2 == 1 ? "on " : "off")} average {times.Average():F2} ms, median {times[150]:F2}, 99% {times[296]:F2}, worst {times[^1]:F2}, {bodies / 300} bodies loaded");
        }
    }

    private void Hold(EntityUid client, BoundKeyState state)
    {
        var function = EngineKeyFunctions.MoveRight;
        var message = new ClientFullInputCmdMessage(
            Client.Timing.CurTick,
            Client.Timing.TickFraction,
            Client.ResolveDependency<IInputManager>().NetworkBindMap.KeyFunctionID(function))
        {
            State = state,
            Coordinates = CEntMan.GetComponent<TransformComponent>(client).Coordinates,
        };
        CEntMan.System<Robust.Client.GameObjects.InputSystem>().HandleInputCommand(Client.Session, function, message);
    }

    [Test]
    public async Task AWorldAtRestIsNotStepped()
    {
        await Start(1);
        await RunTicksSync(200);
        var steps = 0;
        await Server.WaitPost(() => steps = Worlds.StepCount);
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.BodyCount, Is.EqualTo(1));
            Assert.That(Worlds.StepCount, Is.EqualTo(steps));
        });
    }
}
