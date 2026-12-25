using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Gravity;
using Content.Server.ZL.Core;
using Content.Shared.Gravity;
using Content.Shared.Maps;
using Content.Shared.Throwing;
using Content.Shared.ZL;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests.ZL.Physics3D;

/// <summary>Two levels of floor with gravity, one over the other.</summary>
public abstract class ZLPhysics3DLevelsTest : GameTest
{
    protected readonly List<(MapId Id, EntityUid Map, Entity<MapGridComponent> Grid)> Decks = new();

    protected ZLPhysics3DSystem Worlds => SEntMan.System<ZLPhysics3DSystem>();
    protected ZLZLevelsSystem Levels => SEntMan.System<ZLZLevelsSystem>();
    protected SharedMapSystem Maps => SEntMan.System<SharedMapSystem>();
    protected SharedPhysicsSystem Physics => SEntMan.System<SharedPhysicsSystem>();
    protected SharedTransformSystem Transforms => SEntMan.System<SharedTransformSystem>();

    protected async Task Start(bool gravity = true, bool physics3D = true)
    {
        await OverrideCVar(Side.Server, ZLCVars.Physics3DEnabled, physics3D);
        await Server.WaitPost(() =>
        {
            Decks.Clear();
            var plating = Server.ResolveDependency<ITileDefinitionManager>()["Plating"];
            var depths = new Dictionary<EntityUid, int>();

            for (var depth = 0; depth < 2; depth++)
            {
                var map = Maps.CreateMap(out var id);
                var grid = Maps.CreateGridEntity(id);
                if (gravity)
                {
                    SEntMan.EnsureComponent<GravityComponent>(grid.Owner);
                    SEntMan.System<GravitySystem>().EnableGravity(grid.Owner);
                }

                for (var x = -5; x <= 10; x++)
                {
                    for (var y = -5; y <= 5; y++)
                    {
                        Maps.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), new Tile(plating.TileId));
                    }
                }

                Decks.Add((id, map, grid));
                depths[map] = depth;
            }

            Assert.That(Levels.TryAddMapsIntoNetwork(Levels.CreateMapNetwork(), depths));
        });
    }

    protected void Open(int level, int x, int y)
    {
        var grid = Decks[level].Grid;
        Maps.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), Tile.Empty);
    }

    /// <summary>In the middle of a tile.</summary>
    protected EntityUid Spawn(string id, int level, int x, int y, float height = 0f)
    {
        var grid = Decks[level].Grid;
        var uid = SEntMan.SpawnAtPosition(id, Maps.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(x, y)));
        if (height != 0f)
            Levels.SetZPosition(uid, height);

        return uid;
    }

    protected ZLZPhysicsComponent Z(EntityUid uid) => SEntMan.GetComponent<ZLZPhysicsComponent>(uid);

    protected int LevelOf(EntityUid uid)
    {
        var map = SEntMan.GetComponent<TransformComponent>(uid).MapID;
        return Decks.FindIndex(level => level.Id == map);
    }

    /// <summary>In metres above the floor of the lower level.</summary>
    protected float Height(EntityUid uid) => (LevelOf(uid) + Z(uid).LocalPosition) * ZLPhysics3DSystem.LevelHeight;

    protected Vector2 Velocity(EntityUid uid) => SEntMan.GetComponent<PhysicsComponent>(uid).LinearVelocity;

    protected float X(EntityUid uid) => Transforms.GetWorldPosition(uid).X;

    protected ZLTestFallComponent Log(EntityUid uid) => SEntMan.GetComponent<ZLTestFallComponent>(uid);
}
