#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Character
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    /// <summary>
    /// Defines different movement states associated with the character.
    /// </summary>
    public enum MovementMode
    {
        /// <summary>
        /// The character has controlled contact with a support object. The character can move normally.
        /// </summary>
        Traction,
        /// <summary>
        /// The character has uncontrolled contact with a support object. The character should have limited control over its movement.
        /// Imagine sliding down a steep slope.
        /// </summary>
        Sliding,
        /// <summary>
        /// The character has no support.
        /// </summary>
        Floating
    }
}
