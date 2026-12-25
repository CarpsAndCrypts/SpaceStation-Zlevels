#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUutilities
{
    /// <summary>
    /// The current containment state of two objects.
    /// </summary>
    public enum ContainmentType
    {
        /// <summary>
        /// The objects are separate.
        /// </summary>
        Disjoint,
        /// <summary>
        /// One object fully contains the other.
        /// </summary>
        Contains,
        /// <summary>
        /// The objects are intersecting, but neither object fully contains the other.
        /// </summary>
        Intersects
    }
}
