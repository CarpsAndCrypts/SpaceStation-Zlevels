namespace Content.Shared.ZL.Core;

/// <summary>
/// Something mapped standing where it should, over a tile with no floor, such as the rail round a stair opening. The
/// engine cannot anchor anything to an empty tile, so it would be left loose and pushed away. This keeps it static
/// where it was put. From CarpFinder (birdie412).
/// </summary>
[RegisterComponent]
public sealed partial class ZLHoldsPlaceComponent : Component;
