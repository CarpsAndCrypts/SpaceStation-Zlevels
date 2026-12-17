using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.ZL.Core;
using Content.Server.ZL.Shuttles;
using Content.Shared.Maps;
using Content.Shared.ZL.Shuttles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests.ZL.Shuttles;

/// <summary>
/// Land and Take off. The ground is a map that is its own grid, as a planet's is, with a clear sky map above it. The
/// shuttle is a grid of plating with a stock shuttle console, built here.
/// </summary>
[TestFixture]
[TestOf(typeof(ZLShuttleLevelSystem))]
public sealed class ZLShuttleLandingTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    private EntityUid _ground;
    private EntityUid _sky;
    private EntityUid _ship;
    private EntityUid _console;

    private SharedMapSystem Maps => SEntMan.System<SharedMapSystem>();
    private ZLShuttleLevelSystem Helm => SEntMan.System<ZLShuttleLevelSystem>();
    private Tile Plating => new(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);

    private EntityUid MapOf(EntityUid uid) => SEntMan.GetComponent<TransformComponent>(uid).MapUid!.Value;

    private EntityCoordinates Ground(int x, int y)
    {
        return Maps.GridTileToLocal(_ground, SEntMan.GetComponent<MapGridComponent>(_ground), new Vector2i(x, y));
    }

    /// <summary>Ground of 9 by 9 tiles round the origin, a sky over it, and a 3 by 3 shuttle in the sky at the origin.</summary>
    private Task Build()
    {
        return Server.WaitAssertion(() =>
        {
            _ground = Maps.CreateMap(out _);
            var groundGrid = SEntMan.EnsureComponent<MapGridComponent>(_ground);
            for (var x = -4; x <= 4; x++)
            {
                for (var y = -4; y <= 4; y++)
                {
                    Maps.SetTile(_ground, groundGrid, new Vector2i(x, y), Plating);
                }
            }

            _sky = Maps.CreateMap(out var skyId);
            var levels = SEntMan.System<ZLZLevelsSystem>();
            var network = levels.CreateMapNetwork();
            Assert.That(levels.TryAddMapsIntoNetwork(network, new Dictionary<EntityUid, int> { [_ground] = 0, [_sky] = 1 }));

            var ship = Maps.CreateGridEntity(skyId);
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    Maps.SetTile(ship.Owner, ship.Comp, new Vector2i(x, y), Plating);
                }
            }

            _ship = ship.Owner;
            _console = SEntMan.SpawnAtPosition("ComputerShuttle", Maps.GridTileToLocal(ship.Owner, ship.Comp, Vector2i.Zero));
        });
    }

    [Test]
    public async Task AShuttleLandsIsMadeStaticAndTakesOffAgain()
    {
        await Build();

        await Server.WaitAssertion(() =>
        {
            Assert.That(Helm.IsLanded(_sky), Is.False);
            Assert.That(Helm.GroundOffset(_sky), Is.EqualTo(-1), "The ground is one level down.");
            Assert.That(Helm.TryTakeOff(_console, null, out var why), Is.False);
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.NotLanded));

            Assert.That(Helm.TryLand(_console, null, out why), $"Clear ground: the shuttle lands. {why}");
            Assert.That(MapOf(_ship), Is.EqualTo(_ground), "A sinking shuttle moves at once.");
        });

        await Pair.RunSeconds((float) ZLShuttleLevelSystem.ClimbTime.TotalSeconds + 1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Helm.IsLanded(_ground));
            Assert.That(SEntMan.HasComponent<ZLShuttleClimbComponent>(_ship), Is.False);
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(_ship).BodyType, Is.EqualTo(BodyType.Static),
                "Set down, the shuttle is a static body.");

            Assert.That(Helm.TryLand(_console, null, out var why), Is.False);
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.Landed));
            Assert.That(Helm.TryBegin(_console, null, false, out why), Is.False);
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.NoneDown), "Nothing is below the ground.");

            Assert.That(Helm.TryTakeOff(_console, null, out why), $"It takes off again: {why}");
        });

        await Pair.RunSeconds((float) ZLShuttleLevelSystem.ClimbTime.TotalSeconds + 1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(_ship), Is.EqualTo(_sky), "Back in the sky.");
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(_ship).BodyType, Is.EqualTo(BodyType.Dynamic),
                "In the sky it flies free.");
        });
    }

    [Test]
    public async Task LandingIsRefusedOverAHoleAWallOrAWayDown()
    {
        await Build();

        await Server.WaitAssertion(() =>
        {
            var groundGrid = SEntMan.GetComponent<MapGridComponent>(_ground);

            Maps.SetTile(_ground, groundGrid, new Vector2i(1, 1), Tile.Empty);
            Assert.That(Helm.TryLand(_console, null, out var why), Is.False);
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.GroundMissing), "A hole under the hull is no place to land.");
            Assert.That(Helm.TryBegin(_console, null, false, out why), Is.False, "Nor can the arrow sink onto it.");
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.GroundMissing));
            Maps.SetTile(_ground, groundGrid, new Vector2i(1, 1), Plating);

            var wall = SEntMan.SpawnAtPosition("WallSolid", Ground(1, 1));
            Assert.That(SEntMan.GetComponent<TransformComponent>(wall).Anchored, "The wall stands on the ground.");
            Assert.That(Helm.TryLand(_console, null, out why), Is.False);
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.BlockedDown), "A wall under the hull is in the way.");
            SEntMan.DeleteEntity(wall);

            var stairs = SEntMan.SpawnAtPosition("ZLZLevelStairsSteel", Ground(1, 1));
            Assert.That(SEntMan.GetComponent<TransformComponent>(stairs).Anchored, "The stairs stand on the ground.");
            Assert.That(Helm.TryLand(_console, null, out why), Is.False, "The hull would cover the stairs.");
            SEntMan.DeleteEntity(stairs);

            // A ladder stops no body, and is still a way down the hull must not cover.
            var ladder = SEntMan.SpawnAtPosition("ZLLadder", Ground(1, 1));
            Assert.That(SEntMan.GetComponent<TransformComponent>(ladder).Anchored, "The ladder stands on the ground.");
            Assert.That(Helm.TryLand(_console, null, out why), Is.False);
            Assert.That(why, Is.EqualTo(ZLShuttleLevelSystem.WayDown), "The hull would cover the ladder.");
            SEntMan.DeleteEntity(ladder);

            Assert.That(MapOf(_ship), Is.EqualTo(_sky), "Refused each time, the shuttle is still in the sky.");
            Assert.That(Helm.TryLand(_console, null, out why), $"Clear ground: the shuttle lands. {why}");
        });
    }
}
