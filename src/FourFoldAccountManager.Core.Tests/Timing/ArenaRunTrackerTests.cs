using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Data;
using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Timing;
using Xunit;

namespace FourFoldAccountManager.Core.Tests.Timing;

public sealed class ArenaRunTrackerTests
{
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;
    private static readonly FightArea Cave = FightCatalog.Find("bellroot_a4_dungeon_01")!;
    private static readonly FightArea Arena = FightCatalog.Find("coldwoods_arena")!;

    private static LiveLocation Scene(string name) => LiveFeedPayloads.Location(Account, name, Start);
    private static LiveBattleResult Win(int seconds, string name = "Scout") =>
        new(Account, 30, 50, 10, false, 3, name, null, new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), Start.AddSeconds(seconds));

    [Fact]
    public void AFullArenaRecordsCumulativeFloorTimesAndIncludesTravel()
    {
        var timer = new ArenaRunTracker();
        timer.Move(Scene(Arena.Id));
        Assert.Null(timer.StartedAt);
        ArenaRun? run = null;
        for (var i = 0; i < Arena.Encounters.Count; i++)
        {
            Assert.Null(run);
            timer.Move(Scene(Arena.Encounters[i].Id));
            timer.StartBattle(Start.AddSeconds(10 * i + 1));
            run = timer.Reward(Win(10 * i + 6));
        }

        Assert.NotNull(run);
        Assert.Null(timer.StartedAt);
        Assert.Equal(8, run.Splits.Length);
        Assert.Equal(25_000, run.Splits[0]);
        Assert.Equal(215_000, run.Total);
        Assert.Equal(1100, run.Silver);
        Assert.Equal(660, run.Xp);
    }

    [Fact]
    public void DungeonRetriesAndDuplicateResultsCountOnlyOneWin()
    {
        var timer = new ArenaRunTracker();
        timer.Move(Scene(Cave.Id));
        Assert.Null(timer.Reward(Win(1)));
        timer.StartBattle(Start.AddSeconds(2));
        timer.StartBattle(Start.AddSeconds(5));
        Assert.Null(timer.Reward(Win(8)));
        Assert.Null(timer.Reward(Win(8)));
        Assert.Equal(1, timer.Wins);
        timer.Move(Scene("battle"));
        timer.StartBattle(Start.AddSeconds(10));
        Assert.Null(timer.Reward(Win(13)));
        timer.StartBattle(Start.AddSeconds(15));
        var run = timer.Reward(Win(17));
        Assert.NotNull(run);
        Assert.Equal([6000L, 11000L, 15000L], run.Splits);
        Assert.Equal(5000, run.Segment(1));
    }

    [Fact]
    public void CannotRecordAPartialClearOrDoubleCountANamedFight()
    {
        var timer = new ArenaRunTracker();
        timer.Move(Scene(Arena.Encounters[^1].Id));
        timer.StartBattle(Start);
        Assert.Null(timer.StartedAt);
        timer.Move(Scene(Arena.Encounters[0].Id));
        timer.StartBattle(Start.AddSeconds(1));
        timer.Reward(Win(5));
        timer.StartBattle(Start.AddSeconds(6));
        Assert.Null(timer.Reward(Win(9)));
        Assert.Null(timer.StartedAt);
        Assert.Empty(timer.Splits);
    }

    [Fact]
    public void AnAnonymousBattleOnALaterFloorCannotStartARun()
    {
        var timer = new ArenaRunTracker();
        timer.Move(Scene("coldwoods_arena_p3"));
        timer.Move(Scene("battle"));
        timer.StartBattle(Start);
        Assert.Null(timer.StartedAt);
        timer.Move(Scene("coldwoods_arena_p1"));
        timer.Move(Scene("battle"));
        timer.StartBattle(Start.AddSeconds(1));
        Assert.NotNull(timer.StartedAt);
    }

    [Fact]
    public void ChangingClassOrLeavingCancelsUnfinishedRuns()
    {
        var timer = new ArenaRunTracker();
        timer.Move(Scene(Cave.Id));
        timer.StartBattle(Start);
        timer.Reward(Win(2));
        timer.StartBattle(Start.AddSeconds(3));
        Assert.Null(timer.Reward(Win(5, "Charmer")));
        Assert.Null(timer.StartedAt);
        timer.StartBattle(Start.AddSeconds(9));
        timer.Move(Scene("bellroot_a4"));
        Assert.Null(timer.Reward(Win(10)));
        Assert.Null(timer.StartedAt);
        timer.StartBattle(Start.AddSeconds(12));
        Assert.Null(timer.StartedAt);
    }

    [Fact]
    public void PersonalBestAndBestSplitsSurviveRecentHistoryLimit()
    {
        var key = new ArenaCategory(Account, Cave.Id, "Scout", 1);
        var record = ArenaHistory.Record(key, new(Start, [1000, 4000, 5000], 5, 5), null);
        for (var i = 1; i <= 12; i++)
            record = ArenaHistory.Record(key, new(Start.AddMinutes(i), [1500, 3500, 6500], 5, 5), record);
        Assert.Equal(10, record.Recent.Length);
        Assert.Equal(Start.AddMinutes(12), record.Recent[0].FinishedAt);
        Assert.Equal([1000L, 2000L, 1000L], record.BestSegments);
        Assert.Equal(5000, record.PersonalBest.Total);
        Assert.Equal(4500, record.ProjectedFinish([1500, 3500]));
    }

    [Fact]
    public void ArchiveSeparatesClassesPartySizesAndAccountsAndForgetsRemovedAccount()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var key = new ArenaCategory(Account, Cave.Id, "Scout", 2);
            var other = key with { AccountId = Guid.NewGuid() };
            var paths = new LocalDataPaths(folder.FullName);
            using (var store = new ArenaStore(paths))
            {
                store.SetPartySize(Account, 2);
                store.Record(key, new(Start, [1000, 3000, 4000], 50, 10));
                store.Record(other, new(Start, [2000, 5000, 6000], 90, 20));
            }
            using (var store = new ArenaStore(paths))
            {
                Assert.Equal(2, store.PartySize(Account));
                Assert.Equal(4000, store.Get(key)!.PersonalBest.Total);
                Assert.Null(store.Get(key with { PartySize = 1 }));
                Assert.Null(store.Get(key with { ClassName = "Charmer" }));
                store.RemoveAccount(Account);
            }
            using var reloaded = new ArenaStore(paths);
            Assert.Single(reloaded.Categories);
            Assert.Equal(6000, reloaded.Get(other)!.PersonalBest.Total);
            Assert.Equal(1, reloaded.PartySize(Account));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
