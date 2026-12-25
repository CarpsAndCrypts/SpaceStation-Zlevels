#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BEPUutilities;

namespace BEPUphysics.CollisionShapes
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using BEPUutilities;
    public struct EntityShapeVolumeDescription
    {
        public Matrix3x3 VolumeDistribution;
        public float Volume;
    }
}
