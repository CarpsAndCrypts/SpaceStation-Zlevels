// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.ZL.Core;

/// <summary>
/// Allows entity to see through Z-levels
/// </summary>
[UnsavedComponent]
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(fieldDeltas: true)]
[Access(typeof(ZLSharedZLevelsSystem))]
public sealed partial class ZLZLevelViewerComponent : Component
{
    // SpaceStation-Zlevels: the eyes keyed by the level map each looks at. The server checks them against where the viewer
    // stands and mends them, so a missed event cannot leave a player who climbed a level with no eye on the level
    // under them, and a change of level keeps every eye that is still wanted.
    public Dictionary<EntityUid, EntityUid> Eyes = new();

    /// <summary>SpaceStation-Zlevels: set when the viewer's map changes; the eyes are mended on the next tick.</summary>
    public bool EyesDirty = true;
    // SpaceStation-Zlevels end

    /// <summary>
    /// We can look at 1 z-level up.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool LookUp;

    #region Actions

    [DataField]
    public EntProtoId ActionId = "ZLActionToggleLookUp";

    [DataField, AutoNetworkedField]
    public EntityUid? ActionEntity;

    #endregion
}
