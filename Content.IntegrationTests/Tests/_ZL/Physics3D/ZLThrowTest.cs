using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Gravity;
using Content.Server.Hands.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.Gravity;
using Content.Shared.Standing;
using Content.Shared.Throwing;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Throwing;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>What is thrown flies in an arc.</summary>
[TestFixture]
public sealed class ZLThrowTest : ZLPhysics3DLevelsTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    private const string Item = "Crowbar";

    /// <summary>Somebody at a tile throws a crowbar from their hand so that it stops this far to the right.</summary>
    private (EntityUid Thrower, EntityUid Item) Throw(int x, float distance, int level = 0, float height = 0f)
    {
        var thrower = Spawn("MobHuman", level, x, 0, height);
        return (thrower, ThrowFrom(thrower, distance));
    }

    private EntityUid ThrowFrom(EntityUid thrower, float distance)
    {
        var hands = SEntMan.System<HandsSystem>();
        var item = SEntMan.SpawnAtPosition(Item, SEntMan.GetComponent<TransformComponent>(thrower).Coordinates);
        SEntMan.AddComponent<ZLTestThrowComponent>(item);
        SEntMan.AddComponent<ZLTestFallComponent>(item);
        Assert.That(hands.TryPickupAnyHand(thrower, item, checkActionBlocker: false));
        var target = SEntMan.GetComponent<TransformComponent>(thrower).Coordinates.Offset(new Vector2(distance, 0f));
        Assert.That(hands.ThrowHeldItem(thrower, target));
        return item;
    }

    private ZLTestThrowComponent Record(EntityUid uid) => SEntMan.GetComponent<ZLTestThrowComponent>(uid);

    /// <summary>Its height after each tick, in levels over the lower floor.</summary>
    private async Task<List<float>> Follow(EntityUid item, int ticks = 60)
    {
        var heights = new List<float>();
        for (var tick = 0; tick < ticks; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => heights.Add(LevelOf(item) + Z(item).LocalPosition));
        }

        return heights;
    }

    [TestCase(3)]
    [TestCase(6)]
    [TestCase(10)]
    public async Task AThrowLandsWhereStockLandsIt(int distance)
    {
        await Start();
        var ends = new List<(float X, uint Ticks)>();
        foreach (var on in new[] { false, true })
        {
            await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, on);
            await RunTicksSync(5);
            EntityUid item = default, thrower = default;
            uint start = 0;
            await Server.WaitPost(() =>
            {
                start = Server.Timing.CurTick.Value;
                (thrower, item) = Throw(-4, distance);
            });
            await RunTicksSync(90);
            await Server.WaitAssertion(() =>
            {
                Assert.That(Record(item).Landings, Has.Count.EqualTo(1));
                Assert.That(Log(item).Hits, Is.Empty);
                Assert.That(Z(item).LocalPosition, Is.EqualTo(0f).Within(0.001f));
                Assert.That(SEntMan.HasComponent<ZLThrowArcComponent>(item), Is.False);
                ends.Add((X(item), Record(item).Landings[0] - start));
                SEntMan.DeleteEntity(item);
                SEntMan.DeleteEntity(thrower);
            });
        }

        Assert.That(ends[1].X, Is.EqualTo(ends[0].X).Within(0.3f));
        Assert.That((int) ends[1].Ticks - (int) ends[0].Ticks, Is.InRange(-2, 2));
    }

    /// <summary>Who is told of it, for the logs, also when it comes down off something they stand on.</summary>
    [TestCase(0f)]
    [TestCase(0.4f)]
    public async Task WhatLandsKnowsWhoThrewIt(float height)
    {
        await Start();
        EntityUid thrower = default, item = default;
        await Server.WaitPost(() =>
        {
            if (height > 0f)
                Spawn("Table", 0, -4, 0);

            (thrower, item) = Throw(-4, 5f, height: height);
        });
        await RunTicksSync(90);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Z(item).LocalPosition, Is.EqualTo(0f).Within(0.001f));
            Assert.That(Record(item).Users, Is.EqualTo(new EntityUid?[] { thrower }));
        });
    }

    /// <summary>In the hold of a ship that leaves the levels.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WhatIsInTheAirWhenItsShipLeavesTheLevelsLands(bool throwIsOver)
    {
        await Start();
        EntityUid item = default;
        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, -4, 0);
            (_, item) = Throw(-4, 5f, height: 0.4f);
        });
        await RunTicksSync(5);
        var falling = false;
        for (var tick = 0; tick < 90 && throwIsOver && !falling; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => falling = SEntMan.TryGetComponent(item, out ZLThrowArcComponent arc) && arc.Falling);
        }

        Assert.That(falling, Is.EqualTo(throwIsOver));
        await Server.WaitPost(() => Transforms.SetCoordinates(Decks[0].Grid.Owner, new EntityCoordinates(Maps.CreateMap(), Vector2.Zero)));
        await RunTicksSync(60);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Z(item).LocalPosition, Is.Zero);
            Assert.That(Record(item).Landings, Has.Count.EqualTo(1));
            Assert.That(SEntMan.HasComponent<ZLThrowArcComponent>(item), Is.False);
        });
    }

    [TestCase(3)]
    [TestCase(10)]
    public async Task AThrowRisesNoMoreThanItShould(int distance)
    {
        await Start();
        EntityUid item = default;
        await Server.WaitPost(() => (_, item) = Throw(-4, distance));
        var heights = await Follow(item);
        Assert.That(heights.Max(), Is.InRange(0.41f, 0.7f));
        Assert.That(heights[0], Is.GreaterThan(0.4f), "It leaves the hand.");
        await Server.WaitAssertion(() => Assert.That(Log(item).Ceilings, Is.Zero));
    }

    [Test]
    public async Task AThrowGoesOverACrateAndHitsTheOneBehind()
    {
        await Start();
        EntityUid item = default, target = default;
        await Server.WaitPost(() =>
        {
            Spawn("CrateGeneric", 0, -1, 0);
            target = Spawn("MobHuman", 0, 2, 0);
            (_, item) = Throw(-4, 7f);
        });
        await RunTicksSync(60);
        await Server.WaitAssertion(() => Assert.That(Record(item).Hits, Is.EqualTo(new[] { target })));
    }

    /// <summary>At somebody standing where the cursor is, and a little past them.</summary>
    [Test]
    public async Task AThrowAtSomebodyHitsWhenStockHits(
        [Values(2, 4, 6, 9)] int distance,
        [Values(0f, 0.5f, 1f)] float past)
    {
        await Start();
        var hits = new List<bool>();
        foreach (var on in new[] { false, true })
        {
            await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, on);
            await RunTicksSync(5);
            EntityUid item = default, thrower = default, target = default;
            await Server.WaitPost(() =>
            {
                target = Spawn("MobHuman", 0, -4 + distance, 0);
                (thrower, item) = Throw(-4, distance + past);
            });
            await RunTicksSync(60);
            await Server.WaitPost(() =>
            {
                hits.Add(Record(item).Hits.Contains(target));
                SEntMan.DeleteEntity(item);
                SEntMan.DeleteEntity(thrower);
                SEntMan.DeleteEntity(target);
            });
        }

        Assert.That(hits[1], Is.EqualTo(hits[0]));
    }

    /// <summary>As stock has it: nobody ducks under a throw by standing there.</summary>
    [TestCase(-3)]
    [TestCase(-1)]
    [TestCase(1)]
    [TestCase(3)]
    public async Task SomebodyInTheWayIsHit(int x)
    {
        await Start();
        EntityUid item = default, target = default;
        await Server.WaitPost(() =>
        {
            target = Spawn("MobHuman", 0, x, 0);
            (_, item) = Throw(-4, 9f);
        });
        await RunTicksSync(60);
        await Server.WaitAssertion(() => Assert.That(Record(item).Hits, Does.Contain(target)));
    }

    [Test]
    public async Task SomebodyLyingInTheWayIsNot()
    {
        await Start();
        EntityUid item = default;
        await Server.WaitPost(() =>
        {
            var target = Spawn("MobHuman", 0, 0, 0);
            SEntMan.System<StandingStateSystem>().Down(target, force: true);
            (_, item) = Throw(-4, 9f);
        });
        await RunTicksSync(60);
        await Server.WaitAssertion(() => Assert.That(Record(item).Hits, Is.Empty));
    }

    [Test]
    public async Task AThrowAtSomebodyOnATableHitsThem()
    {
        await Start();
        EntityUid item = default, target = default;
        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, 1, 0);
            target = Spawn("MobHuman", 0, 1, 0, 0.42f);
        });
        await RunTicksSync(30);
        await Server.WaitPost(() =>
        {
            Assert.That(Height(target), Is.EqualTo(1f).Within(0.05f));
            (_, item) = Throw(-4, 6f);
        });
        await RunTicksSync(60);
        await Server.WaitAssertion(() => Assert.That(Record(item).Hits, Does.Contain(target)));
    }

    [Test]
    public async Task AThrowFromATableFallsFurther()
    {
        await Start();
        var ends = new List<(float X, uint Ticks)>();
        foreach (var table in new[] { false, true })
        {
            EntityUid item = default, thrower = default;
            uint start = 0;
            await Server.WaitPost(() =>
            {
                if (table)
                    Spawn("Table", 0, -4, 0);

                thrower = Spawn("MobHuman", 0, -4, 0, table ? 0.42f : 0f);
            });
            await RunTicksSync(30);
            await Server.WaitPost(() =>
            {
                start = Server.Timing.CurTick.Value;
                item = ThrowFrom(thrower, 6f);
            });
            await RunTicksSync(90);
            await Server.WaitAssertion(() =>
            {
                Assert.That(Record(item).Landings, Has.Count.EqualTo(1));
                Assert.That(Record(item).Heights[0], Is.LessThan(0.06f), "It lands on the floor, not in the air.");
                Assert.That(Log(item).Ceilings, Is.Zero);
                ends.Add((X(item), Record(item).Landings[0] - start));
                SEntMan.DeleteEntity(item);
                SEntMan.DeleteEntity(thrower);
            });
        }

        Assert.That(ends[1].X, Is.GreaterThan(ends[0].X + 0.2f));
        Assert.That(ends[1].Ticks, Is.GreaterThanOrEqualTo(ends[0].Ticks + 2));
    }

    [Test]
    public async Task AThrowOverAHoleFallsThrough()
    {
        await Start();
        EntityUid item = default;
        await Server.WaitPost(() =>
        {
            for (var x = 0; x <= 4; x++)
            {
                Open(1, x, 0);
            }

            (_, item) = Throw(-4, 6f, level: 1);
        });
        await RunTicksSync(120);
        await Server.WaitAssertion(() =>
        {
            Assert.That(LevelOf(item), Is.Zero);
            Assert.That(Record(item).Landings, Has.Count.EqualTo(1));
            Assert.That(Log(item).Hits, Has.Count.EqualTo(1));
            Assert.That(Z(item).LocalPosition, Is.EqualTo(0f).Within(0.001f));
        });
    }

    [Test]
    public async Task AThrowWithoutGravityFliesLevel()
    {
        await Start(gravity: false);
        EntityUid item = default;
        await Server.WaitPost(() => (_, item) = Throw(-4, 6f));
        var heights = await Follow(item, 30);
        Assert.That(heights, Is.All.EqualTo(0f).Within(0.001f));
        await Server.WaitAssertion(() => Assert.That(X(item), Is.GreaterThan(1f)));
    }

    [Test]
    public async Task Without3DAThrowFliesLevel()
    {
        await Start(physics3D: false);
        EntityUid item = default;
        await Server.WaitPost(() => (_, item) = Throw(-4, 6f));
        var heights = await Follow(item, 30);
        Assert.That(heights, Is.All.EqualTo(0f).Within(0.001f));
    }

    [Test]
    public async Task AThrownPersonLandsUnhurt()
    {
        await Start();
        EntityUid person = default;
        await Server.WaitPost(() =>
        {
            person = Spawn("MobHuman", 0, -4, 0);
            SEntMan.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(person);
            SEntMan.AddComponent<ZLTestThrowComponent>(person);
            SEntMan.AddComponent<ZLTestFallComponent>(person);
            SEntMan.System<ThrowingSystem>().TryThrow(person, new Vector2(5f, 0f), 8f, person);
        });
        var heights = await Follow(person, 60);
        Assert.That(heights.Max(), Is.InRange(0.1f, 0.31f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(X(person), Is.GreaterThan(0.5f));
            Assert.That(Record(person).Landings, Has.Count.EqualTo(1));
            Assert.That(Log(person).Hits, Is.Empty);
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(person), Is.False);
            Assert.That(SEntMan.System<DamageableSystem>().GetTotalDamage(person).Float(), Is.Zero);
        });
    }

    /// <summary>A mouse is an item as well, but nobody has it in their hand when it leaps.</summary>
    [Test]
    public async Task ALeapingMouseStartsAtTheFloor()
    {
        await Start();
        EntityUid mouse = default;
        await Server.WaitPost(() =>
        {
            mouse = Spawn("MobMouse", 0, -4, 0);
            SEntMan.System<ThrowingSystem>().TryThrow(mouse, new Vector2(4f, 0f), 8f, mouse);
        });
        var heights = await Follow(mouse, 30);
        Assert.That(heights.Max(), Is.InRange(0.1f, 0.31f));
    }

    [Test]
    public async Task ASpentCasingFliesLevel()
    {
        await Start();
        EntityUid item = default;
        await Server.WaitPost(() =>
        {
            item = Spawn(Item, 0, 0, 0);
            SEntMan.System<ThrowingSystem>().TryThrow(item, new Vector2(0.01f, 0f), 5f);
        });
        Assert.That(await Follow(item, 20), Is.All.EqualTo(0f).Within(0.001f));
    }

    [Test]
    public async Task GravityLostInFlightLeavesItLevelAtTheEnd()
    {
        await Start();
        EntityUid item = default;
        await Server.WaitPost(() => (_, item) = Throw(-4, 10f));
        await RunTicksSync(5);
        await Server.WaitPost(() =>
        {
            var gravity = SEntMan.GetComponent<GravityComponent>(Decks[0].Grid.Owner);
            gravity.Inherent = false;
            SEntMan.System<GravitySystem>().RefreshGravity(Decks[0].Grid.Owner, gravity);
        });
        var heights = await Follow(item, 40);
        Assert.That(heights[^1], Is.EqualTo(heights[^15]).Within(0.001f));
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<ZLThrowArcComponent>(item), Is.False));
    }

    [Test]
    public async Task ThrownAgainInTheAirItStillLandsOnce()
    {
        await Start();
        EntityUid item = default;
        await Server.WaitPost(() => (_, item) = Throw(-4, 10f));
        await RunTicksSync(8);
        await Server.WaitPost(() => SEntMan.System<ThrowingSystem>().TryThrow(item, new Vector2(-3f, 0f), 10f));
        await RunTicksSync(90);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Record(item).Landings, Has.Count.EqualTo(1));
            Assert.That(Z(item).LocalPosition, Is.EqualTo(0f).Within(0.001f));
        });
    }

    /// <summary>Caught in the air, it is not in the air any more, and nothing lands when it is next put down.</summary>
    [Test]
    public async Task WhatIsPickedUpInTheAirStopsFlying()
    {
        await Start();
        EntityUid item = default;
        await Server.WaitPost(() => (_, item) = Throw(-4, 10f));
        await RunTicksSync(8);
        await Server.WaitPost(() =>
        {
            Assert.That(SEntMan.HasComponent<ZLThrowArcComponent>(item));
            var other = Spawn("MobHuman", 0, 5, 0);
            Assert.That(SEntMan.System<HandsSystem>().TryPickupAnyHand(other, item, checkActionBlocker: false));
        });
        await RunTicksSync(60);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ZLThrowArcComponent>(item), Is.False);
            Assert.That(Z(item).VelocityRaiseEvent, Is.False);
            Assert.That(Record(item).Landings, Is.Empty);
        });
    }
}

[RegisterComponent]
public sealed partial class ZLTestThrowComponent : Component
{
    /// <summary>The tick of each landing, and how high it was then.</summary>
    public readonly List<uint> Landings = new();
    public readonly List<float> Heights = new();
    public readonly List<EntityUid?> Users = new();
    public readonly List<EntityUid> Hits = new();
}

public sealed partial class ZLTestThrowSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ZLTestThrowComponent, LandEvent>(OnLand);
        SubscribeLocalEvent<ZLTestThrowComponent, ThrowDoHitEvent>(OnHit);
    }

    private void OnLand(Entity<ZLTestThrowComponent> ent, ref LandEvent args)
    {
        ent.Comp.Landings.Add(_timing.CurTick.Value);
        ent.Comp.Users.Add(args.User);
        ent.Comp.Heights.Add(Comp<ZLZPhysicsComponent>(ent).LocalPosition);
    }

    private void OnHit(Entity<ZLTestThrowComponent> ent, ref ThrowDoHitEvent args) => ent.Comp.Hits.Add(args.Target);
}
