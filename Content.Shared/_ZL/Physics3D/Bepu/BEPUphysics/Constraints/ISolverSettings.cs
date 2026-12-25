#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Constraints
{
    /// <summary>
    /// Implemented by classes which have solver settings.
    /// </summary>
    public interface ISolverSettings
    {
        /// <summary>
        /// Gets the solver settings for this constraint.
        /// </summary>
        SolverSettings SolverSettings { get; }
    }
}