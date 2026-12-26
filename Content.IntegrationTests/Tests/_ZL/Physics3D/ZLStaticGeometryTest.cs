using System;
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.ZL.Core;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>The 3D colliders made from tiles and anchored entities.</summary>
[TestFixture]
public sealed class ZLStaticGeometryTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: ZLTestBody3D
  id: ZLTestBouncyBody3D
  components:
  - type: ZLPhysicsBody3D
    restitution: 1
";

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

    /// <summary>So that a portal, say, is met by what flies over it too.</summary>
    [Test]
    public async Task WhatKeepsNothingOutHasNoHeight()
    {
        await Start();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Geometry.TryGetSolidHeights(Spawn("Table", 5), out _, out _));
            Assert.That(Geometry.TryGetSolidHeights(Spawn("FloorLavaEntity", 3), out _, out _), Is.False);
        });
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

    /// <summary>Holds a body at a speed for some ticks, as something walking or pushed does.</summary>
    private async Task Drive(EntityUid uid, Vector2 velocity, int ticks)
    {
        for (var i = 0; i < ticks; i++)
        {
            await Server.WaitPost(() => Physics.SetLinearVelocity(uid, velocity));
            await RunTicksSync(1);
        }
    }

    [Test]
    public async Task AWallStopsABodyInBepu()
    {
        await Start();
        EntityUid wall = default, body = default;

        await Server.WaitPost(() =>
        {
            wall = Spawn("WallSolid", 3);
            body = Spawn("ZLTestBody3D", 0);
        });
        await Drive(body, new Vector2(5f, 0f), 40);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Geometry.HasCollider(wall));
            Assert.That(X(wall) - X(body), Is.InRange(0.81f, 0.87f));
            Assert.That(SEntMan.System<ZLTestHitSystem>().Count(body), Is.EqualTo(1), "Its hit was reported once.");
        });
    }

    [TestCase(3f, 3f)]
    [TestCase(5f, 1f)]
    [TestCase(2f, 10f)]
    [TestCase(5f, 8f)]
    public async Task ABodySlidesAlongARowOfWalls(float along, float into)
    {
        await Start();
        EntityUid body = default;

        await Server.WaitPost(() =>
        {
            for (var x = -2; x <= 10; x++)
            {
                Spawn(x % 3 == 2 ? "Airlock" : x % 3 == 1 ? "Window" : "WallSolid", x, 1);
            }

            body = Spawn("ZLTestBody3D", 0);
        });

        var start = 0f;
        await Server.WaitPost(() => start = X(body));
        var ticks = (int) (6f / along * 30f);
        await Drive(body, new Vector2(along, into), ticks);

        await Server.WaitAssertion(() => Assert.That(X(body) - start, Is.InRange(5.2f, 6.1f), "It does not stop where walls meet."));
    }

    [TestCase(0.6f, true)]
    [TestCase(0f, false)]
    public async Task ABodyPassesATableOnlyAboveIt(float height, bool passes)
    {
        await Start();
        EntityUid table = default, body = default;

        await Server.WaitPost(() =>
        {
            table = Spawn("Table", 2);
            body = Spawn("ZLTestBody3D", 0);
        });
        for (var i = 0; i < 40; i++)
        {
            await Server.WaitPost(() => SEntMan.GetComponent<ZLZPhysicsComponent>(body).LocalPosition = height);
            await Drive(body, new Vector2(5f, 0f), 1);
        }

        await Server.WaitAssertion(() =>
        {
            if (passes)
                Assert.That(X(body), Is.GreaterThan(X(table) + 1f));
            else
                Assert.That(X(body), Is.LessThan(X(table) - 0.7f));
        });
    }

    [Test]
    public async Task ABouncyBodyComesBackFromAWall()
    {
        await Start();
        EntityUid body = default;

        await Server.WaitPost(() =>
        {
            Spawn("WallSolid", 3);
            body = Spawn("ZLTestBouncyBody3D", 0);
            Push(body, 5f);
        });
        await RunTicksSync(25);

        await Server.WaitAssertion(() => Assert.That(Speed(body), Is.LessThan(-3f)));
    }

    [Test]
    public async Task ADoorClosingOnABodyDoesNotLaunchIt()
    {
        await Start();
        EntityUid door = default, body = default;
        var fastest = 0f;

        await Server.WaitPost(() =>
        {
            door = Spawn("Airlock", 3);
            Physics.SetCanCollide(door, false);
            body = Spawn("ZLTestBody3D", 3);
            Transforms.SetWorldPosition(body, Transforms.GetWorldPosition(body) + new Vector2(0.2f, 0.1f));
        });
        await RunTicksSync(3);
        await Server.WaitPost(() => Physics.SetCanCollide(door, true));

        for (var i = 0; i < 60; i++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => fastest = MathF.Max(fastest, SEntMan.GetComponent<PhysicsComponent>(body).LinearVelocity.Length()));
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(Geometry.HasCollider(door));
            Assert.That(fastest, Is.LessThan(3f));
            Assert.That((Transforms.GetWorldPosition(body) - Transforms.GetWorldPosition(door)).Length(), Is.LessThan(3f));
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
    public async Task ManyChangesAreLookedAtOnce()
    {
        await Start();
        await Server.WaitPost(() => Spawn("ZLTestBody3D", 0));
        await RunTicksSync(2);

        var raised = new List<int>();
        var seen = new List<Box2>();
        void Count(IReadOnlyList<(Space World, Box2 Bounds)> areas)
        {
            raised.Add(areas.Count);
            foreach (var (_, bounds) in areas)
            {
                seen.Add(bounds);
            }
        }

        await Server.WaitPost(() =>
        {
            Geometry.Rebuilt += Count;
            for (var x = 20; x < 70; x++)
            {
                for (var y = 0; y < 20; y++)
                {
                    SetTile(Grid, x, y, Plating);
                }
            }
        });
        await RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Geometry.Rebuilt -= Count;
            Assert.That(raised, Has.Count.EqualTo(1));
            Assert.That(raised[0], Is.LessThanOrEqualTo(10), "A thousand tiles, by the chunk.");
            for (var x = 20; x < 70; x++)
            {
                Assert.That(seen.Exists(area => area.Contains(new Vector2(x + 0.5f, 0.5f))), $"Tile {x} is in one.");
            }
        });
    }

    [Test]
    public async Task NothingIsDoneWhileItIsOff()
    {
        await Start();
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, false);
        EntityUid wall = default;
        await Server.WaitPost(() =>
        {
            Spawn("ZLTestBody3D", 0);
            wall = Spawn("WallSolid", 3);
        });
        await RunTicksSync(2);

        var raised = 0;
        void Count(IReadOnlyList<(Space World, Box2 Bounds)> areas) => raised++;
        await Server.WaitPost(() =>
        {
            Geometry.Rebuilt += Count;
            SEntMan.DeleteEntity(wall);
            SetTile(Grid, 5, 0, Tile.Empty);
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Geometry.Rebuilt -= Count;
            Assert.That(raised, Is.Zero);
            Assert.That(Geometry.ChunkCount, Is.Zero);
            Assert.That(Worlds.WorldCount, Is.Zero);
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

    /// <summary>Has a grid fly, with nothing to slow it down.</summary>
    private void Fly(EntityUid grid, Vector2 velocity, float spin = 0f)
    {
        var body = SEntMan.GetComponent<PhysicsComponent>(grid);
        Physics.SetBodyType(grid, BodyType.Dynamic, body: body);
        Physics.SetLinearDamping(grid, body, 0f);
        Physics.SetAngularDamping(grid, body, 0f);
        Physics.SetLinearVelocity(grid, velocity, body: body);
        Physics.SetAngularVelocity(grid, spin, body: body);
    }

    private Vector2 OnGrid(EntityUid uid) => SEntMan.GetComponent<TransformComponent>(uid).LocalPosition;

    [Test]
    public async Task AWallOnAMovingTurningShuttleStopsItsCrate()
    {
        await Start();
        EntityUid wall = default, crate = default, ball = default;

        await Server.WaitPost(() =>
        {
            wall = Spawn("WallSolid", 4);
            Spawn("WallSolid", 4, 2);
            crate = Spawn("ZLTestBody3D", 1);
            ball = Spawn("ZLTestBouncyBody3D", 1, 2);
            Fly(Grid, new Vector2(10f, 0f), 0.5f);
            Push(ball, 4f);
        });

        for (var i = 0; i < 60; i++)
        {
            // At the wall, whichever way that is now.
            await Server.WaitPost(() => Physics.SetLinearVelocity(crate,
                Transforms.GetWorldRotation(Grid).RotateVec(new Vector2(4f, 0f))));
            await RunTicksSync(1);

            // Box2D alone would leave it at the wall.
            if (i == 30)
                await Server.WaitAssertion(() => Assert.That(OnGrid(ball).X, Is.LessThan(2.5f), "It came back."));
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(Worlds.IsSimulated(crate) && Geometry.HasCollider(wall));
            Assert.That(Transforms.GetWorldPosition(Grid).Length(), Is.GreaterThan(15f), "It flew.");
            Assert.That(SEntMan.GetComponent<TransformComponent>(crate).ParentUid, Is.EqualTo(Grid));
            Assert.That(OnGrid(wall).X - OnGrid(crate).X, Is.InRange(0.80f, 0.90f));
            Assert.That(OnGrid(crate).Y, Is.EqualTo(OnGrid(wall).Y).Within(0.2f));
        });
    }

    [Test]
    public async Task AShuttlePassingALooseCrateDoesNotUseBepuForIt()
    {
        var ends = new Vector2[2];

        for (var run = 0; run < 2; run++)
        {
            await Start();
            await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, run == 1);
            EntityUid crate = default;

            await Server.WaitPost(() =>
            {
                // A shuttle with a wall for a nose, and a crate adrift in its way.
                Spawn("WallSolid", 12);
                crate = SEntMan.SpawnEntity("ZLTestBody3D", new MapCoordinates(new Vector2(15f, 0.5f), TestMap!.MapId));
                Fly(Grid, new Vector2(5f, 0f));
            });
            await RunTicksSync(30);

            await Server.WaitAssertion(() =>
            {
                Assert.That(Worlds.IsSimulated(crate), Is.EqualTo(run == 1));
                Assert.That(SEntMan.GetComponent<TransformComponent>(crate).ParentUid, Is.EqualTo(TestMap!.MapUid));
                ends[run] = Transforms.GetWorldPosition(crate);
            });
        }

        Assert.That(ends[0].X, Is.GreaterThan(15.5f), "The shuttle hit it.");
        Assert.That((ends[1] - ends[0]).Length(), Is.LessThan(0.2f));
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
