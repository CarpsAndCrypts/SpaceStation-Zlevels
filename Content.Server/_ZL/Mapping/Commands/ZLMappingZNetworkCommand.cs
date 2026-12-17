// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Server.ZL.Core;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Shared.ZL.Mapping;
using Content.Shared.Administration;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server.ZL.Mapping.Commands;

[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class ZLMappingZNetworkCommand : LocalizedEntityCommands
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private ZLZLevelsSystem _zLevel = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private MapSystem _map = default!;

    public override string Command => "zl_znetwork_mapping";
    public override string Description => "Load ZLZLevelMapPrototype as ZNetwork for mapping";


    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        var options = new List<CompletionOption>();
        foreach (var map in _proto.EnumeratePrototypes<ZLZLevelMapPrototype>())
        {
            options.Add(new CompletionOption(map.ID));
        }

        return CompletionResult.FromHintOptions(options, "ZLZLevelMapPrototype");
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (args.Length != 1)
        {
            shell.WriteError("Wrong arguments count.");
            return;
        }
        //Get Map Prototype
        if (!_proto.Resolve<ZLZLevelMapPrototype>(args[0], out var indexedZMap))
        {
            shell.WriteError($"Unknown ZLZLevelMapPrototype {args[0]}");
            return;
        }

        //Ok all parsing is done, we start creating maps

        var network = _zLevel.CreateMapNetwork(indexedZMap.Components);
        _meta.SetEntityName(network, $"Mapping zNetwork: {indexedZMap.ID}");
        Dictionary<EntityUid, int> dict = new();

        List<MapId> createdMaps = new();

        var opts = new DeserializationOptions {StoreYamlUids = true};

        //Loading maps
        var depth = 0;
        foreach (var path in indexedZMap.Maps)
        {
            if (!_mapLoader.TryLoadMap(path, out var mapEnt, out _, opts))
            {
                shell.WriteError($"Failed to load zNetwork map (depth {depth}): {path.ToString()}!");
                return;
            }

            dict.Add(mapEnt.Value, depth);
            createdMaps.Add(mapEnt.Value.Comp.MapId);
            _meta.SetEntityName(mapEnt.Value, $"Mapping {indexedZMap.ID} [{depth}]");
            depth++;
        }

        //Was the maps actually created or did it fail somehow?
        var success = true;
        foreach (var mapId in createdMaps)
        {
            if (!_map.MapExists(mapId))
            {
                success = false;
                shell.WriteError($"For some reason some maps dont exist after loading! MapId: {mapId}");
            }
        }

        if (!_zLevel.TryAddMapsIntoNetwork(network, dict))
        {
            shell.WriteError($"Failed to create zNetwork from loaded maps!");
            return;
        }

        if (!success)
        {
            shell.WriteError("Unloading all created maps...");
            foreach (var mapId in createdMaps)
            {
                _map.DeleteMap(mapId);
            }
            EntityManager.QueueDeleteEntity(network);
            return;
        }

        //Maps successfully created. run misc helpful mapping commands
        if (player.AttachedEntity is { Valid: true } playerEntity &&
            (EntityManager.GetComponent<MetaDataComponent>(playerEntity).EntityPrototype is not { } proto || proto != ServerGameTicker.AdminObserverPrototypeName))
        {
            shell.ExecuteCommand("aghost");
        }

        // don't interrupt mapping with events or auto-shuttle
        shell.ExecuteCommand("changecvar events.enabled false");
        shell.ExecuteCommand("changecvar shuttle.auto_call_time 0");

        //TODO: Autosaves

        shell.ExecuteCommand($"tp 0 0 {createdMaps[0]}");
        shell.RemoteExecuteCommand("mappingclientsidesetup");
        foreach (var mapId in createdMaps)
        {
            DebugTools.Assert(_map.IsPaused(mapId));
        }
    }
}
