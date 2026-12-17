// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say. Here: each level is
// settled before it is saved, so a grid painted after zl_znetwork_combine is saved anchored too.

using Content.Server.Administration;
using Content.Shared.ZL.Core;
using Content.Shared.Administration;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.Server.ZL.Mapping.Commands;

[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class ZLSaveZNetworkCommand : LocalizedEntityCommands
{
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private MapSystem _map = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private ZLZLevelSettleSystem _settle = default!;

    public override string Command => "zl_znetwork_save";
    public override string Description => "Save all zNetwork maps to default server folder";

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length == 1)
        {
            var options = new List<CompletionOption>();
            var query = _entities.EntityQueryEnumerator<ZLZMapNetworkComponent, MetaDataComponent>();
            while (query.MoveNext(out var uid, out _, out var meta))
            {
                options.Add(new CompletionOption(_entities.GetNetEntity(uid).ToString(), meta.EntityName));
            }
            return CompletionResult.FromHintOptions(options, "zNetwork net entity");
        }
        if (args.Length == 2)
        {
            return CompletionResult.FromHint("ZNetwork name (for example: `Dev`)");
        }
        return CompletionResult.Empty;
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 2)
        {
            shell.WriteError("Wrong arguments count.");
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

        foreach (var (depth, mapUid) in levelComp.ZLevels)
        {
            if (!_entities.TryGetComponent<MapComponent>(mapUid, out var mapComp))
            {
                shell.WriteError($"Map entity {mapUid} doesnt have MapComponent.");
                continue;
            }

            var mapId = mapComp.MapId;

            // no saving null space
            if (mapId == MapId.Nullspace)
                return;

            if (!_map.MapExists(mapId))
            {
                shell.WriteError($"Map {mapId} doesnt exist!");
                return;
            }

            if (_map.IsInitialized(mapId))
            {
                shell.WriteError($"Map {mapId} is already initialized, cannot save initialized maps!");
                return;
            }

            // SpaceStation-Zlevels: grids painted since the levels were combined are anchored as well. Air is left alone.
            _settle.Settle(mapUid, fillAir: false, ungrid: false);

            var savePath = new ResPath($"/ZNetworkSaves/{args[1]}/{args[1]}{depth}.yml");
            shell.WriteLine(Loc.GetString("cmd-savemap-attempt", ("mapId", mapId), ("path", savePath)));
            if (_mapLoader.TrySaveMap(mapId, savePath))
            {
                shell.WriteLine(Loc.GetString("cmd-savemap-success"));
            }
            else
            {
                shell.WriteError(Loc.GetString("cmd-savemap-error"));
            }
        }
    }
}
