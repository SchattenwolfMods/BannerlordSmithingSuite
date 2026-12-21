namespace SmithingSuite.Logic
{
    /// <summary>Whether the confirm key (Enter) is held right now (Slice 18, D8). Engine implementation: <c>EngineConfirmKey</c>.</summary>
    public interface IConfirmKey
    {
        bool IsDown { get; }
    }

    /// <summary>
    /// The one place the hold-to-repeat feature asks "is Enter held". A scenario or test sets <see cref="Override"/> (no real
    /// keyboard needed); null means "read the real key". Never saved. Same shape as <see cref="ModifierKeys"/>.
    /// </summary>
    public static class ConfirmKey
    {
        /// <summary>Set by the engine layer once at load (<c>EngineConfirmKey</c>).</summary>
        public static IConfirmKey Source { get; set; }

        /// <summary>When set, wins over <see cref="Source"/>; a test hook.</summary>
        public static IConfirmKey Override { get; set; }

        public static bool IsDown()
        {
            IConfirmKey key = Override ?? Source;
            return key != null && key.IsDown;
        }
    }

    /// <summary>A key whose state the caller sets; for <see cref="ConfirmKey.Override"/> in tests and rig scenarios.</summary>
    public sealed class SimulatedConfirmKey : IConfirmKey
    {
        public bool IsDown { get; set; }
    }
}
