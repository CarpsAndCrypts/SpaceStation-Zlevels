// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Server.ZL.Core;
using Content.Shared.ZL.Core;
using Robust.Shared.Analyzers;
using Robust.Shared.Map.Components;

namespace Content.Server.ZL.Mapping;

public sealed partial class ZLZLevelMappingSystem : EntitySystem
{
    [Dependency] private ZLZLevelsSystem _zLevels = default!;
    [Dependency] private SharedMapSystem _map = default!;

    [SubscribeLocalEvent]
    private void OnAddedIntoZNetwork(Entity<ZLZMapComponent> ent, ref ZLMapAddedIntoZNetworkEvent args)
    {
        if (_map.IsInitialized(ent))
            EntityManager.AddComponents(ent, args.Network.Comp.Components);
        else
        {
            var hasInitializedMaps = false;
            foreach (var existingMapUid in args.Network.Comp.ZLevels.Values)
            {
                if (_map.IsInitialized(existingMapUid))
                {
                    hasInitializedMaps = true;
                    break;
                }
            }

            if (hasInitializedMaps)
                _map.InitializeMap(ent.Owner);
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<ZLZMapComponent> ent, ref MapInitEvent args)
    {
        if (!_zLevels.TryGetMapNetwork(ent, out var network))
            return;

        EntityManager.AddComponents(ent, network.Comp.Components);
    }
}
