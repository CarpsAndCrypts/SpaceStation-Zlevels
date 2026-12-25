#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System.Threading;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUutilities
{
    using System.Threading;
    /// <summary>
    /// BEPU's busy-wait lock, replaced with a Monitor lock: the sandbox forbids the thread calls it spun with.
    /// </summary>
    public class SpinLock
    {
        private readonly object gate = new object();

        public void Enter()
        {
            Monitor.Enter(gate);
        }

        public bool TryEnter()
        {
            return Monitor.TryEnter(gate);
        }

        public void Exit()
        {
            Monitor.Exit(gate);
        }
    }
}
