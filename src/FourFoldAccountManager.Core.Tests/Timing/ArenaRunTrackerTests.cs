using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Data;
using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Timing;
using FourFoldAccountManager.Core.Tests.LiveFeed;
using Xunit;

namespace FourFoldAccountManager.Core.Tests.Timing;

public sealed class ArenaRunTrackerTests
{
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;
    private static readonly FightArea Cave = FightCatalog.Find("bellroot_a4_dungeon_01")!;
    private static readonly FightArea Arena = FightCatalog.Find("coldwoods_arena")!;

    private static LiveLocation Scene(string name, int seconds = 0) => LiveFeedPayloads.Location(Account, name, Start.AddSeconds(seconds));
    private static LiveBattleResult Win(int seconds, string name = "Scout") =>
        new(Account, 30, 50, 10, false, 3, name, null, new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), Start.AddSeconds(seconds));

    [Fact]
    public void AFullArenaRecordsCumulativeFloorTimesAndIncludesTravel()
    {
        var timer = new ArenaRunTracker();
        timer.Move(Scene(Arena.Id));
        Assert.Null(timer.StartedAt);
        for (var i = 0; i < Arena.Encounters.Count; i++)
        {
            timer.Move(Scene(Arena.Encounters[i].Id));
            timer.StartBattle(Start.AddSeconds(10 * i + 1));
            timer.Reward(Win(10 * i + 6));
        }

        Assert.True(timer.AwaitingExit);
        Assert.Equal(Start.AddSeconds(1), timer.StartedAt);
        Assert.Null(timer.Move(Scene(Arena.Id + "_dungeon", 217)));
        Assert.Null(timer.Move(Scene("coldwoods_arena_p8", 218)));
        LiveLocation ArenaLocation(string spawn, int seconds)
        {
            var payload = new MirrorWriter().String(Arena.Id).String(spawn).Bytes(new byte[8]).VarInt(1).Bool(true).ToArray();
            var batch = MirrorWriter.Batch(MirrorWriter.Rpc(GameMessageDecoder.LoadSceneSignature, payload));
            var scene = Assert.IsType<SceneLoaded>(Assert.Single(GameMessageDecoder.DecodeBatch(batch).Events));
            var post = LiveFeedPayloads.ForPlugins(Account, scene, Start.AddSeconds(seconds));
            return Assert.IsType<LiveLocation>(post!.Value.Data);
        }
        Assert.Null(timer.Move(ArenaLocation("coldwoods_arena_p8__inst2", 219)));
        timer.StartBattle(Start.AddSeconds(220));
        timer.Reward(Win(221));
        Assert.True(timer.AwaitingExit);
        var run = Assert.IsType<CompletedRun>(timer.Move(ArenaLocation("entrance", 225))).Run;
        Assert.Null(timer.StartedAt);
        Assert.Equal(9, run.Splits.Length);
        Assert.Equal(25_000, run.Splits[0]);
        Assert.Equal(215_000, run.Splits[^2]);
        Assert.Equal(224_000, run.Total);
        Assert.Equal(Start.AddSeconds(225), run.FinishedAt);
        Assert.Null(timer.Move(Scene(Arena.Id, 226)));
        Assert.Equal(1100, run.Silver);
        Assert.Equal(660, run.Xp);
    }

    [Fact]
    public void MissingAFightOnTheFirstFloorKeepsTheClockAndOnlyCountsRealRewards()
    {
        var timer = new ArenaRunTracker();
        for (var i = 0; i < Arena.Encounters.Count; i++)
        {
            if (i == 1) continue;
            timer.Move(Scene(Arena.Encounters[i].Id, 2 * i));
            timer.StartBattle(Start.AddSeconds(2 * i));
            timer.Reward(Win(2 * i + 1));
            Assert.Equal(Start, timer.StartedAt);
        }

        Assert.Equal(21, timer.Wins);
        Assert.Equal(630, timer.Xp);
        Assert.Equal(1050, timer.Silver);
        Assert.True(timer.AwaitingExit);
        Assert.Null(timer.Move(Scene(Arena.Id, 48)));
        Assert.Null(timer.StartedAt);
        timer.Move(Scene(Arena.Encounters[0].Id, 50));
        timer.StartBattle(Start.AddSeconds(50));
        timer.Reward(Win(51));
        Assert.Equal(Start.AddSeconds(50), timer.StartedAt);
        Assert.Equal(1, timer.Wins);
    }

    [Fact]
    public void ARewardWithAMissingStartCanBeMatchedToItsBattleSceneOnce()
    {
        var timer = new ArenaRunTracker();
        timer.Move(Scene(Cave.Encounters[0].Id, 1));
        timer.StartBattle(Start.AddSeconds(2));
        timer.Reward(Win(5));
        timer.Move(Scene(Cave.Encounters[1].Id, 6));
        timer.Reward(Win(9));
        timer.Reward(Win(10));
        timer.Move(Scene(Cave.Encounters[2].Id, 12));
        timer.StartBattle(Start.AddSeconds(13));
        timer.Reward(Win(16));

        var run = Assert.IsType<CompletedRun>(timer.Move(Scene("bellroot_a4", 20))).Run;
        Assert.Equal([3000L, 7000L, 14000L, 18000L], run.Splits);
        Assert.Equal(90, run.Xp);
    }

    [Fact]
    public void DungeonRetriesAndDuplicateResultsCountOnlyOneWin()
    {
        var timer = new ArenaRunTracker();
        timer.Move(Scene(Cave.Id));
        timer.Reward(Win(1));
        timer.StartBattle(Start.AddSeconds(2));
        timer.StartBattle(Start.AddSeconds(5));
        timer.Reward(Win(8));
        timer.Reward(Win(8));
        Assert.Equal(1, timer.Wins);
        timer.Move(Scene("battle"));
        timer.StartBattle(Start.AddSeconds(10));
        timer.Reward(Win(13));
        timer.StartBattle(Start.AddSeconds(15));
        timer.Reward(Win(17));
        Assert.True(timer.AwaitingExit);
        Assert.Null(timer.Move(Scene(Cave.Id, 18)));
        Assert.Null(timer.Move(Scene("bellroot_a4", 16)));
        var run = Assert.IsType<CompletedRun>(timer.Move(Scene("BELLROOT_A4", 21))).Run;
        Assert.Equal([6000L, 11000L, 15000L, 19000L], run.Splits);
        Assert.Equal(5000, run.Segment(1));
    }

    [Fact]
    public void EveryAreaFinishesOnlyAtItsOwnEntrance()
    {
        foreach (var area in FightCatalog.Areas)
        {
            var timer = new ArenaRunTracker();
            var seconds = 0;
            foreach (var fight in area.Encounters)
            {
                timer.Move(Scene(fight.Id, seconds));
                timer.StartBattle(Start.AddSeconds(seconds++));
                timer.Reward(Win(seconds++));
            }
            Assert.True(timer.AwaitingExit, area.Id);
            var map = area.IsArena ? area.Id : area.Id.Split("_dungeon_")[0];
            var finish = timer.Move(Scene(map, seconds));
            Assert.True(finish?.AreaId == area.Id, area.Id);
            Assert.Equal(ArenaHistory.Stages(area).Length + 1, finish.Run.Splits.Length);
        }
    }

    [Fact]
    public void ATeleportOrAnEarlyLobbyReturnDiscardsTheAttempt()
    {
        var timer = new ArenaRunTracker();
        timer.Move(Scene(Arena.Encounters[0].Id));
        timer.StartBattle(Start);
        timer.Reward(Win(1));
        Assert.Null(timer.Move(Scene(Arena.Id, 2)));
        Assert.Null(timer.StartedAt);
        timer.Move(Scene("coldwoods_d4_battle_01", 3));
        timer.StartBattle(Start.AddSeconds(3));
        timer.Reward(Win(4));
        Assert.True(timer.AwaitingExit);
        Assert.Null(timer.Move(Scene("town", 5)));
        Assert.Null(timer.Move(Scene("coldwoods_d4", 6)));
        Assert.Null(timer.StartedAt);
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
        timer.Reward(Win(9));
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
        timer.Reward(Win(5, "Charmer"));
        Assert.Null(timer.StartedAt);
        timer.StartBattle(Start.AddSeconds(9));
        timer.Move(Scene("bellroot_a4"));
        timer.Reward(Win(10));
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
    public void OlderPersonalBestsStaySeparateFromTimesWithAnExitSplit()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var paths = new LocalDataPaths(folder.FullName);
            var legacy = new ArenaCategory(Account, Cave.Id, "Scout", 1);
            var current = legacy with { EndsAtExit = true };
            using (var store = new ArenaStore(paths))
            {
                store.Record(legacy, new(Start, [1000, 3000, 4000], 50, 10));
                store.Record(current, new(Start.AddMinutes(1), [1500, 3100, 4100, 6200], 50, 10));
            }
            using var loaded = new ArenaStore(paths);
            Assert.Equal(4000, loaded.Get(legacy)!.PersonalBest.Total);
            Assert.Equal(6200, loaded.Get(current)!.PersonalBest.Total);
            Assert.Equal(6600, loaded.Get(current)!.ProjectedFinish([1600, 3300, 4500]));
        }
        finally
        {
            folder.Delete(true);
        }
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
