using Content.Shared.Shuttles.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.ZL.Shuttles;

/// <summary>How fast a helm lets its shuttle fly.</summary>
[Serializable, NetSerializable]
public enum ZLShuttleSpeedMode : byte
{
    /// <summary>Slow, for coming alongside a quay or another ship.</summary>
    Docking,

    /// <summary>Ordinary flying.</summary>
    Cruise,

    /// <summary>As fast as the ship can go: stock's own top speed. What a ship starts in.</summary>
    Full,
}

/// <summary>
/// The speed mode of a shuttle, on the ship's grid so every helm aboard agrees. Given the first time a helm on
/// the ship is opened. <c>ZLShuttleLevelSystem</c> on the server turns the mode into the ship's top speed.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ZLShuttleHelmComponent : Component
{
    [DataField, AutoNetworkedField]
    public ZLShuttleSpeedMode Mode = ZLShuttleSpeedMode.Full; // SpaceStation-Zlevels: stock speed until a pilot picks a slower mode

    /// <summary>Top speed in tiles a second while docking.</summary>
    [DataField]
    public float DockingSpeed = 3f;

    /// <summary>Top speed in tiles a second while cruising.</summary>
    [DataField]
    public float CruiseSpeed = 12f;

    /// <summary>The ship's own top speed, noted when this component is added. 0 until then.</summary>
    [DataField]
    public float FullSpeed;
}

/// <summary>
/// On a shuttle while it rises or sinks a level. Nobody steers it meanwhile. A sinking ship is moved to the level below
/// as this is added, a rising one to the level above when the time is up (<c>ZLShuttleLevelSystem</c>). The client
/// draws the ship scaled through it (<see cref="ZLShuttleClimbScale"/>).
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class ZLShuttleClimbComponent : Component
{
    /// <summary>1 to rise a level, -1 to sink one.</summary>
    [DataField, AutoNetworkedField]
    public int Offset = 1;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan EndsAt;

    /// <summary>How long the whole climb takes, so the client can tell how far along it is and draw it to scale.</summary>
    [DataField, AutoNetworkedField]
    public TimeSpan Duration;

    /// <summary>The helm the order came from, where a refusal at the end is shown.</summary>
    [DataField]
    public EntityUid? Helm;
}

/// <summary>A helm's up or down arrow, sent on <see cref="ShuttleConsoleUiKey.Key"/>.</summary>
[Serializable, NetSerializable]
public sealed class ZLShuttleLevelMessage(bool up) : BoundUserInterfaceMessage
{
    public readonly bool Up = up;
}

/// <summary>A helm's speed button, sent on <see cref="ShuttleConsoleUiKey.Key"/>.</summary>
[Serializable, NetSerializable]
public sealed class ZLShuttleSpeedMessage(ZLShuttleSpeedMode mode) : BoundUserInterfaceMessage
{
    public readonly ZLShuttleSpeedMode Mode = mode;
}

/// <summary>
/// A helm's Land button (<see cref="Land"/> true) or Take off button (false), sent on <see cref="ShuttleConsoleUiKey.Key"/>.
/// </summary>
[Serializable, NetSerializable]
public sealed class ZLShuttleLandMessage(bool land) : BoundUserInterfaceMessage
{
    public readonly bool Land = land;
}
