using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Overlay;
using FourFoldAccountManager.Core.Tracking;
using Xunit;

namespace FourFoldAccountManager.Core.Tests.Calculation;

public sealed class FightCountdownTests
{
    private const string Cave = "bellroot_a4_dungeon_01";
    private const string Arena = "coldwoods_arena";

    [Fact]
    public void ColdwoodsReachesTheTargetOnTheFirstFightOfFloorFour()
    {
        var profile = new ClassProfileSnapshot(100, 11_616, 50_500, null) { ClassName = "Scout" };
        var plan = FightCountdown.Calculate(ExperienceCurve.Project(profile, 101), new(Arena))!;
        Assert.Equal(9, plan.Fights);
        Assert.Equal(4, plan.Floor);
        Assert.Equal(1, plan.FightOnFloor);
        Assert.Equal(0, plan.CompletedRuns);
        var snapshot = new PlayerProgressSnapshot("Alice", "Scout",
            new Dictionary<string, ClassProfileSnapshot> { ["Scout"] = profile }, []);
        var card = XpCalcCardContent.FromSnapshot(snapshot, null, new(Arena));
        Assert.Contains("9 fights", card.RemainingLine);
        Assert.Equal("Coldwoods Arena · F4 · fight 1", card.FightLine);
    }

    [Theory]
    [InlineData(8, 1, false, 1, 0, 1)]
    [InlineData(9, 1, false, 2, 0, 2)]
    [InlineData(27, 1, false, 3, 1, 3)]
    [InlineData(28, 1, false, 4, 1, 1)]
    [InlineData(54, 1, false, 6, 2, 3)]
    [InlineData(28, 2, false, 5, 1, 2)]
    [InlineData(28, 2, true, 2, 0, 2)]
    public void WalksTheActualEncountersAndHandlesExactClears(int xp, int players, bool doubled, int fights,
        int clears, int finalFight)
    {
        // A4 awards 8, 11, 8 solo or 6, 8, 6 in a party of two.
        var plan = FightCountdown.Calculate(Need(xp), new(Cave, players, doubled))!;
        Assert.Equal(fights, plan.Fights);
        Assert.Equal(clears, plan.CompletedRuns);
        Assert.Equal(finalFight, plan.FinalIndex + 1);
    }

    [Fact]
    public void UsesTheLiveCursorAndOnlyTheMatchingAreaPace()
    {
        var progress = new FightProgress(FightCatalog.Find(Cave)!, 1, 20);
        var live = FightCountdown.Calculate(Need(11), new(), progress)!;
        Assert.Equal(1, live.Fights);
        Assert.Equal(2, live.FightOnFloor);
        Assert.Equal(20, live.SecondsRemaining);
        Assert.Equal(2, FightCountdown.Calculate(Need(11), new(Cave), progress)!.Fights);
        Assert.Null(FightCountdown.Calculate(Need(11), new(Arena), progress)!.SecondsRemaining);
        Assert.Null(FightCountdown.Calculate(Need(11), new()));
        Assert.Null(FightCountdown.Calculate(Need(11), new(Arena, 6)));
    }

    [Fact]
    public void ObservesTheOneLevelPerFightLimitAndSkipsBillionsOfRepeatedRuns()
    {
        var start = new ClassProfileSnapshot(1, 0, 10, null);
        Assert.Equal(3, FightCountdown.Calculate(ExperienceCurve.Project(start, 4), new(Arena))!.Fights);
        var far = ExperienceCurve.Project(start, XpCalculatorTargets.MaxTargetLevel);
        var result = FightCountdown.Calculate(far, new(Cave))!;
        // The final clear counts when the last 8 XP crosses the target.
        Assert.Equal((long)((far.RemainingXp + 7) / 27), result.CompletedRuns);
        Assert.True(result.Fights > int.MaxValue);
    }

    [Fact]
    public void TracksWinsByAccountAndRejoinsInTheRightRoom()
    {
        var tracker = new FightProgressTracker();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var at = DateTimeOffset.UnixEpoch;
        LiveBattleResult Win(int seconds) => new(first, 10, 0, 5, false, 100, "Scout", null,
            new StatGains(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), at.AddSeconds(seconds));
        tracker.Observe(new LiveLocation(first, "coldwoods_arena_p2", false, at));
        tracker.Observe(new LiveLocation(second, Cave, false, at));
        Assert.Equal(3, tracker.Get(first)!.NextIndex);
        tracker.Observe(new LiveLocation(first, "coldwoods_arena_p2_battle_02", true, at));
        tracker.Observe(new LiveBattleEnded(first, at));
        Assert.Equal(4, tracker.Get(first)!.NextIndex);
        tracker.Observe(Win(2));
        tracker.Observe(new LiveLocation(first, "coldwoods_arena_p2", false, at));
        Assert.Equal(5, tracker.Get(first)!.NextIndex);
        tracker.Observe(Win(16));
        tracker.Observe(new LiveLocation(first, "coldwoods_arena_p2", false, at));
        Assert.Equal(6, tracker.Get(first)!.NextIndex);
        tracker.Observe(Win(600));
        Assert.Equal(14, tracker.Get(first)!.SecondsPerFight);
        Assert.Equal(0, tracker.Get(second)!.NextIndex);
        tracker.Observe(new LiveLocation(first, "town", false, at));
        Assert.Null(tracker.Get(first));
        tracker.Observe(new LiveStatus("off", null));
        Assert.Null(tracker.Get(second));
    }

    private static ExperienceProjection Need(int remaining) =>
        ExperienceCurve.Project(new ClassProfileSnapshot(3, 60 - remaining, 60, null), 4);
}
