using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Controllers;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;

namespace Content.Shared.ZL.Throwing;

/// <summary>
/// Gives shots a height. They are not bodies of the 3D physics: Box2D finds what they hit, and is told to leave out what
/// is not at their height (<see cref="ZLPhysics3DSystem.HeightsOverlap(EntityUid, EntityUid)"/>).
/// </summary>
public sealed partial class ZLShotHeightSystem : VirtualController
{
    /// <summary>How high a shot itself is, in metres.</summary>
    public const float Height = 0.1f;

    /// <summary>How high over the feet of who shoots it leaves, in metres. It meets an animal and passes who lies down.</summary>
    private const float Muzzle = 0.6f;

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _xforms = default!;
    [Dependency] private ZLPhysics3DSystem _physics3D = default!;
    [Dependency] private ZLSharedZLevelsSystem _levels = default!;
    [Dependency] private EntityQuery<ProjectileComponent> _projectileQuery = default!;
    [Dependency] private EntityQuery<TargetedProjectileComponent> _targetedQuery = default!;
    [Dependency] private EntityQuery<ZLZMapComponent> _zMapQuery = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;

    public override void Initialize()
    {
        // Heights are asked for in what follows.
        UpdatesBefore.Add(typeof(ZLPhysics3DController));
        base.Initialize();
    }

    /// <summary>The bottom of a shot now, in metres above the floor of depth 0.</summary>
    public float HeightAt(Entity<ZLShotHeightComponent> shot)
    {
        var whole = (shot.Comp.Arrives - shot.Comp.Fired).TotalSeconds;
        var part = whole <= 0 ? 1f : (float) Math.Clamp((_timing.CurTime - shot.Comp.Fired).TotalSeconds / whole, 0, 1);
        return MathHelper.Lerp(shot.Comp.Start, shot.Comp.End, part);
    }

    /// <remarks>By its physics, since stock hears of this by the projectile and one system may do that.</remarks>
    [SubscribeLocalEvent]
    private void OnShot(Entity<PhysicsComponent> ent, ref ProjectileShotEvent args)
    {
        RemComp<ZLShotHeightComponent>(ent);

        // What nobody shot, a meteor say, hits whatever is in its way.
        var map = Transform(ent).MapUid;
        if (!_physics3D.Enabled
            || !_zMapQuery.TryComp(map, out var level)
            || _projectileQuery.CompOrNull(ent)?.Shooter is not { } shooter
            || TerminatingOrDeleted(shooter))
            return;

        var floor = level.Depth * ZLPhysics3DSystem.LevelHeight;
        var highest = floor + ZLPhysics3DSystem.LevelHeight - Height;
        var shot = AddComp<ZLShotHeightComponent>(ent);
        shot.Start = shot.End = Math.Clamp(_physics3D.BottomOf(shooter) + Muzzle, floor, highest);
        shot.Fired = shot.Arrives = _timing.CurTime;

        // Level if that hits, which it does behind something low as well.
        if (_targetedQuery.TryComp(ent, out var targeted)
            && !TerminatingOrDeleted(targeted.Target)
            && Transform(targeted.Target).MapUid == map
            && !_physics3D.HeightsOverlap(ent, targeted.Target)
            && _physics3D.TryGetHeights(targeted.Target, out var bottom, out var top)
            && ent.Comp.LinearVelocity.Length() is > 0f and var speed)
        {
            var distance = (_xforms.GetWorldPosition(targeted.Target) - _xforms.GetWorldPosition(ent)).Length();
            shot.End = Math.Clamp((bottom + top - Height) / 2f, floor, highest);
            shot.Arrives += TimeSpan.FromSeconds(distance / speed);
        }

        Dirty(ent, shot);
        SetItemHeight((ent, shot), floor);
    }

    /// <summary>What sticks in something goes where that goes.</summary>
    [SubscribeLocalEvent]
    private void OnParentChanged(Entity<ZLShotHeightComponent> ent, ref EntParentChangedMessage args)
    {
        if (!ZLSharedZLevelsSystem.IsLoose(args.Transform) && !TerminatingOrDeleted(ent))
            RemComp<ZLShotHeightComponent>(ent);
    }

    [SubscribeLocalEvent]
    private void OnPreventCollide(Entity<ZLShotHeightComponent> ent, ref PreventCollideEvent args)
    {
        if (_physics3D.Enabled && !_physics3D.HeightsOverlap(ent, args.OtherEntity))
            args.Cancelled = true;
    }

    /// <summary>An arrow is an item as well, with a height of its own that it is drawn at and 3D bodies meet it at.</summary>
    private void SetItemHeight(Entity<ZLShotHeightComponent> ent, float floor)
    {
        if (_zPhysicsQuery.TryComp(ent, out var item))
            _levels.SetZPosition((ent, item), (HeightAt(ent) - floor) / ZLPhysics3DSystem.LevelHeight);
    }

    public override void UpdateBeforeSolve(bool prediction, float frameTime)
    {
        base.UpdateBeforeSolve(prediction, frameTime);

        var query = EntityQueryEnumerator<ZLShotHeightComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var shot, out var xform))
        {
            if (shot.Start == shot.End || _timing.CurTime > shot.Arrives || !_zMapQuery.TryComp(xform.MapUid, out var level))
                continue;

            SetItemHeight((uid, shot), level.Depth * ZLPhysics3DSystem.LevelHeight);
        }
    }
}
