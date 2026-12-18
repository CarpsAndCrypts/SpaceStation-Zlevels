using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Gravity;
using Content.Server.ZL.Core;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Gravity;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Stunnable;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Damage;
using Content.Shared.ZL.Ghost;
using Content.Shared.ZL.Ladder;
using Content.Shared.ZL.Ledge;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests.ZL.Core;

/// <summary>
/// Stacked maps, falling through open air, stairs, ladders and holes. Levels are small bare maps built here and
/// joined into one network, as a station's own are at round start. The hero is a stock human with no player, so the
/// tests put it where a walker would be. A hole is an empty tile.
/// </summary>
[TestFixture]
[TestOf(typeof(ZLZLevelsSystem))]
[TestOf(typeof(ZLZLevelDamageSystem))]
[TestOf(typeof(ZLLadderSystem))]
public sealed class ZLZLevelTest : GameTest
{
    /// <summary>Blunt damage for each level fallen, the default of <c>zl.fall.damage_per_level</c>.</summary>
    private const float OneLevel = 15f;

    /// <summary>
    /// How far a measured fall may be from the rule. The landing speed is integrated tick by tick, so a fall of one
    /// level lands a little over or under one level's worth.
    /// </summary>
    private const float Slack = 4f;

    public override PoolSettings PoolSettings => new() { Connected = false };

    private readonly List<(MapId Map, Entity<MapGridComponent> Grid)> _levels = new();

    private ZLZLevelsSystem Levels => SEntMan.System<ZLZLevelsSystem>();
    private SharedMapSystem Maps => SEntMan.System<SharedMapSystem>();

    /// <summary>
    /// A level with a square of floor <paramref name="half"/> tiles each way from the middle, or none at all for open
    /// air: a deck that is all hole but its two far corners, so its grid still spans the square and its gravity reaches
    /// through. Its grid has gravity unless <paramref name="gravity"/> is false: a weightless body does not fall.
    /// </summary>
    private MapId Level(bool floor = true, int half = 4, bool gravity = true)
    {
        Maps.CreateMap(out var id);
        var grid = Maps.CreateGridEntity(id);
        if (gravity)
        {
            SEntMan.EnsureComponent<GravityComponent>(grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(grid.Owner);
        }

        var plating = Server.ResolveDependency<ITileDefinitionManager>()["Plating"];
        for (var x = -half; x <= half; x++)
        {
            for (var y = -half; y <= half; y++)
            {
                // A level of open air keeps its two far corners, so the grid exists and spans the square.
                var open = !floor && (x, y) != (half, half) && (x, y) != (-half, -half);
                if (!open)
                    Maps.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), new Tile(plating.TileId));
            }
        }

        _levels.Add((id, grid));
        return id;
    }

    /// <summary>Joins levels into one network, from the lowest up.</summary>
    private void Combine(params MapId[] maps)
    {
        var network = Levels.CreateMapNetwork();
        var depths = new Dictionary<EntityUid, int>();
        for (var i = 0; i < maps.Length; i++)
        {
            depths[Maps.GetMapOrInvalid(maps[i])] = i;
        }

        Assert.That(Levels.TryAddMapsIntoNetwork(network, depths));
    }

    /// <summary>The map so many levels from this one, or null.</summary>
    private MapId? Offset(MapId map, int offset)
    {
        if (!Levels.TryMapOffset(Maps.GetMapOrInvalid(map), offset, out _, out var found))
            return null;

        return found.MapId;
    }

    /// <summary>Takes the floor out of that tile: a hole, or the way out at the top of stairs or a ladder.</summary>
    private void Open(MapId map, int x, int y)
    {
        var (_, grid) = _levels.Find(l => l.Map == map);
        Maps.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), Tile.Empty);
    }

    private EntityCoordinates At(MapId map, int x, int y)
    {
        var (_, grid) = _levels.Find(l => l.Map == map);
        return Maps.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(x, y));
    }
    private EntityUid Hero(MapId map, int x = 0, int y = 0)
    {
        return SEntMan.SpawnAtPosition("MobHuman", At(map, x, y));
    }

    private Task Seconds(float seconds) =>
        Pair.RunTicksSync((int) (Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate * seconds));

    private MapId MapOf(EntityUid uid) => SEntMan.GetComponent<TransformComponent>(uid).MapID;

    private float Damage(EntityUid uid) => SEntMan.System<DamageableSystem>().GetTotalDamage(uid).Float();

    /// <summary>
    /// What the fall did to <paramref name="uid"/>: its damage less that of <paramref name="bystander"/>, who stood
    /// on a floor the whole time. The test maps have no air, and both are hurt alike by that.
    /// </summary>
    private float FallDamage(EntityUid uid, EntityUid bystander) => Damage(uid) - Damage(bystander);

    [SetUp]
    public void Reset()
    {
        _levels.Clear();
    }

    [TestCase(1f)]
    [TestCase(2f)]
    [TestCase(0.5f)]
    public void TheLandingSpeedSaysHowFarItFell(float levels)
    {
        var speed = MathF.Sqrt(2 * ZLSharedZLevelsSystem.ZGravityForce * levels);
        Assert.That(ZLZLevelDamageSystem.LevelsFallen(speed), Is.EqualTo(levels).Within(0.001f));
    }

    [Test]
    public async Task LevelsKnowTheirNeighbours()
    {
        await Server.WaitAssertion(() =>
        {
            var low = Level();
            var high = Level();
            Combine(low, high);

            Assert.That(Offset(low, 1), Is.EqualTo(high));
            Assert.That(Offset(high, -1), Is.EqualTo(low));
            Assert.That(Offset(low, -1), Is.Null);
            Assert.That(Offset(high, 1), Is.Null);
            Assert.That(SEntMan.GetComponent<ZLZMapComponent>(Maps.GetMapOrInvalid(high)).Depth, Is.EqualTo(1));
        });
    }
    /// <summary>Taking a level out of the middle of a stack leaves a hole: nothing skips over it.</summary>
    [Test]
    public async Task RemovingAMiddleLevelLeavesAHole()
    {
        await Server.WaitAssertion(() =>
        {
            var low = Level();
            var mid = Level();
            var high = Level();
            var network = Levels.CreateMapNetwork();
            var depths = new Dictionary<EntityUid, int>
            {
                { Maps.GetMapOrInvalid(low), 0 },
                { Maps.GetMapOrInvalid(mid), 1 },
                { Maps.GetMapOrInvalid(high), 2 },
            };
            Assert.That(Levels.TryAddMapsIntoNetwork(network, depths));

            Assert.That(Levels.TryRemoveMapsFromNetwork(network, new[] { Maps.GetMapOrInvalid(mid) }));

            Assert.That(Offset(low, 1), Is.Null);
            Assert.That(Offset(high, -1), Is.Null);
            Assert.That(Levels.TryGetLevelBounds(network.AsNullable(), out var min, out var max));
            Assert.That((min, max), Is.EqualTo((0, 2)));
        });
    }
    [Test]
    public async Task SteppingInAHoleFallsAndHurts()
    {
        MapId low = default;
        EntityUid hero = default;
        EntityUid bystander = default;
        await Server.WaitPost(() =>
        {
            low = Level();
            var high = Level();
            Combine(low, high);
            Open(high, 0, 0);
            bystander = Hero(low, 3, 3);
            hero = Hero(high, 3, 3);
            SEntMan.System<SharedTransformSystem>().SetCoordinates(hero, At(high, 0, 0));
            SEntMan.System<SharedPhysicsSystem>().WakeBody(hero);
        });

        // Not so long that it stands again.
        await Seconds(1.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(low));
            Assert.That(FallDamage(hero, bystander), Is.EqualTo(OneLevel).Within(Slack), "A fall of one level.");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(hero), "A hard landing knocks you down.");
        });
    }

    [Test]
    public async Task FallsPassThroughOpenAir()
    {
        MapId bottom = default;
        EntityUid hero = default;
        EntityUid bystander = default;
        await Server.WaitPost(() =>
        {
            bottom = Level();
            var air = Level(floor: false);
            var sky = Level(floor: false);
            Combine(bottom, air, sky);
            bystander = Hero(bottom, 3, 3);
            hero = Hero(sky);
        });

        await Seconds(3f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(bottom));
            Assert.That(FallDamage(hero, bystander), Is.EqualTo(2 * OneLevel).Within(2 * Slack), "A fall of two levels.");
        });
    }

    [Test]
    public async Task LooseFurnitureFallsThroughOpenAir()
    {
        MapId bottom = default;
        MapId air = default;
        EntityUid overAir = default;
        EntityUid onFloor = default;
        await Server.WaitPost(() =>
        {
            bottom = Level();
            air = Level(floor: false);
            Combine(bottom, air);
            overAir = SEntMan.SpawnAtPosition("CrateGenericSteel", At(air, 0, 0));
            onFloor = SEntMan.SpawnAtPosition("CrateGenericSteel", At(bottom, 2, 2));
        });

        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(overAir), Is.EqualTo(bottom), "A crate over nothing falls to the floor below.");
            Assert.That(MapOf(onFloor), Is.EqualTo(bottom), "A crate on a floor stays where it is.");
            Assert.That(SEntMan.GetComponent<ZLZPhysicsComponent>(overAir).LocalPosition, Is.EqualTo(0f).Within(0.05f), "It comes to rest on the floor.");
        });
    }

    [Test]
    public async Task GravityBelowPullsThroughAWeightlessUpperLevel()
    {
        MapId low = default;
        MapId high = default;
        EntityUid hero = default;
        await Server.WaitPost(() =>
        {
            low = Level();
            high = Level(gravity: false);
            Combine(low, high);
            Open(high, 0, 0);
            hero = Hero(high);
        });

        await Seconds(1.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(low),
                "Gravity on the lower grid pulls an ordinary body through an opening above it.");
        });
    }

    [Test]
    public async Task WeightlessGridBelowBlocksAutomaticFall()
    {
        MapId low = default;
        MapId high = default;
        EntityUid hero = default;
        EntityUid bystander = default;
        await Server.WaitPost(() =>
        {
            low = Level(gravity: false);
            high = Level();
            Combine(low, high);
            Open(high, 0, 0);
            bystander = Hero(high, 3, 3);
            hero = Hero(high);
        });

        await Seconds(1.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(high),
                "An opening does not drop a body onto a grid with no active gravity.");
            Assert.That(FallDamage(hero, bystander), Is.EqualTo(0f).Within(0.5f),
                "A weightless lower grid does not cause a damaging fall.");
        });
    }

    [Test]
    public async Task GravityChangesBelowRefreshFallThrough()
    {
        MapId low = default;
        Entity<MapGridComponent> lowerGrid = default;
        EntityUid hero = default;
        var gravity = SEntMan.System<GravitySystem>();
        await Server.WaitPost(() =>
        {
            low = Level(gravity: false);
            lowerGrid = _levels.Find(level => level.Map == low).Grid;
            var high = Level(gravity: false);
            Combine(low, high);
            Open(high, 0, 0);
            hero = Hero(high);
        });

        await Seconds(0.5f);
        await Server.WaitAssertion(() => Assert.That(MapOf(hero), Is.Not.EqualTo(low)));

        await Server.WaitPost(() => gravity.EnableGravity(lowerGrid.Owner));
        await Seconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(MapOf(hero), Is.EqualTo(low)));

        await Server.WaitPost(() =>
        {
            Assert.That(Levels.TryMoveUp(hero));
            gravity.RefreshGravity(lowerGrid.Owner);
        });
        await Seconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(MapOf(hero), Is.Not.EqualTo(low)));

        await Server.WaitPost(() => gravity.EnableGravity(lowerGrid.Owner));
        await Seconds(1.5f);
        await Server.WaitAssertion(() => Assert.That(MapOf(hero), Is.EqualTo(low)));
    }

    [Test]
    public async Task NothingBelowMeansNoFall()
    {
        MapId air = default;
        EntityUid hero = default;
        EntityUid bystander = default;
        await Server.WaitPost(() =>
        {
            air = Level(floor: false);
            var top = Level();
            Combine(air, top);
            bystander = Hero(top, 3, 3);
            hero = Hero(air);
        });

        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(air), "With no level below there is nowhere to fall to.");
            Assert.That(FallDamage(hero, bystander), Is.EqualTo(0f).Within(0.5f));
        });
    }

    /// <summary>
    /// A level here is a map holding a grid, as an upper deck built in the editor is. Its tiles change on the grid, not on the map,
    /// and what rests on a tile that is taken up must still fall.
    /// </summary>
    [Test]
    public async Task TakingUpTheFloorDropsWhatRestsOnIt()
    {
        MapId low = default;
        MapId high = default;
        EntityUid crate = default;
        await Server.WaitPost(() =>
        {
            low = Level();
            high = Level();
            Combine(low, high);
            crate = SEntMan.SpawnAtPosition("CrateGenericSteel", At(high, 0, 0));
        });

        await Pair.RunTicksSync(60);
        await Server.WaitPost(() => Open(high, 0, 0));
        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(crate), Is.EqualTo(low), "The crate falls through the hole left under it.");
        });
    }
    /// <summary>
    /// Rising into a ceiling is not a fall of its own. The creature drops back to its floor from under the ceiling,
    /// which is less than a level.
    /// </summary>
    [Test]
    public async Task HittingTheCeilingIsNoLongFall()
    {
        MapId low = default;
        EntityUid hero = default;
        EntityUid bystander = default;
        await Server.WaitPost(() =>
        {
            low = Level();
            Combine(low, Level());
            bystander = Hero(low, 3, 3);
            hero = Hero(low);
        });

        await Pair.RunTicksSync(30);
        await Server.WaitPost(() => Levels.SetZVelocity(hero, 8f));
        await Pair.RunTicksSync(90);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(low), "The floor above holds it back.");
            Assert.That(FallDamage(hero, bystander), Is.LessThanOrEqualTo(OneLevel + Slack), "Only the drop back down hurts.");
        });
    }

    /// <summary>A map being edited in mapping is paused, and nothing on it may fall away while it is.</summary>
    [Test]
    public async Task NothingFallsOnAPausedMap()
    {
        MapId air = default;
        EntityUid hero = default;
        await Server.WaitPost(() =>
        {
            var bottom = Level();
            air = Level(floor: false);
            Combine(bottom, air);
            Maps.SetPaused(air, true);
            hero = Hero(air);
        });

        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(air));
        });
    }
    /// <summary>
    /// Stairs: a ramp on the lower level at the tile given, climbing north, with the tile above its top left open on
    /// the upper level.
    /// </summary>
    private EntityUid Stairs(MapId low, MapId high, int x, int y)
    {
        Open(high, x, y);
        return SEntMan.SpawnAtPosition("ZLZLevelStairsSteel", At(low, x, y));
    }

    /// <summary>Puts the hero so far north of the middle of that tile on whatever level it is on now.</summary>
    private void Step(EntityUid hero, int x, int y, float north)
    {
        var coords = At(MapOf(hero), x, y).Offset(new Vector2(0, north));
        SEntMan.System<SharedTransformSystem>().SetCoordinates(hero, coords);
        SEntMan.System<SharedPhysicsSystem>().WakeBody(hero);
    }
    [Test]
    public async Task StairsCarryYouUpToTheLevelAbove()
    {
        MapId high = default;
        EntityUid hero = default;
        await Server.WaitPost(() =>
        {
            var low = Level();
            high = Level();
            Combine(low, high);
            Stairs(low, high, 0, 0);

            hero = Hero(low, 0, -2);
            Step(hero, 0, 0, 0.45f);
        });

        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(high), "The top of the ramp is the floor of the level above.");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(hero), Is.False);
        });
    }
    /// <summary>
    /// The renderer draws the levels below only where something can be seen through. Every grid in view counts: a
    /// lattice on a small grid over a floored one is an opening, and the floor of one grid covers the open sky past
    /// the edge of another. The old search looked only at the grid under the view's corner.
    /// </summary>
    [Test]
    public async Task AnOpeningOnAnyGridInViewCounts()
    {
        await Server.WaitAssertion(() =>
        {
            var level = Level(half: 12);
            var map = Maps.GetMapOrInvalid(level);
            var zLevels = SEntMan.System<ZLSharedZLevelsSystem>();
            var tiles = Server.ResolveDependency<ITileDefinitionManager>();

            // A small grid over the big one's floor, east of the middle: plating, with a lattice at its middle.
            var side = Maps.CreateGridEntity(level);
            SEntMan.System<SharedTransformSystem>().SetWorldPosition(side, new Vector2(5f, 0f));
            for (var x = 0; x <= 2; x++)
            {
                for (var y = 0; y <= 2; y++)
                {
                    var tile = (x, y) == (1, 1) ? tiles["Lattice"] : tiles["Plating"];
                    Maps.SetTile(side.Owner, side.Comp, new Vector2i(x, y), new Tile(tile.TileId));
                }
            }

            Assert.That(zLevels.HasOpeningInView(map, new Box2(-4f, -4f, 2f, 4f)), Is.False,
                "Floor right across the view hides the levels below.");
            Assert.That(zLevels.HasOpeningInView(map, new Box2(-4f, -4f, 9f, 4f)), Is.True,
                "The lattice on the small grid shows them, though the view's corner is on the big one.");

            Maps.SetTile(side.Owner, side.Comp, new Vector2i(1, 1), new Tile(tiles["Plating"].TileId));
            Assert.That(zLevels.HasOpeningInView(map, new Box2(-4f, -4f, 9f, 4f)), Is.False,
                "Round the small grid the big one's floor covers what would be open sky past its edge.");
            Assert.That(zLevels.HasOpeningInView(map, new Box2(8f, -4f, 15f, 4f)), Is.True,
                "Past the big grid's edge there is open sky.");
        });
    }
    /// <summary>Every stair prototype spawns anchored and is high ground.</summary>
    [TestCase("ZLZLevelStairsSteel")]
    [TestCase("ZLZLevelStairsWhite")]
    [TestCase("ZLZLevelStairsDark")]
    [TestCase("ZLZLevelStairsWood")]
    public async Task EveryRampIsHighGround(string id)
    {
        await Server.WaitAssertion(() =>
        {
            var low = Level();
            var ramp = SEntMan.SpawnAtPosition(id, At(low, 0, 0));
            Assert.That(SEntMan.HasComponent<ZLZLevelHighGroundComponent>(ramp));
            Assert.That(SEntMan.GetComponent<TransformComponent>(ramp).Anchored);
        });
    }
    [Test]
    public async Task StairsCarryYouDownWithoutAFall()
    {
        MapId low = default;
        MapId high = default;
        EntityUid hero = default;
        await Server.WaitPost(() =>
        {
            low = Level();
            high = Level();
            Combine(low, high);
            Stairs(low, high, 0, 0);

            hero = Hero(high, 0, 2);
            Step(hero, 0, 0, 0.45f);
        });

        await Pair.RunTicksSync(15);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(high), "The open tile over the top of the stairs is not a hole.");
        });

        // Down the ramp, a bit at a time, as a walker would.
        for (var north = 0.3f; north >= -0.45f; north -= 0.15f)
        {
            var at = north;
            await Server.WaitPost(() => Step(hero, 0, 0, at));
            await Pair.RunTicksSync(5);
        }

        await Server.WaitPost(() => Step(hero, 0, -1, 0f));
        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(low), "The foot of the ramp is the lower level.");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(hero), Is.False);
        });
    }
    /// <summary>
    /// A stair rail over a two-tile opening, turned for a stair climbing <paramref name="climb"/>: its sides and its
    /// far end are rails a creature cannot cross, and its arrival end and both open tiles are clear. It holds its place
    /// over the empty tiles.
    /// </summary>
    [TestCase(0, 1)]
    [TestCase(1, 0)]
    [TestCase(0, -1)]
    [TestCase(-1, 0)]
    public async Task AStairRailClosesItsSidesAndFarEndInEveryDirection(int climbX, int climbY)
    {
        var climb = new Vector2i(climbX, climbY);
        var side = new Vector2i(climb.Y, -climb.X);
        EntityUid rail = default;
        await Server.WaitPost(() =>
        {
            var high = Level();
            Open(high, 0, 0);
            Open(high, -climb.X, -climb.Y);
            rail = SEntMan.SpawnAtPosition("ZLStairOutline", At(high, 0, 0));
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(rail, Turn(-climb));
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.System<SharedTransformSystem>();
            var matrix = xform.GetWorldMatrix(rail);
            var boxes = new List<Box2>();
            foreach (var fixture in SEntMan.GetComponent<FixturesComponent>(rail).Fixtures.Values)
            {
                Assert.That(fixture.Hard, $"Climbing {climb}: each rail is hard.");
                Assert.That(fixture.CollisionLayer & (int) CollisionGroup.MobMask, Is.Not.Zero,
                    $"Climbing {climb}: a walking creature is stopped by the rail.");
                // The loader turns each box into a polygon: the rail is the box round its corners in the world.
                var poly = (PolygonShape) fixture.Shape;
                var first = Vector2.Transform(poly.Vertices[0], matrix);
                var box = new Box2(first, first);
                for (var i = 1; i < poly.VertexCount; i++)
                {
                    box = box.ExtendToContain(Vector2.Transform(poly.Vertices[i], matrix));
                }

                boxes.Add(box);
            }

            var centre = xform.GetWorldPosition(rail);
            var back = centre - (Vector2) climb;
            bool Railed(Vector2 point) => boxes.Exists(box => box.Contains(point));
            Vector2 Off(Vector2 at, Vector2i way) => at + (Vector2) way * 0.46f;

            Assert.Multiple(() =>
            {
                Assert.That(Railed(Off(centre, side)) && Railed(Off(centre, -side)),
                    $"Climbing {climb}: both sides of the stair's tile are railed.");
                Assert.That(Railed(Off(back, side)) && Railed(Off(back, -side)),
                    $"Climbing {climb}: both sides of the tile behind it are railed.");
                Assert.That(Railed(Off(back, -climb)), $"Climbing {climb}: the far end is railed.");
                Assert.That(Railed(Off(centre, climb)), Is.False, $"Climbing {climb}: the end at the arrival is open.");
                Assert.That(Railed(centre) || Railed(back), Is.False, $"Climbing {climb}: the middle of the opening is open.");
                Assert.That(SEntMan.GetComponent<PhysicsComponent>(rail).BodyType, Is.EqualTo(BodyType.Static),
                    $"Climbing {climb}: it holds its place over the open tiles.");
            });
        });
    }
    /// <summary>The turn that brings a front mapped facing south round to face <paramref name="front"/>.</summary>
    private static Angle Turn(Vector2i front)
    {
        return front switch
        {
            { X: > 0 } => Angle.FromDegrees(90),
            { Y: > 0 } => Angle.FromDegrees(180),
            { X: < 0 } => Angle.FromDegrees(270),
            _ => Angle.Zero,
        };
    }

    /// <summary>A rail round the opening does not stop anyone walking in from the arrival and down the stairs.</summary>
    [Test]
    public async Task AStairRailLetsYouWalkInAndDown()
    {
        MapId low = default;
        EntityUid hero = default;
        await Server.WaitPost(() =>
        {
            low = Level();
            var high = Level();
            Combine(low, high);
            Stairs(low, high, 0, 0);
            Open(high, 0, -1);
            SEntMan.SpawnAtPosition("ZLStairOutline", At(high, 0, 0));

            hero = Hero(high, 0, 2);
            Step(hero, 0, 0, 0.45f);
        });

        await Pair.RunTicksSync(15);

        for (var north = 0.3f; north >= -0.45f; north -= 0.15f)
        {
            var at = north;
            await Server.WaitPost(() => Step(hero, 0, 0, at));
            await Pair.RunTicksSync(5);
        }

        await Server.WaitPost(() => Step(hero, 0, -1, 0f));
        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(low), "Through the open end and down the ramp to the lower level.");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(hero), Is.False, "Walking down past the rail is not a fall.");
        });
    }
    /// <summary>
    /// With gravity off on both levels nobody falls into an opening. A stair is still a way down, with a rail
    /// or without: whoever is in the stairwell has weight, over the opening and on the stair below it.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AStairGivesWeightWhereThereIsNone(bool railed)
    {
        MapId low = default;
        MapId high = default;
        EntityUid hero = default;
        await Server.WaitPost(() =>
        {
            low = Level(gravity: false);
            high = Level(gravity: false);
            Combine(low, high);
            Stairs(low, high, 0, 0);
            if (railed)
                SEntMan.SpawnAtPosition("ZLStairOutline", At(high, 0, 0));

            hero = Hero(high, 0, 2);
        });

        await Pair.RunTicksSync(15);

        // Onto the top of the stair, which is at the upper level's height, and then south down its slope.
        for (var north = 0.3f; north >= -0.45f; north -= 0.15f)
        {
            var at = north;
            await Server.WaitPost(() => Step(hero, 0, 0, at));
            await Pair.RunTicksSync(5);
        }

        // The steps are jumps of a sixth of a tile, quicker than a body settles: it is given a second to come down.
        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            var zPhysics = SEntMan.GetComponent<ZLZPhysicsComponent>(hero);
            Assert.That(zPhysics.InStairwell, Is.True);
            Assert.That(SEntMan.GetComponent<GravityAffectedComponent>(hero).Weightless, Is.False);
            Assert.That(MapOf(hero), Is.EqualTo(low), "The stairwell gives weight, so the stair is gone down.");
            Assert.That(zPhysics.LocalPosition, Is.EqualTo(zPhysics.CachedGroundHeight).Within(0.02f),
                "And the slope is followed down, not floated over.");
            Assert.That(zPhysics.LocalPosition, Is.LessThan(0.9f), "The foot of the stair is lower than its top.");
        });

        // Off the stair and well past its foot, the weight is gone again.
        await Server.WaitPost(() => Step(hero, 0, -3, 0f));
        await Pair.RunTicksSync(15);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<ZLZPhysicsComponent>(hero).InStairwell, Is.False);
            Assert.That(SEntMan.GetComponent<GravityAffectedComponent>(hero).Weightless, Is.True);
        });
    }

    /// <summary>
    /// With the ledge grace on, a mob over a hole stays at floor height for that long, loses the wait as it gets
    /// back onto floor, and falls once the wait is over. A crate gets none.
    /// </summary>
    [Test]
    public async Task AMobHangsOverAHoleForTheGraceThenFalls()
    {
        MapId low = default;
        MapId high = default;
        EntityUid hero = default;
        EntityUid crate = default;
        var cfg = Server.ResolveDependency<IConfigurationManager>();
        await Server.WaitPost(() =>
        {
            cfg.SetCVar(ZLCVars.LedgeGrace, 1f);
            low = Level();
            high = Level();
            Combine(low, high);
            Open(high, 0, 0);
            Open(high, 2, 0);
            hero = Hero(high, 0, 2);
        });

        try
        {
            await Pair.RunTicksSync(10);
            await Server.WaitPost(() =>
            {
                Step(hero, 0, 0, 0f);
                crate = SEntMan.SpawnAtPosition("CrateGenericSteel", At(high, 2, 0));
            });
            await Seconds(0.5f);

            await Server.WaitAssertion(() =>
            {
                Assert.That(MapOf(hero), Is.EqualTo(high), "Half a second in, the mob is still over the hole.");
                Assert.That(SEntMan.GetComponent<ZLZPhysicsComponent>(hero).LocalPosition, Is.EqualTo(0f).Within(0.01f),
                    "And at floor height, not sinking.");
                Assert.That(SEntMan.HasComponent<ZLLedgeGraceComponent>(hero));
                Assert.That(MapOf(crate), Is.EqualTo(low), "A crate does not wait.");
            });

            // Back onto floor inside the wait: it is over, and the next gap gets a whole one.
            await Server.WaitPost(() => Step(hero, 0, 2, 0f));
            await Pair.RunTicksSync(5);
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.HasComponent<ZLLedgeGraceComponent>(hero), Is.False);
                Assert.That(MapOf(hero), Is.EqualTo(high));
            });

            await Server.WaitPost(() => Step(hero, 0, 0, 0f));
            await Seconds(0.8f);
            await Server.WaitAssertion(() => Assert.That(MapOf(hero), Is.EqualTo(high), "A whole second again."));

            await Seconds(1.2f);
            await Server.WaitAssertion(() =>
            {
                Assert.That(MapOf(hero), Is.EqualTo(low), "The wait over, it falls.");
                Assert.That(SEntMan.HasComponent<ZLLedgeGraceComponent>(hero), Is.False, "On the floor below the marker is gone.");
            });
        }
        finally
        {
            await Server.WaitPost(() => cfg.SetCVar(ZLCVars.LedgeGrace, 0f));
        }
    }

    /// <summary>
    /// A wall ladder on the lower level at that tile, hanging on a wall north of it, with the tile above it open. The
    /// grip zone is the wall side of its tile.
    /// </summary>
    private EntityUid Ladder(MapId low, MapId high, int x, int y)
    {
        SEntMan.SpawnAtPosition("WallSolid", At(low, x, y + 1));
        var ladder = SEntMan.SpawnAtPosition("ZLLadder", At(low, x, y));
        Open(high, x, y);
        return ladder;
    }

    [Test]
    public async Task WalkingIntoALadderTakesHold()
    {
        EntityUid hero = default;
        await Server.WaitPost(() =>
        {
            var low = Level();
            var high = Level();
            Combine(low, high);
            Ladder(low, high, 0, 0);

            hero = Hero(low, 0, -2);
            Step(hero, 0, 0, 0.2f);
        });

        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ZLLadderClimberComponent>(hero), "Touching the wall side of the ladder tile takes hold.");
        });
    }
    /// <summary>
    /// The opening over a ladder is the way onto it: whoever steps into its wall side takes the ladder and goes down
    /// without a fall.
    /// </summary>
    [Test]
    public async Task SteppingIntoALaddersOpeningGoesDown()
    {
        MapId low = default;
        EntityUid hero = default;
        EntityUid bystander = default;
        await Server.WaitPost(() =>
        {
            low = Level();
            var high = Level();
            Combine(low, high);
            Ladder(low, high, 0, 0);

            bystander = Hero(low, 3, 3);
            hero = Hero(high, 0, -2);
        });

        await Pair.RunTicksSync(10);
        // On the wall side of the opening, where the ladder hangs.
        await Server.WaitPost(() => Step(hero, 0, 0, 0.2f));
        await Seconds(3f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(hero), Is.EqualTo(low), "It went down the ladder's opening.");
            Assert.That(FallDamage(hero, bystander), Is.EqualTo(0f).Within(0.5f), "Holding the ladder on the way, it took no fall.");
        });
    }

    [Test]
    public async Task GhostsCanShiftLevels()
    {
        await Server.WaitAssertion(() =>
        {
            var low = Level();
            var high = Level();
            Combine(low, high);
            var ghost = SEntMan.SpawnAtPosition("MobObserver", At(low, 0, 0));

            var mover = SEntMan.GetComponent<ZLZLevelGhostMoverComponent>(ghost);
            Assert.That(mover.ZLevelUpActionEntity, Is.Not.Null, "The ghost should get its action buttons.");
            Assert.That(mover.ZLevelDownActionEntity, Is.Not.Null);
            Assert.That(Levels.TryMoveUp(ghost));
            Assert.That(MapOf(ghost), Is.EqualTo(high));
            Assert.That(Levels.TryMoveUp(ghost), Is.False, "There is nothing higher.");
        });
    }
}
