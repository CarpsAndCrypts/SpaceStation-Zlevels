// The events a landing raises come from CrystallEdge's z-level system
// (https://github.com/crystallpunk-14/crystall-edge), by eshhhed, MIT.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): CarpFinder dealt Pathfinder damage here. This file deals
// stock damage instead: blunt, by how far the mob fell, with a knockdown.

using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Effects;
using Content.Shared.Mobs.Components;
using Content.Shared.Stunnable;
using Content.Shared.ZL.Core;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.ZL.Damage;

/// <summary>
/// Turns a hard landing into stock damage. A mob takes blunt damage for every level it fell and is knocked down. What
/// it lands on can soften that (<see cref="ZLZFallingDamageCalculateEvent"/>), and a mob it lands on takes half of
/// it. Items take nothing.
/// </summary>
public sealed partial class ZLZLevelDamageSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedColorFlashEffectSystem _colorFlash = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobQuery = default!;

    private static readonly EntProtoId FallVfx = "ZLDustEffect";
    private static readonly ProtoId<DamageTypePrototype> FallDamageType = "Blunt";

    /// <summary>How many levels a body fell freely to land at this speed.</summary>
    public static float LevelsFallen(float impactSpeed)
    {
        return impactSpeed * impactSpeed / (2f * ZLSharedZLevelsSystem.ZGravityForce);
    }

    [SubscribeLocalEvent]
    private void OnHit(Entity<MobStateComponent> ent, ref ZLZLevelHitEvent args)
    {
        if (_net.IsClient)
        {
            // Only the dust is predicted. The damage is the server's.
            if (_timing.IsFirstTimePredicted)
                SpawnAtPosition(FallVfx, Transform(ent).Coordinates);

            return;
        }

        var levels = LevelsFallen(args.ImpactPower);

        // What the mob landed on can soften the fall.
        var selfEv = new ZLZFallingDamageCalculateEvent(ent, args.ImpactPower);
        RaiseLocalEvent(ent, selfEv);
        var damageMultiplier = selfEv.DamageMultiplier;
        var stunMultiplier = selfEv.StunMultiplier;

        var landedOn = _lookup.GetEntitiesInRange(ent, 0.25f, LookupFlags.Uncontained);
        landedOn.Remove(ent);

        var imFallOnEv = new ZLZImFallOnEvent(landedOn, args.ImpactPower);
        RaiseLocalEvent(ent, imFallOnEv);

        var victims = new List<EntityUid>();
        foreach (var other in landedOn)
        {
            var otherEv = new ZLZFallingDamageCalculateEvent(ent, args.ImpactPower);
            RaiseLocalEvent(other, otherEv);

            // The softest thing landed on counts.
            if (otherEv.DamageMultiplier < damageMultiplier)
                damageMultiplier = otherEv.DamageMultiplier;
            if (otherEv.StunMultiplier < stunMultiplier)
                stunMultiplier = otherEv.StunMultiplier;

            var fellOnMeEv = new ZLZFellOnMeEvent(ent, args.ImpactPower);
            RaiseLocalEvent(other, fellOnMeEv);

            if (_mobQuery.HasComp(other))
                victims.Add(other);
        }

        var flash = new List<EntityUid>();
        var amount = levels * _cfg.GetCVar(ZLCVars.FallDamagePerLevel) * damageMultiplier;
        if (amount > 0f)
        {
            var type = _proto.Index(FallDamageType);
            if (_damageable.TryChangeDamage(ent.Owner, new DamageSpecifier(type, amount)))
                flash.Add(ent);

            // A mob landed on takes half of what the faller takes.
            foreach (var victim in victims)
            {
                if (_damageable.TryChangeDamage(victim, new DamageSpecifier(type, amount / 2f), origin: ent))
                    flash.Add(victim);
            }
        }

        var seconds = MathF.Min(
            levels * _cfg.GetCVar(ZLCVars.FallKnockdownPerLevel) * stunMultiplier,
            _cfg.GetCVar(ZLCVars.FallKnockdownMax));
        if (seconds > 0f)
            _stun.TryKnockdown(ent.Owner, TimeSpan.FromSeconds(seconds));

        if (flash.Count > 0)
            _colorFlash.RaiseEffect(Color.Red, flash, ZLFilter.ZPvsExcept(ent, EntityManager));
    }
}

/// <summary>
/// Raised on the mob that fell, and on everything it fell on. Together they say how much of the fall's damage and
/// knockdown the faller takes: a soft surface lowers the multipliers.
/// </summary>
public sealed partial class ZLZFallingDamageCalculateEvent(EntityUid fallen, float speed) : EntityEventArgs
{
    public EntityUid Fallen = fallen;

    public float DamageMultiplier = 1;
    public float StunMultiplier = 1;
    public float Speed = speed;
}

/// <summary>Raised on a falling mob with everything it is landing on and the speed of the landing.</summary>
public sealed partial class ZLZImFallOnEvent(HashSet<EntityUid> targets, float speed) : EntityEventArgs
{
    public HashSet<EntityUid> Targets = targets;
    public float Speed = speed;
}

/// <summary>Raised on something a mob lands on, with the mob and the speed of the landing.</summary>
public sealed partial class ZLZFellOnMeEvent(EntityUid fallen, float speed) : EntityEventArgs
{
    public EntityUid Fallen = fallen;
    public float Speed = speed;
}
