using Content.Server.ZL.Atmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.EntitySystems;

namespace Content.Server.Atmos.EntitySystems;

// SpaceStation-Zlevels: a partial of stock's atmosphere system, so the stock files carry one marked line.
public sealed partial class AtmosphereSystem
{
    [Dependency] private EntityQuery<ZLSealedOpeningsComponent> _zlSealedQuery = default!;

    /// <summary>
    /// What a tile with no floor lets through. Stock's answer is everything, since such a tile is open space. A
    /// stair opening with a rail round it lets nothing through, so the room beside it keeps its air; the tile
    /// itself still holds the map's air, as nothing fills it.
    /// </summary>
    private AirtightData ZLOpeningAirtight(EntityUid gridUid, Vector2i tile)
    {
        if (_zlSealedQuery.TryComp(gridUid, out var openings) && openings.Tiles.ContainsKey(tile))
            return new AirtightData(AtmosDirection.All, false, false);

        return default;
    }
}
