using FourFoldAccountManager.Core.Calculation;
using Xunit;

namespace FourFoldAccountManager.Core.Tests.Calculation;

public sealed class FightCatalogTests
{
    [Fact]
    public void BleakwoodsIncludesPlayableGatesAndPartyRewards()
    {
        var arena = FightCatalog.Find("bleakwoods_arena_dungeon")!;
        Assert.Same(arena, FightCatalog.Find("bleakwoods_arena_p49"));
        Assert.Equal(97, arena.Encounters.Count);
        Assert.Equal(7, arena.Encounters.Last().Floor);
        Assert.Equal(17, FightCatalog.Areas.Count(a => !a.IsArena && a.Id.StartsWith("bleakwoods_")));
        var dungeon = FightCatalog.Find("BLEAKWOODS_D4_BATTLE_02")!;
        Assert.Equal([550, 950], dungeon.Encounters.Select(f => f.Xp(1, false)));
        Assert.Equal(1120, dungeon.Encounters[1].Xp(5, true));
        Assert.Equal(2, FightCatalog.Find("bleakwoods_h1_dungeon_01")!.Encounters.Count);
        Assert.Null(FightCatalog.Find("bleakwoods_h1_battle_03"));
        Assert.Null(FightCatalog.Find("bleakwoods_d4"));
    }

    [Fact]
    public void EncountersResolveUniquelyAndHavePositivePartyRewards()
    {
        Assert.Equal(73, FightCatalog.Areas.Count);
        Assert.Equal(573, FightCatalog.Areas.Sum(area => area.Encounters.Count));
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
