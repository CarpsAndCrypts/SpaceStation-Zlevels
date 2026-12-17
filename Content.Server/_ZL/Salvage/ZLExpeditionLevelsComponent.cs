namespace Content.Server.ZL.Salvage;

/// <summary>
/// On the ground map of a salvage expedition that has a sky level above it. Stock's
/// <c>SalvageExpeditionComponent</c> stays on this map. Driven by <see cref="ZLExpeditionLevelsSystem"/>.
/// </summary>
[RegisterComponent]
public sealed partial class ZLExpeditionLevelsComponent : Component
{
    /// <summary>The map one level above the ground, where a shuttle arrives and flies free.</summary>
    [ViewVariables]
    public EntityUid Sky;

    /// <summary>The z-network that joins the two.</summary>
    [ViewVariables]
    public EntityUid Network;
}

/// <summary>On the sky map of a salvage expedition: the map a shuttle jumps to.</summary>
[RegisterComponent]
public sealed partial class ZLExpeditionSkyComponent : Component
{
    /// <summary>The expedition's ground map, one level below.</summary>
    [ViewVariables]
    public EntityUid Ground;
}
