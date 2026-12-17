// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Shared.ZL.Core;
using Robust.Shared.Analyzers;

namespace Content.Shared.ZL.Ghost;

public abstract partial class ZLSharedZLevelGhostMoverSystem : EntitySystem
{
    [Dependency] private ZLSharedZLevelsSystem _zLevel = null!;

    [SubscribeLocalEvent]
    private void OnZLevelDown(Entity<ZLZLevelGhostMoverComponent> ent, ref ZLZLevelActionDown args)
    {
        if (args.Handled)
            return;

        args.Handled = _zLevel.TryMoveDown(ent);
    }

    [SubscribeLocalEvent]
    private void OnZLevelUp(Entity<ZLZLevelGhostMoverComponent> ent, ref ZLZLevelActionUp args)
    {
        if (args.Handled)
            return;

        args.Handled = _zLevel.TryMoveUp(ent);
    }
}
