using Content.Shared.ActionBlocker;
using Content.Shared.Input;
using Content.Shared.Movement.Components;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.Input.Binding;
using Robust.Shared.Player;

namespace Content.Shared.ZL.Movement;

/// <summary>
/// Steers somebody with a jetpack on up and down by the keys they hold. Where stock lets a jetpack be on is stock's: not
/// on a grid with gravity.
/// </summary>
public sealed partial class ZLJetpackLiftSystem : EntitySystem
{
    /// <summary>In levels per second.</summary>
    private const float Speed = 1f;

    /// <summary>In levels per second squared: from full speed to none in a quarter of a second.</summary>
    private const float Acceleration = 4f;

    /// <summary>How high one gets on the highest level, whose own ceiling nothing marks.</summary>
    private const float Top = 0.9f;

    /// <summary>How hard it brakes for the top of all levels, in speed by distance.</summary>
    private const float Braking = 5f;

    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private ZLPhysics3DSystem _physics3D = default!;
    [Dependency] private ZLSharedZLevelsSystem _levels = default!;
    [Dependency] private ZLZGravitySystem _gravity = default!;
    [Dependency] private EntityQuery<ZLVerticalInputComponent> _inputQuery = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;

    private bool _wasEnabled;

    public override void Initialize()
    {
        base.Initialize();

        CommandBinds.Builder
            .Bind(ContentKeyFunctions.ZLUp,
                InputCmdHandler.FromDelegate(s => SetHeld(s, true, true), s => SetHeld(s, true, false), handle: false))
            .Bind(ContentKeyFunctions.ZLDown,
                InputCmdHandler.FromDelegate(s => SetHeld(s, false, true), s => SetHeld(s, false, false), handle: false))
            .Register<ZLJetpackLiftSystem>();
    }

    /// <summary>What holds up whoever has a jetpack on now depends on 3D physics, which can be switched at any time.</summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_wasEnabled == _physics3D.Enabled)
            return;

        _wasEnabled = _physics3D.Enabled;
        var query = EntityQueryEnumerator<JetpackUserComponent, ZLZPhysicsComponent>();
        while (query.MoveNext(out var uid, out _, out var height))
        {
            _levels.SetZVelocity((uid, height), 0f);
            _levels.RefreshVelocityRaiseEvent(uid);
            Refresh(uid);
        }
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<ZLJetpackLiftSystem>();
    }

    private void SetHeld(ICommonSession? session, bool up, bool held)
    {
        if (session?.AttachedEntity is not { Valid: true } player || !_zPhysicsQuery.HasComp(player))
            return;

        var input = EnsureComp<ZLVerticalInputComponent>(player);
        if (up)
            input.Up = held;
        else
            input.Down = held;

        Dirty(player, input);
    }

    /// <summary>Nobody lets go of the keys of a body that was left.</summary>
    [SubscribeLocalEvent]
    private void OnDetached(Entity<ZLVerticalInputComponent> ent, ref PlayerDetachedEvent args)
    {
        ent.Comp.Up = false;
        ent.Comp.Down = false;
        Dirty(ent);
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<JetpackUserComponent> ent, ref ComponentStartup args)
    {
        _levels.RefreshVelocityRaiseEvent(ent.Owner);
        Refresh(ent);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<JetpackUserComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent) || !_zPhysicsQuery.TryComp(ent, out var height) || !height.VelocityRaiseEvent)
            return;

        // Out of gas it does not go on climbing for good.
        _levels.SetZVelocity((ent, height), 0f);
        _levels.RefreshVelocityRaiseEvent(ent.Owner);
        Refresh(ent);
    }

    private void Refresh(EntityUid uid)
    {
        if (!_zPhysicsQuery.TryComp(uid, out var height))
            return;

        _levels.RecacheGround((uid, height));
        _levels.UpdateGravityState((uid, height));
    }

    [SubscribeLocalEvent]
    private void OnRefreshVelocityRaise(Entity<JetpackUserComponent> ent, ref ZLRefreshVelocityRaiseEvent args)
    {
        if (_physics3D.Enabled && ent.Comp.LifeStage < ComponentLifeStage.Stopping)
            args.Raise = true;
    }

    /// <summary>It holds up who is weightless, over a station's gravity too.</summary>
    [SubscribeLocalEvent]
    private void OnCheckGravity(Entity<JetpackUserComponent> ent, ref ZLCheckGravityEvent args)
    {
        if (_physics3D.Enabled && ent.Comp.LifeStage < ComponentLifeStage.Stopping && _gravity.IsWeightless(ent))
            args.Gravity = 0f;
    }

    [SubscribeLocalEvent]
    private void OnGetZVelocity(Entity<JetpackUserComponent> ent, ref ZLGetZVelocityEvent args)
    {
        var height = args.Target.Comp;
        if (height.GravityMultiplier > 0f || Transform(ent).MapUid is not { } map)
            return;

        var wanted = 0f;
        if (_inputQuery.TryComp(ent, out var input) && _blocker.CanMove(ent))
            wanted = (input.Up ? Speed : 0f) - (input.Down ? Speed : 0f);

        if (wanted > 0f && !_levels.TryMapUp(map, out _))
            wanted = Math.Clamp((Top - height.LocalPosition) * Braking, 0f, wanted);

        var most = Acceleration * args.FrameTime;
        args.VelocityDelta += Math.Clamp(wanted - height.Velocity, -most, most) / args.FrameTime;
    }
}
