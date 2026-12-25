#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable


using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseSystems
{
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
    ///<summary>
    /// Requires that a class have a BoundingBox.
    ///</summary>
    public interface IBoundingBoxOwner
    {
        ///<summary>
        /// Gets the bounding box of the object.
        ///</summary>
        BoundingBox BoundingBox { get; }
    }
}
