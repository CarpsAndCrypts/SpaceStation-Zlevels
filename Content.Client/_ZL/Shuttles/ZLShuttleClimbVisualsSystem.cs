using Content.Shared.ZL.Shuttles;
using System.Numerics;
using Content.Client.ZL.Core;
using Content.Client.Movement.Systems;
using Content.Shared.ZL;
using Content.Shared.Camera;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Client.ZL.Shuttles;

/// <summary>
/// Draws a climbing shuttle scaled (<see cref="ZLShuttleClimbScale"/>): every sprite aboard is scaled and pushed out
/// from the ship's middle so it keeps its place on the drawn deck, the camera of a player aboard gets the same push,
/// and <see cref="ZLShuttleClimbFloorOverlay"/> draws the floor. Only how it looks: positions and collision are
/// untouched. This is the apply pass, run after the z-level height is added; <see cref="ZLShuttleClimbStripSystem"/>
/// takes it all back before the next frame's animations, so nothing adds up.
/// </summary>
public sealed partial class ZLShuttleClimbVisualsSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;
    [Dependency] private EntityQuery<MetaDataComponent> _metaQuery = default!;

    private readonly List<EntityUid> _stack = new();
    private readonly List<EntityUid> _gone = new();

    /// <summary>The player's setting, <see cref="ZLCVars.ShuttleShrinkInPlace"/>.</summary>
    private bool _shrinkInPlace;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(ZLClientZLevelsPostAnimSystem));
        // The camera reads the push: it must be there before the eye offset is worked out this frame.
        UpdatesBefore.Add(typeof(ContentEyeSystem));
        Subs.CVar(_cfg, ZLCVars.ShuttleShrinkInPlace, value => _shrinkInPlace = value, true);

        var capture = new ZLShuttleClimbCaptureOverlay();
        _overlays.AddOverlay(capture);
        _overlays.AddOverlay(new ZLShuttleClimbFloorOverlay(capture));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<ZLShuttleClimbFloorOverlay>();
        _overlays.RemoveOverlay<ZLShuttleClimbCaptureOverlay>();
    }

    /// <summary>How large the ship is drawn now, 1 when it is not climbing.</summary>
    public float FactorOf(ZLShuttleClimbComponent climb)
    {
        return ZLShuttleClimbScale.Factor(climb.Offset, ZLShuttleClimbScale.Progress(_timing.CurTime, climb),
            ShrinksInPlace(climb));
    }

    /// <summary>
    /// Whether climbing ships have their real floor painted over with what lies under it, so a ship drawn larger shows
    /// none of it in its notches and one drawn smaller none round it. Part of the same setting: it costs a screen copy.
    /// </summary>
    public bool CoversFloors => _shrinkInPlace;

    /// <summary>Whether this ship is drawn below its own size, its real floor covered by what lies under it.</summary>
    public bool ShrinksInPlace(ZLShuttleClimbComponent climb)
    {
        return _shrinkInPlace && climb.Offset < 0;
    }

    public override void FrameUpdate(float frameTime)
    {
        var ships = EntityQueryEnumerator<ZLShuttleClimbComponent, MapGridComponent, TransformComponent>();
        while (ships.MoveNext(out var ship, out var climb, out var grid, out var shipXform))
        {
            var factor = FactorOf(climb);
            if (factor == 1f)
                continue;

            var centre = Vector2.Transform(grid.LocalAABB.Center, _transform.GetWorldMatrix(shipXform));

            _stack.Clear();
            _stack.Add(ship);
            while (_stack.Count > 0)
            {
                var uid = _stack[^1];
                _stack.RemoveAt(_stack.Count - 1);

                if (!_xformQuery.TryComp(uid, out var xform))
                    continue;

                var children = xform.ChildEnumerator;
                while (children.MoveNext(out var child))
                {
                    // Held, worn and stored things are drawn as part of what holds them, if at all.
                    if (_metaQuery.TryComp(child, out var meta) && (meta.Flags & MetaDataFlags.InContainer) != 0)
                        continue;

                    _stack.Add(child);
                }

                if (uid == ship || !_spriteQuery.TryComp(uid, out var sprite))
                    continue;

                Apply((uid, sprite, xform), centre, factor);
            }
        }

        // What no climbing ship reached this frame (the climb is over, it walked off) was put back by the strip pass.
        var markers = EntityQueryEnumerator<ZLShuttleClimbScaledComponent>();
        while (markers.MoveNext(out var uid, out var scaled))
        {
            if (!scaled.Applied)
                _gone.Add(uid);
        }

        foreach (var uid in _gone)
        {
            RemComp<ZLShuttleClimbScaledComponent>(uid);
        }

        _gone.Clear();
    }

    private void Apply(Entity<SpriteComponent, TransformComponent> ent, Vector2 centre, float factor)
    {
        // The strip pass has already put back the sprite's own values, so what it holds now is its base.
        var scaled = EnsureComp<ZLShuttleClimbScaledComponent>(ent);
        var (worldPos, worldRot) = _transform.GetWorldPositionRotation(ent.Comp2);
        var worldPush = (worldPos - centre) * (factor - 1f);
        var pushed = ZLShuttleSpritePush.Local(worldPush, worldRot, _eye.CurrentEye.Rotation, ent.Comp1.NoRotation,
            ent.Comp1.SnapCardinals);

        scaled.BaseScale = ent.Comp1.Scale;
        scaled.BaseOffset = ent.Comp1.Offset;
        scaled.WrittenScale = scaled.BaseScale * factor;
        scaled.WrittenOffset = scaled.BaseOffset + pushed;
        scaled.WorldPush = worldPush;
        scaled.Factor = factor;
        scaled.Applied = true;

        _sprite.SetOffset((ent, ent.Comp1), scaled.WrittenOffset);
        _sprite.SetScale((ent, ent.Comp1), scaled.WrittenScale);
    }

    /// <summary>
    /// The camera of a player aboard follows their body to where it is drawn, so it stays centred. An eye's offset is
    /// in world space, as the push is.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnEyeOffset(Entity<ZLShuttleClimbScaledComponent> ent, ref GetEyeOffsetEvent args)
    {
        args.Offset += ent.Comp.WorldPush;
    }
}

/// <summary>
/// The strip pass of <see cref="ZLShuttleClimbVisualsSystem"/>: before the animations and the z-level passes run, each
/// sprite it changed last frame gets back its own scale and offset. A value something else set in between (a body's
/// size, a thrown item landing) is kept as the sprite's own instead. The marker stays; the apply pass takes it off
/// what it no longer reaches.
/// </summary>
public sealed partial class ZLShuttleClimbStripSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesBefore.Add(typeof(AnimationPlayerSystem));
        UpdatesBefore.Add(typeof(ZLClientZLevelsPreAnimSystem));
    }

    public override void FrameUpdate(float frameTime)
    {
        var query = EntityQueryEnumerator<ZLShuttleClimbScaledComponent>();
        while (query.MoveNext(out var uid, out var scaled))
        {
            if (scaled.Applied && _spriteQuery.TryComp(uid, out var sprite))
            {
                if (sprite.Scale == scaled.WrittenScale)
                    _sprite.SetScale((uid, sprite), scaled.BaseScale);

                if (sprite.Offset == scaled.WrittenOffset)
                    _sprite.SetOffset((uid, sprite), scaled.BaseOffset);
            }

            scaled.Applied = false;
        }
    }
}
