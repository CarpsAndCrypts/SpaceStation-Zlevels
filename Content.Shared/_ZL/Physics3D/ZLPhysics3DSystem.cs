using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics;
using Robust.Shared.Configuration;

namespace Content.Shared.ZL.Physics3D;

/// <summary>
/// Owns the 3D physics world. So far one empty world, to prove BEPUphysics runs on both sides.
/// </summary>
public sealed partial class ZLPhysics3DSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;

    private bool _enabled;

    /// <summary>The world. Becomes one per z-level stack in the next phase.</summary>
    public Space World { get; private set; } = default!;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, ZLCVars.Physics3DEnabled, value => _enabled = value, true);

        // Stepped once even when the cvar is off, so a client that cannot run the library fails at startup.
        World = new Space();
        World.Update();
        Log.Info("BEPU world ready");
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_enabled || frameTime <= 0f)
            return;

        World.TimeStepSettings.TimeStepDuration = frameTime;
        World.Update();
    }
}
