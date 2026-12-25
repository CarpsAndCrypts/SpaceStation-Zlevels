#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Constraints;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.NarrowPhaseSystems.Pairs
{
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Constraints;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests;
    ///<summary>
    /// Defines a pair handler which can have children.
    ///</summary>
    public interface IPairHandlerParent
    {
        ///<summary>
        /// Called when a child adds a contact.
        ///</summary>
        ///<param name="contact">Contact added.</param>
        void OnContactAdded(Contact contact);

        /// <summary>
        /// Called when a child removes a contact.
        /// </summary>
        /// <param name="contact">Contact removed.</param>
        void OnContactRemoved(Contact contact);

        ///<summary>
        /// Called when a child attempts to add a solver updateable to the solver.
        ///</summary>
        ///<param name="addedItem">Item to add.</param>
        void AddSolverUpdateable(SolverUpdateable addedItem);


        ///<summary>
        /// Called when a child attempts to remove a solver updateable from the solver.
        ///</summary>
        ///<param name="removedItem">Item to remove.</param>
        void RemoveSolverUpdateable(SolverUpdateable removedItem);
    }
}
