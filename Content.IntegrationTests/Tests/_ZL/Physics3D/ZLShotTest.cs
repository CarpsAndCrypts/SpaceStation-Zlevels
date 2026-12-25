using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.ZL.Core;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>Shots have a height: they pass over what is lower and tilt towards what was clicked.</summary>
[TestFixture]
public sealed class ZLShotTest : ZLPhysics3DLevelsTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: ZLTestGun
  components:
  - type: Gun
    minAngle: 0
    maxAngle: 0
    fireRate: 30
  - type: BasicEntityAmmoProvider
    proto: ZLTestBullet

- type: entity
  id: ZLTestSlowGun
  parent: ZLTestGun
  components:
  - type: Gun
    minAngle: 0
    maxAngle: 0
    projectileSpeed: 2

- type: entity
  id: ZLTestBow
  parent: ZLTestGun
  components:
  - type: BasicEntityAmmoProvider
    proto: ZLTestArrow

- type: entity
  id: ZLTestBullet
  parent: BulletPistol
  components:
  - type: ZLTestShot

- type: entity
  id: ZLTestArrow
  parent: ArrowRegular
  components:
  - type: ZLTestShot
";

    public override PoolSettings PoolSettings => new() { Connected = false };

    private const int From = -4;

    private List<EntityUid> Hits => SEntMan.System<ZLTestShotSystem>().Hits;

    private async Task<EntityUid> Shooter(float height = 0f, bool physics3D = true, int level = 0)
    {
        await Start(physics3D: physics3D);
        EntityUid shooter = default;
        await Server.WaitPost(() =>
        {
            Hits.Clear();
            if (height > 0f)
                Spawn("Table", level, From, 0);

            shooter = Spawn("MobHuman", level, From, 0, height);
        });
        await RunTicksSync(30);
        return shooter;
    }

    /// <summary>To the right, and at something if it was clicked.</summary>
    private async Task Shoot(EntityUid shooter, EntityUid? target = null, string weapon = "ZLTestGun", int ticks = 30)
    {
        await Server.WaitPost(() =>
        {
            var at = SEntMan.GetComponent<TransformComponent>(shooter).Coordinates;
            var gun = SEntMan.SpawnAtPosition(weapon, at);
            Assert.That(SEntMan.System<GunSystem>().AttemptShoot(
                shooter,
                (gun, SEntMan.GetComponent<GunComponent>(gun)),
                at.Offset(new Vector2(8f, 0f)),
                target));
        });
        await RunTicksSync(ticks);
    }

    private async Task<EntityUid> Put(string id, int x, float height = 0f, bool down = false, int level = 0)
    {
        EntityUid uid = default;
        await Server.WaitPost(() =>
        {
            uid = Spawn(id, level, x, 0, height);
            if (down)
                SEntMan.System<StandingStateSystem>().Down(uid, force: true);
        });
        await RunTicksSync(height > 0f ? 20 : 2);
        return uid;
    }

    private async Task<EntityUid> OnATable(int x)
    {
        await Put("Table", x);
        var uid = await Put("MobHuman", x, 0.42f);
        await Server.WaitAssertion(() => Assert.That(Height(uid), Is.EqualTo(1f).Within(0.05f)));
        return uid;
    }

    private void AssertHit(EntityUid? target)
    {
        Assert.That(Hits, target == null ? Is.Empty : Is.EqualTo(new[] { target.Value }));
    }

    [TestCase("MobHuman")]
    [TestCase("WallSolid")]
    [TestCase("ComputerFrame")]
    [TestCase("MobMouse")]
    public async Task AnUnaimedShotHits(string id)
    {
        var shooter = await Shooter();
        var target = await Put(id, 1);
        await Shoot(shooter);
        AssertHit(target);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SomebodyOnATableIsHitIfAimedAt(bool aimed)
    {
        var shooter = await Shooter();
        var target = await OnATable(1);
        await Shoot(shooter, aimed ? target : null);
        AssertHit(aimed ? target : null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SomebodyLyingDownIsHitIfAimedAt(bool aimed)
    {
        var shooter = await Shooter();
        var target = await Put("MobHuman", 1, down: true);
        await Shoot(shooter, aimed ? target : null);
        AssertHit(aimed ? target : null);
    }

    /// <summary>Over the machine, and the head of somebody standing behind it is not that low.</summary>
    [Test]
    public async Task AShotFromATableFliesOverAMachine()
    {
        var shooter = await Shooter(0.42f);
        await Put("ComputerFrame", 0);
        var target = await Put("MobHuman", 3);
        await Shoot(shooter);
        AssertHit(target);
    }

    /// <summary>It comes down to the one aimed at, and flies on at their height if it misses them.</summary>
    [Test]
    public async Task AnAimedShotComesDownBehindAMachine()
    {
        var shooter = await Shooter(0.42f);
        await Put("ComputerFrame", -2);
        var target = await Put("MobHuman", 3, down: true);
        await Shoot(shooter, target);
        AssertHit(target);
    }

    [Test]
    public async Task AMachineRightInFrontOfWhoIsAimedAtTakesTheShot()
    {
        var shooter = await Shooter(0.42f);
        var machine = await Put("ComputerFrame", 2);
        var target = await Put("MobHuman", 3, down: true);
        await Shoot(shooter, target);
        AssertHit(machine);
    }

    [TestCase(0.35f, false)]
    [TestCase(0.2f, true)]
    public async Task AJumperIsMissedOnlyWhileAboveTheShot(float height, bool hit)
    {
        var shooter = await Shooter();
        var target = await Put("MobHuman", -1);
        await Server.WaitPost(() =>
        {
            Levels.SetZPosition(target, height);
            Z(target).GravityMultiplier = 0f;
        });
        await Shoot(shooter);
        AssertHit(hit ? target : null);
    }

    /// <summary>Who stands is hit over what is right in front of them.</summary>
    [Test]
    public async Task AnAimedShotStaysLevelIfThatHits()
    {
        var shooter = await Shooter(0.42f);
        await Put("ComputerFrame", 2);
        var target = await Put("MobHuman", 3);
        await Shoot(shooter, target);
        AssertHit(target);
    }

    /// <summary>One so slow that it is over the machine for a while before it is down.</summary>
    [Test]
    public async Task ASlowShotComesDownToo()
    {
        var shooter = await Shooter(0.42f);
        await Put("ComputerFrame", -2);
        var target = await Put("MobHuman", 3, down: true);
        await Shoot(shooter, target, "ZLTestSlowGun", 150);
        AssertHit(target);
    }

    [Test]
    public async Task ASlowShotMeetsWhatItComesDownOn()
    {
        var shooter = await Shooter(0.42f);
        var machine = await Put("ComputerFrame", 1);
        var target = await Put("MobHuman", 2, down: true);
        await Shoot(shooter, target, "ZLTestSlowGun", 150);
        AssertHit(machine);
    }

    [Test]
    public async Task AnAimedArrowIsDrawnAsItComesDown()
    {
        var shooter = await Shooter(0.42f);
        var target = await Put("MobHuman", 3, down: true);
        await Shoot(shooter, target, "ZLTestBow", 4);
        await Server.WaitAssertion(() =>
        {
            var arrows = SEntMan.EntityQueryEnumerator<ZLTestShotComponent, ZLZPhysicsComponent>();
            Assert.That(arrows.MoveNext(out _, out _, out var height));
            Assert.That(height.LocalPosition, Is.InRange(0.15f, 0.6f));
        });
        await RunTicksSync(26);
        AssertHit(target);
    }

    [Test]
    public async Task AnArrowWithout3DFliesOnTheFloor()
    {
        var shooter = await Shooter(physics3D: false);
        await Shoot(shooter, weapon: "ZLTestBow", ticks: 4);
        await Server.WaitAssertion(() =>
        {
            var arrows = SEntMan.EntityQueryEnumerator<ZLTestShotComponent, ZLZPhysicsComponent>();
            Assert.That(arrows.MoveNext(out _, out _, out var height));
            Assert.That(height.LocalPosition, Is.Zero);
        });
    }

    [Test]
    public async Task ShotsWithout3DHitAsBefore()
    {
        var shooter = await Shooter(physics3D: false);
        var target = await Put("MobHuman", 1);
        await Server.WaitPost(() => Levels.SetZPosition(target, 0.4f));
        await Shoot(shooter);
        AssertHit(target);
    }

    [TestCase("ZLTestGun")]
    [TestCase("ZLTestBow")]
    public async Task AShotStaysOnItsLevel(string weapon)
    {
        var shooter = await Shooter(level: 1);
        var target = await Put("MobHuman", 5, level: 1);
        await Server.WaitPost(() =>
        {
            for (var x = 0; x <= 3; x++)
            {
                Open(1, x, 0);
            }
        });
        await Shoot(shooter, weapon: weapon);
        AssertHit(target);
    }

    /// <summary>An arrow has a height as an item too, which has to agree, and is given up where it sticks.</summary>
    [Test]
    public async Task AnArrowFliesOverAMachineAndSticks()
    {
        var shooter = await Shooter(0.42f);
        await Put("ComputerFrame", 0);
        var target = await Put("WallSolid", 3);
        await Shoot(shooter, weapon: "ZLTestBow", ticks: 4);
        await Server.WaitAssertion(() =>
        {
            var arrows = SEntMan.EntityQueryEnumerator<ZLTestShotComponent, ZLZPhysicsComponent>();
            Assert.That(arrows.MoveNext(out _, out _, out var height));
            Assert.That(height.LocalPosition, Is.EqualTo(0.64f).Within(0.03f));
        });
        await RunTicksSync(26);
        AssertHit(target);
        await Server.WaitAssertion(() =>
        {
            var arrows = SEntMan.EntityQueryEnumerator<ZLTestShotComponent, ZLZPhysicsComponent>();
            Assert.That(arrows.MoveNext(out var arrow, out _, out _));
            Assert.That(SEntMan.HasComponent<Content.Shared.ZL.Throwing.ZLShotHeightComponent>(arrow), Is.False);
        });
    }
}

[RegisterComponent]
public sealed partial class ZLTestShotComponent : Component;

public sealed partial class ZLTestShotSystem : EntitySystem
{
    public readonly List<EntityUid> Hits = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ZLTestShotComponent, ProjectileHitEvent>(OnHit);
    }

    private void OnHit(Entity<ZLTestShotComponent> ent, ref ProjectileHitEvent args) => Hits.Add(args.Target);
}
