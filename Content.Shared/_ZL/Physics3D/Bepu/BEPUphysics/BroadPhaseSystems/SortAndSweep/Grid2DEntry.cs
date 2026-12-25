#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseSystems.SortAndSweep
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.BroadPhaseEntries;
    class Grid2DEntry
    {
        internal void Initialize(BroadPhaseEntry entry)
        {
            this.item = entry;
            Grid2DSortAndSweep.ComputeCell(ref entry.boundingBox.Min, out previousMin);
            Grid2DSortAndSweep.ComputeCell(ref entry.boundingBox.Max, out previousMax);
        }


        internal BroadPhaseEntry item;
        internal Int2 previousMin;
        internal Int2 previousMax;
    }
}
