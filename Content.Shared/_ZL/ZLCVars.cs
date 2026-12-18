using Robust.Shared;
using Robust.Shared.Configuration;

namespace Content.Shared.ZL;

/// <summary>
/// Settings for the z-level system. Every name starts with <c>zl.</c>.
/// </summary>
[CVarDefs]
public sealed partial class ZLCVars : CVars
{
    /// <summary>
    /// Draws a lip under tile edges bordering an opening into the level below, giving floors visual thickness. Off
    /// until the lip art (<c>Textures/_ZL/Tiles/Volume/default.png</c>) is drawn at the size the overlay reads: 32
    /// pixels wide per variant, and as high as the lip is thick.
    /// </summary>
    public static readonly CVarDef<bool> ZLevelsRenderingTileVolume =
        CVarDef.Create("zl.zlevels.rendering_tile_volume", false, CVar.ARCHIVE | CVar.CLIENTONLY);

    /// <summary>Decibels taken off a positioned sound for every level between it and the listener.</summary>
    public static readonly CVarDef<float> ZLevelsAudioPerLevelAttenuation =
        CVarDef.Create("zl.zlevels.audio_per_level_attenuation_db", 9f, CVar.ARCHIVE | CVar.CLIENT);

    /// <summary>Occlusion added to a sound from another level when an opaque tile lies between it and the listener.</summary>
    public static readonly CVarDef<float> ZLevelsAudioFloorOcclusion =
        CVarDef.Create("zl.zlevels.audio_floor_occlusion", 3f, CVar.ARCHIVE | CVar.CLIENT);

    /// <summary>Blunt damage a mob takes for each level it fell. 0 turns fall damage off.</summary>
    public static readonly CVarDef<float> FallDamagePerLevel =
        CVarDef.Create("zl.fall.damage_per_level", 15f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>Seconds a mob is knocked down for each level it fell. 0 turns the knockdown off.</summary>
    public static readonly CVarDef<float> FallKnockdownPerLevel =
        CVarDef.Create("zl.fall.knockdown_per_level", 1.5f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>The longest a fall knocks a mob down, in seconds.</summary>
    public static readonly CVarDef<float> FallKnockdownMax =
        CVarDef.Create("zl.fall.knockdown_max", 6f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Seconds a mob stays at floor height over an opening before it falls, so one that comes at a gap with speed
    /// gets across. At stock speeds, 1 second carries a runner about four tiles and a walker about two. 0 turns it
    /// off: a mob falls the moment it is over an opening.
    /// </summary>
    public static readonly CVarDef<float> LedgeGrace =
        CVarDef.Create("zl.ledge_grace", 1f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// A sinking shuttle is drawn shrinking below its own size, with what lies under it painted over its real floor.
    /// It costs a full-screen copy each frame such a climb is in view, so a slow machine can turn it off and keep the
    /// cheaper look (shrinking from large back to its size).
    /// </summary>
    public static readonly CVarDef<bool> ShuttleShrinkInPlace =
        CVarDef.Create("zl.shuttle_shrink_in_place", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// A salvage expedition gets a sky level above its planet: the shuttle arrives there, free to fly, and lands
    /// with the shuttle console. Off: expeditions are exactly stock's.
    /// </summary>
    public static readonly CVarDef<bool> ExpeditionLevels =
        CVarDef.Create("zl.expedition_levels", false, CVar.SERVERONLY);
}
