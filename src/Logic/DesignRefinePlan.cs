using System;
using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>Why a design's missing materials cannot be covered by refining (SPEC-SLICE17 D4).</summary>
    public enum DesignBlockKind
    {
        /// <summary>Nothing blocks: the plan covers every missing material.</summary>
        None,

        /// <summary>A raw material no refine can make (iron ore, hardwood) is short; <see cref="DesignRefinePlan.BlockMaterial"/> and <see cref="DesignRefinePlan.BlockCount"/> say which and how many more.</summary>
        NeedsMaterial,

        /// <summary>The materials exist but no smith has the stamina (or the recipe) for the next step.</summary>
        NoStamina,

        /// <summary>No smith in the party knows a recipe that makes the material.</summary>
        NoRecipe
    }

    /// <summary>
    /// The refine steps that cover what one weapon design is missing (SPEC-SLICE17 D2-D4), in execution order,
    /// plus what the player should be told about them. Engine-free value object; built by
    /// <see cref="DesignRefinePlanner"/>.
    /// </summary>
    public sealed class DesignRefinePlan
    {
        /// <summary>Per material: how many the design needs beyond the stock (0 = none). Never null.</summary>
        public MaterialStock Missing { get; }

        /// <summary>The steps; only meaningful when <see cref="IsComplete"/> (a blocked plan is never executed).</summary>
        public IReadOnlyList<RefineAction> Actions { get; }

        /// <summary>True when nothing is missing or the steps cover everything that is.</summary>
        public bool IsComplete => Block == DesignBlockKind.None;

        public DesignBlockKind Block { get; }
        public int BlockMaterial { get; }
        public int BlockCount { get; }

        /// <summary>Charcoal the steps take out of the reserve (0 when the plan stays above it) - the "Uses N of your M reserve charcoal" figure.</summary>
        public int ReserveUsed { get; }

        /// <summary>The charcoal reserve the plan was made against.</summary>
        public int Reserve { get; }

        /// <summary>Charcoal in stock when the plan was made.</summary>
        public int CharcoalHave { get; }

        /// <summary>With <see cref="DesignBlockKind.NeedsMaterial"/>: the party's stamina would not have covered all steps of the chain either.</summary>
        public bool AlsoNoStamina { get; }

        public DesignRefinePlan(
            MaterialStock missing, IReadOnlyList<RefineAction> actions, DesignBlockKind block, int blockMaterial, int blockCount,
            int reserveUsed, int reserve, int charcoalHave, bool alsoNoStamina = false)
        {
            Missing = missing ?? new MaterialStock();
            Actions = actions ?? new RefineAction[0];
            Block = block;
            BlockMaterial = blockMaterial;
            BlockCount = blockCount;
            ReserveUsed = reserveUsed;
            Reserve = reserve;
            CharcoalHave = charcoalHave;
            AlsoNoStamina = alsoNoStamina;
        }

        /// <summary>True when something is missing at all.</summary>
        public bool HasMissing
        {
            get
            {
                for (int material = 0; material < MaterialNames.Count; material++)
                {
                    if (Missing.Get(material) > 0)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>The missing (material, count) pairs in ordinal order.</summary>
        public IReadOnlyList<KeyValuePair<int, int>> MissingList
        {
            get
            {
                var list = new List<KeyValuePair<int, int>>();
                for (int material = 0; material < MaterialNames.Count; material++)
                {
                    if (Missing.Get(material) > 0)
                    {
                        list.Add(new KeyValuePair<int, int>(material, Missing.Get(material)));
                    }
                }

                return list;
            }
        }
    }
}
