#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseSystems;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries.MobileCollidables;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests.CollisionAlgorithms.GJK;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests.Manifolds;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Constraints.Collision;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.PositionUpdating;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Settings;
 

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.NarrowPhaseSystems.Pairs
{
    using System;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseSystems;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries.MobileCollidables;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests.CollisionAlgorithms.GJK;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests.Manifolds;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Constraints.Collision;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.PositionUpdating;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Settings;
    ///<summary>
    /// Handles a convex-convex collision pair.
    ///</summary>
    public class GeneralConvexPairHandler : ConvexConstraintPairHandler
    {
        ConvexCollidable convexA;
        ConvexCollidable convexB;

        GeneralConvexContactManifold contactManifold = new GeneralConvexContactManifold();


        public override Collidable CollidableA
        {
            get { return convexA; }
        }
        public override Collidable CollidableB
        {
            get { return convexB; }
        }    
        /// <summary>
        /// Gets the contact manifold used by the pair handler.
        /// </summary>
        public override ContactManifold ContactManifold
        {
            get { return contactManifold; }
        }
        public override Entities.Entity EntityA
        {
            get { return convexA.entity; }
        }
        public override Entities.Entity EntityB
        {
            get { return convexB.entity; }
        }

        ///<summary>
        /// Initializes the pair handler.
        ///</summary>
        ///<param name="entryA">First entry in the pair.</param>
        ///<param name="entryB">Second entry in the pair.</param>
        public override void Initialize(BroadPhaseEntry entryA, BroadPhaseEntry entryB)
        {

            convexA = entryA as ConvexCollidable;
            convexB = entryB as ConvexCollidable;

            if (convexA == null || convexB == null)
            {
                throw new ArgumentException("Inappropriate types used to initialize pair.");
            }

            base.Initialize(entryA, entryB);


        }


        ///<summary>
        /// Cleans up the pair handler.
        ///</summary>
        public override void CleanUp()
        {
            base.CleanUp();

            convexA = null;
            convexB = null;



        }




    }
}
