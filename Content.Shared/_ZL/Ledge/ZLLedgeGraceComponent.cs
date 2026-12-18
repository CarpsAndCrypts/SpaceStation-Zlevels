using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.ZL.Ledge;

/// <summary>
/// A mob over an opening it would fall into. Until <see cref="Ends"/> vertical physics does not pull it, so it stays
/// at floor height and can get across a gap. Then it is <see cref="Expired"/> and falls. The component stays while
/// it falls, so crossing more of the opening does not start the wait again, and goes once it is over floor.
/// <see cref="ZLLedgeGraceSystem"/> runs it. After CarpFinder's ledge grace (birdie412), without its saves.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class ZLLedgeGraceComponent : Component
{
    /// <summary>When the wait is over and the mob falls.</summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan Ends;

    /// <summary>The wait is over: gravity is back. The marker goes once the mob is over floor again.</summary>
    [DataField, AutoNetworkedField]
    public bool Expired;
}
