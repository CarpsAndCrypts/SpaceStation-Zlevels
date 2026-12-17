// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Shared.ZL.Core;
using JetBrains.Annotations;
using Robust.Server.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Server.ZL.Core;

public sealed partial class ZLZLevelsSystem
{
    [Dependency] private PvsOverrideSystem _pvs = default!;

    /// <summary>
    /// Creates a new zLevel Map Network entity
    /// </summary>
    [PublicAPI]
    public Entity<ZLZMapNetworkComponent> CreateMapNetwork(ComponentRegistry? components = null)
    {
        var ent = Spawn();

        var zLevel = EnsureComp<ZLZMapNetworkComponent>(ent);
        // SpaceStation-Zlevels: stock PVS force-send stands in for CrystallEdge's override component.
        _pvs.AddForceSend(ent);

        zLevel.Components = components ?? new ComponentRegistry();

        return (ent, zLevel);
    }

    /// <summary>
    /// Attempts to add the specified maps to the zNetwork network at the specified depths
    /// </summary>
    [PublicAPI]
    public bool TryAddMapsIntoNetwork(Entity<ZLZMapNetworkComponent> network, Dictionary<EntityUid, int> maps)
    {
        var success = true;
        var addedAny = false;

        foreach (var (mapUid, depth) in maps)
        {
            if (TryGetMapNetwork(mapUid, out var otherNetwork))
            {
                Log.Error($"Failed attempt to add map {mapUid} to ZLevelNetwork {network}: This map is already in another network {otherNetwork}.");
                success = false;
                continue;
            }

            if (network.Comp.ZLevels.ContainsKey(depth))
            {
                Log.Error($"Failed to add map {mapUid} to ZLevelNetwork {network}: This depth is already occupied.");
                success = false;
                continue;
            }

            if (network.Comp.ZLevels.ContainsValue(mapUid))
            {
                Log.Error($"Failed attempt to add map {mapUid} to ZLevelNetwork {network} at depth {depth}: This map is already in this network.");
                success = false;
                continue;
            }

            network.Comp.ZLevels[depth] = mapUid;
            network.Comp.ZLevelByEntity[mapUid] = depth;

            // SpaceStation-Zlevels: the depth and network are set before the component is added. A map that is already
            // initialized runs its MapInit handlers as the component arrives, and they look the network up.
            if (!TryComp(mapUid, out ZLZMapComponent? mapComponent))
            {
                mapComponent = Factory.GetComponent<ZLZMapComponent>();
                mapComponent.Depth = depth;
                mapComponent.NetworkUid = network;
                AddComp(mapUid, mapComponent);
            }
            else
            {
                mapComponent.Depth = depth;
                mapComponent.NetworkUid = network;
            }

            Dirty(mapUid, mapComponent);
            addedAny = true;

            var ev = new ZLMapAddedIntoZNetworkEvent(network, depth);
            RaiseLocalEvent(mapUid, ref ev);
        }

        if (!addedAny)
            return success;

        Dirty(network);

        RaiseLocalEvent(network.Owner, new ZLZLevelMapNetworkUpdatedEvent(network.Owner), broadcast: true);

        return success;
    }

    /// <summary>
    /// Attempts to detach the specified maps from the zNetwork, freeing their depths for reuse and
    /// removing <see cref="ZLZMapComponent"/> so nothing traverses into them any more.
    /// Does not delete the map entities themselves.
    /// </summary>
    [PublicAPI]
    public bool TryRemoveMapsFromNetwork(Entity<ZLZMapNetworkComponent> network, IReadOnlyCollection<EntityUid> maps)
    {
        var success = true;
        var removed = new List<(EntityUid Map, int Depth)>(maps.Count);

        foreach (var mapUid in maps)
        {
            if (!network.Comp.ZLevelByEntity.TryGetValue(mapUid, out var depth))
            {
                Log.Error($"Failed attempt to remove map {mapUid} from ZLevelNetwork {network}: This map is not in this network.");
                success = false;
                continue;
            }

            network.Comp.ZLevels.Remove(depth);
            network.Comp.ZLevelByEntity.Remove(mapUid);

            removed.Add((mapUid, depth));
        }

        if (removed.Count == 0)
            return success;

        // A hole in the network stays a real hole: traversal stops at it instead of skipping to the next depth.
        foreach (var (mapUid, _) in removed)
        {
            if (!TerminatingOrDeleted(mapUid))
                RemComp<ZLZMapComponent>(mapUid);
        }

        Dirty(network);

        foreach (var (mapUid, depth) in removed)
        {
            var ev = new ZLMapRemovedFromZNetworkEvent(network, depth);
            RaiseLocalEvent(mapUid, ref ev);
        }

        RaiseLocalEvent(network.Owner, new ZLZLevelMapNetworkUpdatedEvent(network.Owner), broadcast: true);

        return success;
    }

    /// <summary>
    /// Returns the map entity at a specific depth within a z-network, or false if none exists.
    /// </summary>
    [PublicAPI]
    public bool TryGetMapAtDepth(Entity<ZLZMapNetworkComponent?> network, int depth, out EntityUid mapUid)
    {
        mapUid = EntityUid.Invalid;

        if (!Resolve(network, ref network.Comp, false) ||
            !network.Comp.ZLevels.TryGetValue(depth, out var uid))
            return false;

        mapUid = uid;
        return true;
    }

    /// <summary>
    /// Deletes a map z-network: queues deletion of all maps in the network, then the network entity itself.
    /// </summary>
    [PublicAPI]
    public void DeleteMapNetwork(EntityUid networkUid)
    {
        if (!TryComp<ZLZMapNetworkComponent>(networkUid, out var zNet))
        {
            Log.Error($"ZLZLevelsSystem: entity {networkUid} does not have ZLZMapNetworkComponent.");
            return;
        }

        foreach (var (_, mapUid) in zNet.ZLevels)
        {
            QueueDel(mapUid);
        }

        QueueDel(networkUid);
    }
}

/// <summary>
/// Called on ZLevel Network Entity, when maps added or removed from network.
/// </summary>
public sealed class ZLZLevelMapNetworkUpdatedEvent(EntityUid network) : EntityEventArgs
{
    public readonly EntityUid Network = network;
}

/// <summary>
/// Called on map, when it added to ZNetwork
/// </summary>
[ByRefEvent]
public readonly struct ZLMapAddedIntoZNetworkEvent(Entity<ZLZMapNetworkComponent> network, int depth)
{
    public readonly Entity<ZLZMapNetworkComponent> Network = network;
    public readonly int Depth = depth;
}

/// <summary>
/// Called on map, when it is detached from a ZNetwork. The map entity itself is not deleted by this.
/// </summary>
[ByRefEvent]
public readonly struct ZLMapRemovedFromZNetworkEvent(Entity<ZLZMapNetworkComponent> network, int depth)
{
    public readonly Entity<ZLZMapNetworkComponent> Network = network;
    public readonly int Depth = depth;
}