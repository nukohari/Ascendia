using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>The soul splinters (31518-31522) and their level bands. Ascendia has them switched off.</summary>
    public sealed class LevelDropsTests
    {
        [Fact]
        public void No_monster_drops_a_splinter()
        {
            LevelDrops.Forget();
            Assert.Equal(5, LevelDrops.All.Count);
            Assert.All(Enumerable.Range(1, 200), level => Assert.Empty(LevelDrops.For(level)));
        }

        [Fact]
        public void The_rate_runs_linearly_between_the_two_ends()
        {
            LevelDrops.Forget();
            var row = LevelDrops.All.Single(r => r.Item == 31518);
            Assert.Equal(1.0, row.ChanceAt(1), 6);
            Assert.Equal(4.0, row.ChanceAt(50), 6);
            Assert.Equal(1.0 + 3.0 * 24 / 49, row.ChanceAt(25), 6);
            Assert.Equal(0.0, row.ChanceAt(51));
            Assert.All(LevelDrops.All.Where(r => r.Item == 31522), r => Assert.Equal(4.0, r.ChanceAt(195)));
        }

        [Fact]
        public void Every_level_from_1_to_200_has_exactly_one_splinter_band()
        {
            LevelDrops.Forget();
            for (int level = 1; level <= 200; level++)
                Assert.Single(LevelDrops.All, r => r.ChanceAt(level) > 0);
        }

        [Fact]
        public void The_higher_splinters_give_two_of_the_lower_one_on_double_click()
        {
            var effect = new DatabaseManager.ItemEffectData { EffectId = BonusItemHandler.GainItems, DiceNum = 0, DiceSide = 2, Value = 31518 };
            var given = BonusItemHandler.GivenItems(new[] { effect }, 31519);
            Assert.Equal(new[] { (31518, 2) }, given!.ToArray());
        }
    }
}
