using Robust.Shared.GameStates;

namespace Content.Shared.ZL.Movement;

/// <summary>Which of the up and down keys a player holds.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ZLVerticalInputComponent : Component
{
    [ViewVariables, AutoNetworkedField]
    public bool Up;

    [ViewVariables, AutoNetworkedField]
    public bool Down;

    public override bool SendOnlyToOwner => true;
}
