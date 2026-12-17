// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say. Here: every level is
// settled as it is combined (ZLZLevelSettleSystem), and a level with no air of its own takes the others'.
// SpaceStation-Zlevels alone: grids keep the air they have (a station in space must not be flooded with air).

using Content.Server.Atmos.EntitySystems;
using Content.Server.ZL.Core;
using Content.Server.ZL.Mapping;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.Map;

namespace Content.Server.ZL.Mapping.Commands;

[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class ZLCombineZNetworkCommand : LocalizedEntityCommands
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private MapSystem _map = default!;
    [Dependency] private ZLZLevelsSystem _zLevels = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private ZLZLevelSettleSystem _settle = default!;
    [Dependency] private AtmosphereSystem _atmos = default!;

    public override string Command => "zl_znetwork_combine";
    public override string Description => "Connects maps, ground first, into a network of z-levels. A map that is its own grid becomes a map holding a grid, and every grid on a level that has no shuttle console is anchored so shuttles cannot shove it. Grids keep the air they have. Does not work if one of the maps is already in a z-level network";

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return CompletionResult.FromHintOptions(CompletionHelper.MapIds(_entities), "Map Id in order from the lowest level up");
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 2)
        {
            shell.WriteError("Not enough maps to form a network of levels");
            return;
        }

        List<MapId> maps = new();
        foreach (var arg in args)
        {
            if (!int.TryParse(arg, out var mapIdInt))
            {
                shell.WriteError($"Cannot parse `{arg}` into mapId");
                return;
            }

            var mapId = new MapId(mapIdInt);

            if (mapId == MapId.Nullspace)
            {
                shell.WriteError($"Cannot parse NullSpace");
                return;
            }

            if (!_map.MapExists(mapId))
            {
                shell.WriteError($"Map {mapId} dont exist");
                return;
            }

            if (maps.Contains(mapId))
            {
                shell.WriteError($"Duplication maps: {mapId}");
                return;
            }

            maps.Add(mapId);
        }

        // SpaceStation-Zlevels: a level with no breathable air of its own takes the first level's that has some.
        MapAtmosphereComponent? air = null;
        foreach (var mapId in maps)
        {
            if (_entities.TryGetComponent(_map.GetMap(mapId), out MapAtmosphereComponent? mapAir) && !mapAir.Space)
            {
                air = mapAir;
                break;
            }
        }

        foreach (var mapId in maps)
        {
            var mapUid = _map.GetMap(mapId);
            if (air != null && (!_entities.TryGetComponent(mapUid, out MapAtmosphereComponent? own) || own.Space))
            {
                _atmos.SetMapAtmosphere(mapUid, false, new GasMixture(air.Mixture));
                shell.WriteLine($"Map {mapId} takes the air of the other levels.");
            }

            // Grids keep their own air: stock's fixgridatmos is there for a mapper who wants a level filled.
            var (anchored, ungridded) = _settle.Settle(mapUid, fillAir: false, ungrid: true);
            if (ungridded)
                shell.WriteLine($"Map {mapId} was a grid itself: its tiles and everything on them are now a grid on the map.");
            shell.WriteLine($"Map {mapId}: {anchored} grid(s) anchored.");
        }
        // SpaceStation-Zlevels end

        var network = _zLevels.CreateMapNetwork();
        _meta.SetEntityName(network, $"Combined zNetwork: {network.Owner.Id}");
        var counter = 0;
        Dictionary<EntityUid, int> dict = new();
        foreach (var findMap in maps)
        {
            dict.Add( _map.GetMap(findMap), counter);
            counter++;
        }

        var success = _zLevels.TryAddMapsIntoNetwork(network, dict);

        if (success)
            shell.WriteLine($"Created z-level network! Z-Network entity: {network}");
        else
            shell.WriteLine($"Created z-level network {network}, but something went wrong!");
    }
}
