using Content.Client.ZL.Core;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>How the client draws what is off its floor.</summary>
[TestFixture]
public sealed class ZLHeightDrawingTest : ZLPhysics3DLevelsTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    private async Task StartWithViewer()
    {
        await Start();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, Spawn("MobHuman", 0, -3, 0)));
        await RunUntilSynced();
    }

    private EntityUid OnClient(EntityUid server) => CEntMan.GetEntity(SEntMan.GetNetEntity(server));

    private SpriteComponent Sprite(EntityUid server) => CEntMan.GetComponent<SpriteComponent>(OnClient(server));

    /// <summary>A headless client renders nothing by itself.</summary>
    private async Task Frames(int count = 30)
    {
        await Client.WaitPost(() =>
        {
            for (var i = 0; i < count; i++)
            {
                CEntMan.FrameUpdate(1f / 60f);
            }
        });
    }

    [Test]
    public async Task TheUpperOfAStackOnATableIsDrawnInFront()
    {
        await StartWithViewer();
        EntityUid lower = default, upper = default;
        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, 0, 0);
            lower = Spawn("ZLPhysics3DTestCrate", 0, 0, 0, 0.42f);
            upper = Spawn("ZLPhysics3DTestCrate", 0, 0, 0, 0.85f);
        });
        await RunTicksSync(60);
        await Frames();

        await Server.WaitAssertion(() => Assert.That(Height(upper) - Height(lower), Is.EqualTo(1f).Within(0.05f)));
        await Client.WaitAssertion(() =>
        {
            Assert.That(Sprite(lower).DrawDepth, Is.EqualTo((int) DrawDepth.OverMobs));
            Assert.That(Sprite(upper).DrawDepth, Is.EqualTo((int) DrawDepth.OverMobs));
            Assert.That(Sprite(upper).RenderOrder, Is.GreaterThan(Sprite(lower).RenderOrder));
            Assert.That(Sprite(lower).RenderOrder, Is.EqualTo(ZLClientZLevelsSystem.HeightOrder(0.4f)).Within(5u));
        });
    }

    [TestCase(0u)]
    [TestCase(5000u)]
    public async Task LandingPutsTheOrderBack(uint before)
    {
        await StartWithViewer();
        EntityUid crate = default;
        await Server.WaitPost(() => crate = Spawn("ZLPhysics3DTestCrate", 0, 0, 0));
        await RunTicksSync(10);
        await Client.WaitPost(() => Sprite(crate).RenderOrder = before);
        await Server.WaitPost(() => Levels.SetZPosition(crate, 0.8f));
        await RunTicksSync(3);
        await Frames(3);
        await Client.WaitAssertion(() =>
        {
            if (before == 0)
                Assert.That(Sprite(crate).RenderOrder, Is.GreaterThan(1u));
            else
                Assert.That(Sprite(crate).RenderOrder, Is.EqualTo(before), "Another system's order is left alone.");
        });
        await RunTicksSync(90);
        await Frames();

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ZLZVisualHeightComponent>(OnClient(crate)), Is.False);
            Assert.That(Sprite(crate).RenderOrder, Is.EqualTo(before));
        });
    }

    [Test]
    public async Task TheOrderComesBackAfterAnotherSystemResetsIt()
    {
        await StartWithViewer();
        EntityUid crate = default;
        await Server.WaitPost(() =>
        {
            Spawn("Table", 0, 0, 0);
            crate = Spawn("ZLPhysics3DTestCrate", 0, 0, 0, 0.42f);
        });
        await RunTicksSync(60);
        await Frames();
        await Client.WaitPost(() => Sprite(crate).RenderOrder = 0);
        await Frames(1);

        await Client.WaitAssertion(() => Assert.That(Sprite(crate).RenderOrder, Is.GreaterThan(1u)));
    }
}
