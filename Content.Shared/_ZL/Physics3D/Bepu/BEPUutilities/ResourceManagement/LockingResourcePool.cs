#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System;
using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.DataStructures;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.ResourceManagement
{
    using System;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUutilities.DataStructures;
    /// <summary>
    /// Uses a spinlock to safely access resources.
    /// </summary>
    /// <typeparam name="T">Type of object to store in the pool.</typeparam>
    public class LockingResourcePool<T> : ResourcePool<T> where T : class
    {
        private readonly ConcurrentDeque<T> stack;

        /// <summary>
        /// Constructs a new thread-unsafe resource pool.
        /// </summary>
        /// <param name="initialResourceCount">Number of resources to include in the pool by default.</param>
        /// <param name="initializer">Function to initialize new instances in the resource pool with.</param>
        public LockingResourcePool(Func<T> factory, int initialResourceCount, Action<T> initializer)
        {
            Factory = factory;
            InstanceInitializer = initializer;
            stack = new ConcurrentDeque<T>(initialResourceCount);
            Initialize(initialResourceCount);
        }

        /// <summary>
        /// Constructs a new thread-unsafe resource pool.
        /// </summary>
        /// <param name="initialResourceCount">Number of resources to include in the pool by default.</param>
        public LockingResourcePool(Func<T> factory, int initialResourceCount)
            : this(factory, initialResourceCount, null)
        {
        }

        /// <summary>
        /// Constructs a new thread-unsafe resource pool.
        /// </summary>
        public LockingResourcePool(Func<T> factory)
            : this(factory, 10)
        {
        }

        /// <summary>
        /// Gets the number of resources in the pool.
        /// Even if the resource count hits 0, resources
        /// can still be requested; they will be allocated
        /// dynamically.
        /// </summary>
        public override int Count
        {
            get { return stack.Count; }
        }

        /// <summary>
        /// Gives an item back to the resource pool.
        /// </summary>
        /// <param name="item">Item to return.</param>
        public override void GiveBack(T item)
        {
            stack.Enqueue(item);
        }


        /// <summary>
        /// Initializes the pool with some resources.
        /// Throws away excess resources.
        /// </summary>
        /// <param name="initialResourceCount">Number of resources to include.</param>
        public override void Initialize(int initialResourceCount)
        {
            while (stack.Count > initialResourceCount)
            {
                T toRemove;
                stack.TryUnsafeDequeueFirst(out toRemove);
            }
            int length = stack.lastIndex - stack.firstIndex + 1; //lastIndex is inclusive, so add 1.
            if (InstanceInitializer != null)
                for (int i = 0; i < length; i++)
                {
                    InstanceInitializer(stack.array[(stack.firstIndex + i) % stack.array.Length]);
                }
            while (stack.Count < initialResourceCount)
            {
                stack.UnsafeEnqueue(CreateNewResource());
            }
        }

        /// <summary>
        /// Takes an item from the resource pool.
        /// </summary>
        /// <returns>Item to take.</returns>
        public override T Take()
        {
            T toTake;
            if (stack.TryDequeueFirst(out toTake))
            {
                return toTake;
            }

            return CreateNewResource();
        }

        /// <summary>
        /// Clears out the resource pool.
        /// </summary>
        public override void Clear()
        {
            while (stack.Count > 0)
            {
                T item;
                stack.TryDequeueFirst(out item);
            }
        }
    }
}