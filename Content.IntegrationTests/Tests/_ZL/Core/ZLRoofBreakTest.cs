using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Gravity;
using Content.Server.ZL.Core;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Maps;
using Content.Shared.Stacks;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests.ZL.Core;

/// <summary>
/// A roof piece breaks in three stages: the whole piece, then a roof frame, then a hole onto the room below. A hit of
/// any size only takes one stage, and a hole only opens over open floor.
/// </summary>
[TestFixture]
[TestOf(typeof(ZLOpenHoleBehavior))]
public sealed class ZLRoofBreakTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    private const string Planks = "MaterialWoodPlank1";

    private MapId _low;
    private MapId _high;
    private Entity<MapGridComponent> _lowGrid;
    private Entity<MapGridComponent> _highGrid;

    private ZLZLevelsSystem Levels => SEntMan.System<ZLZLevelsSystem>();
    private SharedMapSystem Maps => SEntMan.System<SharedMapSystem>();
    private IGameTiming Timing => Server.ResolveDependency<IGameTiming>();

    private Task Seconds(float seconds) => Pair.RunTicksSync((int) (Timing.TickRate * seconds));

    private async Task TwoLevels()
    {
        await Server.WaitPost(() =>
        {
            var tiles = Server.ResolveDependency<ITileDefinitionManager>();
            Maps.CreateMap(out _low);
            _lowGrid = Maps.CreateGridEntity(_low);
            Maps.CreateMap(out _high);
            _highGrid = Maps.CreateGridEntity(_high);
            for (var x = -4; x <= 4; x++)
            {
                for (var y = -4; y <= 4; y++)
                {
                    Maps.SetTile(_lowGrid.Owner, _lowGrid.Comp, new Vector2i(x, y), new Tile(tiles["Plating"].TileId));
                    Maps.SetTile(_highGrid.Owner, _highGrid.Comp, new Vector2i(x, y), new Tile(tiles["Plating"].TileId));
                }
            }

            var network = Levels.CreateMapNetwork();
            Assert.That(Levels.TryAddMapsIntoNetwork(network, new Dictionary<EntityUid, int>
            {
                [Maps.GetMapOrInvalid(_low)] = 0,
                [Maps.GetMapOrInvalid(_high)] = 1,
            }));
        });
    }

    private EntityCoordinates At(int x, int y) => Maps.GridTileToLocal(_highGrid.Owner, _highGrid.Comp, new Vector2i(x, y));

    private EntityUid Spawn(string proto, int x, int y, double degrees = 0)
    {
        var uid = SEntMan.SpawnAtPosition(proto, At(x, y));
        if (degrees != 0)
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(uid, Angle.FromDegrees(degrees));
        return uid;
    }

    private void Hit(EntityUid uid, int amount)
    {
        var damage = new DamageSpecifier();
        damage.DamageDict["Blunt"] = amount;
        SEntMan.System<DamageableSystem>().TryChangeDamage(uid, damage, ignoreResistances: true);
    }

    private List<EntityUid> On(int x, int y)
    {
        return Maps.GetAnchoredEntities(_highGrid.Owner, _highGrid.Comp, new Vector2i(x, y)).ToList();
    }

    private string Proto(EntityUid uid) => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;

    private EntityUid? Find(int x, int y, string proto) => On(x, y).Cast<EntityUid?>().FirstOrDefault(e => Proto(e!.Value) == proto);

    private bool Empty(int x, int y) => Maps.GetTileRef(_highGrid.Owner, _highGrid.Comp, new Vector2i(x, y)).Tile.IsEmpty;

    private int Dropped(string proto)
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent>();
        while (query.MoveNext(out var uid, out var meta))
        {
            if (meta.EntityPrototype?.ID == proto)
                count += SEntMan.TryGetComponent(uid, out StackComponent stack) ? stack.Count : 1;
        }

        return count;
    }

    [TestCase("ZLRoofWood", "ZLRoofFrame")]
    [TestCase("ZLRoofWoodCorner", "ZLRoofFrameCorner")]
    [TestCase("ZLRoofWoodCornerInner", "ZLRoofFrameCornerInner")]
    public async Task ARoofPieceBecomesAFrameTurnedTheSame(string roof, string frameId)
    {
        await TwoLevels();
        await Server.WaitAssertion(() =>
        {
            Hit(Spawn(roof, 0, 0, 90), 30);

            var frame = Find(0, 0, frameId);
            Assert.That(frame, Is.Not.Null, "The roof became a frame of its shape.");
            Assert.That(SEntMan.GetComponent<TransformComponent>(frame!.Value).LocalRotation.Degrees,
                Is.EqualTo(90).Within(0.01), "The frame keeps the roof's turn.");
            Assert.That(Empty(0, 0), Is.False, "The floor under a frame is still there.");
            Assert.That(Dropped(Planks), Is.GreaterThan(0), "Planks dropped.");
        });
    }

    [Test]
    public async Task TheFrameBreaksIntoAHole()
    {
        await TwoLevels();
        await Server.WaitAssertion(() =>
        {
            Hit(Spawn("ZLRoofWood", 0, 0), 30);
            var frame = Find(0, 0, "ZLRoofFrame");
            Assert.That(frame, Is.Not.Null);
            Hit(frame!.Value, 20);
            Assert.That(Empty(0, 0), Is.True, "Its own tile is open.");
            Assert.That(Empty(1, 0), Is.False, "No other tile is.");
            Assert.That(Empty(0, 1), Is.False, "The tile behind it is ordinary floor, not roofing, and stays.");
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Find(0, 0, "ZLRoofFrame"), Is.Null, "The frame is gone.");
        });
    }

    /// <summary>
    /// Stock runs an entity's thresholds until one deletes it. A roof's only threshold turns it into its frame, so a
    /// hit far past both numbers still leaves the frame standing.
    /// </summary>
    [Test]
    public async Task OneHugeHitLeavesAFrame()
    {
        await TwoLevels();
        await Server.WaitAssertion(() =>
        {
            Hit(Spawn("ZLRoofWood", 0, 0), 500);
            Assert.That(Find(0, 0, "ZLRoofFrame"), Is.Not.Null, "One hit takes one stage.");
            Assert.That(Empty(0, 0), Is.False);
        });
    }

    /// <summary>A hole opens only onto open floor: over a wall on the level below, the frame goes and the tile stays.</summary>
    [Test]
    public async Task OverAWallTheTileStays()
    {
        await TwoLevels();
        await Server.WaitAssertion(() =>
        {
            var wall = SEntMan.SpawnAtPosition("WallSolid", Maps.GridTileToLocal(_lowGrid.Owner, _lowGrid.Comp, new Vector2i(2, 0)));
            Assert.That(SEntMan.GetComponent<TransformComponent>(wall).Anchored);

            Hit(Spawn("ZLRoofWood", 2, 0), 30);
            var frame = Find(2, 0, "ZLRoofFrame");
            Assert.That(frame, Is.Not.Null);
            Hit(frame!.Value, 20);
            Assert.That(Empty(2, 0), Is.False, "Nobody is dropped into a wall.");
        });
    }

    [Test]
    public async Task TheHoleDropsIntoTheRoom()
    {
        EntityUid crate = default;
        await TwoLevels();
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<GravitySystem>().EnableGravity(_lowGrid.Owner);
            Hit(Spawn("ZLRoofWood", 0, 0), 30);
            crate = SEntMan.SpawnAtPosition("CrateGenericSteel", At(0, 0));
        });

        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(crate).MapID, Is.EqualTo(_high), "A frame still holds what stands on its tile.");
            Hit(Find(0, 0, "ZLRoofFrame")!.Value, 20);
        });

        await Seconds(2f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(crate).MapID, Is.EqualTo(_low), "The crate fell into the room below.");
        });
    }
}
