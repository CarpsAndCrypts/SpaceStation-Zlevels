#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System;
using System.Diagnostics;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUutilities
{
    using System;
    using System.Diagnostics;
    /// <summary>
    /// Contains conditional extensions to check for bad values in various structures.
    /// </summary>
    public static class MathChecker
    {
        /// <summary>
        /// Checks a single float for validity.  Separate from the extension method to avoid throwing exceptions deep in a call tree.
        /// </summary>
        /// <param name="f">Value to validate.</param>
        /// <returns>True if the value is invalid, false if it is valid.</returns>
        private static bool IsInvalid(float f)
        {
            return float.IsNaN(f) || float.IsInfinity(f);
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this float f)
        {
#if CHECKMATH
            if (IsInvalid(f))
            {
                throw new InvalidOperationException("Invalid value.");
            }
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this Vector3 v)
        {
#if CHECKMATH
            if (IsInvalid(v.LengthSquared()))
            {
                throw new InvalidOperationException("Invalid value.");
            }
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this Matrix2x2 m)
        {
#if CHECKMATH
            if (IsInvalid(m.M11) || IsInvalid(m.M12) ||
                IsInvalid(m.M21) || IsInvalid(m.M22))
            {
                throw new InvalidOperationException("Invalid value.");
            }
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this Matrix3x2 m)
        {
#if CHECKMATH
            if (IsInvalid(m.M11) || IsInvalid(m.M12) ||
                IsInvalid(m.M21) || IsInvalid(m.M22) ||
                IsInvalid(m.M31) || IsInvalid(m.M32))
            {
                throw new InvalidOperationException("Invalid value.");
            }
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this Matrix2x3 m)
        {
#if CHECKMATH
            if (IsInvalid(m.M11) || IsInvalid(m.M12) || IsInvalid(m.M13) ||
                IsInvalid(m.M21) || IsInvalid(m.M22) || IsInvalid(m.M23))
            {
                throw new InvalidOperationException("Invalid value.");
            }
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this Matrix3x3 m)
        {
#if CHECKMATH
            m.Right.Validate();
            m.Up.Validate();
            m.Backward.Validate();
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this Matrix m)
        {
#if CHECKMATH
            m.Right.Validate();
            m.Up.Validate();
            m.Backward.Validate();
            m.Translation.Validate();
            if (IsInvalid(m.M14) || IsInvalid(m.M24) || IsInvalid(m.M34) || IsInvalid(m.M44))
            {
                throw new InvalidOperationException("Invalid value.");
            }
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this Quaternion q)
        {
#if CHECKMATH
            if (IsInvalid(q.LengthSquared()))
            {
                throw new InvalidOperationException("Invalid value.");
            }
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this RigidTransform r)
        {
#if CHECKMATH
            r.Position.Validate();
            r.Orientation.Validate();
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this AffineTransform a)
        {
#if CHECKMATH
            a.LinearTransform.Validate();
            a.Translation.Validate();
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this BoundingBox b)
        {
#if CHECKMATH
            b.Min.Validate();
            b.Max.Validate();
        
#endif
        }

        /// <summary>
        /// Checks the value to see if it is a NaN or infinite.  If it is, an exception is thrown.
        /// This is only run when the CHECKMATH symbol is defined.
        /// </summary>
        public static void Validate(this BoundingSphere b)
        {
#if CHECKMATH
            b.Center.Validate();
            if (IsInvalid(b.Radius))
                throw new InvalidOperationException("Invalid value.");
        
#endif
        }

    }
}
