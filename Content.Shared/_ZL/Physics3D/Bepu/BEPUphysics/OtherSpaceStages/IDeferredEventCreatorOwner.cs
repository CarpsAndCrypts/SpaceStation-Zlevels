#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.OtherSpaceStages
{
    ///<summary>
    /// Defines an object that owns a deferred event creator.
    ///</summary>
    public interface IDeferredEventCreatorOwner
    {
        ///<summary>
        /// Gets the event creator owned by the object.
        ///</summary>
        IDeferredEventCreator EventCreator { get; }
    }
}
