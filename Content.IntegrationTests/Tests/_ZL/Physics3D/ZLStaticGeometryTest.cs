using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.ZL.Core;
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

/// <summary>The 3D colliders made from tiles and anchored entities.</summary>
[TestFixture]
public sealed class ZLStaticGeometryTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    private ZLPhysics3DSystem Worlds => SEntMan.System<ZLPhysics3DSystem>();
    private ZLStaticGeometrySystem Geometry => SEntMan.System<ZLStaticGeometrySystem>();
    private SharedMapSystem Maps => SEntMan.System<SharedMapSystem>();
    private SharedPhysicsSystem Physics => SEntMan.System<SharedPhysicsSystem>();
    private SharedTransformSystem Transforms => SEntMan.System<SharedTransformSystem>();

    private EntityUid Grid => TestMap!.Grid.Owner;

    private async Task Start()
    {
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, true);
        await CreateTestMap();
        await Server.WaitPost(() => Floor(Grid));
    }

    private Tile Plating => Maps.GetTileRef(TestMap!.Grid, Vector2i.Zero).Tile;

    private void Floor(EntityUid grid)
    {
        for (var x = -3; x <= 12; x++)
        {
            for (var y = -3; y <= 3; y++)
            {
                SetTile(grid, x, y, Plating);
            }
        }
    }

    private void SetTile(EntityUid grid, int x, int y, Tile tile)
    {
        Maps.SetTile(grid, SEntMan.GetComponent<MapGridComponent>(grid), new Vector2i(x, y), tile);
    }

    /// <summary>Spawned in the middle of a tile, so that an anchored one keeps its place.</summary>
    private EntityUid Spawn(string id, int x, int y = 0, EntityUid? grid = null)
    {
        return SEntMan.SpawnEntity(id, new EntityCoordinates(grid ?? Grid, new Vector2(x + 0.5f, y + 0.5f)));
    }

    private void Push(EntityUid uid, float x) => Physics.SetLinearVelocity(uid, new Vector2(x, 0f));

    private float X(EntityUid uid) => Transforms.GetWorldPosition(uid).X;

    private float Speed(EntityUid uid) => SEntMan.GetComponent<PhysicsComponent>(uid).LinearVelocity.X;

    private (float Bottom, float Top) Heights(EntityUid uid)
    {
        Assert.That(Geometry.TryGetHeights(uid, out var bottom, out var top), $"{SEntMan.ToPrettyString(uid)} has a collider.");
        return (bottom, top);
    }

    [Test]
    public async Task AWallIsFullHeightAndATableIsNot()
    {
        await Start();
        EntityUid wall = default, table = default;

        await Server.WaitPost(() =>
        {
            wall = Spawn("WallSolid", 3);
            table = Spawn("Table", 5);
            Spawn("ZLTestBody3D", 0);
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Heights(wall), Is.EqualTo((0f, 2.5f)));
            Assert.That(Heights(table), Is.EqualTo((0f, 1f)));
        });
    }

    [Test]
    public async Task NothingIsBuiltWithoutABodyNearby()
    {
        await Start();
        await Server.WaitPost(() => Spawn("WallSolid", 3));
        await RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(Geometry.ChunkCount, Is.Zero));
    }

    [Test]
    public async Task AnIdleChunkIsDropped()
    {
        await Start();
        EntityUid body = default;

        await Server.WaitPost(() => body = Spawn("ZLTestBody3D", 0));
        await RunTicksSync(2);
        await Server.WaitPost(() =>
        {
            Assert.That(Geometry.ChunkCount, Is.GreaterThan(0));
            SEntMan.DeleteEntity(body);
        });
        await RunTicksSync(330);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Geometry.ChunkCount, Is.Zero);
            Assert.That(Worlds.WorldCount, Is.Zero);
        });
    }

    [Test]
    public async Task ATileChangeRebuildsTheChunk()
    {
        await Start();
        await Server.WaitPost(() => Spawn("ZLTestBody3D", 0));
        await RunTicksSync(2);
        await Server.WaitPost(() =>
        {
            Assert.That(Geometry.HasFloor(Grid, new Vector2i(1, 0)));
            SetTile(Grid, 1, 0, Tile.Empty);
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Geometry.HasFloor(Grid, new Vector2i(1, 0)), Is.False);
            Assert.That(Geometry.HasFloor(Grid, new Vector2i(2, 0)));
        });
    }

    [Test]
    public async Task UnanchoringOrDeletingAWallRemovesIt()
    {
        await Start();
        EntityUid first = default, second = default, third = default;

        await Server.WaitPost(() =>
        {
            first = Spawn("WallSolid", 3);
            second = Spawn("WallSolid", 4);
            Spawn("ZLTestBody3D", 0);
        });
        await RunTicksSync(2);
        await Server.WaitPost(() =>
        {
            Assert.That(Geometry.HasCollider(first) && Geometry.HasCollider(second));
            Transforms.Unanchor(first);
        });
        await RunTicksSync(2);

        // One at a time: any of these rebuilds the whole chunk.
        await Server.WaitPost(() =>
        {
            Assert.That(Geometry.HasCollider(first), Is.False);
            SEntMan.DeleteEntity(second);
        });
        await RunTicksSync(2);
        await Server.WaitPost(() =>
        {
            Assert.That(Geometry.HasCollider(second), Is.False);
            third = Spawn("WallSolid", 5);
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() => Assert.That(Geometry.HasCollider(third)));
    }

    [Test]
    public async Task AnOpenDoorHasNoCollider()
    {
        await Start();
        EntityUid door = default;

        await Server.WaitPost(() =>
        {
            door = Spawn("Airlock", 3);
            Spawn("ZLTestBody3D", 0);
        });
        await RunTicksSync(2);
        await Server.WaitPost(() =>
        {
            Assert.That(Heights(door).Top, Is.EqualTo(2.5f));
            Physics.SetCanCollide(door, false);
        });
        await RunTicksSync(2);
        await Server.WaitPost(() =>
        {
            Assert.That(Geometry.HasCollider(door), Is.False);
            Physics.SetCanCollide(door, true);
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() => Assert.That(Geometry.HasCollider(door)));
    }

    [Test]
    public async Task ADeletedGridDropsItsChunks()
    {
        await Start();
        await Server.WaitPost(() =>
        {
            Spawn("WallSolid", 3);
            Spawn("ZLTestBody3D", 0);
        });
        await RunTicksSync(2);
        await Server.WaitPost(() => SEntMan.DeleteEntity(Grid));
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Geometry.ChunkCount, Is.Zero);
            Assert.That(Worlds.WorldCount, Is.Zero);
        });
    }

    [Test]
    public async Task ASplitGridKeepsItsWalls()
    {
        await Start();
        EntityUid wall = default;

        await Server.WaitPost(() =>
        {
            wall = Spawn("WallSolid", 6);
            Spawn("ZLTestBody3D", 5, 1);
            Spawn("ZLTestBody3D", 1);
        });
        await RunTicksSync(2);
        await Server.WaitPost(() =>
        {
            for (var y = -3; y <= 3; y++)
            {
                SetTile(Grid, 3, y, Tile.Empty);
            }
        });
        await RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Geometry.HasCollider(wall));
            var grids = new HashSet<EntityUid>();
            var query = SEntMan.EntityQueryEnumerator<MapGridComponent>();
            while (query.MoveNext(out var uid, out _))
            {
                grids.Add(uid);
            }

            Assert.That(grids, Has.Count.EqualTo(2), "The grid split.");
            Assert.That(Geometry.GridOf(wall), Is.EqualTo(SEntMan.GetComponent<TransformComponent>(wall).GridUid));
        });
    }

    [Test]
    public async Task CollidersAreNotSaved()
    {
        await Start();
        var path = new ResPath("/zl_physics3d_test.yml");
        var loader = SEntMan.System<MapLoaderSystem>();
        var before = 0;

        await Server.WaitPost(() =>
        {
            Spawn("WallSolid", 3);
            Spawn("Table", 5);
            var crate = Spawn("ZLPhysics3DTestCrate", 0);
            SEntMan.GetComponent<ZLPhysicsBody3DComponent>(crate).Mass = 33f;
        });
        await RunTicksSync(3);
        await Server.WaitPost(() =>
        {
            Assert.That(Geometry.ChunkCount, Is.GreaterThan(0));
            before = SEntMan.GetComponent<TransformComponent>(Grid).ChildCount;
            Assert.That(loader.TrySaveMap(TestMap!.MapId, path));
            SEntMan.DeleteEntity(TestMap.MapUid);
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(loader.TryLoadMap(path, out _, out var grids));
            var crates = SEntMan.AllEntityQueryEnumerator<ZLPhysicsBody3DComponent, TransformComponent>();
            Assert.That(crates.MoveNext(out _, out var body, out var xform));
            Assert.That(body.Mass, Is.EqualTo(33f));
            Assert.That(SEntMan.GetComponent<TransformComponent>(xform.GridUid!.Value).ChildCount, Is.EqualTo(before));
        });
    }
}
