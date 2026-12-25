#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Materials
{
    ///<summary>
    /// Contains the blended friction and bounciness of a pair of objects.
    ///</summary>
    public struct InteractionProperties
    {
        ///<summary>
        /// Kinetic friction between the pair of objects.
        ///</summary>
        public float KineticFriction;
        ///<summary>
        /// Static friction between the pair of objects.
        ///</summary>
        public float StaticFriction;
        ///<summary>
        /// Bounciness between the pair of objects.
        ///</summary>
        public float Bounciness;
    }
}
