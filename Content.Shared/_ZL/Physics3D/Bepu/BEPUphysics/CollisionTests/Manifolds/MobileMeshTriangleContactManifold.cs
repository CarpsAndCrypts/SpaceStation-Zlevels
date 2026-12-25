#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests.CollisionAlgorithms;
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.ResourceManagement;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests.Manifolds
{
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests.CollisionAlgorithms;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.ResourceManagement;
    ///<summary>
    /// Manages persistent contacts between a convex and an instanced mesh.
    ///</summary>
    public class MobileMeshTriangleContactManifold : MobileMeshContactManifold
    {

        UnsafeResourcePool<TriangleTrianglePairTester> testerPool = new UnsafeResourcePool<TriangleTrianglePairTester>(() => new TriangleTrianglePairTester());
        protected override void GiveBackTester(TrianglePairTester tester)
        {
            testerPool.GiveBack((TriangleTrianglePairTester)tester);
        }

        protected override TrianglePairTester GetTester()
        {
            return testerPool.Take();
        }

    }
}
