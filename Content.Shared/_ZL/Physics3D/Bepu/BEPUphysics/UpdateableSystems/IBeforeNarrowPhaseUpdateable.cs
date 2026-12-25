#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.UpdateableSystems
{
    ///<summary>
    /// Defines an object which is updated by the space before the narrow phase runs.
    ///</summary>
    public interface IBeforeNarrowPhaseUpdateable : ISpaceUpdateable
    {
        ///<summary>
        /// Updates the updateable before the narrow phase.
        ///</summary>
        ///<param name="dt">Time step duration.</param>
        void Update(float dt);

    }
}
