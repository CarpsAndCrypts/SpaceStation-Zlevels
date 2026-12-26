using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.IntegrationTests.Tests.ZL.Physics3D;
using Content.Server.Hands.Systems;
using Content.Shared.Atmos.Components;
using Content.Shared.Gravity;
using Content.Shared.Input;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Movement;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.ZL.Core;

/// <summary>A jetpack in open space beside the levels goes up and down.</summary>
[TestFixture]
public sealed class ZLJetpackLiftTest : ZLPeopleTest
{
    /// <summary>Beside the levels, whose floors end at 11.</summary>
    private const int Space = 16;

    private EntityUid _jetpack;

    private async Task<EntityUid> Fly(int lead = 1, int level = 0, bool on = true, bool physics3D = true, float x = Space)
    {
        var player = await Start(lead, physics3D, level);
        await Server.WaitAssertion(() =>
        {
            Transforms.SetCoordinates(player, new EntityCoordinates(Decks[level].Map, new Vector2(x, 0.5f)));
            _jetpack = SEntMan.SpawnAtPosition("JetpackBlueFilled", SEntMan.GetComponent<TransformComponent>(player).Coordinates);
            Assert.That(SEntMan.System<HandsSystem>().TryPickupAnyHand(player, _jetpack, checkActionBlocker: false));
        });

        // Where they are has been taken in by now, so only the jetpack can change what holds them.
        await RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            if (on)
                SEntMan.System<SharedJetpackSystem>().SetEnabled(_jetpack, true, player);

            Assert.That(SEntMan.HasComponent<JetpackUserComponent>(player), Is.EqualTo(on));
        });
        await RunTicksSync(15);
        return player;
    }

    private float Levels3D(EntityUid player) => LevelOf(player) + Z(player).LocalPosition;

    private async Task<List<float>> Follow(EntityUid player, int ticks)
    {
        var heights = new List<float>();
        for (var tick = 0; tick < ticks; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => heights.Add(Levels3D(player)));
        }

        return heights;
    }

    [Test]
    public async Task HoldingUpRisesALevelAndHoldingDownSinksIt()
    {
        var player = await Fly();
        await Hold(player, ContentKeyFunctions.ZLUp);
        var heights = await Follow(player, 45);
        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
        for (var i = 1; i < heights.Count; i++)
        {
            Assert.That(heights[i] - heights[i - 1], Is.InRange(-0.001f, 1.05f / 30f));
        }

        var first = heights.FindIndex(h => h > 0f);
        Assert.That(heights[first], Is.LessThan(0.5f / 30f), "It gathers speed.");
        Assert.That(heights[^1], Is.InRange(1.1f, 1.5f));
        await RunTicksSync(15);
        await AssertAgree(player);

        await Hold(player, ContentKeyFunctions.ZLDown);
        await RunTicksSync(75);
        await Hold(player, ContentKeyFunctions.ZLDown, BoundKeyState.Up);
        await RunTicksSync(15);
        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(player), Is.Zero);
            Assert.That(Levels3D(player), Is.EqualTo(0f).Within(0.02f), "Under the lowest level there is nothing.");
            Assert.That(SEntMan.HasComponent<JetpackUserComponent>(player));
        });
        await AssertAgree(player);
    }

    [Test]
    public async Task LettingGoStops()
    {
        var player = await Fly();
        await Hold(player, ContentKeyFunctions.ZLUp);
        await RunTicksSync(20);
        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
        await RunTicksSync(16);
        var height = 0f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(MathF.Abs(Z(player).Velocity), Is.LessThan(0.05f));
            height = Levels3D(player);
            Assert.That(height, Is.GreaterThan(0.3f));
        });
        await RunTicksSync(60);
        await Server.WaitAssertion(() => Assert.That(Levels3D(player), Is.EqualTo(height).Within(0.02f)));
    }

    [Test]
    public async Task TheHighestLevelHasATop()
    {
        var player = await Fly(level: 1);
        await Hold(player, ContentKeyFunctions.ZLUp);
        await RunTicksSync(90);
        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
        await Server.WaitAssertion(() => Assert.That(Levels3D(player), Is.EqualTo(1.9f).Within(0.03f)));
    }

    /// <summary>A floor without gravity of its own, since stock lets no jetpack be on over one that has it.</summary>
    [Test]
    public async Task HoldingDownStopsAtTheFloor()
    {
        var player = await Fly(level: 1);
        await Server.WaitPost(() =>
        {
            Deck(1);
            Levels.SetZPosition(player, 0.6f);
        });
        await Hold(player, ContentKeyFunctions.ZLDown);
        await RunTicksSync(60);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Levels3D(player), Is.EqualTo(1f).Within(0.02f));
            Assert.That(Blunt(player), Is.Zero);
        });
        await Hold(player, ContentKeyFunctions.ZLDown, BoundKeyState.Up);
    }

    /// <summary>Nothing pulls there, so without a jetpack the level above would hold them.</summary>
    [Test]
    public async Task ItSinksOntoAFloorWithoutGravityALevelDown()
    {
        var player = await Fly(level: 1);
        await Server.WaitPost(() =>
        {
            Deck(0);
            Levels.RecacheGround((player, Z(player)));
            Assert.That(Z(player).CachedGroundHeight, Is.EqualTo(-1f));

            var jetpacks = SEntMan.System<SharedJetpackSystem>();
            jetpacks.SetEnabled(_jetpack, false, player);
            Assert.That(Z(player).CachedGroundHeight, Is.Zero);
            jetpacks.SetEnabled(_jetpack, true, player);
        });
        await Hold(player, ContentKeyFunctions.ZLDown);
        await RunTicksSync(60);
        await Hold(player, ContentKeyFunctions.ZLDown, BoundKeyState.Up);
        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(player), Is.Zero);
            Assert.That(Z(player).LocalPosition, Is.EqualTo(0f).Within(0.02f));
        });
    }

    [Test]
    public async Task ARoofStopsIt()
    {
        var player = await Fly();
        await Server.WaitPost(() => Deck(1));
        await Hold(player, ContentKeyFunctions.ZLUp);
        await RunTicksSync(60);
        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(player), Is.Zero);
            Assert.That(Z(player).LocalPosition, Is.InRange(0.4f, 1f));
        });
    }

    /// <summary>Some tiles in open space.</summary>
    private void Deck(int level)
    {
        var grid = Maps.CreateGridEntity(Decks[level].Id);
        SEntMan.RemoveComponent<GravityComponent>(grid);
        var tile = Maps.GetTileRef(Decks[level].Grid, Vector2i.Zero).Tile;
        for (var x = -3; x <= 3; x++)
        {
            for (var y = -3; y <= 3; y++)
            {
                Maps.SetTile(grid, new Vector2i(x, y), tile);
            }
        }

        Transforms.SetWorldPosition(grid, new Vector2(Space, 0f));
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task NothingHappensWithoutAJetpackOr3D(bool on, bool physics3D)
    {
        var player = await Fly(on: on, physics3D: physics3D);
        await Hold(player, ContentKeyFunctions.ZLUp);
        var heights = await Follow(player, 30);
        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
        Assert.That(heights, Is.All.EqualTo(0f).Within(0.001f));
    }

    /// <summary>The owner may switch 3D physics in the middle of a round.</summary>
    [Test]
    public async Task Switching3DOffAndOnIsHeeded()
    {
        var player = await Fly();
        await Hold(player, ContentKeyFunctions.ZLUp);
        await RunTicksSync(15);
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, false);
        await RunTicksSync(3);
        var heights = await Follow(player, 20);
        Assert.That(heights.Max() - heights.Min(), Is.LessThan(0.001f));

        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, true);
        await RunTicksSync(3);
        heights = await Follow(player, 15);
        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
        Assert.That(heights[^1] - heights[0], Is.GreaterThan(0.2f));
    }

    [Test]
    public async Task RunningDryStops()
    {
        var player = await Fly();
        await Hold(player, ContentKeyFunctions.ZLUp);
        await RunTicksSync(15);
        await Server.WaitPost(() => SEntMan.GetComponent<GasTankComponent>(_jetpack).Air.Clear());
        await RunTicksSync(12);
        var heights = await Follow(player, 30);
        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<JetpackUserComponent>(player), Is.False);
            Assert.That(Z(player).VelocityRaiseEvent, Is.False);
        });
        Assert.That(heights.Max() - heights.Min(), Is.LessThan(0.001f));
    }

    [Test]
    public async Task WhoIsStunnedDoesNotSteer()
    {
        var player = await Fly();
        await Hold(player, ContentKeyFunctions.ZLUp);
        await RunTicksSync(15);

        // A stun of the stun system has them drop the jetpack too.
        await Server.WaitPost(() => SEntMan.EnsureComponent<StunnedComponent>(player));
        await RunTicksSync(16);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<JetpackUserComponent>(player));
            Assert.That(MathF.Abs(Z(player).Velocity), Is.LessThan(0.05f));
        });
        await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);
    }

    /// <summary>Over the station, where its gravity would pull down who has no jetpack.</summary>
    [Test]
    public async Task ItHoldsUpOverAHoleInTheStation()
    {
        var player = await Fly(level: 1);
        await Server.WaitPost(() =>
        {
            for (var x = 11; x <= 20; x++)
            {
                var grid = Decks[0].Grid;
                Maps.SetTile(grid, new Vector2i(x, 0), Maps.GetTileRef(grid, Vector2i.Zero).Tile);
            }
        });

        // They drift over it.
        await Server.WaitPost(() => Transforms.SetWorldPosition(player, new Vector2(Space + 1f, 0.5f)));
        await RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(Levels.HasGravityBelow((player, Z(player)))));
        var heights = await Follow(player, 60);
        Assert.That(heights, Is.All.EqualTo(1f).Within(0.01f));
        await Server.WaitPost(() => SEntMan.System<SharedJetpackSystem>().SetEnabled(_jetpack, false, player));
        await RunTicksSync(60);
        await Server.WaitAssertion(() => Assert.That(Levels3D(player), Is.EqualTo(0f).Within(0.02f), "Without it they fall."));
    }

    [Test]
    public async Task SpaceWithAJetpackOnDoesNotJump()
    {
        var player = await Fly();
        await Server.WaitAssertion(() =>
        {
            // As in magnetic boots.
            Transforms.SetCoordinates(player, Maps.GridTileToLocal(Decks[0].Grid, Decks[0].Grid.Comp, Vector2i.Zero));
            SEntMan.EnsureComponent<JetpackUserComponent>(player);
        });
        await RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<ZLJumpSystem>().TryJump(player), Is.False);
            SEntMan.RemoveComponent<JetpackUserComponent>(player);
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(SEntMan.System<ZLJumpSystem>().TryJump(player)));
    }

    [Test]
    public async Task ItHoldsNobodyUpWhereTheyHaveWeight()
    {
        var player = await Fly();
        await Server.WaitAssertion(() =>
        {
            Transforms.SetCoordinates(player, Maps.GridTileToLocal(Decks[0].Grid, Decks[0].Grid.Comp, Vector2i.Zero));
            SEntMan.EnsureComponent<JetpackUserComponent>(player);
            Levels.SetZPosition(player, 0.9f);
        });
        await RunTicksSync(8);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<JetpackUserComponent>(player));
            Assert.That(Z(player).Velocity, Is.LessThan(-2f));
        });
    }

    [Test]
    public async Task WhoLeavesTheBodyLetsGo()
    {
        var player = await Fly();
        await Hold(player, ContentKeyFunctions.ZLUp);
        await RunTicksSync(10);
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, null));
        await RunTicksSync(16);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<ZLVerticalInputComponent>(player).Up, Is.False);
            Assert.That(MathF.Abs(Z(player).Velocity), Is.LessThan(0.05f));
        });
    }

    [Test]
    public async Task ItIsPredicted()
    {
        var player = await Fly(6);
        var client = OnClient(player);
        var before = new List<float>();
        var after = new List<float>();
        await Hold(player, ContentKeyFunctions.ZLUp);
        for (var tick = 0; tick < 30; tick++)
        {
            if (tick == 15)
                await Hold(player, ContentKeyFunctions.ZLUp, BoundKeyState.Up);

            await RunTicksSync(1);
            await Client.WaitPost(() => before.Add(CEntMan.GetComponent<ZLZPhysicsComponent>(client).LocalPosition));
            await Server.WaitPost(() => after.Add(Z(player).LocalPosition));
        }

        var foreseen = before.FindIndex(h => h > 0f);
        var later = after.FindIndex(h => h > 0f) - foreseen;
        Assert.That(foreseen, Is.InRange(0, 1), "The client does not wait for the server.");
        Assert.That(later, Is.GreaterThan(3));
        for (var tick = 0; tick + later < 30; tick++)
        {
            Assert.That(before[tick], Is.EqualTo(after[tick + later]).Within(0.05f), $"Tick {tick}");
        }

        await RunTicksSync(15);
        await AssertAgree(player);
    }
}
