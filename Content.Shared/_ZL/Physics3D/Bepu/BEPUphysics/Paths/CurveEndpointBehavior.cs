#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Paths
{
    /// <summary>
    /// Defines how a curve behaves beyond an endpoint.
    /// </summary>
    public enum CurveEndpointBehavior
    {
        /// <summary>
        /// When the time exceeds the endpoint, it wraps around to the other end of the curve.
        /// </summary>
        Wrap,
        /// <summary>
        /// Times exceeding the endpoint are clamped to the endpoint's value.
        /// </summary>
        Clamp,
        /// <summary>
        /// Times exceeding the endpoint will reverse direction and sample backwards.
        /// </summary>
        Mirror
    }
}