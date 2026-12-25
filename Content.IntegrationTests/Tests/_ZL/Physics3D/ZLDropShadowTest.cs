using System.Collections.Generic;
using System.Numerics;
using Content.Client.ZL.Shadows;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Ghost.Components;
using Content.Shared.Stealth.Components;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Shuttles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>Where the shadows of raised bodies fall. Nothing has gravity here, so what is put in the air stays there.</summary>
[TestFixture]
public sealed class ZLDropShadowTest : ZLPhysics3DLevelsTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    /// <summary>Puts something in the air and has the client draw it.</summary>
    private async Task<List<ZLDropShadow>> ShadowsOf(int level, float height, string id = "ZLPhysics3DTestCrate", System.Action<EntityUid> then = null)
    {
        await Server.WaitPost(() =>
        {
            var uid = Spawn(id, level, 0, 0, height);
            then?.Invoke(uid);
        });
        await RunTicksSync(10);
        return await Shadows();
    }

    private async Task<List<ZLDropShadow>> Shadows()
    {
        var shadows = new List<ZLDropShadow>();
        await Client.WaitPost(() =>
        {
            for (var i = 0; i < 30; i++)
            {
                CEntMan.FrameUpdate(1f / 60f);
            }

            shadows.AddRange(CEntMan.System<ZLDropShadowSystem>().Shadows);
        });
        return shadows;
    }

    private async Task StartWithViewer(int level = 0)
    {
        await Start(gravity: false);
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, Spawn("MobHuman", level, -3, 0)));
        await RunUntilSynced();
    }

    [Test]
    public async Task ACrateInTheAirHasAShadowOnItsFloor()
    {
        await StartWithViewer();
        var shadows = await ShadowsOf(0, 0.5f);

        Assert.That(shadows, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(shadows[0].Map, Is.EqualTo(Decks[0].Id));
            Assert.That(shadows[0].Position, Is.EqualTo(new Vector2(0.5f, 0.5f)));
            Assert.That(shadows[0].SurfaceHeight, Is.Zero);
            Assert.That(shadows[0].Radius, Is.EqualTo(0.35f).Within(0.02f));
            Assert.That(shadows[0].Opacity, Is.EqualTo(0.275f).Within(0.01f), "Half way from 0.4 to 0.15.");
        });
    }

    [Test]
    public async Task ACrateOnTheFloorHasNone()
    {
        await StartWithViewer();
        Assert.That(await ShadowsOf(0, 0f), Is.Empty);
    }

    [TestCase(0.4f, 0)]
    [TestCase(0.7f, 1)]
    public async Task ATableIsSomethingToStandOn(float height, int count)
    {
        await StartWithViewer();
        await Server.WaitPost(() => Spawn("Table", 0, 0, 0));
        var shadows = await ShadowsOf(0, height);

        Assert.That(shadows, Has.Count.EqualTo(count));
        if (count == 1)
            Assert.That(shadows[0].SurfaceHeight, Is.EqualTo(0.4f).Within(0.01f));
    }

    [Test]
    public async Task ACrateOverAnotherShadowsThatOne()
    {
        await StartWithViewer();
        await Server.WaitPost(() => Spawn("ZLPhysics3DTestCrate", 0, 0, 0));
        var shadows = await ShadowsOf(0, 0.8f);

        Assert.That(shadows, Has.Count.EqualTo(1));
        Assert.That(shadows[0].SurfaceHeight, Is.EqualTo(0.4f).Within(0.01f));
    }

    [Test]
    public async Task WhatIsOverheadDoesNotCatchAShadow()
    {
        await StartWithViewer();
        await Server.WaitPost(() => Spawn("ZLPhysics3DTestCrate", 0, 0, 0, 0.55f));
        var shadows = await ShadowsOf(0, 0.1f);

        Assert.That(shadows, Has.Count.EqualTo(2));
        shadows.Sort((a, b) => a.SurfaceHeight.CompareTo(b.SurfaceHeight));
        Assert.That(shadows[0].SurfaceHeight, Is.Zero);
        Assert.That(shadows[1].SurfaceHeight, Is.EqualTo(0.5f).Within(0.01f));
    }

    [Test]
    public async Task ARiderHasNoShadowOfItsOwn()
    {
        await StartWithViewer();
        var shadows = await ShadowsOf(0, 0.5f, then: mount =>
            Transforms.SetParent(SEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(mount, Vector2.Zero)), mount));

        Assert.That(shadows, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ACrateOverAHoleShadowsTheLevelBelow()
    {
        await StartWithViewer(1);
        await Server.WaitPost(() => Open(1, 0, 0));
        var shadows = await ShadowsOf(1, 0.5f);

        Assert.That(shadows, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(shadows[0].Map, Is.EqualTo(Decks[0].Id));
            Assert.That(shadows[0].Position, Is.EqualTo(new Vector2(0.5f, 0.5f)));
            Assert.That(shadows[0].Opacity, Is.EqualTo(0.15f).Within(0.001f), "More than a level down it fades no more.");
        });
    }

    [Test]
    public async Task NothingBelowMeansNoShadow()
    {
        await StartWithViewer(1);
        await Server.WaitPost(() =>
        {
            Open(1, 0, 0);
            Open(0, 0, 0);
        });
        Assert.That(await ShadowsOf(1, 0.5f), Is.Empty);
    }

    [Test]
    public async Task AClimbingShipHasNoShadows()
    {
        await StartWithViewer();
        await Server.WaitPost(() => SEntMan.AddComponent(Decks[0].Grid.Owner, new ZLShuttleClimbComponent
        {
            Duration = System.TimeSpan.FromMinutes(1),
            EndsAt = Server.Timing.CurTime + System.TimeSpan.FromMinutes(1),
        }));
        Assert.That(await ShadowsOf(0, 0.5f), Is.Empty);
    }

    /// <summary>Run by hand, in Release: <c>dotnet test -c Release --filter MeasureShadows</c>.</summary>
    [Test]
    [Explicit]
    public async Task MeasureShadows()
    {
        await StartWithViewer();
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < 200; i++)
            {
                Spawn("ZLPhysics3DTestCrate", 0, i % 16 - 5, i / 16 % 11 - 5, 0.1f + i / 16 / 11 * 0.45f);
            }
        });
        await RunTicksSync(30);
        await Shadows();
        await Client.WaitPost(() =>
        {
            var system = CEntMan.System<ZLDropShadowSystem>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 1000; i++)
            {
                system.FrameUpdate(0f);
            }

            TestContext.Out.WriteLine($"MEASURED {system.Shadows.Count} shadows: {watch.Elapsed.TotalMilliseconds / 1000:F3} ms a frame");
        });
    }

    [Test]
    public async Task WhatIsHiddenIsNotGivenAway()
    {
        await StartWithViewer();
        Assert.That(await ShadowsOf(0, 0.5f, then: uid => SEntMan.AddComponent<StealthComponent>(uid)), Is.Empty);
        Assert.That(await ShadowsOf(0, 0.5f, then: uid => SEntMan.EnsureComponent<GhostComponent>(uid)), Is.Empty);
    }
}
