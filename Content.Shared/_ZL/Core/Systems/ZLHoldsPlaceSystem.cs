using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared.ZL.Core;

/// <summary>Keeps a <see cref="ZLHoldsPlaceComponent"/> body static when it could not be anchored. From CarpFinder (birdie412).</summary>
public sealed partial class ZLHoldsPlaceSystem : EntitySystem
{
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<ZLHoldsPlaceComponent> ent, ref MapInitEvent args)
    {
        if (Transform(ent).Anchored || !_physicsQuery.TryComp(ent, out var body))
            return;

        _physics.SetBodyType(ent, BodyType.Static, body: body);
    }
}
