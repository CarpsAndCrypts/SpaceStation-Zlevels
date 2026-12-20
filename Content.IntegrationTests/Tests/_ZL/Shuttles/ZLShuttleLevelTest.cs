using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.ZL.Core;
using Content.Server.ZL.Shuttles;
using Content.Shared.Maps;
using Content.Shared.Shuttles.Components;
using Content.Shared.ZL.Shuttles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.ZL.Shuttles;

/// <summary>
/// The shuttle console's level arrows and speed modes, on a small shuttle built here: a grid of plating with a stock
/// shuttle console on it, floating on a stack of empty maps.
/// </summary>
[TestFixture]
[TestOf(typeof(ZLShuttleLevelSystem))]
public sealed class ZLShuttleLevelTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    private SharedMapSystem Maps => SEntMan.System<SharedMapSystem>();
    private ZLShuttleLevelSystem Helm => SEntMan.System<ZLShuttleLevelSystem>();

    /// <summary>A 3 by 3 shuttle on that map, with a console at its middle.</summary>
    private (EntityUid Ship, EntityUid Console) Shuttle(MapId map)
    {
        var grid = Maps.CreateGridEntity(map);
        var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                Maps.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), plating);
            }
        }

        var console = SEntMan.SpawnAtPosition("ComputerShuttle", Maps.GridTileToLocal(grid.Owner, grid.Comp, Vector2i.Zero));
        return (grid.Owner, console);
    }

    private EntityUid MapOf(EntityUid uid) => SEntMan.GetComponent<TransformComponent>(uid).MapUid!.Value;

    [TestCase(true)]
    [TestCase(false)]
    public async Task HeldLiftCannotMoveReservedShuttles(bool emergency)
    {
        EntityUid low = default, ship = default, console = default, pilot = default;
        await Server.WaitAssertion(() =>
        {
            low = Maps.CreateMap(out var id);
            var high = Maps.CreateMap(out _);
            var levels = SEntMan.System<ZLZLevelsSystem>();
            Assert.That(levels.TryAddMapsIntoNetwork(levels.CreateMapNetwork(),
                new Dictionary<EntityUid, int> { [low] = 0, [high] = 1 }));

            (ship, console) = Shuttle(id);
            if (emergency)
                SEntMan.EnsureComponent<EmergencyShuttleComponent>(ship);
            else
                SEntMan.EnsureComponent<ArrivalsShuttleComponent>(ship);

            pilot = SEntMan.SpawnAttachedTo("MobHuman", SEntMan.GetComponent<TransformComponent>(console).Coordinates);
            Assert.That(Helm.SetPilotVerticalInput(pilot, console, 1, true), Is.False);
            SEntMan.EnsureComponent<PilotComponent>(pilot).Console = console;
            Helm.SetPilotVerticalInput(pilot, console, 1, true);
        });

        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(ship), Is.EqualTo(low));
            Assert.That(SEntMan.HasComponent<ZLShuttleClimbComponent>(ship), Is.False);
            Helm.SetPilotVerticalInput(pilot, console, 1, false);
        });
    }

    [Test]
    public async Task TimedClimbTakesTheShuttleUpALevel()
    {
        EntityUid low = default;
        EntityUid high = default;
        EntityUid ship = default;
        EntityUid console = default;
        EntityUid crate = default;

        await Server.WaitAssertion(() =>
        {
            low = Maps.CreateMap(out var lowId);
            high = Maps.CreateMap(out _);
            var levels = SEntMan.System<ZLZLevelsSystem>();
            var network = levels.CreateMapNetwork();
            Assert.That(levels.TryAddMapsIntoNetwork(network, new Dictionary<EntityUid, int> { [low] = 0, [high] = 1 }));

            (ship, console) = Shuttle(lowId);
            var grid = SEntMan.GetComponent<MapGridComponent>(ship);
            crate = SEntMan.SpawnAtPosition("CrateGenericSteel", Maps.GridTileToLocal(ship, grid, new Vector2i(1, 1)));

            Assert.That(Helm.TryBegin(console, null, false, out var why), Is.False);
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.NoneDown), "Nothing is below the lowest level.");

            Assert.That(Helm.TryBegin(console, null, true, out why), $"It begins to rise: {why}");
            Assert.That(SEntMan.HasComponent<ZLShuttleClimbComponent>(ship), "The climb is under way.");
            Assert.That(MapOf(ship), Is.EqualTo(low), "A rising shuttle moves when its climb ends.");
            Assert.That(Helm.TryBegin(console, null, true, out _), Is.False, "A climb under way is finished first.");
        });

        await Pair.RunSeconds((float) ZLShuttleLevelSystem.ClimbTime.TotalSeconds + 1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(ship), Is.EqualTo(high), "The shuttle is on the level above.");
            Assert.That(MapOf(crate), Is.EqualTo(high), "What rode on its deck went with it.");
            Assert.That(SEntMan.HasComponent<ZLShuttleClimbComponent>(ship), Is.False, "The climb is over.");
            Assert.That(SEntMan.GetComponent<ShuttleComponent>(ship).Enabled, "It can be steered again.");

            Assert.That(Helm.TryBegin(console, null, true, out var why), Is.False);
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.NoneUp), "Nothing is above the highest level.");
        });
    }

    [Test]
    public async Task AMapWithNoLevelsRefusesAndTheSpeedModeCapsTheShuttle()
    {
        await Server.WaitAssertion(() =>
        {
            Maps.CreateMap(out var mapId);
            var (ship, console) = Shuttle(mapId);

            Assert.That(Helm.TryBegin(console, null, true, out var why), Is.False);
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.NoneUp));
            Assert.That(Helm.TryBegin(console, null, false, out why), Is.False);
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.NoneDown));
            Assert.That(SEntMan.HasComponent<ZLShuttleClimbComponent>(ship), Is.False);

            var shuttle = SEntMan.GetComponent<ShuttleComponent>(ship);
            var own = shuttle.BaseMaxLinearVelocity;

            var comp = Helm.EnsureHelm(ship);
            Assert.That(comp, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(comp!.Mode, Is.EqualTo(ZLShuttleSpeedMode.Full), "A shuttle starts at stock speed.");
                Assert.That(comp.FullSpeed, Is.EqualTo(own));
                Assert.That(shuttle.BaseMaxLinearVelocity, Is.EqualTo(own), "Nothing changes until a mode is picked.");
            });

            Assert.That(Helm.SetMode(ship, ZLShuttleSpeedMode.Docking));
            Assert.That(shuttle.BaseMaxLinearVelocity, Is.EqualTo(MathF.Min(comp!.DockingSpeed, own)));

            Assert.That(Helm.SetMode(ship, ZLShuttleSpeedMode.Cruise));
            Assert.That(shuttle.BaseMaxLinearVelocity, Is.EqualTo(MathF.Min(comp.CruiseSpeed, own)));

            Assert.That(Helm.SetMode(ship, ZLShuttleSpeedMode.Full));
            Assert.That(shuttle.BaseMaxLinearVelocity, Is.EqualTo(own), "Full gives the shuttle its own speed back.");

            Assert.That(Helm.SetMode(ship, (ZLShuttleSpeedMode) 200), Is.False, "A value that is no mode is ignored.");
            Assert.That(comp.Mode, Is.EqualTo(ZLShuttleSpeedMode.Full));
            Assert.That(shuttle.BaseMaxLinearVelocity, Is.EqualTo(own));
        });
    }
}
