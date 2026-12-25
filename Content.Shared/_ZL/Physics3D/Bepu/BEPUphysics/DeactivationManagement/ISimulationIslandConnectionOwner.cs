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
    /// Denotes a class which owns a simulation island connection.
    /// </summary>
    public interface ISimulationIslandConnectionOwner
    {
        /// <summary>
        /// Gets the connection associated with the object.
        /// </summary>
        SimulationIslandConnection SimulationIslandConnection
        {
            get;
        }
    }
}
