#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Materials
{
    ///<summary>
    /// Defines an object that has a material.
    ///</summary>
    public interface IMaterialOwner
    {
        ///<summary>
        /// Gets or sets the material of the object.
        ///</summary>
        Material Material { get; set; }
    }
}
