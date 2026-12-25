#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System;
using System.Diagnostics;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests;
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics
{
    using System;
    using System.Diagnostics;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.CollisionTests;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities;
    /// <summary>
    /// Contains conditional extensions to check for bad values in various structures.
    /// </summary>
    public static class PhysicsChecker
    {

        /// <summary>
        /// Checks the contact to see if it contains NaNs or infinities.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this Contact contact)
        {
#if CHECKMATH
            contact.Normal.Validate();
            if (contact.Normal.LengthSquared() < 0.9f)
                throw new InvalidOperationException("Invalid contact normal.");
            contact.Position.Validate();
            contact.PenetrationDepth.Validate();
        
#endif
        }


        /// <summary>
        /// Checks the contact to see if it contains NaNs or infinities.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this ContactData contact)
        {
#if CHECKMATH
            contact.Normal.Validate();
            contact.Position.Validate();
            contact.PenetrationDepth.Validate();
        
#endif
        }

    }
}
