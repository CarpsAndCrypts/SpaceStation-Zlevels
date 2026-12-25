using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Server.Atmos.Components;
using Content.Shared.Buckle;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors.Systems;
using Content.Shared.DragDrop;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Robust.Client.Input;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>People and animals as 3D bodies, walked about by a client.</summary>
[TestFixture]
public sealed class ZLPeople3DTest : ZLPhysics3DLevelsTest
{
    private const float TableTop = 1f;

    public override PoolSettings PoolSettings => new() { Connected = true };

    private EntityUid OnClient(EntityUid server) => CEntMan.GetEntity(SEntMan.GetNetEntity(server));

    private async Task<EntityUid> Start(
        int lead,
        bool physics3D = true,
        int level = 0,
        int x = 0,
        int y = 0,
        string id = "MobHuman")
    {
        await base.Start(physics3D: physics3D);
        EntityUid player = default;
        await Server.WaitPost(() =>
        {
            player = Spawn(id, level, x, y);

            // There is no air here, and what that does to them is blunt damage too.
            SEntMan.RemoveComponent<BarotraumaComponent>(player);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, player);
        });
        await RunUntilSynced();
        await OverrideCVar(Side.Client, CVars.NetPredictTickBias, lead + 1);
        await RunTicksSync(15);
        return player;
    }

    private async Task Hold(EntityUid player, BoundKeyFunction key, BoundKeyState state = BoundKeyState.Down)
    {
        var client = OnClient(player);
        await Client.WaitPost(() =>
        {
            var message = new ClientFullInputCmdMessage(
                Client.Timing.CurTick,
                Client.Timing.TickFraction,
                Client.ResolveDependency<IInputManager>().NetworkBindMap.KeyFunctionID(key))
            {
                State = state,
                Coordinates = CEntMan.GetComponent<TransformComponent>(client).Coordinates,
            };
            CEntMan.System<Robust.Client.GameObjects.InputSystem>().HandleInputCommand(Client.Session, key, message);
        });
    }

    private async Task Walk(EntityUid player, BoundKeyFunction key, int ticks)
    {
        await Hold(player, key);
        await RunTicksSync(ticks);
        await Hold(player, key, BoundKeyState.Up);
        await RunTicksSync(20);
    }

    private Vector3 At(EntityUid uid)
    {
        var position = Transforms.GetWorldPosition(uid);
        return new Vector3(position.X, position.Y, Height(uid));
    }

    private Vector3 ClientAt(EntityUid server)
    {
        var client = OnClient(server);
        var xform = CEntMan.GetComponent<TransformComponent>(client);
        var position = CEntMan.System<SharedTransformSystem>().GetWorldPosition(xform);
        var level = CEntMan.GetComponent<ZLZMapComponent>(xform.MapUid!.Value).Depth;
        var height = CEntMan.GetComponent<ZLZPhysicsComponent>(client).LocalPosition;
        return new Vector3(position.X, position.Y, (level + height) * ZLPhysics3DSystem.LevelHeight);
    }

    private async Task AssertAgree(EntityUid player, float within = 0.05f)
    {
        var server = Vector3.Zero;
        var client = Vector3.Zero;
        await Server.WaitPost(() => server = At(player));
        await Client.WaitPost(() => client = ClientAt(player));
        Assert.That(Vector3.Distance(server, client), Is.LessThan(within), $"Server {server}, client {client}");
    }

    private float Blunt(EntityUid uid)
    {
        return SEntMan.System<DamageableSystem>().GetAllDamage(uid).DamageDict.TryGetValue("Blunt", out var blunt)
            ? blunt.Float()
            : 0f;
    }

    private bool IsDown(EntityUid uid) => SEntMan.System<StandingStateSystem>().IsDown(uid);

    private void KnockDown(EntityUid uid, float seconds)
    {
        Assert.That(SEntMan.System<SharedStunSystem>().TryKnockdown(uid, TimeSpan.FromSeconds(seconds), force: true));
    }

    [TestCase("MobHuman", 1.2f)]
    [TestCase("MobMouse", 0.8f)]
    [TestCase("MobCorgi", 0.8f)]
    [TestCase("PlayerBorgBattery", 1.2f)]
    public async Task ItIsABody(string id, float height)
    {
        await base.Start();
        EntityUid mob = default;
        await Server.WaitPost(() => mob = Spawn(id, 0, 0, 0));
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(mob));
            Assert.That(Worlds.HeightOf((mob, SEntMan.GetComponent<ZLPhysicsBody3DComponent>(mob))), Is.EqualTo(height));
        });
    }

    [Test]
    public async Task AGhostIsNoBody()
    {
        await base.Start();
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<ZLPhysicsBody3DComponent>(Spawn("MobObserver", 0, 0, 0)), Is.False));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MovingIsAsFastAsBefore(bool walk)
    {
        var moved = new float[2];
        for (var run = 0; run < 2; run++)
        {
            var player = await Start(6, run == 1, x: -4);
            if (walk)
                await Hold(player, EngineKeyFunctions.Walk);

            var from = 0f;
            await Server.WaitPost(() => from = X(player));
            await Walk(player, EngineKeyFunctions.MoveRight, 60);
            await Hold(player, EngineKeyFunctions.Walk, BoundKeyState.Up);
            await Server.WaitPost(() =>
            {
                moved[run] = X(player) - from;
                Assert.That(Worlds.IsSimulated(player), Is.EqualTo(run == 1));
            });
            await AssertAgree(player);
        }

        Assert.That(moved[0], Is.GreaterThan(walk ? 3f : 6f));
        Assert.That(moved[1], Is.EqualTo(moved[0]).Within(0.1f));
    }

    [Test]
    public async Task AWallStopsThem()
    {
        var player = await Start(6);
        await Server.WaitPost(() => Spawn("WallSolid", 0, 3, 0));
        await Walk(player, EngineKeyFunctions.MoveRight, 60);
        await Server.WaitAssertion(() => Assert.That(X(player), Is.EqualTo(2.65f).Within(0.05f)));
        await AssertAgree(player);
    }

    [Test]
    public async Task TheySlideAlongAWall()
    {
        var moved = new float[2];
        for (var run = 0; run < 2; run++)
        {
            var player = await Start(6, run == 1, x: -4);
            await Server.WaitPost(() =>
            {
                for (var x = -5; x <= 10; x++)
                {
                    Spawn("WallSolid", 0, x, 1);
                }
            });
            await Hold(player, EngineKeyFunctions.MoveUp);
            await Walk(player, EngineKeyFunctions.MoveRight, 60);
            await Hold(player, EngineKeyFunctions.MoveUp, BoundKeyState.Up);
            await RunTicksSync(20);
            await Server.WaitAssertion(() =>
            {
                Assert.That(At(player).Y, Is.EqualTo(0.65f).Within(0.05f));
                moved[run] = X(player);
            });
            await AssertAgree(player);
        }

        // Walls are smooth in 3D, so they keep the speed they walk along it with. Box2D's rub half of it off.
        var free = 4.5f / MathF.Sqrt(2f) * 62f / 30f;
        Assert.That(moved[1], Is.GreaterThan(moved[0]));
        Assert.That(moved[1] + 3.5f, Is.EqualTo(free).Within(0.5f));
    }

    [Test]
    public async Task ADoorLetsThemThrough()
    {
        var player = await Start(6);
        EntityUid door = default;
        await Server.WaitPost(() => door = Spawn("WoodDoor", 0, 3, 0));
        await Walk(player, EngineKeyFunctions.MoveRight, 45);
        await Server.WaitAssertion(() => Assert.That(X(player), Is.LessThan(3f), "It is shut."));

        await Server.WaitPost(() => SEntMan.System<SharedDoorSystem>().StartOpening(door));
        await RunTicksSync(45);
        await Walk(player, EngineKeyFunctions.MoveRight, 45);
        await Server.WaitAssertion(() => Assert.That(X(player), Is.GreaterThan(4f)));
        await AssertAgree(player);
    }

    [Test]
    public async Task CrawlingPassesUnderATable()
    {
        var player = await Start(6, x: 1);
        await Server.WaitPost(() => Spawn("Table", 0, 3, 0));
        await Walk(player, EngineKeyFunctions.MoveRight, 45);
        await Server.WaitAssertion(() => Assert.That(X(player), Is.LessThan(2.8f), "Not standing."));

        await Server.WaitPost(() => KnockDown(player, 60f));
        await RunTicksSync(10);
        await Server.WaitAssertion(() =>
            Assert.That(Worlds.HeightOf((player, SEntMan.GetComponent<ZLPhysicsBody3DComponent>(player))), Is.EqualTo(0.5f)));

        await Hold(player, EngineKeyFunctions.MoveRight);
        var highest = 0f;
        for (var tick = 0; tick < 90; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => highest = MathF.Max(highest, Height(player)));
        }

        await Hold(player, EngineKeyFunctions.MoveRight, BoundKeyState.Up);
        await RunTicksSync(20);
        await Server.WaitAssertion(() => Assert.That(X(player), Is.GreaterThan(4.2f)));
        Assert.That(highest, Is.LessThan(0.1f));
        await AssertAgree(player);
    }

    [Test]
    public async Task ThereIsNoRoomToStandUnderATable()
    {
        var player = await Start(1);
        await Server.WaitPost(() =>
        {
            KnockDown(player, 1f);
            Spawn("Table", 0, 0, 0);
        });
        await RunTicksSync(150);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsDown(player));
            Assert.That(Height(player), Is.EqualTo(0f).Within(0.05f));
        });
    }

    /// <summary>Lying down switches a table's collision off, which must not drop who is on one into it.</summary>
    [Test]
    public async Task KnockedDownOnATableTheyStayAndGetUp()
    {
        var player = await Start(6);
        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, 0, 0);
            Levels.SetZPosition(player, 0.45f);
        });
        await RunTicksSync(60);
        await Server.WaitPost(() => KnockDown(player, 1f));
        var lowest = 9f;
        var wasDown = false;
        for (var tick = 0; tick < 150; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                lowest = MathF.Min(lowest, Height(player));
                wasDown |= IsDown(player);
            });
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(wasDown);
            Assert.That(lowest, Is.EqualTo(TableTop).Within(0.05f));
            Assert.That(IsDown(player), Is.False, "Nothing over them keeps them down.");
            Assert.That(Height(player), Is.EqualTo(TableTop).Within(0.05f));
        });
        await AssertAgree(player);
    }

    [Test]
    public async Task AFallHurtsAsBefore()
    {
        var hurt = new float[2];
        for (var run = 0; run < 2; run++)
        {
            var player = await Start(6, run == 1, level: 1);
            await Server.WaitPost(() => Open(1, 0, 0));
            var down = false;
            for (var tick = 0; tick < 60; tick++)
            {
                await RunTicksSync(1);
                await Server.WaitPost(() => down |= IsDown(player));
            }

            await Server.WaitAssertion(() =>
            {
                Assert.That(LevelOf(player), Is.Zero);
                Assert.That(down);
                hurt[run] = Blunt(player);
            });
        }

        Assert.That(hurt[0], Is.GreaterThan(0f));
        Assert.That(hurt[1], Is.EqualTo(hurt[0]).Within(hurt[0] * 0.1f));
    }

    [TestCase(1)]
    [TestCase(6)]
    public async Task ClimbingATablePutsYouOnIt(int lead)
    {
        var player = await Start(lead);
        EntityUid table = default;
        await Server.WaitPost(() => table = Spawn("Table", 0, 1, 0));
        await RunTicksSync(15);
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(
            new DragDropRequestEvent(SEntMan.GetNetEntity(player), SEntMan.GetNetEntity(table))));

        var seen = new List<Vector3>();
        for (var tick = 0; tick < 120; tick++)
        {
            await RunTicksSync(1);
            await Client.WaitPost(() => seen.Add(ClientAt(player)));
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(Height(player), Is.EqualTo(TableTop).Within(0.05f));
            Assert.That(X(player), Is.EqualTo(1.5f).Within(0.2f));
            Assert.That(SEntMan.GetComponent<ClimbingComponent>(player).IsClimbing, Is.False, "It stands on it, and is not in it.");
            Assert.That(SEntMan.GetComponent<ClimbingComponent>(player).DisabledFixtureMasks, Is.Empty);
        });
        await AssertAgree(player);

        var up = seen.FindIndex(p => p.Z > 0.9f);
        Assert.That(up, Is.GreaterThan(0));
        Assert.That(seen.GetRange(up, seen.Count - up).TrueForAll(p => p.Z > 0.9f), "Once up it stays up.");

        await Walk(player, EngineKeyFunctions.MoveRight, 30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(X(player), Is.GreaterThan(2.5f));
            Assert.That(Height(player), Is.EqualTo(0f).Within(0.05f));
            Assert.That(Blunt(player), Is.Zero);
            Assert.That(IsDown(player), Is.False);
        });
        await AssertAgree(player);
    }

    /// <summary>Somebody at the very middle of it is not moved sideways, which must not leave them climbing for good.</summary>
    [Test]
    public async Task ClimbingWhereYouAreEnds()
    {
        var player = await Start(1);
        await Server.WaitPost(() =>
        {
            var table = Spawn("Table", 0, 0, 0);
            SEntMan.System<ClimbSystem>().Climb(player, player, table);
        });
        await RunTicksSync(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Height(player), Is.EqualTo(TableTop).Within(0.05f));
            Assert.That(SEntMan.GetComponent<ClimbingComponent>(player).IsClimbing, Is.False);
        });
    }

    [Test]
    public async Task ClimbingSomethingLoosePutsYouOnIt()
    {
        var player = await Start(6);
        await Server.WaitPost(() =>
        {
            var box = Spawn("OreBox", 0, 1, 0);
            Assert.That(SEntMan.GetComponent<TransformComponent>(box).Anchored, Is.False);
            SEntMan.System<ClimbSystem>().Climb(player, player, box);
        });
        await RunTicksSync(60);
        await Server.WaitAssertion(() => Assert.That(Height(player), Is.EqualTo(1f).Within(0.05f)));
        await AssertAgree(player);
    }

    /// <summary>Whom the ceiling leaves no room up there climbs as before, and nobody climbs down by climbing.</summary>
    [TestCase(0f, 0f, 0.4f)]
    [TestCase(0f, 0.6f, 0.6f)]
    [TestCase(0.3f, 0f, 0f)]
    public async Task ClimbingPutsYouOnlyWhereYouFit(float boxHeight, float from, float to)
    {
        var player = await Start(1);
        await Server.WaitAssertion(() =>
        {
            var box = Spawn("OreBox", 0, 1, 0, boxHeight);
            Levels.SetZPosition(player, from);
            SEntMan.System<ClimbSystem>().Climb(player, player, box);
            Assert.That(Z(player).LocalPosition, Is.EqualTo(to).Within(0.001f));
        });
    }

    [Test]
    public async Task ClimbingIsAsBeforeWithoutPhysics3D()
    {
        var player = await Start(1, false);
        await Server.WaitPost(() => SEntMan.System<ClimbSystem>().Climb(player, player, Spawn("Table", 0, 1, 0)));
        await RunTicksSync(60);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Height(player), Is.Zero);
            Assert.That(SEntMan.GetComponent<ClimbingComponent>(player).IsClimbing);
        });
    }

    [Test]
    public async Task APersonOnATableCanPull()
    {
        var player = await Start(6, y: 4);
        EntityUid crate = default;
        await Server.WaitPost(() =>
        {
            for (var y = -5; y <= 4; y++)
            {
                Spawn("Table", 0, 0, y);
            }

            Levels.SetZPosition(player, 0.45f);
            crate = Spawn("CrateGeneric", 0, 1, 4);
        });
        await RunTicksSync(40);
        await Server.WaitAssertion(() => Assert.That(SEntMan.System<PullingSystem>().TryStartPull(player, crate)));
        await RunTicksSync(10);

        await Hold(player, EngineKeyFunctions.MoveDown);
        var lowest = 9f;
        var furthest = 0f;
        for (var tick = 0; tick < 60; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                lowest = MathF.Min(lowest, Height(player));
                furthest = MathF.Max(furthest, (Transforms.GetWorldPosition(player) - Transforms.GetWorldPosition(crate)).Length());
            });
        }

        await Hold(player, EngineKeyFunctions.MoveDown, BoundKeyState.Up);
        await RunTicksSync(20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<PullerComponent>(player).Pulling, Is.EqualTo(crate));
            Assert.That(Worlds.OwnsMotion(player));
            Assert.That(Worlds.IsSimulated(crate), Is.False);
            Assert.That(lowest, Is.EqualTo(TableTop).Within(0.05f));
            Assert.That(Height(crate), Is.EqualTo(0f).Within(0.05f));
            Assert.That(At(player).Y, Is.LessThan(1f));
            Assert.That(furthest, Is.LessThan(2f));
        });
        await AssertAgree(player, 0.15f);
    }

    /// <summary>What is pulled holds its puller back as much as before, also along a wall.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task PullingIsAsFastAsBefore(bool wall)
    {
        var moved = new float[2];
        for (var run = 0; run < 2; run++)
        {
            var player = await Start(6, run == 1, x: -3);
            await Server.WaitPost(() =>
            {
                for (var x = -5; x <= 10 && wall; x++)
                {
                    Spawn("WallSolid", 0, x, 1);
                }

                Assert.That(SEntMan.System<PullingSystem>().TryStartPull(player, Spawn("CrateGeneric", 0, -4, 0)));
            });
            await RunTicksSync(10);
            if (wall)
                await Hold(player, EngineKeyFunctions.MoveUp);

            var from = 0f;
            await Server.WaitPost(() => from = X(player));
            await Walk(player, EngineKeyFunctions.MoveRight, 60);
            await Hold(player, EngineKeyFunctions.MoveUp, BoundKeyState.Up);
            await Server.WaitPost(() => moved[run] = X(player) - from);
        }

        TestContext.Out.WriteLine($"PULLED {moved[0]} before, {moved[1]} now");
        Assert.That(moved[0], Is.GreaterThan(1.5f));
        if (wall)
            Assert.That(moved[1], Is.InRange(moved[0], 6.6f), "A smooth wall, but the crate still holds them back.");
        else
            Assert.That(moved[1], Is.EqualTo(moved[0]).Within(moved[0] * 0.05f));
    }

    /// <summary>Who pulls something that will not move gets no further than their arm, also along a wall.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WhatWillNotMoveHoldsItsPuller(bool wall)
    {
        var player = await Start(6);
        EntityUid crate = default;
        await Server.WaitPost(() =>
        {
            for (var x = -5; x <= 10 && wall; x++)
            {
                Spawn("WallSolid", 0, x, 1);
            }

            crate = Spawn("CrateGeneric", 0, -1, 0);
            foreach (var (id, fixture) in SEntMan.GetComponent<FixturesComponent>(crate).Fixtures)
            {
                Physics.SetDensity(crate, id, fixture, 1000000f);
            }

            Assert.That(SEntMan.System<PullingSystem>().TryStartPull(player, crate));
        });
        await RunTicksSync(10);
        if (wall)
            await Hold(player, EngineKeyFunctions.MoveUp);

        await Hold(player, EngineKeyFunctions.MoveRight);
        var furthest = 0f;
        for (var tick = 0; tick < 60; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => furthest = MathF.Max(furthest, X(player) - X(crate)));
        }

        await Hold(player, EngineKeyFunctions.MoveRight, BoundKeyState.Up);
        await Hold(player, EngineKeyFunctions.MoveUp, BoundKeyState.Up);
        await RunTicksSync(20);
        Assert.That(furthest, Is.InRange(1f, 1.5f));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PullingDownAStairKeepsThePull(bool physics3D)
    {
        var player = await Start(6, physics3D, level: 1, y: 2);
        EntityUid crate = default;
        await Server.WaitPost(() =>
        {
            Open(1, 0, 0);
            Spawn("ZLZLevelStairsSteel", 0, 0, 0);
            crate = Spawn("CrateGeneric", 1, 0, 3);
            Assert.That(SEntMan.System<PullingSystem>().TryStartPull(player, crate));
        });
        await RunTicksSync(10);
        await Walk(player, EngineKeyFunctions.MoveDown, 60);
        await RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(player), Is.Zero);
            Assert.That(LevelOf(crate), Is.Zero);
            Assert.That(SEntMan.GetComponent<PullerComponent>(player).Pulling, Is.EqualTo(crate));
            Assert.That(Blunt(player), Is.Zero);
        });
    }

    [Test]
    public async Task BucklingTakesThemOutAndBack()
    {
        var player = await Start(6);
        await Server.WaitPost(() =>
        {
            var chair = Spawn("Chair", 0, 0, 0);
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(player, player, chair));
        });
        await RunTicksSync(15);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(player), Is.False);
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryUnbuckle(player, player));
        });
        await RunTicksSync(15);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(player));
            Assert.That(Height(player), Is.EqualTo(0f).Within(0.05f));
        });
        await Walk(player, EngineKeyFunctions.MoveUp, 20);
        await Server.WaitAssertion(() => Assert.That(At(player).Y, Is.GreaterThan(1.5f)));
        await AssertAgree(player);
    }

    [Test]
    public async Task PeopleDoNotBlockEachOther()
    {
        var moved = new float[2];
        for (var run = 0; run < 2; run++)
        {
            var player = await Start(1, run == 1);
            await Server.WaitPost(() => Spawn("MobHuman", 0, 2, 0));
            await Walk(player, EngineKeyFunctions.MoveRight, 45);
            await Server.WaitPost(() => moved[run] = X(player));
        }

        Assert.That(moved[1], Is.EqualTo(moved[0]).Within(0.3f));
    }
}
