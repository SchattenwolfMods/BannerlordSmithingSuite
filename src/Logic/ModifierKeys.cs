namespace SmithingSuite.Logic
{
    /// <summary>The held-key state the bulk action reads (Slice 16, D5). Engine implementation: <c>EngineModifierKeys</c>.</summary>
    public interface IModifierKeys
    {
        bool IsShiftDown { get; }

        bool IsCtrlDown { get; }
    }

    /// <summary>
    /// The one place the mod asks "which modifier is held". A scenario or test sets <see cref="Override"/> to a fixed
    /// state (no real keyboard needed); null means "read the real keys". Never saved.
    /// </summary>
    public static class ModifierKeys
    {
        /// <summary>Set by the engine layer once at load (<c>EngineModifierKeys</c>).</summary>
        public static IModifierKeys Source { get; set; }

        /// <summary>When set, wins over <see cref="Source"/>; a test hook.</summary>
        public static IModifierKeys Override { get; set; }

        public static BulkModifier Read()
        {
            IModifierKeys keys = Override ?? Source;
            return keys == null ? BulkModifier.None : BulkRepeat.Resolve(keys.IsShiftDown, keys.IsCtrlDown);
        }

        /// <summary>A fixed state for <see cref="Override"/>.</summary>
        public static IModifierKeys Fixed(BulkModifier modifier)
        {
            return new FixedKeys(modifier);
        }

        private sealed class FixedKeys : IModifierKeys
        {
            private readonly BulkModifier _modifier;

            public FixedKeys(BulkModifier modifier)
            {
                _modifier = modifier;
            }

            public bool IsShiftDown => _modifier == BulkModifier.Shift;

            public bool IsCtrlDown => _modifier == BulkModifier.Ctrl;
        }
    }
}
