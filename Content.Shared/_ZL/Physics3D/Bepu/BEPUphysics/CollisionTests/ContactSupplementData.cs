#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable


using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests
{
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
    ///<summary>
    /// Extra data associated with a contact point used to refresh contacts each frame.
    ///</summary>
    public struct ContactSupplementData
    {
        /// <summary>
        /// Offset from the center of the first object to the contact point in the object's local space.
        /// </summary>
        public Vector3 LocalOffsetA;

        /// <summary>
        /// Offset from the center of the second object to the contact point in the object's local space.
        /// </summary>
        public Vector3 LocalOffsetB;
        /// <summary>
        /// Original penetration depth computed at the associatd contact.
        /// </summary>
        public float BasePenetrationDepth;
    }
}
