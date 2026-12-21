using System;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Remembers the last <see cref="DesignRefinePlan"/> together with the key it was made for, so a UI that is asked for the
    /// same state many times (the vanilla crafting screen changes up to 18 bound values in one refresh, and every change is
    /// read back synchronously) plans it once. The key is whatever the caller says the plan depends on.
    /// </summary>
    public sealed class DesignPlanCache
    {
        private string _key;
        private DesignRefinePlan _plan;

        /// <summary>How often the factory ran (for tests and the log).</summary>
        public int Plans { get; private set; }

        public DesignRefinePlan GetOrPlan(string key, Func<DesignRefinePlan> plan)
        {
            if (_plan == null || !string.Equals(_key, key, StringComparison.Ordinal))
            {
                _plan = plan();
                _key = key;
                Plans++;
            }

            return _plan;
        }

        public void Clear()
        {
            _plan = null;
            _key = null;
        }
    }
}
