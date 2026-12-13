using FourFoldAccountManager.Core.Calculation;
using Xunit;

namespace FourFoldAccountManager.Core.Tests.Calculation;

public sealed class FightCatalogTests
{
    [Fact]
    public void EncountersResolveUniquelyAndHavePositivePartyRewards()
    {
        Assert.Equal(55, FightCatalog.Areas.Count);
        Assert.Equal(438, FightCatalog.Areas.Sum(area => area.Encounters.Count));
        foreach (var area in FightCatalog.Areas)
        {
            Assert.Same(area, FightCatalog.Find(area.Id));
            Assert.NotEmpty(area.Encounters);
            var floor = 0;
            foreach (var fight in area.Encounters)
            {
                Assert.InRange(fight.Floor, Math.Max(floor, 1), floor + 1);
                floor = fight.Floor;
                Assert.Same(area, FightCatalog.Find(fight.Id));
                Assert.Equal(5, fight.XpByPartySize.Count);
                Assert.All(fight.XpByPartySize, xp => Assert.True(xp > 0));
            }
        }
    }

    [Fact]
    public void ArenaRoomsUseCorrectedFloorGroupingWithoutAliasingOverworldMaps()
    {
        var bellroot = FightCatalog.Find("Bellroot_Arena_P2")!;
        Assert.Equal("bellroot_arena", bellroot.Id);
        Assert.Equal(14, bellroot.Encounters.Count(f => f.Floor == 1));
        Assert.Equal(7, bellroot.Encounters.Last().Floor);
        Assert.Equal(15, FightCatalog.Find("fatal_fortress")!.Encounters.Count(f => f.Floor == 1));
        Assert.Null(FightCatalog.Find("coldwoods_d5"));
        Assert.Null(FightCatalog.Find("coldwoods_arena_p999"));
    }
}
