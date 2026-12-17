// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.ZL.Core;

/// <summary>
/// Tracker that tracks all maps added to the zLevel network. Usually, entity in Nullspace,
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ZLZMapNetworkComponent : Component
{
    /// <summary>
    /// SpaceStation-Zlevels: the one record of which map is at which depth. A depth with no map is a hole; nothing skips it.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public readonly Dictionary<int, EntityUid> ZLevels = new();

    /// <summary>
    /// Shared components for all zLevels maps
    /// </summary>
    [DataField(serverOnly: true)]
    public ComponentRegistry Components = new();

    /// <remarks>
    /// Reversed version of <see cref="ZLevels"/>, written only where <see cref="ZLevels"/> is.
    /// </remarks>
    [ViewVariables, AutoNetworkedField]
    public readonly Dictionary<EntityUid, int> ZLevelByEntity = new();
}
