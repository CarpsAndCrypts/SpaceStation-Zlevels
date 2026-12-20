/*
 * This file is sublicensed under MIT License
 * https://github.com/space-wizards/space-station-14/blob/master/LICENSE.TXT
 * Adapted from CrystallEdge z-level grid-network code in Monolith's eris-pzn2 branch.
 * Z-level improvements by Monolith and erisws (eris-pzn2), adapted via CarpFinder for SpaceStation-Zlevels.
 */

using System.Linq;
using Content.Shared.ZL.Core;
using JetBrains.Annotations;
using Robust.Shared.Map.Components;

namespace Content.Server.ZL.Core;

public sealed partial class ZLZLevelsSystem
{
    /// <summary>Creates a runtime manager for a connected set of map grids.</summary>
    [PublicAPI]
    public Entity<ZLZGridNetworkComponent> CreateGridNetwork()
    {
        var uid = Spawn();
        var network = EnsureComp<ZLZGridNetworkComponent>(uid);
        network.NetworkId = Guid.NewGuid().ToString("N");
        // Like the map network, this manager lives in nullspace. Only send the manager itself.
        _pvs.AddForceSend(uid);
        Dirty(uid, network);
        return (uid, network);
    }

    /// <summary>Adds a map grid to a runtime z-grid network.</summary>
    [PublicAPI]
    public bool TryAddGridToNetwork(Entity<ZLZGridNetworkComponent> network, EntityUid grid)
    {
        if (TerminatingOrDeleted(grid) || TerminatingOrDeleted(network.Owner) ||
            !_mapGridQuery.HasComp(grid) || TryGetGridNetwork(grid, out _))
            return false;

        network.Comp.Grids.Add(grid);
        var member = EnsureComp<ZLZGridComponent>(grid);
        member.NetworkId = network.Comp.NetworkId;
        member.Network = network.Owner;
        Dirty(grid, member);
        Dirty(network);

        var added = new ZLZGridAddedToNetworkEvent(network);
        RaiseLocalEvent(grid, ref added);
        RaiseLocalEvent(network, new ZLZGridNetworkUpdatedEvent());
        return true;
    }

    /// <summary>Removes a grid from its runtime z-grid network.</summary>
    [PublicAPI]
    public bool TryRemoveGridFromNetwork(EntityUid grid)
    {
        if (!TryGetGridNetwork(grid, out var network))
            return false;

        RemComp<ZLZGridComponent>(grid);
        return true;
    }

    // Direct grid deletion also stops the component. Drop its UID while the manager is still reachable.
    [SubscribeLocalEvent]
    private void OnGridMemberShutdown(Entity<ZLZGridComponent> grid, ref ComponentShutdown args)
    {
        if (!TryComp(grid.Comp.Network, out ZLZGridNetworkComponent? manager) ||
            !manager.Grids.Remove(grid.Owner))
            return;

        Entity<ZLZGridNetworkComponent> network = (grid.Comp.Network, manager);
        var removed = new ZLZGridRemovedFromNetworkEvent(network);
        RaiseLocalEvent(grid.Owner, ref removed);

        if (TerminatingOrDeleted(network.Owner))
            return;

        Dirty(network);
        if (manager.Grids.Count == 0)
            QueueDel(network.Owner);
        else
            RaiseLocalEvent(network.Owner, new ZLZGridNetworkUpdatedEvent());
    }

    /// <summary>Removes all members and deletes a runtime z-grid network.</summary>
    [PublicAPI]
    public void DeleteGridNetwork(Entity<ZLZGridNetworkComponent> network)
    {
        foreach (var grid in network.Comp.Grids.ToArray())
        {
            TryRemoveGridFromNetwork(grid);
        }

        if (!TerminatingOrDeleted(network.Owner))
            QueueDel(network.Owner);
    }

    [SubscribeLocalEvent]
    private void OnGridNetworkShutdown(Entity<ZLZGridNetworkComponent> network, ref ComponentShutdown args)
    {
        var members = network.Comp.Grids.ToArray();
        network.Comp.Grids.Clear();
        foreach (var grid in members)
        {
            if (TryComp(grid, out ZLZGridComponent? member) && member.Network == network.Owner)
            {
                var removed = new ZLZGridRemovedFromNetworkEvent(network);
                RaiseLocalEvent(grid, ref removed);
                RemComp<ZLZGridComponent>(grid);
            }
        }
    }
}
