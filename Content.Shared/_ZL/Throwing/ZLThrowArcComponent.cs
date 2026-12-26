using Robust.Shared.GameStates;

namespace Content.Shared.ZL.Throwing;

/// <summary>On a thrown 3D body from the throw until it is on the floor.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ZLThrowArcComponent : Component
{
    /// <summary>What pulls it down while it flies, in levels per second squared, so that it lands when stock would have it.</summary>
    [DataField, AutoNetworkedField]
    public float Gravity = 9.8f;

    /// <summary>The throw is over and it was not on the floor yet: it falls as anything does, and has still to land.</summary>
    [DataField, AutoNetworkedField]
    public bool Falling;

    /// <summary>Whose doing the landing is. Only the server knows, which keeps the logs.</summary>
    [ViewVariables]
    public EntityUid? Thrower;

    [DataField, AutoNetworkedField]
    public bool PlayLandSound = true;
}
