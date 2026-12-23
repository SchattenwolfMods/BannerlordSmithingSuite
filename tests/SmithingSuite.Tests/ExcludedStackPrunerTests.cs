using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    public class ExcludedStackPrunerTests
    {
        private static SmeltCandidate Stack(string key)
            => new SmeltCandidate(key, key, 1, false, 10, "tpl", false, key,
                new[] { 0, 0, 0, 0, 0, 0, 0, 0, -1 }, false, ItemQualityLevel.Common, false);

        [Fact]
        public void Prune_RemovesKeyWithoutCandidate()
        {
            var excluded = new HashSet<string> { "gone" };

            ExcludedStackPruner.Prune(excluded, new[] { Stack("alive") });

            Assert.Empty(excluded);
        }

        [Fact]
        public void Prune_KeepsKeyWithCandidate_AndRemovesOnlyStaleOnes()
        {
            var excluded = new HashSet<string> { "alive", "gone" };

            ExcludedStackPruner.Prune(excluded, new[] { Stack("alive"), Stack("other") });

            Assert.Equal(new[] { "alive" }, excluded.ToArray());
        }

        [Fact]
        public void Prune_EmptySet_StaysEmpty()
        {
            var excluded = new HashSet<string>();

            ExcludedStackPruner.Prune(excluded, new[] { Stack("alive") });

            Assert.Empty(excluded);
        }
    }
}
