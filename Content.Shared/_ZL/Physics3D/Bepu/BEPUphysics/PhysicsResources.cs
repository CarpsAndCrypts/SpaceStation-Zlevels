#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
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
    public static class PhysicsResources
    {
        static PhysicsResources()
        {
            ResetPools();
        }

        public static void ResetPools()
        {

            SubPoolRayCastResultList = new LockingResourcePool<RawList<RayCastResult>>(() => new RawList<RayCastResult>());
            SubPoolBroadPhaseEntryList = new LockingResourcePool<RawList<BroadPhaseEntry>>(() => new RawList<BroadPhaseEntry>());
            SubPoolCollidableList = new LockingResourcePool<RawList<Collidable>>(() => new RawList<Collidable>());
            SubPoolCompoundChildList = new LockingResourcePool<RawList<CompoundChild>>(() => new RawList<CompoundChild>());

            SubPoolEntityRawList = new LockingResourcePool<RawList<Entity>>(() => new RawList<Entity>(), 16);
            SubPoolTriangleShape = new LockingResourcePool<TriangleShape>(() => new TriangleShape());
            SubPoolTriangleCollidables = new LockingResourcePool<TriangleCollidable>(() => new TriangleCollidable());
            SimulationIslandConnections = new LockingResourcePool<SimulationIslandConnection>(() => new SimulationIslandConnection());
        }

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
            return SubPoolRayCastResultList.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="list">List to return.</param>
        public static void GiveBack(RawList<RayCastResult> list)
        {
            list.Clear();
            SubPoolRayCastResultList.GiveBack(list);
        }

        /// <summary>
        /// Retrieves an BroadPhaseEntry list from the resource pool.
        /// </summary>
        /// <returns>Empty BroadPhaseEntry list.</returns>
        public static RawList<BroadPhaseEntry> GetBroadPhaseEntryList()
        {
            return SubPoolBroadPhaseEntryList.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="list">List to return.</param>
        public static void GiveBack(RawList<BroadPhaseEntry> list)
        {
            list.Clear();
            SubPoolBroadPhaseEntryList.GiveBack(list);
        }

        /// <summary>
        /// Retrieves a Collidable list from the resource pool.
        /// </summary>
        /// <returns>Empty Collidable list.</returns>
        public static RawList<Collidable> GetCollidableList()
        {
            return SubPoolCollidableList.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="list">List to return.</param>
        public static void GiveBack(RawList<Collidable> list)
        {
            list.Clear();
            SubPoolCollidableList.GiveBack(list);
        }

        /// <summary>
        /// Retrieves an CompoundChild list from the resource pool.
        /// </summary>
        /// <returns>Empty information list.</returns>
        public static RawList<CompoundChild> GetCompoundChildList()
        {
            return SubPoolCompoundChildList.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="list">List to return.</param>
        public static void GiveBack(RawList<CompoundChild> list)
        {
            list.Clear();
            SubPoolCompoundChildList.GiveBack(list);
        }

      

        /// <summary>
        /// Retrieves an Entity RawList from the resource pool.
        /// </summary>
        /// <returns>Empty Entity raw list.</returns>
        public static RawList<Entity> GetEntityRawList()
        {
            return SubPoolEntityRawList.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="list">List to return.</param>
        public static void GiveBack(RawList<Entity> list)
        {
            list.Clear();
            SubPoolEntityRawList.GiveBack(list);
        }
        
      

        /// <summary>
        /// Retrieves a TriangleCollidable from the resource pool.
        /// </summary>
        /// <returns>Initialized TriangleCollidable.</returns>
        public static TriangleCollidable GetTriangleCollidable()
        {
            return SubPoolTriangleCollidables.Take();
        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="triangle">Triangle collidable to return.</param>
        public static void GiveBack(TriangleCollidable triangle)
        {
            triangle.CleanUp();
            SubPoolTriangleCollidables.GiveBack(triangle);
        }

        /// <summary>
        /// Retrieves a simulation island connection from the resource pool.
        /// </summary>
        /// <returns>Uninitialized simulation island connection.</returns>
        public static SimulationIslandConnection GetSimulationIslandConnection()
        {
            return SimulationIslandConnections.Take();

        }

        /// <summary>
        /// Returns a resource to the pool.
        /// </summary>
        /// <param name="connection">Connection to return.</param>
        public static void GiveBack(SimulationIslandConnection connection)
        {
            connection.CleanUp();
            SimulationIslandConnections.GiveBack(connection);

        }
    }
}