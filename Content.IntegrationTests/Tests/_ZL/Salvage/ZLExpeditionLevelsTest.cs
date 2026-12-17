using Content.IntegrationTests.Fixtures;
using Content.Server.Shuttles.Components;
using Content.Server.ZL.Core;
using Content.Server.ZL.Salvage;
using Content.Shared.Maps;
using Content.Shared.Shuttles.Components;
using Content.Shared.ZL.Core;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.ZL.Salvage;

/// <summary>
/// The sky level over an expedition's ground. The ground here is a bare map that is its own grid with a jump
/// destination, as stock's expedition job leaves one, without the biome, the dungeon or the mission.
/// </summary>
[TestFixture]
[TestOf(typeof(ZLExpeditionLevelsSystem))]
public sealed class ZLExpeditionLevelsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [Test]
    public async Task TheSkyTakesTheDestinationAndGoesWithTheGround()
    {
        EntityUid ground = default;
        EntityUid sky = default;
        EntityUid network = default;

        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var levels = SEntMan.System<ZLZLevelsSystem>();
            var expeditions = SEntMan.System<ZLExpeditionLevelsSystem>();

            ground = maps.CreateMap(out _);
            var grid = SEntMan.EnsureComponent<MapGridComponent>(ground);
            maps.SetTile(ground, grid, Vector2i.Zero, new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId));

            var dest = SEntMan.AddComponent<FTLDestinationComponent>(ground);
            dest.BeaconsOnly = true;
            dest.RequireCoordinateDisk = true;
            SEntMan.AddComponent<FTLBeaconComponent>(ground);

            var disk = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            SEntMan.AddComponent<ShuttleDestinationCoordinatesComponent>(disk).Destination = ground;

            Assert.That(expeditions.AddSky(ground), "The ground gets its sky.");
            Assert.That(expeditions.AddSky(ground), Is.False, "Only once.");

            var marker = SEntMan.GetComponent<ZLExpeditionLevelsComponent>(ground);
            sky = marker.Sky;
            network = marker.Network;

            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.HasComponent<MapGridComponent>(sky), Is.False, "The sky is no grid, so a shuttle arrives free to fly.");
                Assert.That(SEntMan.GetComponent<ZLZMapComponent>(ground).Depth, Is.EqualTo(0));
                Assert.That(SEntMan.GetComponent<ZLZMapComponent>(sky).Depth, Is.EqualTo(1));
                Assert.That(levels.TryMapUp(ground, out var above) && above.Owner == sky, "The sky is the level above the ground.");

                Assert.That(SEntMan.HasComponent<FTLDestinationComponent>(ground), Is.False, "Nothing jumps straight to the ground.");
                Assert.That(SEntMan.HasComponent<FTLBeaconComponent>(ground), Is.False);
                Assert.That(SEntMan.HasComponent<FTLBeaconComponent>(sky));
                var moved = SEntMan.GetComponent<FTLDestinationComponent>(sky);
                Assert.That(moved.BeaconsOnly && moved.RequireCoordinateDisk, "The destination keeps its settings.");
                Assert.That(SEntMan.GetComponent<ShuttleDestinationCoordinatesComponent>(disk).Destination, Is.EqualTo(sky),
                    "The coordinates disk leads to the sky.");

                Assert.That(expeditions.TryGetGround(sky, out var fromSky) && fromSky == ground);
                Assert.That(expeditions.TryGetGround(ground, out var fromGround) && fromGround == ground);
                Assert.That(expeditions.TryGetGround(disk, out _), Is.False);
            });

            SEntMan.DeleteEntity(ground);
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(sky), "The sky goes with the ground.");
            Assert.That(SEntMan.Deleted(network), "So does the network that joined them.");
        });
    }
}
