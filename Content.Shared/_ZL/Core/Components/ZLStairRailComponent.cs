namespace Content.Shared.ZL.Core;

/// <summary>
/// A stair rail, which makes the opening it stands round work on a station: it gives weight to whatever is in the
/// stairwell, so a weightless body still goes down the stair, and it lets no air through the opening, so the room
/// round it keeps its air. From SpaceStation-Zlevels (birdie412).
/// </summary>
/// <remarks>
/// The rail stands on the level above its stair. Its <see cref="Zone"/> counts on that level and on the one below,
/// which is the stair itself and the tile before its foot.
/// </remarks>
[RegisterComponent]
public sealed partial class ZLStairRailComponent : Component
{
    /// <summary>
    /// The stairwell, in the rail's own space: its own tile and the one behind it, as its three rails stand.
    /// </summary>
    [DataField]
    public Box2 Zone = new(-0.5f, -1.5f, 0.5f, 0.5f);

    /// <summary>
    /// Whether a body in the stairwell has weight although its grid or map has no gravity.
    /// </summary>
    [DataField]
    public bool GivesWeight = true;

    /// <summary>
    /// Whether the empty tiles of the stairwell let no air through.
    /// </summary>
    [DataField]
    public bool Airtight = true;

    /// <summary>The grid whose tiles this rail has sealed. Server only, and not saved.</summary>
    [ViewVariables]
    public EntityUid? SealedGrid;

    /// <summary>The tiles of <see cref="SealedGrid"/> this rail has sealed. Server only, and not saved.</summary>
    [ViewVariables]
    public List<Vector2i> SealedTiles = new();
}
