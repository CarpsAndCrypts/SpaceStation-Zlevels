using System.Numerics;
using Content.Client.Resources;
using Content.Client.ZL.Shuttles;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client.ZL.Shadows;

/// <summary>
/// Draws <see cref="ZLDropShadowSystem.Shadows"/>, over floors, tables and items and under mobs. Each level is drawn in a pass
/// of its own, with the ones that fall on it.
/// </summary>
public sealed partial class ZLDropShadowOverlay : Overlay
{
    [Dependency] private IResourceCache _cache = default!;

    private readonly ZLDropShadowSystem _shadows;
    private readonly Texture _texture;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    public ZLDropShadowOverlay(ZLDropShadowSystem shadows)
    {
        IoCManager.InjectDependencies(this);
        _shadows = shadows;
        _texture = _cache.GetTexture("/Textures/_ZL/Effects/drop_shadow.png");
        ZIndex = (int) DrawDepth.BelowMobs;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var rotation = args.Viewport.Eye?.Rotation ?? Angle.Zero;

        foreach (var shadow in _shadows.Shadows)
        {
            if (shadow.Map != args.MapId)
                continue;

            // What it falls on is itself drawn that much up the screen.
            var position = shadow.Position + ZLShuttleClimbProjection.LevelShift(rotation, shadow.SurfaceHeight);
            var bounds = Box2.CenteredAround(position, new Vector2(shadow.Radius * 2f));
            if (bounds.Intersects(args.WorldAABB))
                args.WorldHandle.DrawTextureRect(_texture, bounds, Color.Black.WithAlpha(shadow.Opacity));
        }
    }
}
