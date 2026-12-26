using Content.Shared.ActionBlocker;
using Content.Shared.Input;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Standing;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Input.Binding;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.ZL.Movement;

/// <summary>
/// Jumping up under one's own power. It only sets a vertical speed: gravity and the 3D physics do the rest, and stock
/// movement neither steers nor slows a body in the air, so a jump carries on the way it started.
/// </summary>
public sealed partial class ZLJumpSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private StandingStateSystem _standing = default!;
    [Dependency] private ZLPhysics3DSystem _physics3D = default!;
    [Dependency] private ZLSharedZLevelsSystem _levels = default!;
    [Dependency] private ZLZGravitySystem _gravity = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<JetpackUserComponent> _jetpackUserQuery = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;
    [Dependency] private EntityQuery<ZLZMapComponent> _zMapQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<PullableComponent> _pullableQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        CommandBinds.Builder
            .Bind(ContentKeyFunctions.ZLUp, InputCmdHandler.FromDelegate(OnUp, handle: false))
            .Register<ZLJumpSystem>();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<ZLJumpSystem>();
    }

    private void OnUp(ICommonSession? session)
    {
        if (session?.AttachedEntity is { Valid: true } player && Exists(player))
            TryJump(player);
    }

    /// <summary>Makes somebody who stands on something jump. False if they cannot now.</summary>
    public bool TryJump(Entity<ZLJumperComponent?> ent)
    {
        if (!Resolve(ent, ref ent.Comp, false)
            || _timing.CurTime < ent.Comp.NextJump
            || !CanJump(ent))
            return false;

        ent.Comp.NextJump = _timing.CurTime + ent.Comp.Cooldown;
        Dirty(ent);

        _levels.SetZVelocity(ent.Owner, MathF.Sqrt(2f * ZLSharedZLevelsSystem.ZGravityForce * ent.Comp.Height));
        _audio.PlayPredicted(ent.Comp.Sound, ent, ent);
        return true;
    }

    private bool CanJump(EntityUid uid)
    {
        var xform = Transform(uid);
        return _physics3D.Enabled
               && _bodyQuery.HasComp(uid)
               && !_jetpackUserQuery.HasComp(uid)
               && _zPhysicsQuery.TryComp(uid, out var height)
               && !height.Disabled
               && _zMapQuery.HasComp(xform.MapUid)
               && (xform.ParentUid == xform.GridUid || xform.ParentUid == xform.MapUid)
               && _physicsQuery.TryComp(uid, out var physics)
               && physics.BodyStatus == BodyStatus.OnGround
               && !_gravity.IsWeightless(uid)
               && !_standing.IsDown(uid)
               && !(_pullableQuery.TryComp(uid, out var pullable) && pullable.BeingPulled)
               && _blocker.CanMove(uid);
    }
}
