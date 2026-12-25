#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Constraints.SolverGroups
{
    /// <summary>
    /// Constraint made from other constraints.
    /// Putting constraints into a solver group can help with organization and, in some cases, performance.
    /// 
    /// If you have multiple constraints between the same two entities, putting the constraints into a 
    /// CustomizableSolverGroup can lower lock contention.
    /// 
    /// Be careful about overloading a single solvergroup; it should be kept relatively small to ensure that the multithreading loads stay balanced.
    /// </summary>
    public class CustomizableSolverGroup : SolverGroup
    {
        /// <summary>
        /// Adds a new solver updateable to the solver group.
        /// </summary>
        /// <param name="solverUpdateable">Solver updateable to add.</param>
        public new void Add(SolverUpdateable solverUpdateable)
        {
            base.Add(solverUpdateable);
        }

        /// <summary>
        /// Removes a solver updateable from the solver group.
        /// </summary>
        /// <param name="solverUpdateable">Solver updateable to remove.</param>
        public new void Remove(SolverUpdateable solverUpdateable)
        {
            base.Remove(solverUpdateable);
        }
    }
}