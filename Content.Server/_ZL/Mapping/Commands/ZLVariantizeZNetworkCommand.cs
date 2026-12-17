// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Server.Administration;
using Content.Shared.ZL.Core;
using Content.Shared.Administration;
using Content.Shared.Maps;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.ZL.Mapping.Commands;

[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class ZLVariantizeZNetworkCommand : LocalizedEntityCommands
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private MapSystem _map = default!;
    [Dependency] private TileSystem _tile = default!;
    [Dependency] private TurfSystem _turf = default!;

    public override string Command => "zl_znetwork_variantize";
    public override string Description => "Random tile variations over all zNetwork maps";

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        var options = new List<CompletionOption>();
        var query = _entities.EntityQueryEnumerator<ZLZMapNetworkComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out _, out var meta))
        {
            options.Add(new CompletionOption(_entities.GetNetEntity(uid).ToString(), meta.EntityName));
        }

        return CompletionResult.FromHintOptions(options, "zNetwork net entity");
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("shell-wrong-arguments-number"));
            return;
        }

        // get the target
        EntityUid? target;

        if (!NetEntity.TryParse(args[0], out var targetNet) ||
            !_entities.TryGetEntity(targetNet, out target))
        {
            shell.WriteError($"Unable to find entity {args[1]}");
            return;
        }

        if (!_entities.TryGetComponent<ZLZMapNetworkComponent>(target, out var levelComp))
        {
            shell.WriteError($"Target entity doesnt have ZLZMapNetworkComponent {args[1]}");
            return;
        }

        foreach (var (_, mapUid) in levelComp.ZLevels)
        {
            if (!_entities.TryGetComponent<MapGridComponent>(mapUid, out var gridComp))
            {
                shell.WriteError($"Euid '{mapUid}' does not exist or is not a grid.");
                continue;
            }

            foreach (var tile in _map.GetAllTiles(mapUid, gridComp))
            {
                var def = _turf.GetContentTileDefinition(tile);
                var newTile = new Tile(tile.Tile.TypeId, tile.Tile.Flags, _tile.PickVariant(def), tile.Tile.RotationMirroring);
                _map.SetTile(mapUid, gridComp, tile.GridIndices, newTile);
            }
        }
    }
}
