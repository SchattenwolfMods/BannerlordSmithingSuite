using System;
using System.IO;
using System.Linq;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    public class SearchCacheTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "ss-cache-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        private static readonly DesignPiece[] Unlocked =
        {
            new DesignPiece("blade-a", 0, 3, 100), new DesignPiece("handle-a", 2, 2, 100),
        };

        private static SearchFingerprint Fingerprint(DesignPiece[] pieces = null, int skill = 250, float reachWeight = 0.2f,
            ScoreReference reference = null, string orderRequirements = null)
            => new SearchFingerprint(pieces ?? Unlocked, skill, new ScoreWeights(1f, 1f, reachWeight, 0.5f),
                reference ?? ScoreReference.Typical, AdvisorSearchPolicy.ScaleSteps, orderRequirements);

        private static string Key(string usage = "OneHandedSword", MountedContext context = MountedContext.OnFoot, string order = null)
            => SearchCache.Key("sword", usage, context, order, onlyCraftable: false);

        [Fact]
        public void TheCraftableOnlySwitchHasItsOwnEntry()
        {
            Assert.NotEqual(SearchCache.Key("sword", "OneHandedSword", MountedContext.OnFoot, null, onlyCraftable: false),
                SearchCache.Key("sword", "OneHandedSword", MountedContext.OnFoot, null, onlyCraftable: true));
        }

        private static CachedDesign Entry(float score = 186.25f)
            => new CachedDesign(new DesignCandidate("sword", new[]
            {
                new DesignPiece("blade-a", 0, 3, 105), new DesignPiece("handle-a", 2, 2, 90),
            }), true, 210, false, score, 4321, 186.5f);

        private static SearchCache With(string key, SearchFingerprint fingerprint)
        {
            var cache = new SearchCache();
            cache.Put(key, fingerprint, Entry());
            return cache;
        }

        [Fact]
        public void SurvivesARoundTripThroughItsText()
        {
            SearchCache read = SearchCache.Parse(With(Key(), Fingerprint()).Serialize());

            Assert.True(read.TryGet(Key(), Fingerprint(), out CachedDesign entry, out string reason));
            Assert.Equal("hit", reason);
            Assert.Equal("sword", entry.Best.TemplateId);
            Assert.Equal(new[] { "blade-a/0/3/105", "handle-a/2/2/90" },
                entry.Best.Pieces.Select(p => p.PieceId + "/" + p.PieceType + "/" + p.PieceTier + "/" + p.ScalePercentage));
            Assert.True(entry.HasLegalResult);
            Assert.False(entry.ExceededDifficultyCap);
            Assert.Equal(210, entry.Difficulty);
            Assert.Equal(186.25f, entry.Score);
            Assert.Equal(4321, entry.Evaluations);
            Assert.Equal(186.5f, entry.TopScore);
        }

        [Fact]
        public void KeepsOneEntryPerClassAndContext()
        {
            string[] keys =
            {
                Key(), Key("TwoHandedSword"), Key(context: MountedContext.Mounted), Key(order: "lord/a"),
                SearchCache.Key("dagger", "OneHandedSword", MountedContext.OnFoot, null, false),
            };

            Assert.Equal(keys.Length, keys.Distinct().Count());
        }

        [Fact]
        public void SaysWhyItMustSearchAgain()
        {
            SearchCache cache = With(Key(), Fingerprint());

            Assert.Equal("no_entry", Reason(cache, Key("Dagger"), Fingerprint()));
            Assert.Equal("parts_changed", Reason(cache, Key(), Fingerprint(Unlocked.Concat(new[] { new DesignPiece("blade-b", 0, 4, 100) }).ToArray())));
            Assert.Equal("skill_changed", Reason(cache, Key(), Fingerprint(skill: 251)));
            Assert.Equal("weights_changed", Reason(cache, Key(), Fingerprint(reachWeight: 0.3f)));
            Assert.Equal("game_data_changed", Reason(cache, Key(), Fingerprint(reference: new ScoreReference(31f, 100f, 100f, 100f))));
        }

        [Fact]
        public void TheOrderOfTheUnlockedPartsDoesNotMatter()
        {
            Assert.Equal("hit", Reason(With(Key(), Fingerprint()), Key(), Fingerprint(Unlocked.Reverse().ToArray())));
        }

        private static string Reason(SearchCache cache, string key, SearchFingerprint fingerprint)
        {
            bool hit = cache.TryGet(key, fingerprint, out CachedDesign entry, out string reason);
            Assert.Equal(hit, entry != null);
            Assert.Equal(hit, reason == "hit");
            return reason;
        }

        // Order ids are a per-campaign counter, but the file is shared: the same id can name another order.
        [Fact]
        public void AnOrderWithOtherRequirementsUnderTheSameIdIsSearchedAgain()
        {
            SearchCache cache = With(Key(order: "town_order_3"), Fingerprint(orderRequirements: "swing=Cut;SwingDamage=80"));
            SearchCache read = SearchCache.Parse(cache.Serialize());

            Assert.Equal("hit", Reason(read, Key(order: "town_order_3"), Fingerprint(orderRequirements: "swing=Cut;SwingDamage=80")));
            Assert.Equal("order_changed", Reason(read, Key(order: "town_order_3"), Fingerprint(orderRequirements: "swing=Cut;SwingDamage=95")));
            Assert.Equal("order_changed", Reason(read, Key(order: "town_order_3"), Fingerprint()));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("garbage")]
        [InlineData("SmithingSuiteAdvisorCache\t0\n")]
        [InlineData("SmithingSuiteAdvisorCache\t1\nbroken line\n")]
        [InlineData("SmithingSuiteAdvisorCache\t1\nkey\tparts\tx\ty\tz\tsword\t1\t0\tnot-a-number\t1\t1\tblade,0,1,100\t1\n")]
        public void CorruptOrOldTextIsIgnored(string text)
        {
            Assert.Equal(0, SearchCache.Parse(text).Count);
        }

        [Fact]
        public void KeepsOnlyTheNewestEntries()
        {
            var cache = new SearchCache();
            for (int i = 0; i <= SearchCache.MaxEntries; i++)
            {
                cache.Put(Key(order: "o" + i), Fingerprint(), Entry());
            }

            Assert.Equal(SearchCache.MaxEntries, cache.Count);
            Assert.Equal("no_entry", Reason(cache, Key(order: "o0"), Fingerprint()));
            Assert.Equal("hit", Reason(cache, Key(order: "o" + SearchCache.MaxEntries), Fingerprint()));
        }

        [Fact]
        public void IsWrittenToAFileAndReadBack()
        {
            string path = Path.Combine(_folder, "sub", "advisor-cache.txt");

            Assert.Equal(0, SearchCache.Load(path).Count);
            Assert.True(With(Key(), Fingerprint()).Save(path));
            Assert.True(With(Key("Dagger"), Fingerprint()).Save(path));

            Assert.Equal("hit", Reason(SearchCache.Load(path), Key("Dagger"), Fingerprint()));
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)));
        }

        [Fact]
        public void AFileThatCannotBeReadOrWrittenIsNeverACrash()
        {
            // A folder where the file should be.
            Directory.CreateDirectory(_folder);
            string error = null;

            Assert.Equal(0, SearchCache.Load(_folder, message => error = message).Count);
            Assert.NotNull(error);
            error = null;
            Assert.False(With(Key(), Fingerprint()).Save(_folder, message => error = message));
            Assert.NotNull(error);
        }
    }
}
