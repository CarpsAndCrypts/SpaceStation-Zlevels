using Robust.Shared.Physics.Controllers;

namespace Content.Shared.ZL.Core;

/// <summary>
/// SpaceStation-Zlevels: runs vertical physics inside Robust's physics step, after each solve, at the physics rate and with its
/// prediction flag. It replaces CrystallEdge's own fixed timestep in <c>Update</c>, which kept a second clock beside
/// the engine's and stepped every body on the client, the server's included.
/// </summary>
public sealed partial class ZLZPhysicsController : VirtualController
{
    [Dependency] private ZLSharedZLevelsSystem _zLevels = default!;

    public override void UpdateAfterSolve(bool prediction, float frameTime)
    {
        base.UpdateAfterSolve(prediction, frameTime);
        _zLevels.StepBodies(prediction, frameTime);
    }
}
