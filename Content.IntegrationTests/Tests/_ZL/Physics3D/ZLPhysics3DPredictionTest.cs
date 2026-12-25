using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.GameObjects;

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

    /// <param name="lead">How many ticks the client is ahead of the server. 6 is 200 ms.</param>
    private async Task<EntityUid> Start(int lead, string id = "ZLTestPlayer3D", float height = 0f)
    {
        await Start();
        EntityUid player = default;
        await Server.WaitPost(() =>
        {
            player = Spawn(id, 0, 0, 0, height);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, player);
        });
        await RunUntilSynced();
        await Pair.SyncTicks(lead);
        await RunTicksSync(5);
        return player;
    }

    [Test]
    public async Task AClientThatPredictsNothingStepsNothing()
    {
        await Start(1, "MobHuman");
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
