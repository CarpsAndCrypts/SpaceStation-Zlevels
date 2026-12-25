using Content.IntegrationTests.Fixtures;
using Content.Shared.ZL;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.Configuration;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

[TestFixture]
public sealed class ZLPhysics3DSystemTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task BothSidesHaveAWorld()
    {
        var server = SEntMan.System<ZLPhysics3DSystem>().World;
        var client = CEntMan.System<ZLPhysics3DSystem>().World;

        Assert.Multiple(() =>
        {
            Assert.That(server, Is.Not.Null);
            Assert.That(client, Is.Not.Null);
            Assert.That(client, Is.Not.SameAs(server));
        });

        await Task.CompletedTask;
    }

    [Test]
    public async Task TheCvarIsOffByDefault()
    {
        await Server.WaitAssertion(() =>
        {
            var cfg = Server.ResolveDependency<IConfigurationManager>();
            Assert.That(cfg.GetCVar(ZLCVars.Physics3DEnabled), Is.False);
        });
    }
}
