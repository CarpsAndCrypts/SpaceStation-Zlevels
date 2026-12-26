using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Gravity;
using Content.Server.Hands.Systems;
using Content.Server.ZL.Core;
using Content.Shared.Gravity;
using Content.Shared.Maps;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Physics;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Movement;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>What 3D bodies cost.</summary>
[TestFixture]
public sealed class ZLPhysics3DCostTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    private ZLPhysics3DSystem Worlds => SEntMan.System<ZLPhysics3DSystem>();
    private SharedMapSystem Maps => SEntMan.System<SharedMapSystem>();
    private SharedPhysicsSystem Physics => SEntMan.System<SharedPhysicsSystem>();
    private SharedTransformSystem Transforms => SEntMan.System<SharedTransformSystem>();

    [Test]
    public async Task RestingBodiesAreNotReloaded()
    {
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, true);
        await CreateTestMap();
        var crates = new List<EntityUid>();
        var loads = 0;

        await Server.WaitPost(() =>
        {
            var tile = Maps.GetTileRef(TestMap!.Grid, Vector2i.Zero).Tile;
            for (var x = 0; x < 20; x++)
            {
                for (var y = 0; y < 10; y++)
                {
                    Maps.SetTile(TestMap.Grid, new Vector2i(x, y), tile);
                    crates.Add(SEntMan.SpawnEntity("ZLPhysics3DTestCrate",
                        new EntityCoordinates(TestMap.Grid, new Vector2(x + 0.5f, y + 0.5f))));
                }
            }
        });
        await RunTicksSync(150);
        await Server.WaitPost(() =>
        {
            Assert.That(crates.All(Worlds.IsSimulated));
            loads = Worlds.LoadCount;
        });
        await RunTicksSync(30);

        var before = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            Assert.That(Worlds.LoadCount - loads, Is.Zero);

            // The first of a row, at the second.
            before = Transforms.GetWorldPosition(crates[10]);
            Physics.SetLinearVelocity(crates[0], new Vector2(12f, 0f));
        });
        await RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Transforms.GetWorldPosition(crates[10]).X - before.X, Is.GreaterThan(0.1f), "The hit moved it.");
            Assert.That(Worlds.LoadCount - loads, Is.GreaterThan(0));
        });
    }

    /// <summary>Run by hand, in Release: <c>dotnet test -c Release --filter MeasureOnAStation</c>.</summary>
    [Test]
    [Explicit]
    public async Task MeasureOnAStation()
    {
        MapId map = default;
        var tiles = new List<EntityCoordinates>();

        await Server.WaitPost(() =>
        {
            Assert.That(SEntMan.System<MapLoaderSystem>().TryLoadMap(new ResPath("/Maps/box.yml"), out var loaded, out var grids));
            map = loaded!.Value.Comp.MapId;
            Maps.InitializeMap(map);
            var grid = grids!.MaxBy(x => x.Comp.LocalAABB.Width);
            tiles = ClearFloor(grid);
        });
        await RunTicksSync(60);

        var random = new Random(1);
        var walking = new List<(EntityUid Uid, Vector2 Way)>();
        var moving = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < 20; i++)
            {
                moving.Add(SEntMan.SpawnEntity("CrateGeneric", tiles[random.Next(tiles.Count)]));
            }

            for (var i = 0; i < 10; i++)
            {
                walking.Add((SEntMan.SpawnEntity("MobHuman", tiles[random.Next(tiles.Count)]), Vector2.Zero));
            }
        });

        // Off, on, off, on: the first round also warms everything up.
        for (var round = 0; round < 10; round++)
        {
            var on = round % 2 == 1;
            await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, on);
            await RunTicksSync(150);
            var times = new List<double>();
            var worst = (Time: 0.0, Tick: 0, Collections: "");

            for (var tick = 0; tick < 300; tick++)
            {
                await Server.WaitPost(() =>
                {
                    foreach (var uid in moving)
                    {
                        if (tick % 30 == 0)
                            Physics.SetLinearVelocity(uid, new Angle(random.NextDouble() * Math.Tau).ToVec() * 6f);
                    }

                    for (var i = 0; i < walking.Count; i++)
                    {
                        if (tick % 30 == 0)
                            walking[i] = (walking[i].Uid, new Angle(random.NextDouble() * Math.Tau).ToVec() * 4.5f);

                        Physics.SetLinearVelocity(walking[i].Uid, walking[i].Way);
                    }
                });

                var (gen0, gen1, gen2) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
                var watch = Stopwatch.StartNew();
                await Server.WaitRunTicks(1);
                times.Add(watch.Elapsed.TotalMilliseconds);
                if (times[^1] > worst.Time)
                    worst = (times[^1], tick, $"{GC.CollectionCount(0) - gen0}/{GC.CollectionCount(1) - gen1}/{GC.CollectionCount(2) - gen2}");
            }

            times.Sort();
            TestContext.Out.WriteLine(
                $"MEASURED 3D {(on ? "on " : "off")} average {times.Average():F2} ms, median {times[150]:F2}, 99% {times[296]:F2}, worst {times[^1]:F2} at tick {worst.Tick} with {worst.Collections} collections, {Worlds.BodyCount} bodies");
        }
    }

    private sealed class Person
    {
        public EntityUid Uid;
        public EntityUid Item;
    }

    /// <summary>A station that is a level, with ten players on its clear floor and something in the hand of each.</summary>
    private async Task<(MapId Map, List<Person> People)> CrowdedStation(Random random)
    {
        MapId map = default;
        await Server.WaitPost(() =>
        {
            Assert.That(SEntMan.System<MapLoaderSystem>().TryLoadMap(new ResPath("/Maps/packed.yml"), out var loaded, out var grids));
            map = loaded!.Value.Comp.MapId;
            Maps.InitializeMap(map);
            var grid = grids!.MaxBy(x => x.Comp.LocalAABB.Width);
            SEntMan.EnsureComponent<GravityComponent>(grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(grid.Owner);
            var levels = SEntMan.System<ZLZLevelsSystem>();
            Assert.That(levels.TryAddMapsIntoNetwork(levels.CreateMapNetwork(), new Dictionary<EntityUid, int> { [loaded.Value.Owner] = 0 }));
            _tiles = ClearFloor(grid);
        });

        // Its power, doors and air come to rest.
        await RunTicksSync(300);

        await Server.WaitPost(() => _bodiesBefore = Worlds.BodyCount);
        var people = new List<Person>();
        var sessions = await Server.AddDummySessions(10);
        await Server.WaitPost(() =>
        {
            foreach (var session in sessions)
            {
                var at = _tiles[random.Next(_tiles.Count)];
                var person = new Person { Uid = SEntMan.SpawnEntity("MobHuman", at), Item = SEntMan.SpawnEntity("Wrench", at) };
                Server.PlayerMan.SetAttachedEntity(session, person.Uid);
                people.Add(person);
            }
        });
        return (map, people);
    }

    private List<EntityCoordinates> _tiles = new();
    private int _bodiesBefore;

    /// <summary>Everybody does as they like: a new way each second or so, a jump or a throw every other.</summary>
    private void Act(List<Person> people, Random random, bool jumps = true)
    {
        var hands = SEntMan.System<HandsSystem>();
        foreach (var person in people)
        {
            if (random.Next(30) == 0)
                SEntMan.GetComponent<InputMoverComponent>(person.Uid).HeldMoveButtons = (MoveButtons) (1 << random.Next(4));

            if (random.Next(60) == 0 && jumps)
                SEntMan.System<ZLJumpSystem>().TryJump(person.Uid);

            if (random.Next(60) != 0)
                continue;

            var here = SEntMan.GetComponent<TransformComponent>(person.Uid).Coordinates;
            Transforms.SetCoordinates(person.Item, here);
            if (hands.TryPickupAnyHand(person.Uid, person.Item, checkActionBlocker: false, animate: false))
                hands.ThrowHeldItem(person.Uid, here.Offset(new Angle(random.NextDouble() * Math.Tau).ToVec() * 5f));
        }
    }

    /// <summary>The component states of the last tick that somebody sees, in bytes before compression.</summary>
    private long StateBytes(EntityUid viewer, Dictionary<string, long> byComponent)
    {
        var serializer = Server.ResolveDependency<IRobustSerializer>();
        var last = Server.Timing.CurTick - 1;
        var xform = SEntMan.GetComponent<TransformComponent>(viewer);
        var box = Box2.CenteredAround(Transforms.GetWorldPosition(xform), new Vector2(25f, 25f));
        using var stream = new MemoryStream();
        var query = SEntMan.EntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var meta, out var other))
        {
            if (meta.EntityLastModifiedTick < last || other.MapID != xform.MapID || !box.Contains(Transforms.GetWorldPosition(other)))
                continue;

            foreach (var (_, component) in SEntMan.GetNetComponents(uid))
            {
                if (!component.NetSyncEnabled || component.LastModifiedTick < last)
                    continue;

                if (SEntMan.GetComponentState(SEntMan.EventBus, component, null, last - 1) is not { } state)
                    continue;

                var before = stream.Position;
                serializer.Serialize(stream, state);
                var name = component.GetType().Name;
                byComponent[name] = byComponent.GetValueOrDefault(name) + stream.Position - before;
            }
        }

        return stream.Position;
    }

    /// <summary>Run by hand, in Release: <c>dotnet test -c Release --filter TenPeopleOnAStation</c>.</summary>
    [Test]
    [Explicit]
    public async Task TenPeopleOnAStation()
    {
        var (_, people) = await CrowdedStation(new Random(1));

        // The first two rounds warm everything up. Nobody can jump with 3D off, so there is one with it on without jumps too.
        for (var round = 0; round < 8; round++)
        {
            var on = round is 1 or 3 or 4 or 6 or 7;
            var jumps = round is not (4 or 7);
            var random = new Random(2);
            var byComponent = new Dictionary<string, long>();
            await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, on);
            await RunTicksSync(150);
            var times = new List<double>();
            var bytes = 0L;
            var ticks = round < 2 ? 600 : 1800;

            for (var tick = 0; tick < ticks; tick++)
            {
                await Server.WaitPost(() => Act(people, random, jumps));
                var watch = Stopwatch.StartNew();
                await Server.WaitRunTicks(1);
                times.Add(watch.Elapsed.TotalMilliseconds);
                await Server.WaitPost(() => bytes += people.Sum(person => StateBytes(person.Uid, byComponent)));
            }

            times.Sort();
            TestContext.Out.WriteLine(
                $"MEASURED ten people, 3D {(on ? "on " : "off")} average {times.Average():F2} ms, 99% {times[ticks * 99 / 100]:F2}, worst {times[^1]:F2}, {(double) bytes / ticks / people.Count:F0} bytes per tick and player, {Worlds.BodyCount} bodies{(jumps ? "" : ", no jumps")}: "
                + string.Join(", ", byComponent.OrderByDescending(x => x.Value).Take(8).Select(x => $"{x.Key} {(double) x.Value / ticks / people.Count:F1}")));
        }
    }

    [Test]
    public async Task ALongRoundLeavesNothingBehind()
    {
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, true);
        var random = new Random(1);
        var (map, people) = await CrowdedStation(random);
        var before = _bodiesBefore;

        for (var tick = 0; tick < 300; tick++)
        {
            await Server.WaitPost(() => Act(people, random));
            await Server.WaitRunTicks(1);
        }

        await Server.WaitPost(() =>
        {
            foreach (var person in people)
            {
                SEntMan.DeleteEntity(person.Uid);
                SEntMan.DeleteEntity(person.Item);
            }
        });
        await RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(before, Is.GreaterThan(100), "The station has loose things of its own.");
            Assert.That(Worlds.BodyCount, Is.EqualTo(before));

            var query = SEntMan.EntityQueryEnumerator<ZLZPhysicsComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var height, out var xform))
            {
                if (xform.MapID == map)
                    Assert.That(height.LocalPosition, Is.InRange(0f, 1f), SEntMan.ToPrettyString(uid).ToString());
            }

            SEntMan.DeleteEntity(Maps.GetMap(map));
        });
        await RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(Worlds.BodyCount, Is.Zero));
    }

    private List<EntityCoordinates> ClearFloor(Entity<MapGridComponent> grid)
    {
        var tiles = new List<EntityCoordinates>();
        foreach (var tile in Maps.GetAllTiles(grid.Owner, grid.Comp))
        {
            var anchored = Maps.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile.GridIndices);
            var free = true;
            while (anchored.MoveNext(out var uid))
            {
                free &= !SEntMan.TryGetComponent(uid, out PhysicsComponent body) || !body.CanCollide || !body.Hard;
            }

            if (free)
                tiles.Add(Maps.GridTileToLocal(grid.Owner, grid.Comp, tile.GridIndices));
        }

        return tiles;
    }
}
