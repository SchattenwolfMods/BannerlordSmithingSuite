namespace SmithingSuite.Logic
{
    /// <summary>
    /// Switches smithing-while-waiting off for the session after <see cref="WaitSmithing.MaxConsecutiveFailures"/>
    /// failed ticks in a row; a success in between starts the count again. <see cref="Reset"/> on game load.
    /// </summary>
    public sealed class WaitFailSafe
    {
        private int _consecutiveFailures;

        public bool IsDisabled { get; private set; }

        public void RecordSuccess()
        {
            _consecutiveFailures = 0;
        }

        /// <summary>Returns true when THIS failure disabled the feature.</summary>
        public bool RecordFailure()
        {
            _consecutiveFailures++;
            if (!IsDisabled && _consecutiveFailures >= WaitSmithing.MaxConsecutiveFailures)
            {
                IsDisabled = true;
                return true;
            }

            return false;
        }

        public void Reset()
        {
            _consecutiveFailures = 0;
            IsDisabled = false;
        }
    }
}
