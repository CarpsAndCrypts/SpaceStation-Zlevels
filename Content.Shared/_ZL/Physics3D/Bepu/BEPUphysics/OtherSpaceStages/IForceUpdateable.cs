#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.OtherSpaceStages
{
    ///<summary>
    /// Defines an object which can be updated using forces by the ForceUpdater.
    ///</summary>
    public interface IForceUpdateable
    {
        ///<summary>
        /// Applies forces to the object.
        ///</summary>
        ///<param name="dt">Time step duration.</param>
        void UpdateForForces(float dt);

        ///<summary>
        /// Force updater that owns this object.
        ///</summary>
        ForceUpdater ForceUpdater { get; set; }

        ///<summary>
        /// Gets whether or not this object is dynamic.
        /// Only dynamic objects are updated by the force updater.
        ///</summary>
        bool IsDynamic { get; }

        ///<summary>
        /// Gets whether or not this object is active.  Only active objects are updated by the force updater.
        ///</summary>
        bool IsActive { get; }
    }
}
