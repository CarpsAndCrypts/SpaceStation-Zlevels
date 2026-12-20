/*
 * This file is sublicensed under MIT License
 * https://github.com/space-wizards/space-station-14/blob/master/LICENSE.TXT
 * Adapted from CrystallEdge z-level grid-network code in Monolith's eris-pzn2 branch.
 * Z-level improvements by Monolith and erisws (eris-pzn2), adapted via CarpFinder for SpaceStation-Zlevels.
 */

using JetBrains.Annotations;

namespace Content.Shared.ZL.Core;

public abstract partial class ZLSharedZLevelsSystem
{
    [Dependency] private EntityQuery<ZLZGridComponent> _zGridQuery = default!;
    [Dependency] private EntityQuery<ZLZGridNetworkComponent> _zGridNetworkQuery = default!;

    /// <summary>Returns the runtime network that currently contains a grid.</summary>
    [PublicAPI]
    public bool TryGetGridNetwork(EntityUid grid, out Entity<ZLZGridNetworkComponent> network)
    {
        network = default;
        if (!_zGridQuery.TryComp(grid, out var member) || !member.Network.IsValid() ||
            !_zGridNetworkQuery.TryComp(member.Network, out var component) || !component.Grids.Contains(grid))
        {
            return false;
        }

        network = (member.Network, component);
        return true;
    }
}

/// <summary>Raised on a z-grid network after its membership changes.</summary>
public sealed class ZLZGridNetworkUpdatedEvent : EntityEventArgs;

/// <summary>Raised on a grid after it joins a z-grid network.</summary>
[ByRefEvent]
public readonly struct ZLZGridAddedToNetworkEvent(Entity<ZLZGridNetworkComponent> network)
{
    public readonly Entity<ZLZGridNetworkComponent> Network = network;
}

/// <summary>Raised on a grid after it leaves a z-grid network.</summary>
[ByRefEvent]
public readonly struct ZLZGridRemovedFromNetworkEvent(Entity<ZLZGridNetworkComponent> network)
{
    public readonly Entity<ZLZGridNetworkComponent> Network = network;
}
