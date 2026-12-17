// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Robust.Shared.Analyzers;
namespace Content.Shared.ZL.Damage.SoftSurface;

public sealed partial class ZLSoftSurfaceSystem : EntitySystem
{

    [SubscribeLocalEvent]
    private void OnFallingDamageCalculate(Entity<ZLSoftSurfaceComponent> ent, ref ZLZFallingDamageCalculateEvent args)
    {
        if (args.Fallen == ent.Owner)
            return;

        args.DamageMultiplier *= ent.Comp.DamageMultiplier;
        args.StunMultiplier *= ent.Comp.StunMultiplier;
    }
}
