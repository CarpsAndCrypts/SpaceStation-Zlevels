/*
 * This file is sublicensed under MIT License
 * https://github.com/space-wizards/space-station-14/blob/master/LICENSE.TXT
 * Adapted from Monolith's CrystallEdge z-level transit map contract, eris-pzn2:
 * Content.Shared/_CE/ZLevels/Core/Components/CEZTransitMapComponent.cs.
 * SpaceStation-Zlevels uses one temporary map per deck and tracks the group through its grid network.
 * Z-level improvements by Monolith and erisws (eris-pzn2), adapted via CarpFinder for SpaceStation-Zlevels.
 */

using Robust.Shared.GameStates;

namespace Content.Shared.ZL.Core;

/// <summary>A temporary map holding a shuttle between two maps in a CF z-level network.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ZLZTransitMapComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid LowerMap;

    [DataField, AutoNetworkedField]
    public EntityUid UpperMap;

    [DataField, AutoNetworkedField]
    public EntityUid PrimaryGrid;
}
