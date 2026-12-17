namespace Content.Server.ZL.Core;

/// <summary>
/// A grid that is part of the world and never moves: a level of a station or of a planet. Its body is static,
/// so a shuttle that rams it stops against it instead of shoving it away. Shuttles never have this.
/// </summary>
[RegisterComponent]
public sealed partial class ZLAnchoredGridComponent : Component
{
    /// <summary>
    /// Grids that split off this one, such as the islands of a cave stock's dungeon job cut loose as it finished. They
    /// belong to it: <see cref="ZLAnchoredGridSystem.DeleteWithPieces"/> deletes them with it.
    /// </summary>
    [ViewVariables]
    public readonly List<EntityUid> Pieces = new();
}
