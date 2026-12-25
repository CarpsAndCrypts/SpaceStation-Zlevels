#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionShapes.ConvexShapes;
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
 

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries.MobileCollidables
{
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionShapes.ConvexShapes;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
    ///<summary>
    /// Special case collidable for reuseable triangles.
    ///</summary>
    public class TriangleCollidable : ConvexCollidable<TriangleShape>
    {
        ///<summary>
        /// Constructs a new shapeless collidable.
        ///</summary>
        public TriangleCollidable()
            : base(new TriangleShape())
        {
        }

        ///<summary>
        /// Constructs the triangle collidable using the given shape.
        ///</summary>
        ///<param name="shape">TriangleShape to use in the collidable.</param>
        public TriangleCollidable(TriangleShape shape)
            : base(shape)
        {
        }

        ///<summary>
        /// Initializes the collidable using the new triangle shape, but does NOT
        /// fire any shape-changed events.
        ///</summary>
        ///<param name="a">First vertex in the triangle.</param>
        ///<param name="b">Second vertex in the triangle. </param>
        ///<param name="c">Third vertex in the triangle. </param>
        public void Initialize(ref Vector3 a, ref Vector3 b, ref Vector3 c)
        {
            var shape = Shape;
            shape.collisionMargin = 0;
            shape.sidedness = TriangleSidedness.DoubleSided;
            shape.vA = a;
            shape.vB = b;
            shape.vC = c;
        }

        ///<summary>
        /// Cleans up the collidable by removing all events.
        ///</summary>
        public void CleanUp()
        {
            events.RemoveAllEvents();
        }
    }
}
