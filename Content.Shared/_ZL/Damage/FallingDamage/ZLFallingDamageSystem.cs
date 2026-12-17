// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Shared.ZL.Core;
using Content.Shared.Damage.Systems;
using Content.Shared.Effects;
using Robust.Shared.Analyzers;

namespace Content.Shared.ZL.Damage.FallingDamage;

public sealed partial class ZLFallingDamageSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedColorFlashEffectSystem _colorFlash = default!;

    [SubscribeLocalEvent]
    private void OnFallOnMe(Entity<ZLFallingDamageComponent> ent, ref ZLZFellOnMeEvent args)
    {
        if (_damageable.TryChangeDamage(args.Fallen, ent.Comp.Damage * args.Speed))
            _colorFlash.RaiseEffect(Color.Red, new List<EntityUid> { args.Fallen }, ZLFilter.ZPvsExcept(args.Fallen, EntityManager));
    }
}
