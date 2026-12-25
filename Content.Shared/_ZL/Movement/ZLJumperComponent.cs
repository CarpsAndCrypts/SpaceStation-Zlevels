using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.ZL.Movement;

/// <summary>Can jump with the key for it, where the 3D physics is on.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause, Access(typeof(ZLJumpSystem))]
public sealed partial class ZLJumperComponent : Component
{
    /// <summary>How far the feet rise, in levels.</summary>
    [DataField]
    public float Height = 0.5f;

    /// <summary>From one jump to the next.</summary>
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(0.5);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan NextJump;

    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/Weapons/punchmiss.ogg", AudioParams.Default.WithVolume(-6f).WithVariation(0.1f));
}
