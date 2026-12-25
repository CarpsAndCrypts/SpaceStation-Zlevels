#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.OtherSpaceStages
{
    ///<summary>
    /// Defines an object which can create deferred events.
    ///</summary>
    public interface IDeferredEventCreator
    {
        //Needs backreference in order to add/remove itself to the dispatcher when deferred event handlers are added/removed.
        ///<summary>
        /// Gets or sets the deferred event dispatcher that owns this creator.
        ///</summary>
        DeferredEventDispatcher DeferredEventDispatcher { get; set; }

        ///<summary>
        /// Gets or sets the activity state of this creator.
        ///</summary>
        bool IsActive { get; set; }

        ///<summary>
        /// Dispatches the events created by this creator.
        ///</summary>
        void DispatchEvents();

        /// <summary>
        /// Gets or sets the number of child deferred event creators.
        /// </summary>
        int ChildDeferredEventCreators { get; set; }
    }
}
