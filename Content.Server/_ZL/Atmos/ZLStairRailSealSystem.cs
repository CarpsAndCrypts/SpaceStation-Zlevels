using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.ZL.Core;
using Robust.Shared.Map.Components;

namespace Content.Server.ZL.Atmos;

/// <summary>
/// Makes a stair rail do its two jobs as it is put up and taken down: the tiles of its stairwell are listed on
/// their grid as airtight (<see cref="ZLSealedOpeningsComponent"/>), and whatever stands in the stairwell is asked
/// again whether it has weight. From SpaceStation-Zlevels (birdie412).
/// </summary>
public sealed partial class ZLStairRailSealSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private ZLZGravitySystem _zGravity = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<ZLSealedOpeningsComponent> _sealedQuery = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<ZLStairRailComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.Airtight)
            Seal(ent);

        _zGravity.RefreshBodiesAt(ent);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<ZLStairRailComponent> ent, ref ComponentShutdown args)
    {
        Unseal(ent);

        // The rail is still there to be found, so it is named as the one to leave out.
        _zGravity.RefreshBodiesAt(ent, ent.Owner);
    }

    private void Seal(Entity<ZLStairRailComponent> ent)
    {
        var xform = Transform(ent);
        var matrix = _transform.GetWorldMatrix(xform);

        // A rail over an empty tile is not always a child of the grid it stands in.
        var gridUid = xform.GridUid;
        if (gridUid == null && _map.TryFindGridAt(xform.MapID, Vector2.Transform(Vector2.Zero, matrix), out var found, out _))
            gridUid = found;

        if (gridUid is not { } grid || !_gridQuery.TryComp(grid, out var gridComp))
            return;

        var openings = EnsureComp<ZLSealedOpeningsComponent>(grid);
        ent.Comp.SealedGrid = grid;

        // Every tile of the stairwell is listed. Atmos only asks for one that has no floor.
        var zone = ent.Comp.Zone;
        for (var x = zone.Left + 0.5f; x < zone.Right; x += 1f)
        {
            for (var y = zone.Bottom + 0.5f; y < zone.Top; y += 1f)
            {
                var tile = _map.WorldToTile(grid, gridComp, Vector2.Transform(new Vector2(x, y), matrix));
                openings.Tiles[tile] = openings.Tiles.GetValueOrDefault(tile) + 1;
                ent.Comp.SealedTiles.Add(tile);
                Invalidate(grid, tile);
            }
        }
    }

    private void Unseal(Entity<ZLStairRailComponent> ent)
    {
        if (ent.Comp.SealedGrid is not { } grid)
            return;

        ent.Comp.SealedGrid = null;
        if (TerminatingOrDeleted(grid) || !_sealedQuery.TryComp(grid, out var openings))
        {
            ent.Comp.SealedTiles.Clear();
            return;
        }

        foreach (var tile in ent.Comp.SealedTiles)
        {
            var left = openings.Tiles.GetValueOrDefault(tile) - 1;
            if (left > 0)
                openings.Tiles[tile] = left;
            else
                openings.Tiles.Remove(tile);

            Invalidate(grid, tile);
        }

        ent.Comp.SealedTiles.Clear();
    }

    /// <summary>
    /// A tile's neighbours are joined to it or cut off from it as it is looked at again, and so are they.
    /// </summary>
    private void Invalidate(EntityUid grid, Vector2i tile)
    {
        _atmos.InvalidateTile(grid, tile);
        _atmos.InvalidateTile(grid, tile + new Vector2i(1, 0));
        _atmos.InvalidateTile(grid, tile + new Vector2i(-1, 0));
        _atmos.InvalidateTile(grid, tile + new Vector2i(0, 1));
        _atmos.InvalidateTile(grid, tile + new Vector2i(0, -1));
    }
}
