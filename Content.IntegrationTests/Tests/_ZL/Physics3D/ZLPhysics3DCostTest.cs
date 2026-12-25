using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.ZL;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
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
            foreach (var tile in Maps.GetAllTiles(grid.Owner, grid.Comp))
            {
                // Clear floor only.
                var anchored = Maps.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile.GridIndices);
                var free = true;
                while (anchored.MoveNext(out var uid))
                {
                    free &= !SEntMan.TryGetComponent(uid, out PhysicsComponent body) || !body.CanCollide || !body.Hard;
                }

                if (free)
                    tiles.Add(Maps.GridTileToLocal(grid.Owner, grid.Comp, tile.GridIndices));
            }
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
}
