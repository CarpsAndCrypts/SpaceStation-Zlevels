#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries.MobileCollidables;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests.Manifolds;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities;

using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionShapes.ConvexShapes;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.DeactivationManagement;
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.DataStructures;
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.ResourceManagement;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics
{
    using System;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries.MobileCollidables;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests.Manifolds;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionShapes.ConvexShapes;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.DeactivationManagement;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.DataStructures;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.ResourceManagement;
    /// <summary>
    /// Handles allocation and management of commonly used resources.
    /// </summary>
    public static class PhysicsThreadResources
    {
        static LockingResourcePool<RawList<RayCastResult>> SubPoolRayCastResultList;
        static LockingResourcePool<RawList<BroadPhaseEntry>> SubPoolBroadPhaseEntryList;
        static LockingResourcePool<RawList<Collidable>> SubPoolCollidableList;
        static LockingResourcePool<RawList<Entity>> SubPoolEntityRawList;
        static LockingResourcePool<TriangleShape> SubPoolTriangleShape;
        static LockingResourcePool<RawList<CompoundChild>> SubPoolCompoundChildList;
        static LockingResourcePool<TriangleCollidable> SubPoolTriangleCollidables;
        static LockingResourcePool<SimulationIslandConnection> SimulationIslandConnections;
        //#endif
        /// <summary>
        /// Retrieves a ray cast result list from the resource pool.
        /// </summary>
        /// <returns>Empty ray cast result list.</returns>
        public static RawList<RayCastResult> GetRayCastResultList()
        {
            if (SubPoolRayCastResultList == null)
                SubPoolRayCastResultList = new LockingResourcePool<RawList<RayCastResult>>(() => new RawList<RayCastResult>());
            return SubPoolRayCastResultList.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="list">List to return.</param>
        public static void GiveBack(RawList<RayCastResult> list)
        {
            if (SubPoolRayCastResultList == null)
                SubPoolRayCastResultList = new LockingResourcePool<RawList<RayCastResult>>(() => new RawList<RayCastResult>());
            list.Clear();
            SubPoolRayCastResultList.GiveBack(list);
        }

        /// <summary>
        /// Retrieves an BroadPhaseEntry list from the resource pool.
        /// </summary>
        /// <returns>Empty BroadPhaseEntry list.</returns>
        public static RawList<BroadPhaseEntry> GetBroadPhaseEntryList()
        {
            if (SubPoolBroadPhaseEntryList == null)
                SubPoolBroadPhaseEntryList = new LockingResourcePool<RawList<BroadPhaseEntry>>(() => new RawList<BroadPhaseEntry>());
            return SubPoolBroadPhaseEntryList.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="list">List to return.</param>
        public static void GiveBack(RawList<BroadPhaseEntry> list)
        {
            if (SubPoolBroadPhaseEntryList == null)
                SubPoolBroadPhaseEntryList = new LockingResourcePool<RawList<BroadPhaseEntry>>(() => new RawList<BroadPhaseEntry>());
            list.Clear();
            SubPoolBroadPhaseEntryList.GiveBack(list);
        }

        /// <summary>
        /// Retrieves a Collidable list from the resource pool.
        /// </summary>
        /// <returns>Empty Collidable list.</returns>
        public static RawList<Collidable> GetCollidableList()
        {
            if (SubPoolCollidableList == null)
                SubPoolCollidableList = new LockingResourcePool<RawList<Collidable>>(() => new RawList<Collidable>());
            return SubPoolCollidableList.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="list">List to return.</param>
        public static void GiveBack(RawList<Collidable> list)
        {
            if (SubPoolCollidableList == null)
                SubPoolCollidableList = new LockingResourcePool<RawList<Collidable>>(() => new RawList<Collidable>());
            list.Clear();
            SubPoolCollidableList.GiveBack(list);
        }

        /// <summary>
        /// Retrieves an CompoundChild list from the resource pool.
        /// </summary>
        /// <returns>Empty information list.</returns>
        public static RawList<CompoundChild> GetCompoundChildList()
        {
            if (SubPoolCompoundChildList == null)
                SubPoolCompoundChildList = new LockingResourcePool<RawList<CompoundChild>>(() => new RawList<CompoundChild>());
            return SubPoolCompoundChildList.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="list">List to return.</param>
        public static void GiveBack(RawList<CompoundChild> list)
        {
            if (SubPoolCompoundChildList == null)
                SubPoolCompoundChildList = new LockingResourcePool<RawList<CompoundChild>>(() => new RawList<CompoundChild>());
            list.Clear();
            SubPoolCompoundChildList.GiveBack(list);
        }



        /// <summary>
        /// Retrieves an Entity RawList from the resource pool.
        /// </summary>
        /// <returns>Empty Entity raw list.</returns>
        public static RawList<Entity> GetEntityRawList()
        {
            if (SubPoolEntityRawList == null)
                SubPoolEntityRawList = new LockingResourcePool<RawList<Entity>>(() => new RawList<Entity>());
            return SubPoolEntityRawList.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="list">List to return.</param>
        public static void GiveBack(RawList<Entity> list)
        {
            if (SubPoolEntityRawList == null)
                SubPoolEntityRawList = new LockingResourcePool<RawList<Entity>>(() => new RawList<Entity>());
            list.Clear();
            SubPoolEntityRawList.GiveBack(list);
        }

        /// <summary>
        /// Retrieves a Triangle shape from the resource pool.
        /// </summary>
        /// <returns>Initialized TriangleShape.</returns>
        public static TriangleShape GetTriangle()
        {
            if (SubPoolTriangleShape == null)
                SubPoolTriangleShape = new LockingResourcePool<TriangleShape>(() => new TriangleShape());
            return SubPoolTriangleShape.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="triangle">Triangle to return.</param>
        public static void GiveBack(TriangleShape triangle)
        {
            if (SubPoolTriangleShape == null)
                SubPoolTriangleShape = new LockingResourcePool<TriangleShape>(() => new TriangleShape());
            triangle.collisionMargin = 0;
            triangle.sidedness = TriangleSidedness.DoubleSided;
            SubPoolTriangleShape.GiveBack(triangle);
        }


        /// <summary>
        /// Retrieves a TriangleCollidable from the resource pool.
        /// </summary>
        /// <param name="a">First vertex in the triangle.</param>
        /// <param name="b">Second vertex in the triangle.</param>
        /// <param name="c">Third vertex in the triangle.</param>
        /// <returns>Initialized TriangleCollidable.</returns>
        public static TriangleCollidable GetTriangleCollidable(ref Vector3 a, ref Vector3 b, ref Vector3 c)
        {
            if (SubPoolTriangleCollidables == null)
                SubPoolTriangleCollidables = new LockingResourcePool<TriangleCollidable>(() => new TriangleCollidable());
            var tri = SubPoolTriangleCollidables.Take();
            var shape = tri.Shape;
            shape.vA = a;
            shape.vB = b;
            shape.vC = c;
            var identity = RigidTransform.Identity;
            tri.UpdateBoundingBoxForTransform(ref identity);
            return tri;

        }

        /// <summary>
        /// Retrieves a TriangleCollidable from the resource pool.
        /// </summary>
        /// <returns>Initialized TriangleCollidable.</returns>
        public static TriangleCollidable GetTriangleCollidable()
        {
            if (SubPoolTriangleCollidables == null)
                SubPoolTriangleCollidables = new LockingResourcePool<TriangleCollidable>(() => new TriangleCollidable());
            return SubPoolTriangleCollidables.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="triangle">Triangle collidable to return.</param>
        public static void GiveBack(TriangleCollidable triangle)
        {
            if (SubPoolTriangleCollidables == null)
                SubPoolTriangleCollidables = new LockingResourcePool<TriangleCollidable>(() => new TriangleCollidable());
            triangle.CleanUp();
            SubPoolTriangleCollidables.GiveBack(triangle);
        }


        /// <summary>
        /// Retrieves a simulation island connection from the resource pool.
        /// </summary>
        /// <returns>Uninitialized simulation island connection.</returns>
        public static SimulationIslandConnection GetSimulationIslandConnection()
        {
            if (SimulationIslandConnections == null)
                SimulationIslandConnections = new LockingResourcePool<SimulationIslandConnection>(() => new SimulationIslandConnection());
            return SimulationIslandConnections.Take();

        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="connection">Connection to return.</param>
        public static void GiveBack(SimulationIslandConnection connection)
        {
            if (SimulationIslandConnections == null)
                SimulationIslandConnections = new LockingResourcePool<SimulationIslandConnection>(() => new SimulationIslandConnection());
            connection.CleanUp();
            SimulationIslandConnections.GiveBack(connection);

        }
    }
}