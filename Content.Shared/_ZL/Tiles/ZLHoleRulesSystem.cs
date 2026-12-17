using Content.Shared.Maps;
using Content.Shared.Parallax.Biomes;
using Content.Shared.Physics;
using Content.Shared.ZL.Core;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared.ZL.Tiles;

/// <summary>
/// Says where a hole may be opened on purpose. From CarpFinder's floor-breaking code (birdie412), which is not
/// ported: only this rule is.
/// </summary>
public sealed partial class ZLHoleRulesSystem : EntitySystem
{
    [Dependency] private ZLSharedZLevelsSystem _zLevels = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private TurfSystem _turf = default!;

    /// <summary>
    /// Whether a floor tile may be emptied on purpose: there is a level below with open floor under the tile (no
    /// wall, door or table), and neither the grid nor its map is a planet's ground.
    /// </summary>
    public bool HoleAllowed(EntityUid gridUid, Vector2i tile)
    {
        if (!TryComp(gridUid, out MapGridComponent? grid) || Transform(gridUid).MapUid is not { } map ||
            HasComp<BiomeComponent>(gridUid) || HasComp<BiomeComponent>(map) ||
            !_zLevels.TryMapDown((map, null), out var mapBelow))
        {
            return false;
        }

        var world = _maps.GridTileToWorldPos(gridUid, grid, tile);
        if (!_maps.TryFindGridAt(mapBelow.Owner, world, out var lowerUid, out var lower))
            return false;

        // A grid is found wherever its chunks reach, floor or not.
        var landing = _maps.GetTileRef(lowerUid, lower, _maps.WorldToTile(lowerUid, lower, world));
        return !landing.Tile.IsEmpty && !_turf.IsTileBlocked(landing, CollisionGroup.Impassable | CollisionGroup.MidImpassable);
    }
}
