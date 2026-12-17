namespace Content.Server.ZL.Atmos;

/// <summary>
/// On a grid: the tiles a stair rail keeps airtight while they are empty. Atmos reads it for a tile with no floor,
/// which it would otherwise take for open space. Kept by <see cref="ZLStairRailSealSystem"/> from the rails that
/// stand there, so it is never saved. From SpaceStation-Zlevels (birdie412).
/// </summary>
[RegisterComponent, UnsavedComponent]
public sealed partial class ZLSealedOpeningsComponent : Component
{
    /// <summary>Each sealed tile, with how many rails seal it.</summary>
    [ViewVariables]
    public Dictionary<Vector2i, int> Tiles = new();
}
