#undef WINDOWS
// Vendored from bepu/bepuphysics1 88243f8 (Apache-2.0), modified by Tools/_ZL/vendor_bepu.py. Do not edit.
#nullable disable
#pragma warning disable
using System.Collections.Generic;
using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Constraints;

namespace Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.UpdateableSystems
{
    using System.Collections.Generic;
    using Content.Shared.ZL.Physics3D.Bepu.BEPUphysics.Constraints;
    ///<summary>
    /// A class which is both a space updateable and a Solver Updateable.
    ///</summary>
    public abstract class CombinedUpdateable : SolverUpdateable, ISpaceUpdateable
    {
        private bool isSequentiallyUpdated = true;

        protected CombinedUpdateable()
        {
            IsUpdating = true;
        }

        #region ISpaceUpdateable Members

        List<UpdateableManager> managers = new List<UpdateableManager>();
        List<UpdateableManager> ISpaceUpdateable.Managers
        {
            get
            {
                return managers;
            }
        }

        /// <summary>
        /// Gets and sets whether or not the updateable should be updated sequentially even in a multithreaded space.
        /// If this is true, the updateable can make use of the space's ParallelLooper for internal multithreading.
        /// </summary>
        public bool IsUpdatedSequentially
        {
            get { return isSequentiallyUpdated; }
            set
            {
                bool oldValue = isSequentiallyUpdated;
                isSequentiallyUpdated = value;
                if (value != oldValue)
                    for (int i = 0; i < managers.Count; i++)
                    {
                        managers[i].SequentialUpdatingStateChanged(this);
                    }
            }
        }


        /// <summary>
        /// Gets and sets whether or not the updateable should be updated by the space.
        /// </summary>
        public bool IsUpdating
        {
            get;
            set;
        }


        #endregion

    }
}
