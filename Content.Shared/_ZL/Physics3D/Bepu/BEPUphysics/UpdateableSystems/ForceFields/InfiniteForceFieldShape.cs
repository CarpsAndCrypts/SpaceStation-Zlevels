#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System.Collections.Generic;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities;
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.DataStructures;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.UpdateableSystems.ForceFields
{
    using System.Collections.Generic;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Entities;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.DataStructures;
    /// <summary>
    /// Defines the area in which a force field works using an entity's shape.
    /// </summary>
    public class InfiniteForceFieldShape : ForceFieldShape
    {
        private IList<Entity> boxedList;
        /// <summary>
        /// Determines the possibly involved entities.
        /// </summary>
        /// <returns>Possibly involved entities.</returns>
        public override IList<Entity> GetPossiblyAffectedEntities()
        {
            return boxedList ?? (boxedList = (ForceField as ISpaceObject).Space.Entities);
        }

        /// <summary>
        /// Determines if the entity is affected by the force field.
        /// </summary>
        /// <param name="testEntity">Entity to test.</param>
        /// <returns>Whether the entity is affected.</returns>
        public override bool IsEntityAffected(Entity testEntity)
        {
            return true;
        }
    }
}