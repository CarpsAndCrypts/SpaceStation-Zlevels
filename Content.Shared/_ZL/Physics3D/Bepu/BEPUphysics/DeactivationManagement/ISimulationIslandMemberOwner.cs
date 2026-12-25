#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.DeactivationManagement
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    /// <summary>
    /// Defines an object which owns a SimulationIslandMember.
    /// </summary>
    public interface ISimulationIslandMemberOwner
    {
        /// <summary>
        /// Gets the simulation island member associated with the object.
        /// </summary>
        SimulationIslandMember ActivityInformation { get; }
    }
}
