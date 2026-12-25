using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Events;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.Analyzers;
using Robust.Shared.Timing;

namespace Content.Shared.ZL.Climbing;

/// <summary>
/// Puts a 3D body that climbs onto something on top of it. The stock climb leaves it at floor height, inside what it
/// climbed, with their collision switched off for as long as it is there.
/// </summary>
public sealed partial class ZLClimb3DSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ZLPhysics3DSystem _physics3D = default!;
    [Dependency] private ZLSharedZLevelsSystem _levels = default!;
    [Dependency] private EntityQuery<ClimbingComponent> _climbingQuery = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;
    [Dependency] private EntityQuery<ZLZMapComponent> _zMapQuery = default!;

    [SubscribeLocalEvent]
    private void OnStartClimb(Entity<ZLPhysicsBody3DComponent> ent, ref StartClimbEvent args)
    {
        if (!_physics3D.Enabled
            || !_climbingQuery.TryComp(ent, out var climbing)
            || !_zPhysicsQuery.TryComp(ent, out var height)
            || height.Disabled
            || !_zMapQuery.TryComp(Transform(ent).MapUid, out var level)
            || !_physics3D.TryGetHeights(args.Climbable, out _, out var top))
            return;

        // In levels above the floor of the climber's own.
        var local = top / ZLPhysics3DSystem.LevelHeight - level.Depth;
        if (local <= height.LocalPosition
            || local >= 1f
            || local + _physics3D.HeightOf(ent) / ZLPhysics3DSystem.LevelHeight > 1f && _levels.HasTileAbove(ent))
            return;

        // Stock carries the climber over from the side. A hop keeps them up until they are there, and at the end of it
        // stock finds that they are not in what they climbed and gives them their collision back.
        climbing.NextTransition ??= _timing.CurTime;
        Dirty(ent, climbing);

        var seconds = (float) (climbing.NextTransition.Value - _timing.CurTime).TotalSeconds;
        _levels.SetZPosition(ent.Owner, local);
        _levels.SetZVelocity(ent.Owner, ZLSharedZLevelsSystem.ZGravityForce * height.GravityMultiplier * seconds / 2f);
    }
}
