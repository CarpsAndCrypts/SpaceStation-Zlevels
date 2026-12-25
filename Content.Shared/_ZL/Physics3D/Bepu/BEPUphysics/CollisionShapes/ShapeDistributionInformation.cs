#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
 

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionShapes
{
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
    ///<summary>
    /// Contains data about the distribution of volume in a shape.
    ///</summary>
    public struct ShapeDistributionInformation
    {
        ///<summary>
        /// The distribution of volume in a shape.
        /// This can be scaled to create an inertia tensor for a shape.
        ///</summary>
        public Matrix3x3 VolumeDistribution;
        /// <summary>
        /// The center of a shape.
        /// </summary>
        public Vector3 Center;
        /// <summary>
        /// The volume of a shape.
        /// </summary>
        public float Volume;

    }
}
