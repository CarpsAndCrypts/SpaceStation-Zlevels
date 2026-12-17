// Ported from CrystallEdge's z-level system (https://github.com/crystallpunk-14/crystall-edge),
// with permission from eshhhed. CrystallEdge sublicenses it under the MIT License.
// CarpFinder and SpaceStation-Zlevels changes (birdie412): names and namespaces, and whatever each file's comments say.

using Content.Shared.ZL.Core;
using Content.Shared.Projectiles;

namespace Content.Shared.ZL.Throwing;

/// <summary>
/// Keeps z-physics out of the way of a shot physical projectile (arrows, bolts).
/// The gun system launches projectiles with BodyStatus.InAir so tile friction doesn't apply,
/// but z-physics would sync BodyStatus back to OnGround (the projectile is at ground height),
/// making it slide to a stop after a few tiles. Z-physics is resumed once the projectile embeds.
/// </summary>
public sealed partial class ZLZLevelProjectileSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnShot(Entity<ZLZPhysicsComponent> ent, ref ProjectileShotEvent args)
    {
        ent.Comp.Disabled = true;
        DirtyField(ent, ent.Comp, nameof(ZLZPhysicsComponent.Disabled));
    }

    [SubscribeLocalEvent]
    private void OnEmbed(Entity<ZLZPhysicsComponent> ent, ref EmbedEvent args)
    {
        ent.Comp.Disabled = false;
        DirtyField(ent, ent.Comp, nameof(ZLZPhysicsComponent.Disabled));
    }
}
