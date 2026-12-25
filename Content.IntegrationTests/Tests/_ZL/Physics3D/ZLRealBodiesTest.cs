using System;
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>The game's own items, crates and seats as 3D bodies.</summary>
[TestFixture]
public sealed class ZLRealBodiesTest : ZLPhysics3DLevelsTest
{
    private const string Crate = "CrateGeneric";
    private const string Locker = "LockerSteel";
    private const string Item = "Crowbar";
    private const string Seat = "ChairOfficeLight";

    public override PoolSettings PoolSettings => new() { Connected = false };

    [TestCase(Crate)]
    [TestCase(Locker)]
    [TestCase(Item)]
    [TestCase(Seat)]
    public async Task ItFallsALevelAndLands(string id)
    {
        await Start();
        EntityUid body = default;
        var simulated = false;
        await Server.WaitPost(() =>
        {
            Open(1, 0, 0);
            body = Spawn(id, 1, 0, 0, 0.1f);
        });

        for (var tick = 0; tick < 90; tick++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => simulated |= Worlds.OwnsMotion(body));
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(simulated, "BEPU moved it.");
            Assert.That(LevelOf(body), Is.Zero);
            Assert.That(Height(body), Is.EqualTo(0f).Within(0.05f));
        });
    }

    [TestCase(Crate, 1f)]
    [TestCase(Locker, 2f)]
    public async Task ACrateRestsOnTopOfIt(string id, float top)
    {
        await Start();
        EntityUid upper = default;
        await Server.WaitPost(() =>
        {
            Open(1, 0, 0);
            Spawn(id, 0, 0, 0);
            upper = Spawn(Crate, 1, 0, 0, 0.1f);
        });
        await RunTicksSync(150);

        await Server.WaitAssertion(() => Assert.That(Height(upper), Is.EqualTo(top).Within(0.06f)));
    }

    /// <summary>Bolted down a thing is as high as it is loose, but what reaches the ceiling still does.</summary>
    [TestCase(Locker, false, 2f)]
    [TestCase(Locker, true, 2f)]
    [TestCase(Crate, false, 1f)]
    [TestCase("FirelockFrame", true, 2.5f)]
    public async Task ThingsAreAsHighAsTheyShouldBe(string id, bool anchored, float height)
    {
        await Start();
        await Server.WaitAssertion(() =>
        {
            var low = Spawn(id, 0, 0, 0);
            var xform = SEntMan.GetComponent<TransformComponent>(low);
            if (anchored && !xform.Anchored)
                Transforms.AnchorEntity(low);
            else if (!anchored && xform.Anchored)
                Transforms.Unanchor(low);

            Assert.That(xform.Anchored, Is.EqualTo(anchored));

            // Just over and just under where the top should be.
            var probe = Spawn(Item, 0, 0, 0);
            Levels.SetZPosition(probe, (height + 0.01f) / ZLPhysics3DSystem.LevelHeight);
            Assert.That(Worlds.HeightsOverlap(probe, low), Is.False, "Just over it.");
            Levels.SetZPosition(probe, (height - 0.15f) / ZLPhysics3DSystem.LevelHeight);
            Assert.That(Worlds.HeightsOverlap(probe, low), "Just under its top.");
        });
    }

    /// <summary>Lockers, canisters and chairs that are bolted down are walls to what is loose.</summary>
    [Test]
    public async Task WhatIsAnchoredIsNoBody()
    {
        await Start();
        EntityUid locker = default, crate = default;
        await Server.WaitPost(() =>
        {
            locker = Spawn(Locker, 0, 2, 0);
            Assert.That(Transforms.AnchorEntity(locker));
            crate = Spawn(Crate, 0, 0, 0);
        });
        for (var i = 0; i < 60; i++)
        {
            await Server.WaitPost(() => Physics.SetLinearVelocity(crate, new Vector2(3f, 0f)));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(locker), Is.False);
            Assert.That(X(locker) - X(crate), Is.EqualTo(0.25f + 0.4f).Within(0.05f));
            Transforms.Unanchor(locker);
        });
        for (var i = 0; i < 30; i++)
        {
            await Server.WaitPost(() => Physics.SetLinearVelocity(crate, new Vector2(3f, 0f)));
            await RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(locker));
            Assert.That(X(locker), Is.GreaterThan(2.6f), "Loose, it is pushed along.");
        });
    }

    [Test]
    public async Task ARestingItemIsNotSimulated()
    {
        await Start();
        EntityUid item = default;
        await Server.WaitPost(() => item = Spawn(Item, 0, 0, 0));
        await RunTicksSync(300);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(item), Is.False);
            Physics.SetLinearVelocity(item, new Vector2(4f, 0f));
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() => Assert.That(Worlds.OwnsMotion(item)));
        await RunTicksSync(300);
        await Server.WaitAssertion(() => Assert.That(Worlds.IsSimulated(item), Is.False));
    }

    [Test]
    public async Task AnItemOnATableLiesAtFloorHeight()
    {
        await Start();
        EntityUid item = default;
        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, 0, 0);
            item = Spawn(Item, 0, 0, 0);
            Physics.SetLinearVelocity(item, new Vector2(1f, 0f));
        });
        await RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Height(item), Is.Zero);
            Assert.That(X(item), Is.GreaterThan(0.55f), "The table does not hold it.");
        });
    }

    [TestCase(Crate)]
    [TestCase(Item)]
    [TestCase(Seat)]
    public async Task ItSlidesAsFarAsBefore(string id)
    {
        var moved = new float[2];
        for (var run = 0; run < 2; run++)
        {
            await Start(physics3D: run == 1);
            EntityUid body = default;
            await Server.WaitPost(() => body = Spawn(id, 0, 0, 0));
            await RunTicksSync(20);
            await Server.WaitPost(() => Physics.SetLinearVelocity(body, new Vector2(8f, 0f)));
            await RunTicksSync(90);
            await Server.WaitPost(() => moved[run] = X(body) - 0.5f);
        }

        Assert.That(moved[0], Is.GreaterThan(0.15f));
        Assert.That(moved[1], Is.EqualTo(moved[0]).Within(0.1f));
    }

    /// <summary>Without a mass of its own a body has the one its fixtures give it.</summary>
    [Test]
    public async Task ItWeighsWhatItsFixturesSay()
    {
        await Start();
        await Server.WaitAssertion(() =>
        {
            var crate = Spawn(Crate, 0, 0, 0);
            var body = SEntMan.GetComponent<ZLPhysicsBody3DComponent>(crate);
            Assert.That(body.Mass, Is.Null);
            Assert.That(Worlds.MassOf((crate, body)), Is.EqualTo(SEntMan.GetComponent<PhysicsComponent>(crate).Mass));
            body.Mass = 7f;
            Assert.That(Worlds.MassOf((crate, body)), Is.EqualTo(7f));
        });
    }

    /// <summary>Both sides have it from the prototype, so a station full of items costs nothing to send.</summary>
    [Test]
    public async Task TheComponentIsNotSent()
    {
        await Start();
        await Server.WaitAssertion(() =>
        {
            var item = Spawn(Item, 0, 0, 0);
            Assert.That(SEntMan.HasComponent<ZLPhysicsBody3DComponent>(item));
            var serializer = Server.ResolveDependency<Robust.Shared.Serialization.IRobustSerializer>();
            Assert.That(ZLStateSize.Measure(SEntMan, serializer, item).ByComponent.Keys, Has.None.EqualTo("ZLPhysicsBody3D"));
        });
    }
}
