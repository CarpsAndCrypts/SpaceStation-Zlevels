using System.Numerics;
using Content.Client.ZL.Core;
using Content.Shared.Ghost.Components;
using Content.Shared.Stealth.Components;
using Content.Shared.ZL.Core;
using Content.Shared.ZL.Physics3D;
using Content.Shared.ZL.Shuttles;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;

namespace Content.Client.ZL.Shadows;

/// <param name="Map">The level it falls on, which may be under the body's own.</param>
/// <param name="Position">Where in the world the body is.</param>
/// <param name="SurfaceHeight">How high over that level's floor what it falls on is, in levels.</param>
/// <param name="Radius">In metres.</param>
public readonly record struct ZLDropShadow(MapId Map, Vector2 Position, float SurfaceHeight, float Radius, float Opacity);

/// <summary>Finds what lies under each body that is drawn off its floor.</summary>
public sealed partial class ZLDropShadowSystem : EntitySystem
{
    /// <summary>A body this little over what is under it, in levels, stands on it.</summary>
    private const float Gap = 0.02f;

    /// <summary>
    /// A body this close to the ground vertical physics has for it, in levels, is standing or walking. A stair ends a
    /// tenth over the floor and its top is a little over what a body can reach.
    /// </summary>
    private const float Step = 0.15f;

    private const float NearOpacity = 0.4f;
    private const float FarOpacity = 0.15f;

    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _xforms = default!;
    [Dependency] private ZLClientZLevelsPreAnimSystem _drawn = default!;
    [Dependency] private ZLClientZLevelsSystem _levels = default!;
    [Dependency] private ZLPhysics3DSystem _worlds = default!;
    [Dependency] private ZLStaticGeometrySystem _geometry = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;
    [Dependency] private EntityQuery<MapComponent> _mapQuery = default!;
    [Dependency] private EntityQuery<SpriteComponent> _spriteQuery = default!;
    [Dependency] private EntityQuery<StealthComponent> _stealthQuery = default!;
    [Dependency] private EntityQuery<TransformComponent> _xformQuery = default!;
    [Dependency] private EntityQuery<ZLPhysicsBody3DComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<ZLShuttleClimbComponent> _climbQuery = default!;
    [Dependency] private EntityQuery<ZLZLevelHighGroundComponent> _highGroundQuery = default!;
    [Dependency] private EntityQuery<ZLZMapComponent> _zMapQuery = default!;
    [Dependency] private EntityQuery<ZLZPhysicsComponent> _zPhysicsQuery = default!;
    [Dependency] private EntityQuery<ZLZVisualHeightComponent> _visualQuery = default!;

    private readonly List<ZLDropShadow> _shadows = new();
    private readonly HashSet<Entity<ZLPhysicsBody3DComponent>> _under = new();

    /// <summary>This frame's shadows.</summary>
    public IReadOnlyList<ZLDropShadow> Shadows => _shadows;

    public override void Initialize()
    {
        base.Initialize();

        // Once the bodies are where they are drawn this frame, and their heights with them.
        UpdatesAfter.Add(typeof(TransformSystem));
        UpdatesAfter.Add(typeof(ZLClientZLevelsPreAnimSystem));
        _overlay.AddOverlay(new ZLDropShadowOverlay(this));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<ZLDropShadowOverlay>();
    }

    public override void FrameUpdate(float frameTime)
    {
        _shadows.Clear();

        foreach (var uid in _drawn.ZVisualEntities)
        {
            if (!_visualQuery.TryComp(uid, out var visual)
                || !_zPhysicsQuery.TryComp(uid, out var height)
                || !_xformQuery.TryComp(uid, out var xform)
                || xform.MapUid is not { } map
                || MathF.Abs(height.LocalPosition - height.CachedGroundHeight) < Step
                || !CastsShadow(uid, xform))
                continue;

            var position = _xforms.GetWorldPosition(xform);
            if (!TryGetSurfaceBelow(map, position, height, out var levelUid, out var levelsDown, out var surface)
                || !_mapQuery.TryComp(levelUid, out var level))
                continue;

            var gap = visual.VisualPosition + levelsDown - surface;
            if (gap < Gap)
                continue;

            _shadows.Add(new ZLDropShadow(
                level.MapId,
                position,
                surface,
                GetRadius(uid),
                MathHelper.Lerp(NearOpacity, FarOpacity, Math.Clamp(gap, 0f, 1f))));
        }
    }

    /// <summary>Not a rider, which has its mount's, nor one whose shadow would give it away.</summary>
    private bool CastsShadow(EntityUid uid, TransformComponent xform)
    {
        return !_zPhysicsQuery.HasComp(xform.ParentUid)
               && !_ghostQuery.HasComp(uid)
               && !(_stealthQuery.TryComp(uid, out var stealth) && stealth.Enabled)
               && _spriteQuery.TryComp(uid, out var sprite) && sprite.Visible
               && !_climbQuery.HasComp(xform.GridUid);
    }

    /// <summary>The highest thing under a body's middle: a floor, a structure or a 3D body.</summary>
    /// <param name="levelsDown">How many levels under the body's own that is.</param>
    /// <param name="surface">How high over that level's floor, in levels.</param>
    private bool TryGetSurfaceBelow(
        EntityUid map,
        Vector2 position,
        ZLZPhysicsComponent height,
        out EntityUid level,
        out int levelsDown,
        out float surface)
    {
        level = map;
        surface = 0f;

        for (levelsDown = 0; levelsDown <= ZLSharedZLevelsSystem.MaxZLevelsBelowRendering; levelsDown++)
        {
            if (levelsDown > 0)
            {
                if (!_levels.TryMapOffset(map, -levelsDown, out var below))
                    return false;

                level = below;
            }

            if (TryGetSurface(level, position, height.LocalPosition + levelsDown, height.CachedGroundHeight + levelsDown, out surface))
                return true;
        }

        return false;
    }

    /// <summary>The highest thing on one level that is no higher than a body's bottom.</summary>
    /// <param name="ground">Where vertical physics has the body's ground, which is what a stair or a ramp counts as.</param>
    private bool TryGetSurface(EntityUid level, Vector2 position, float bottom, float ground, out float surface)
    {
        surface = 0f;
        if (!_mapQuery.TryComp(level, out var map))
            return false;

        var found = false;
        var floor = (_zMapQuery.CompOrNull(level)?.Depth ?? 0) * ZLPhysics3DSystem.LevelHeight;

        if (_maps.TryFindGridAt(level, position, out var gridUid, out var grid) && !_climbQuery.HasComp(gridUid))
        {
            var tile = _maps.WorldToTile(gridUid, grid, position);
            found = bottom > -Gap && _maps.TryGetTileRef(gridUid, grid, tile, out var tileRef) && !tileRef.Tile.IsEmpty;

            var anchored = _maps.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
            while (anchored.MoveNext(out var structure))
            {
                if (_highGroundQuery.HasComp(structure))
                    found |= Raise(ground, bottom, ref surface);
                else if (_geometry.TryGetSolidHeights(structure.Value, out _, out var top))
                    found |= Raise((top - floor) / ZLPhysics3DSystem.LevelHeight, bottom, ref surface);
            }
        }

        _under.Clear();
        _lookup.GetEntitiesInRange(map.MapId, position, 0.01f, _under, LookupFlags.Dynamic | LookupFlags.Sundries);
        foreach (var other in _under)
        {
            // What rides on another is not under it.
            if (_zPhysicsQuery.TryComp(other, out var otherHeight) && !_zPhysicsQuery.HasComp(Transform(other).ParentUid))
                found |= Raise(otherHeight.LocalPosition + _worlds.HeightOf(other) / ZLPhysics3DSystem.LevelHeight, bottom, ref surface);
        }

        return found;
    }

    /// <summary>What is higher than the body, itself included, is not under it.</summary>
    private static bool Raise(float top, float bottom, ref float surface)
    {
        if (top > bottom + Gap)
            return false;

        surface = MathF.Max(surface, top);
        return true;
    }

    private float GetRadius(EntityUid uid)
    {
        var radius = 0f;
        if (_fixturesQuery.TryComp(uid, out var fixtures))
        {
            foreach (var fixture in fixtures.Fixtures.Values)
            {
                if (!fixture.Hard)
                    continue;

                var box = fixture.Shape.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0);
                radius = MathF.Max(radius, MathF.Max(box.Width, box.Height) / 2f);
            }
        }

        return radius > 0f ? radius : 0.25f;
    }
}
