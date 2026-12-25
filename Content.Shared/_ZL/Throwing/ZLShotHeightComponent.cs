using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.ZL.Throwing;

/// <summary>
/// How high a shot flies: from one height to another in the time it takes to its target, and level from there. Worked out
/// from the time, so nothing is sent while it flies. In metres above the floor of depth 0.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class ZLShotHeightComponent : Component
{
    [DataField, AutoNetworkedField]
    public float Start;

    [DataField, AutoNetworkedField]
    public float End;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan Fired;

    /// <summary>When it is where it was aimed.</summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan Arrives;
}
