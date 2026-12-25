#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.ResourceManagement
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    /// <summary>
    /// Provides storage for reusable arrays with power-of-2 lengths.
    /// Provides thread safe TakeFromPoolIndex, Take, and GiveBack implementations.
    /// </summary>
    /// <typeparam name="T">Type of resource contained in the buffers.</typeparam>
    public class LockingBufferPool<T> : BufferPool<T>
    {
        private SpinLock locker = new SpinLock();

        /// <summary>
        /// Takes a buffer from the given pool index.
        /// </summary>
        /// <param name="poolIndex">Pool to grab a buffer from.</param>
        /// <returns>Pool of the requested size.</returns>
        public override T[] TakeFromPoolIndex(int poolIndex)
        {
            locker.Enter();
            try
            {
                var toReturn = base.TakeFromPoolIndex(poolIndex);
                return toReturn;
            }
            finally
            {
                locker.Exit();
            }
        }
        
        /// <summary>
        /// Releases a buffer back to the pool without clearing it out.
        /// </summary>
        /// <param name="buffer">Buffer to return to the pool.</param>
        /// <param name="poolIndex">Pool index associated with the buffer.</param>
        public override void GiveBack(T[] buffer, int poolIndex)
        {
            locker.Enter();
            try
            {
                base.GiveBack(buffer, poolIndex);
            }
            finally
            {
                locker.Exit();
            }
        }


    }
}
