using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Gravity;
using Content.Shared.Buckle;
using Content.Shared.Gravity;
using Content.Shared.Input;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.StepTrigger.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Stunnable;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Ledge;
using Content.Shared.ZL.Movement;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>Jumping, by key and by call.</summary>
[TestFixture]
public sealed class ZLJumpTest : ZLPeopleTest
{
    private ZLJumpSystem Jumps => SEntMan.System<ZLJumpSystem>();

    /// <summary>The height on its level after each tick, in levels.</summary>
    private async Task<List<float>> Rise(EntityUid player, int ticks = 40)
    {
        var heights = new List<float>();
        for (var tick = 0; tick < ticks; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => heights.Add(LevelOf(player) + Z(player).LocalPosition));
        }

        return heights;
    }

    /// <summary>Runs right and presses jump when the client has the player there.</summary>
    private async Task RunAndJump(EntityUid player, float at, int ticks = 60, bool walk = false)
    {
        if (walk)
            await Hold(player, EngineKeyFunctions.Walk);

        await Hold(player, EngineKeyFunctions.MoveRight);
        var jumped = false;
        for (var tick = 0; tick < ticks; tick++)
        {
            await RunTicksSync(1);
            var x = 0f;
            await Client.WaitPost(() => x = ClientAt(player).X);
            if (jumped || x < at)
                continue;

            jumped = true;
            await Hold(player, ContentKeyFunctions.ZLUp);
        }

        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
        await Hold(player, EngineKeyFunctions.MoveRight, BoundKeyState.Up);
        await Hold(player, EngineKeyFunctions.Walk, BoundKeyState.Up);
        await RunTicksSync(40);
        Assert.That(jumped);
    }

    /// <summary>A railing across the way, over the far side of its tile.</summary>
    private void Railing(int x)
    {
        Transforms.SetLocalRotation(Spawn("Railing", 0, x, 0), Angle.FromDegrees(90));
    }

    [Test]
    public async Task AJumpRisesHalfALevel()
    {
        var player = await Start(6);
        await Server.WaitAssertion(() => Assert.That(Jumps.TryJump(player)));
        var heights = await Rise(player);

        Assert.That(heights.Max(), Is.InRange(0.47f, 0.5f));
        Assert.That(heights[^1], Is.EqualTo(0f).Within(0.01f));
        Assert.That(heights.FindLastIndex(h => h > 0.02f), Is.InRange(15, 22), "Up and down in two thirds of a second.");
        await Server.WaitAssertion(() =>
        {
            Assert.That(Blunt(player), Is.Zero);
            Assert.That(IsDown(player), Is.False);
        });
        await AssertAgree(player);
    }

    [Test]
    public async Task ARunnerClearsARailing()
    {
        var player = await Start(6, x: -3);
        await Server.WaitPost(() => Railing(1));
        await RunAndJump(player, 0.1f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(X(player), Is.GreaterThan(2.5f));
            Assert.That(Height(player), Is.EqualTo(0f).Within(0.05f));
            Assert.That(IsDown(player), Is.False);
        });
        await AssertAgree(player);
    }

    [Test]
    public async Task ARailingStopsWhoDoesNotJumpOrJumpsTooEarly()
    {
        var player = await Start(6, x: -3);
        await Server.WaitPost(() => Railing(1));
        await RunAndJump(player, 0f, walk: true);
        await Server.WaitAssertion(() => Assert.That(X(player), Is.EqualTo(1.4f).Within(0.06f)));
        await AssertAgree(player);
    }

    [Test]
    public async Task ARunnerLandsOnATable()
    {
        var player = await Start(6, x: -3);
        await Server.WaitPost(() =>
        {
            for (var x = 1; x <= 10; x++)
            {
                Spawn("Table", 0, x, 0);
            }
        });
        await RunAndJump(player, -0.9f, 45);
        await Server.WaitAssertion(() =>
        {
            Assert.That(X(player), Is.GreaterThan(1.5f));
            Assert.That(Height(player), Is.EqualTo(1f).Within(0.05f));
        });
        await AssertAgree(player);
    }

    [Test]
    public async Task AJumpUnderAHoleDoesNotReachTheNextLevel()
    {
        var player = await Start(6);
        await Server.WaitPost(() =>
        {
            Open(1, 0, 0);
            Assert.That(Jumps.TryJump(player));
        });
        var heights = await Rise(player);
        Assert.That(heights.Max(), Is.LessThan(0.51f));
        await Server.WaitAssertion(() => Assert.That(LevelOf(player), Is.Zero));
    }

    /// <summary>The wait a mob gets over an edge holds it up, which must not hold up one that is in the air anyway.</summary>
    [Test]
    public async Task JumpingOverAGapComesDownAgain()
    {
        var player = await Start(6, level: 1, x: -3);
        await OverrideCVar(Side.Server, ZLCVars.LedgeGrace, 1f);
        await Server.WaitPost(() =>
        {
            Open(1, 1, 0);
            Open(1, 2, 0);
        });
        await RunAndJump(player, 0.7f, 45);
        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(player), Is.EqualTo(1));
            Assert.That(X(player), Is.GreaterThan(3f));
            Assert.That(Z(player).LocalPosition, Is.EqualTo(0f).Within(0.02f));
        });
    }

    [Test]
    public async Task AJumpIntoAHoleFalls()
    {
        var player = await Start(6, level: 1, x: 1);
        await OverrideCVar(Side.Server, ZLCVars.LedgeGrace, 1f);
        await Server.WaitPost(() =>
        {
            for (var x = 2; x <= 10; x++)
            {
                Open(1, x, 0);
            }
        });
        await RunAndJump(player, 1.6f, 30);
        await RunTicksSync(60);
        await Server.WaitAssertion(() => Assert.That(LevelOf(player), Is.Zero));
    }

    public enum Hindrance
    {
        None,
        Lying,
        Pulled,
        Buckled,
        Weightless,
        Dead,
        InTheAir,
        Physics3DOff,
        InALocker,
        Stunned,
        HeldUpOverAHole,
    }

    [TestCase(Hindrance.None)]
    [TestCase(Hindrance.Lying)]
    [TestCase(Hindrance.Pulled)]
    [TestCase(Hindrance.Buckled)]
    [TestCase(Hindrance.Weightless)]
    [TestCase(Hindrance.Dead)]
    [TestCase(Hindrance.InTheAir)]
    [TestCase(Hindrance.Physics3DOff)]
    [TestCase(Hindrance.InALocker)]
    [TestCase(Hindrance.Stunned)]
    [TestCase(Hindrance.HeldUpOverAHole)]
    public async Task NoJumpWhen(Hindrance hindrance)
    {
        var player = await Start(
            1,
            hindrance != Hindrance.Physics3DOff,
            level: hindrance == Hindrance.HeldUpOverAHole ? 1 : 0);
        await OverrideCVar(Side.Server, ZLCVars.LedgeGrace, 1f);
        await Server.WaitPost(() =>
        {
            switch (hindrance)
            {
                case Hindrance.Lying:
                    KnockDown(player, 60f);
                    break;
                case Hindrance.Pulled:
                    Assert.That(SEntMan.System<PullingSystem>().TryStartPull(Spawn("MobHuman", 0, 1, 0), player));
                    break;
                case Hindrance.Buckled:
                    Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(player, player, Spawn("Chair", 0, 0, 0)));
                    break;
                case Hindrance.Weightless:
                    var gravity = SEntMan.GetComponent<GravityComponent>(Decks[0].Grid.Owner);
                    gravity.Inherent = false;
                    SEntMan.System<GravitySystem>().RefreshGravity(Decks[0].Grid.Owner, gravity);
                    break;
                case Hindrance.Dead:
                    SEntMan.System<MobStateSystem>().ChangeMobState(player, MobState.Dead);
                    break;
                case Hindrance.InTheAir:
                    Levels.SetZPosition(player, 0.45f);
                    break;
                case Hindrance.InALocker:
                    Assert.That(SEntMan.System<SharedEntityStorageSystem>().Insert(player, Spawn("LockerSteel", 0, 1, 0)));
                    break;
                case Hindrance.Stunned:
                    Assert.That(SEntMan.System<SharedStunSystem>().TryAddStunDuration(player, TimeSpan.FromSeconds(60)));
                    break;
                case Hindrance.HeldUpOverAHole:
                    Open(1, 1, 0);
                    Transforms.SetWorldPosition(player, Transforms.GetWorldPosition(player) + Vector2.UnitX);
                    break;
            }
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ZLLedgeGraceComponent>(player), Is.EqualTo(hindrance == Hindrance.HeldUpOverAHole));
            Assert.That(Jumps.TryJump(player), Is.EqualTo(hindrance == Hindrance.None));
        });
    }

    [Test]
    public async Task ThereIsAWaitBetweenJumps()
    {
        var player = await Start(1);
        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, 0, 0);
            Levels.SetZPosition(player, 0.42f);
        });
        await RunTicksSync(40);

        // Under the ceiling a jump off a table is over before the wait is.
        await Server.WaitAssertion(() => Assert.That(Jumps.TryJump(player)));
        await RunTicksSync(12);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Height(player), Is.EqualTo(1f).Within(0.05f), "It is back on the table.");
            Assert.That(Jumps.TryJump(player), Is.False);
        });
        await RunTicksSync(6);
        await Server.WaitAssertion(() => Assert.That(Jumps.TryJump(player)));
    }

    [Test]
    public async Task JumpingOverSoapDoesNotSlip()
    {
        var player = await Start(6, x: -4);
        await Server.WaitPost(() => Spawn("Soap", 0, 1, 0));
        await RunAndJump(player, 0.1f, 45);
        await Server.WaitAssertion(() =>
        {
            Assert.That(X(player), Is.GreaterThan(2.5f));
            Assert.That(IsDown(player), Is.False);
        });
    }

    [Test]
    public async Task LandingOnSoapSlips()
    {
        var player = await Start(6, x: -4);
        await Server.WaitPost(() =>
        {
            for (var x = 0; x < 8; x++)
            {
                Spawn("Soap", 0, x, 0);
            }
        });

        var slipped = false;
        await Hold(player, EngineKeyFunctions.MoveRight);
        var jumped = false;
        for (var tick = 0; tick < 60; tick++)
        {
            await RunTicksSync(1);
            var x = 0f;
            await Client.WaitPost(() => x = ClientAt(player).X);
            if (!jumped && x > -0.8f)
            {
                jumped = true;
                await Hold(player, ContentKeyFunctions.ZLUp);
            }

            await Server.WaitPost(() =>
            {
                if (!slipped && IsDown(player))
                {
                    slipped = true;
                    Assert.That(X(player), Is.GreaterThan(0.8f), "Not before it landed.");
                }
            });
        }

        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
        await Hold(player, EngineKeyFunctions.MoveRight, BoundKeyState.Up);
        await RunTicksSync(5);
        Assert.That(slipped);
    }

    /// <summary>What lies flat on the floor is met on landing, and not on the way over.</summary>
    [TestCase("FloorLavaEntity")]
    [TestCase("FloorChasmEntity")]
    [TestCase("LandMineModular")]
    public async Task LandingOnATrapSetsItOff(string id)
    {
        var player = await Start(1);
        EntityUid trap = default;
        await Server.WaitPost(() =>
        {
            Assert.That(Jumps.TryJump(player));
        });
        await RunTicksSync(4);
        await Server.WaitPost(() => trap = Spawn(id, 0, 0, 0));
        for (var tick = 0; tick < 9; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                Assert.That(Z(player).LocalPosition, Is.GreaterThan(0f));
                Assert.That(SEntMan.GetComponent<StepTriggerComponent>(trap).CurrentlySteppedOn, Is.Empty);
            });
        }

        var steppedOn = false;
        for (var tick = 0; tick < 25 && !steppedOn; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => steppedOn = !SEntMan.TryGetComponent(trap, out StepTriggerComponent step) || step.CurrentlySteppedOn.Count > 0);
        }

        Assert.That(steppedOn);
    }

    /// <summary>The far side of a jump by shuttle is not a level, and neither is what lies between.</summary>
    [Test]
    public async Task WhoIsInTheAirWhenTheirShipLeavesTheLevelsComesDown()
    {
        var player = await Start(6);
        await Server.WaitAssertion(() => Assert.That(Jumps.TryJump(player)));
        await RunTicksSync(8);
        await Server.WaitPost(() =>
        {
            Assert.That(Z(player).LocalPosition, Is.GreaterThan(0.3f));
            var map = Maps.CreateMap();
            Transforms.SetCoordinates(Decks[0].Grid.Owner, new EntityCoordinates(map, Vector2.Zero));
        });
        await RunTicksSync(5);
        var before = 0f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Z(player).LocalPosition, Is.Zero);
            Assert.That(Z(player).Velocity, Is.Zero);
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(player).BodyStatus, Is.EqualTo(BodyStatus.OnGround));
            before = X(player);
        });
        await Walk(player, EngineKeyFunctions.MoveRight, 20);
        await Server.WaitAssertion(() => Assert.That(X(player), Is.GreaterThan(before + 1f), "They can walk."));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<ZLZPhysicsComponent>(OnClient(player)).LocalPosition, Is.Zero));
    }

    [Test]
    public async Task TheJumpIsPredicted()
    {
        var player = await Start(6);
        var client = OnClient(player);
        var before = new List<float>();
        var after = new List<float>();
        var sounds = new HashSet<EntityUid>();
        var lead = 0;
        await Client.WaitPost(() => lead = (int) Client.Timing.CurTick.Value - (int) Server.Timing.CurTick.Value - 1);
        await Hold(player, ContentKeyFunctions.ZLUp);
        for (var tick = 0; tick < 50; tick++)
        {
            await RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                before.Add(CEntMan.GetComponent<ZLZPhysicsComponent>(client).LocalPosition);
                var query = CEntMan.EntityQueryEnumerator<AudioComponent>();
                while (query.MoveNext(out var uid, out var audio))
                {
                    if (audio.FileName == "/Audio/Weapons/punchmiss.ogg")
                        sounds.Add(uid);
                }
            });
            await Server.WaitPost(() => after.Add(Z(player).LocalPosition));
        }

        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
        await RunTicksSync(5);

        var foreseen = before.FindIndex(h => h > 0f);
        var later = after.FindIndex(h => h > 0f) - foreseen;
        Assert.That(foreseen, Is.InRange(0, 1), "The client does not wait for the server.");
        Assert.That(later, Is.EqualTo(lead).Within(1));
        for (var tick = 0; tick + later < 50; tick++)
        {
            Assert.That(before[tick], Is.EqualTo(after[tick + later]).Within(0.05f), $"Tick {tick}");
        }

        Assert.That(sounds, Has.Count.EqualTo(1));
    }
}
