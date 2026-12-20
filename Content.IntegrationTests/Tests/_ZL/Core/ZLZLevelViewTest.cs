// Z-level improvements by Monolith and erisws (eris-pzn2), adapted via CarpFinder for SpaceStation-Zlevels.

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Content.Server.Gravity;
using Content.Server.ZL.Core;
using Content.Shared.ZL.Core;
using Content.Shared.Maps;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.ZL.Core;

/// <summary>
/// A player sees the level below: the server keeps an eye on each level in view for the player's session, so what
/// stands on the level below is sent to the client. Levels here are maps holding a grid each.
/// </summary>
[TestFixture]
[TestOf(typeof(ZLZLevelsSystem))]
public sealed class ZLZLevelViewTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string Thing = "MobHuman";

    private SharedMapSystem Maps => SEntMan.System<SharedMapSystem>();
    private ZLZLevelsSystem Levels => SEntMan.System<ZLZLevelsSystem>();

    /// <summary>A map with a square of floor round the middle, on a grid of its own.</summary>
    private (EntityUid Map, Entity<MapGridComponent> Grid) Level()
    {
        var map = Maps.CreateMap(out var id);
        var grid = Maps.CreateGridEntity(id);
        var plating = Server.ResolveDependency<ITileDefinitionManager>()["Plating"];
        for (var x = -4; x <= 4; x++)
        {
            for (var y = -4; y <= 4; y++)
            {
                Maps.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), new Tile(plating.TileId));
            }
        }

        return (map, grid);
    }

    private void Combine(EntityUid low, EntityUid high)
    {
        var network = Levels.CreateMapNetwork();
        Assert.That(Levels.TryAddMapsIntoNetwork(network, new Dictionary<EntityUid, int> { { low, 0 }, { high, 1 } }));
    }

    /// <summary>Whether the player's session has an eye on that map.</summary>
    private bool EyeOn(EntityUid map)
    {
        return Pair.Player!.ViewSubscriptions.Any(eye =>
            SEntMan.TryGetComponent(eye, out TransformComponent xform) && xform.MapUid == map);
    }

    /// <summary>Whether something has a hard fixture, so a body cannot stand where it is.</summary>
    private bool Solid(EntityUid uid)
    {
        return SEntMan.TryGetComponent(uid, out Robust.Shared.Physics.FixturesComponent fixtures) &&
               fixtures.Fixtures.Values.Any(f => f.Hard);
    }

    /// <summary>Whether the client has the server's entity, somewhere other than nullspace.</summary>
    private bool ClientSees(EntityUid serverUid)
    {
        var net = SEntMan.GetNetEntity(serverUid);
        return CEntMan.TryGetEntity(net, out var local) &&
               CEntMan.TryGetComponent(local, out TransformComponent xform) &&
               xform.MapID != MapId.Nullspace;
    }

    [Test]
    public async Task FiveLevelsBelowAreVisibleButTheSixthIsNot()
    {
        await Server.WaitPost(() => Server.CfgMan.SetCVar(CVars.NetPVS, true));
        var maps = new EntityUid[7];
        var cargo = new EntityUid[6];
        await Server.WaitAssertion(() =>
        {
            var depths = new Dictionary<EntityUid, int>();
            for (var depth = 0; depth < maps.Length; depth++)
            {
                var level = Level();
                maps[depth] = level.Map;
                depths.Add(level.Map, depth);
                var tile = Maps.GridTileToLocal(level.Grid, level.Grid.Comp, Vector2i.Zero);
                if (depth < cargo.Length)
                    cargo[depth] = SEntMan.SpawnAtPosition("CrateGenericSteel", tile);
                else
                    Server.PlayerMan.SetAttachedEntity(Pair.Player!, SEntMan.SpawnAtPosition("MobHuman", tile));
            }

            Assert.That(Levels.TryAddMapsIntoNetwork(Levels.CreateMapNetwork(), depths));
        });

        await Pair.RunTicksSync(45);
        await Server.WaitAssertion(() =>
        {
            Assert.That(EyeOn(maps[0]), Is.False);
            for (var depth = 1; depth <= 5; depth++)
                Assert.That(EyeOn(maps[depth]), Is.True, $"Missing eye at depth {depth}");
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientSees(cargo[0]), Is.False);
            for (var depth = 1; depth <= 5; depth++)
                Assert.That(ClientSees(cargo[depth]), Is.True, $"Missing cargo at depth {depth}");
        });
    }

    [Test]
    public async Task OnlyNearbyTransitDecksGetAnEye()
    {
        // The integration pool turns spatial PVS off by default.
        await Server.WaitPost(() => Server.CfgMan.SetCVar(CVars.NetPVS, true));
        EntityUid hero = default, near = default, far = default, cargo = default, remote = default;
        await Server.WaitPost(() =>
        {
            var low = Level();
            var high = Level();
            Combine(low.Map, high.Map);
            hero = SEntMan.SpawnAtPosition("MobHuman", Maps.GridTileToLocal(low.Grid, low.Grid.Comp, Vector2i.Zero));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, hero);

            (EntityUid Map, EntityUid Cargo) AddGap(float x)
            {
                var gap = Level();
                SEntMan.System<SharedTransformSystem>().SetWorldPosition(gap.Grid, new Vector2(x, 0));
                var transit = SEntMan.AddComponent<ZLZTransitMapComponent>(gap.Map);
                transit.LowerMap = low.Map;
                transit.UpperMap = high.Map;
                transit.PrimaryGrid = gap.Grid;
                var crate = SEntMan.SpawnAtPosition("CrateGenericSteel", Maps.GridTileToLocal(gap.Grid, gap.Grid.Comp, Vector2i.Zero));
                return (gap.Map, crate);
            }

            (near, cargo) = AddGap(0);
            (far, remote) = AddGap(300);
        });
        await Pair.RunTicksSync(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(EyeOn(near));
            Assert.That(EyeOn(far), Is.False);
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientSees(cargo));
            Assert.That(ClientSees(remote), Is.False);
        });
        await Server.WaitPost(() => SEntMan.DeleteEntity(near));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(EyeOn(near), Is.False);
            Assert.That(EyeOn(far), Is.False);
        });
    }

    [Test]
    public async Task ClimbingALevelKeepsTheLevelBelowInView()
    {
        (EntityUid Map, Entity<MapGridComponent> Grid) low = default, high = default;
        EntityUid hero = default, thing = default;

        await Server.WaitPost(() =>
        {
            low = Level();
            high = Level();
            Combine(low.Map, high.Map);

            hero = SEntMan.SpawnAtPosition("MobHuman", Maps.GridTileToLocal(low.Grid, low.Grid.Comp, Vector2i.Zero));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, hero);
        });

        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ZLZLevelViewerComponent>(hero), "A player's body is a viewer.");
            Assert.That(EyeOn(high.Map), "Standing on the lower level, the player has an eye on the level above.");

            // Up a level, as stairs take a walker.
            Assert.That(Levels.TryMove(hero, 1), "The hero moves up a level.");
        });

        await Pair.RunTicksSync(30);

        await Server.WaitPost(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(hero).MapUid, Is.EqualTo(high.Map));
            thing = SEntMan.SpawnAtPosition(Thing, Maps.GridTileToLocal(low.Grid, low.Grid.Comp, new Vector2i(1, 1)));
        });

        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(EyeOn(low.Map), "On the upper level the player has an eye on the level below.");
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientSees(thing), "What stands on the level below reaches the client.");
        });
    }

    /// <summary>The player's eye on that map, or null.</summary>
    private EntityUid? EyeFor(EntityUid map)
    {
        foreach (var eye in Pair.Player!.ViewSubscriptions)
        {
            if (SEntMan.TryGetComponent(eye, out TransformComponent xform) && xform.MapUid == map)
                return eye;
        }

        return null;
    }

    /// <summary>
    /// Changing level keeps every eye still wanted: the eye on the bottom level is the same one after a step down
    /// from the top, and only the level just left gets a new eye.
    /// </summary>
    [Test]
    public async Task ChangingLevelKeepsTheEyesItCanReuse()
    {
        (EntityUid Map, Entity<MapGridComponent> Grid) bottom = default, middle = default, top = default;
        EntityUid hero = default;
        EntityUid? bottomEye = null;

        await Server.WaitPost(() =>
        {
            bottom = Level();
            middle = Level();
            top = Level();
            var network = Levels.CreateMapNetwork();
            Assert.That(Levels.TryAddMapsIntoNetwork(network,
                new Dictionary<EntityUid, int> { { bottom.Map, 0 }, { middle.Map, 1 }, { top.Map, 2 } }));

            hero = SEntMan.SpawnAtPosition("MobHuman", Maps.GridTileToLocal(top.Grid, top.Grid.Comp, Vector2i.Zero));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, hero);
        });

        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            bottomEye = EyeFor(bottom.Map);
            Assert.That(bottomEye, Is.Not.Null, "From the top level the player has an eye on the bottom one.");
            Assert.That(EyeFor(top.Map), Is.Null, "No eye on the level the player stands on.");
            Assert.That(Levels.TryMove(hero, -1), "The hero moves down a level.");
        });

        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(EyeFor(bottom.Map), Is.EqualTo(bottomEye), "The bottom level's eye is kept.");
            Assert.That(EyeFor(top.Map), Is.Not.Null, "The level just left now has an eye.");
            Assert.That(EyeFor(middle.Map), Is.Null, "No eye on the level the player stands on.");
        });
    }

    /// <summary>
    /// The client simulates only its own body: a crate dropped through a hole is never marked awake there, so the
    /// client's physics step never walks it.
    /// </summary>
    [Test]
    public async Task TheClientWakesNoBodyItDoesNotPredict()
    {
        (EntityUid Map, Entity<MapGridComponent> Grid) low = default, high = default;
        EntityUid crate = default;

        await Server.WaitPost(() =>
        {
            low = Level();
            high = Level();
            Combine(low.Map, high.Map);
            var hero = SEntMan.SpawnAtPosition("MobHuman", Maps.GridTileToLocal(low.Grid, low.Grid.Comp, new Vector2i(-2, -2)));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, hero);
            Maps.SetTile(high.Grid.Owner, high.Grid.Comp, new Vector2i(2, 2), Tile.Empty);
            crate = SEntMan.SpawnAtPosition("CrateGenericSteel", Maps.GridTileToLocal(high.Grid, high.Grid.Comp, new Vector2i(2, 2)));
        });

        var everAwake = false;
        for (var t = 0; t < 60; t++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                if (CEntMan.TryGetEntity(SEntMan.GetNetEntity(crate), out var local) &&
                    CEntMan.HasComponent<ZLZActiveComponent>(local.Value))
                    everAwake = true;
            });
        }

        Assert.That(everAwake, Is.False, "The server alone steps a body the client does not predict.");
    }

    /// <summary>
    /// The player's own body, resting and asleep on the client, wakes there when the server launches it, so its
    /// height is predicted again and not drawn from raw states.
    /// </summary>
    [Test]
    public async Task TheClientWakesItsOwnBodyWhenTheServerLaunchesIt()
    {
        EntityUid hero = default;
        await Server.WaitPost(() =>
        {
            var low = Level();
            var high = Level();
            Combine(low.Map, high.Map);
            hero = SEntMan.SpawnAtPosition("MobHuman", Maps.GridTileToLocal(low.Grid, low.Grid.Comp, Vector2i.Zero));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, hero);
        });

        await Pair.RunTicksSync(150);

        EntityUid local = default;
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetEntity(SEntMan.GetNetEntity(hero), out var found));
            local = found!.Value;
            Assert.That(CEntMan.HasComponent<ZLZActiveComponent>(local), Is.False, "At rest the body sleeps.");
        });

        await Server.WaitPost(() => SEntMan.System<Content.Shared.ZL.Core.ZLSharedZLevelsSystem>()
            .SetZVelocity(hero, 3f));

        var woke = false;
        for (var t = 0; t < 10 && !woke; t++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => woke = CEntMan.HasComponent<ZLZActiveComponent>(local));
        }

        Assert.That(woke, "Launched by the server, the body is awake on the client again.");
    }

    /// <summary>
    /// With prediction off the client still steps no body it does not predict: a crate held in mid-air on the client
    /// stays where the server last put it.
    /// </summary>
    [Test]
    public async Task OutsidePredictionTheClientStepsNothing()
    {
        (EntityUid Map, Entity<MapGridComponent> Grid) low = default, high = default;
        EntityUid crate = default;
        await Server.WaitPost(() =>
        {
            low = Level();
            high = Level();
            Combine(low.Map, high.Map);
            var hero = SEntMan.SpawnAtPosition("MobHuman", Maps.GridTileToLocal(low.Grid, low.Grid.Comp, new Vector2i(-2, -2)));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, hero);
            crate = SEntMan.SpawnAtPosition("CrateGenericSteel", Maps.GridTileToLocal(low.Grid, low.Grid.Comp, new Vector2i(2, 2)));
        });

        await Pair.RunTicksSync(30);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetEntity(SEntMan.GetNetEntity(crate), out var found));
            var local = found!.Value;
            var z = CEntMan.GetComponent<ZLZPhysicsComponent>(local);
            z.LocalPosition = 0.5f;
            CEntMan.EnsureComponent<ZLZActiveComponent>(local);
            var zLevels = CEntMan.System<Content.Shared.ZL.Core.ZLSharedZLevelsSystem>();
            for (var i = 0; i < 10; i++)
            {
                zLevels.StepBodies(prediction: false, 1f / 30f);
            }

            Assert.That(z.LocalPosition, Is.EqualTo(0.5f), "The client did not move a body it does not predict.");
        });
    }

    /// <summary>
    /// The client draws another body's height eased, and only while it is off its floor: a crate that falls a level
    /// is marked on the client as it falls and unmarked once it has landed.
    /// </summary>
    [Test]
    public async Task TheClientDrawsAFallingBodyAndForgetsItOnceLanded()
    {
        (EntityUid Map, Entity<MapGridComponent> Grid) low = default, high = default;
        EntityUid crate = default;

        await Server.WaitPost(() =>
        {
            low = Level();
            SEntMan.System<GravitySystem>().EnableGravity(low.Grid.Owner);
            high = Level();
            Combine(low.Map, high.Map);

            var hero = SEntMan.SpawnAtPosition("MobHuman", Maps.GridTileToLocal(low.Grid, low.Grid.Comp, Vector2i.Zero));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, hero);
        });

        await Pair.RunTicksSync(30);

        await Server.WaitPost(() =>
        {
            Maps.SetTile(high.Grid.Owner, high.Grid.Comp, new Vector2i(2, 2), Tile.Empty);
            crate = SEntMan.SpawnAtPosition("CrateGenericSteel", Maps.GridTileToLocal(high.Grid, high.Grid.Comp, new Vector2i(2, 2)));
        });

        var marked = false;
        for (var i = 0; i < 60 && !marked; i++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                if (CEntMan.TryGetEntity(SEntMan.GetNetEntity(crate), out var local))
                    marked |= CEntMan.HasComponent<Content.Client.ZL.Core.ZLZVisualHeightComponent>(local);
            });
        }

        await Pair.RunTicksSync(90);

        // A headless test client renders no frames, so half a second of them is run here: the drawn height eases
        // down to the floor, and a settled body is let go.
        await Client.WaitPost(() =>
        {
            for (var i = 0; i < 30; i++)
            {
                CEntMan.FrameUpdate(1f / 60f);
            }
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(crate).MapUid, Is.EqualTo(low.Map), "The crate fell.");
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(marked, "While it fell the client drew its height.");
            Assert.That(CEntMan.TryGetEntity(SEntMan.GetNetEntity(crate), out var local));
            Assert.That(CEntMan.HasComponent<Content.Client.ZL.Core.ZLZVisualHeightComponent>(local!.Value), Is.False,
                "Landed, it is no longer visited every frame.");
        });
    }

    [Test]
    public async Task APlayerPutOnTheUpperLevelSeesTheLevelBelow()
    {
        (EntityUid Map, Entity<MapGridComponent> Grid) low = default, high = default;
        EntityUid thing = default;

        await Server.WaitPost(() =>
        {
            low = Level();
            high = Level();
            Combine(low.Map, high.Map);

            thing = SEntMan.SpawnAtPosition(Thing, Maps.GridTileToLocal(low.Grid, low.Grid.Comp, new Vector2i(-1, 1)));
            var hero = SEntMan.SpawnAtPosition("MobHuman", Maps.GridTileToLocal(high.Grid, high.Grid.Comp, Vector2i.Zero));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, hero);
        });

        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(EyeOn(low.Map), "The player has an eye on the level below.");
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientSees(thing), "What stands on the level below reaches the client.");
        });
    }
}
