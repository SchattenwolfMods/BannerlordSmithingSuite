using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>Lets a repeating failure reach the log once, without hiding a different one that follows.</summary>
    public sealed class SeenMessages
    {
        private readonly HashSet<string> _seen = new HashSet<string>();

        /// <summary>True the first time this exact message is asked about.</summary>
        public bool FirstTime(string message)
        {
            return _seen.Add(message ?? string.Empty);
        }
    }
}
