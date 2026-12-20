// Z-level improvements by Monolith and erisws (eris-pzn2), adapted via CarpFinder for SpaceStation-Zlevels.

using Content.Shared.ZL.Shuttles;
using System.Numerics;
using Content.Client.ZL.Core;
using Content.Client.Movement.Systems;
using Content.Shared.Camera;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Client.ZL.Shuttles;

/// <summary>
/// Translates sprites and the rider's eye together for timed climbs on a regular map.
/// The viewport handles pilot-controlled flight, including the floor and everyone aboard.
/// </summary>
public sealed partial class ZLShuttleClimbVisualsSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;
    [Dependency] private EntityQuery<MetaDataComponent> _metaQuery = default!;

    private readonly List<EntityUid> _stack = new();
    private readonly List<EntityUid> _gone = new();

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(ZLClientZLevelsPostAnimSystem));
        // The camera reads the push: it must be there before the eye offset is worked out this frame.
        UpdatesBefore.Add(typeof(ContentEyeSystem));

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

    public Vector2 DeckOffset(ZLShuttleClimbComponent climb)
    {
        var height = ZLShuttleClimbProjection.DeckHeight(_timing.CurTime, climb);
        return height == 0f ? Vector2.Zero : ZLShuttleClimbProjection.LevelShift(_eye.CurrentEye.Rotation, height);
    }

    public override void FrameUpdate(float frameTime)
    {
        var ships = EntityQueryEnumerator<ZLShuttleClimbComponent, MapGridComponent, TransformComponent>();
        while (ships.MoveNext(out var ship, out var climb, out _, out _))
        {
            var offset = DeckOffset(climb);
            if (offset == Vector2.Zero)
                continue;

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

                Apply((uid, sprite, xform), offset);
            }
        }

        // What no climbing ship reached this frame (the climb is over, it walked off) was put back by the strip pass.
        var markers = EntityQueryEnumerator<ZLShuttleClimbOffsetComponent>();
        while (markers.MoveNext(out var uid, out var marker))
        {
            if (!marker.Applied)
                _gone.Add(uid);
        }

        foreach (var uid in _gone)
        {
            RemComp<ZLShuttleClimbOffsetComponent>(uid);
        }

        _gone.Clear();
    }

    private void Apply(Entity<SpriteComponent, TransformComponent> ent, Vector2 worldPush)
    {
        // The strip pass has already put back the sprite's own values, so what it holds now is its base.
        var marker = EnsureComp<ZLShuttleClimbOffsetComponent>(ent);
        var worldRot = _transform.GetWorldRotation(ent.Comp2);
        var pushed = ZLShuttleSpritePush.Local(worldPush, worldRot, _eye.CurrentEye.Rotation, ent.Comp1.NoRotation,
            ent.Comp1.SnapCardinals);

        marker.BaseOffset = ent.Comp1.Offset;
        marker.WrittenOffset = marker.BaseOffset + pushed;
        marker.WorldPush = worldPush;
        marker.Applied = true;

        _sprite.SetOffset((ent, ent.Comp1), marker.WrittenOffset);
    }

    /// <summary>
    /// The camera of a player aboard follows their body to where it is drawn, so it stays centred. An eye's offset is
    /// in world space, as the push is.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnEyeOffset(Entity<ZLShuttleClimbOffsetComponent> ent, ref GetEyeOffsetEvent args)
    {
        args.Offset += ent.Comp.WorldPush;
    }
}

/// <summary>
/// The strip pass of <see cref="ZLShuttleClimbVisualsSystem"/>: before the animations and the z-level passes run, each
/// sprite it changed last frame gets back its own offset. A value something else set in between (a thrown
/// item landing) is kept as the sprite's own instead. The marker stays; the apply pass takes it off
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
        var query = EntityQueryEnumerator<ZLShuttleClimbOffsetComponent>();
        while (query.MoveNext(out var uid, out var marker))
        {
            if (marker.Applied && _spriteQuery.TryComp(uid, out var sprite) && sprite.Offset == marker.WrittenOffset)
                _sprite.SetOffset((uid, sprite), marker.BaseOffset);

            marker.Applied = false;
        }
    }
}
