namespace SmithingSuite.Advisor
{
    /// <summary>
    /// The seam between the search algorithm and the engine. The real implementation (Slice 5,
    /// <c>Integration/EngineDesignEvaluator.cs</c>) calls <c>TaleWorlds.Core.Crafting.GenerateItem</c>
    /// to actually build the item and read its computed stats - which means it needs a running game.
    /// Without this interface, <c>DesignSearch</c> could only be exercised inside Bannerlord. Tests instead
    /// substitute a fake with hand-set <see cref="DesignEvaluation"/> results.
    ///
    /// <see cref="Evaluate"/> is the EXPENSIVE call: building an item via the engine is orders of magnitude
    /// slower than comparing scores, which is why the search prunes with <see cref="Difficulty"/>, runs a few
    /// milliseconds per frame and only goes through every combination where there are few enough. Both
    /// calls may throw; the search counts that and reports a failed search when nothing could be rated.
    /// </summary>
    public interface IDesignEvaluator
    {
        DesignEvaluation Evaluate(DesignCandidate candidate);

        /// <summary>
        /// The design's difficulty alone, without building the item: cheap enough to drop designs above the
        /// smith's skill before <see cref="Evaluate"/>. <c>int.MaxValue</c> = cannot be built.
        /// </summary>
        int Difficulty(DesignCandidate candidate);
    }
}
