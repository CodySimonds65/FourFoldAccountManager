using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Quests;
using Xunit;

namespace FourFoldAccountManager.Core.Tests.Quests;

public class QuestRouteTests
{
    private const string Edgar = "edgar-east-patrol";
    private const string Beacon = "bellroot-beacon";
    private const string Puppet = "nathaniel-night-watch";

    private static QuestJournal Journal(string active, params string[] completed)
    {
        var entries = completed.ToDictionary(k => k, _ => new QuestEntry(QuestStatus.Completed, [1]));
        entries[active] = new QuestEntry(QuestStatus.InProgress, [0]);
        return new(new QuestJournalUpdated(entries));
    }

    [Fact]
    public void AnAcceptedEdgarQuestResumesAfterBothPortalUnlocks()
    {
        var goal = QuestCatalog.Find(Edgar)!;
        var first = QuestCatalog.Route(goal, "shikaakwa_a3", Journal(Edgar, "town-road-ledger", "south-gate-dispatch"));
        Assert.Equal(Beacon, first.Current.Id);
        Assert.Equal("Storm the Lighthouse → The Puppet → The Evil to the East", first.Chain);
        Assert.NotNull(first.Marker);
        var next = QuestCatalog.Route(goal, "bellroot_a1", Journal(Edgar, "town-road-ledger", "south-gate-dispatch", Beacon));
        Assert.Equal(Puppet, next.Current.Id);
        Assert.Equal("Nathaniel", QuestCatalog.Route(goal, "bellroot_h2", Journal(Edgar, Beacon)).Marker!.Label);
        var final = QuestCatalog.Route(goal, "bellroot_f1", Journal(Edgar, Beacon, Puppet));
        Assert.Equal(Edgar, final.Current.Id);
        Assert.Equal("bellroot_g1", final.NextMap);
        Assert.Equal("bellroot_g1_dungeon_01", final.Area);
        Assert.Equal(QuestMarkerKind.Dungeon, QuestCatalog.Route(goal, "bellroot_g1", Journal(Edgar, Beacon, Puppet)).Marker!.Kind);
    }

    private static QuestRoute ActiveRoute(string id, string scene, string? from, params int[] counts)
    {
        var goal = QuestCatalog.Find(id)!;
        var entries = QuestCatalog.All.ToDictionary(q => q.Id, _ => new QuestEntry(QuestStatus.Completed, []));
        entries[id] = new(QuestStatus.InProgress, counts);
        return QuestCatalog.Route(goal, scene, new(new QuestJournalUpdated(entries)), from: from);
    }

    [Fact]
    public void HeartOfThornsGoesAroundTheCliffAndCanStillUseTheNorthSide()
    {
        const string id = "heart-of-thorns";
        Assert.Equal("westhills_d3", ActiveRoute(id, "westhills_e3", "westhills_e4", 1, 0).NextMap);
        Assert.Equal("westhills_e3", ActiveRoute(id, "westhills_e2", "westhills_e3", 1, 0).NextMap);
        Assert.Equal("westhills_e1", ActiveRoute(id, "westhills_e2", "westhills_d2", 1, 0).NextMap);
        Assert.Null(ActiveRoute(id, "westhills_e2", null, 1, 0).Marker);
        var step = QuestCatalog.Find(id)!.Steps[2];
        Assert.Equal(QuestCatalog.MapName("westhills_d3"), QuestCatalog.NextMarker(step, "westhills_e3")!.Label);
    }

    [Fact]
    public void RosiesMapFiveCanReachTheD3DungeonOnlyFromC3()
    {
        const string id = "rosie-trail-markers";
        var east = ActiveRoute(id, "bellroot_d3", "bellroot_e3", 0);
        Assert.Equal("bellroot_c2_dungeon_01", east.Area);
        Assert.Equal("bellroot_d2", east.NextMap);
        Assert.Equal("bellroot_c2_dungeon_01", ActiveRoute(id, "bellroot_i4", null, 0).Area);
        Assert.Equal("bellroot_d3_dungeon_01", ActiveRoute(id, "bellroot_d3", "bellroot_c3", 0).NextMap);
        Assert.Equal("bellroot_d3", ActiveRoute(id, "bellroot_c3", "bellroot_b3", 0).NextMap);
        Assert.Equal("Bellroot C3", QuestCatalog.NextMarker(QuestCatalog.Find(id)!.Steps[^1],
            "bellroot_d3", from: "bellroot_d3_dungeon_01")!.Label);
    }

    [Fact]
    public void EnchantedChallengePrefersG2FromJonaButKeepsArenaOnlyTargets()
    {
        const string id = "enchanted-challenge";
        var agloolik = ActiveRoute(id, "shikaakwa_b3", null, 0, 0, 0, 0, 0, 0);
        Assert.Equal("bellroot_g2_dungeon_01", agloolik.Area);
        Assert.Equal("bellroot_a4", agloolik.NextMap);
        var step = agloolik.Step!;
        Assert.StartsWith("Bellroot G2", step.Destination);
        Assert.Equal(agloolik.Marker!.Destination, QuestCatalog.NextMarker(step, "westhills_e4")!.Destination);
        Assert.Equal("bellroot_arena", ActiveRoute(id, "shikaakwa_b3", null, 1, 0, 0, 0, 0, 0).Area);
        Assert.True(new QuestProgress(1).Win(agloolik.Current, "fatal_fortress_p34_battle_01").Done(1));
    }

    [Fact]
    public void EveryGoalCanBeWalkedFromAFreshJournalWithoutPortalLoops()
    {
        foreach (var goal in QuestCatalog.All)
        {
            var entries = new Dictionary<string, QuestEntry>();
            var scene = "shikaakwa_b3";
            string? previous = null;
            var completed = new List<string>();
            var seen = new HashSet<string>();
            for (var i = 0; i < 1200; i++)
            {
                var route = QuestCatalog.Route(goal, scene, new(new QuestJournalUpdated(entries)), from: previous);
                if (route.Step == null) break;
                var id = route.Current.Id;
                Assert.True(route.Marker != null, $"{goal.Id} at {scene} · {route.Problem}");
                if (route.Marker.Kind == QuestMarkerKind.Portal)
                {
                    Assert.True(seen.Add(scene), $"Portal loop at {scene} for {goal.Name}");
                    (previous, scene) = (scene, route.NextMap!);
                    if (scene == "bellroot_g1") Assert.Contains(Puppet, completed);
                    if (scene == "bellroot_h2") Assert.Contains(Beacon, completed);
                    continue;
                }

                // Simulate confirmation of one objective or conversation.
                seen.Clear();
                var n = route.Current.Steps.Length - 2;
                var counts = entries.GetValueOrDefault(id)?.Counts.ToArray() ?? new int[n];
                if (route.Progress.Step > 0 && route.Progress.Step <= n)
                    counts[route.Progress.Step - 1] = route.Step.Count;
                // Father Wildfire is inside a dungeon, including on the turn-in step.
                var status = route.Progress.Step == n + 1 ? QuestStatus.Completed :
                    route.Progress.Step == n ? QuestStatus.Ready : QuestStatus.InProgress;
                entries[id] = new(status, counts);
                if (status == QuestStatus.Completed) completed.Add(id);
            }
            Assert.Contains(goal.Id, completed);
            if (goal.Id == Edgar)
                Assert.Equal(["town-road-ledger", "south-gate-dispatch", Beacon, Puppet, Edgar], completed);
        }
    }

    [Fact]
    public void EveryQuestCanStartFromTownAndEveryStepHasAnUnlockedRoute()
    {
        var quests = QuestCatalog.All;
        var empty = new QuestJournal(new QuestJournalUpdated(new Dictionary<string, QuestEntry>()));
        foreach (var quest in quests)
        {
            var start = QuestCatalog.Route(quest, "shikaakwa_b3", empty);
            Assert.True(start.Marker != null, $"{quest.Id} · {start.Problem}");
            var all = quests.Where(q => q != quest).Select(q => q.Id).ToArray();
            var entries = new Dictionary<string, QuestEntry>(Journal(quest.Id, all).Entries);
            var counts = new int[quest.Steps.Length - 2];
            for (var i = 0; i < quest.Steps.Length; i++)
            {
                if (i >= 2) counts[i - 2] = quest.Steps[i - 1].Count;
                entries[quest.Id] = new(i == 0 ? QuestStatus.Unavailable : QuestStatus.InProgress, counts);
                var route = QuestCatalog.Route(quest, "shikaakwa_b3", new(new QuestJournalUpdated(entries)));
                Assert.Equal(quest, route.Current);
                Assert.Equal(i, route.Progress.Step);
                Assert.True(route.Marker != null, $"{quest.Id} step {i} · {route.Problem}");
            }
        }
    }

    [Theory]
    [InlineData("bittersweet-revenge")]
    [InlineData("tsulas-path")]
    public void EitherCompletedUnlockAllowsBleakwoodsD3(string prerequisite)
    {
        var goal = QuestCatalog.Find("heart-of-thorns")!;
        var result = QuestCatalog.Route(goal, "bleakwoods_d4", Journal(Edgar, prerequisite));
        Assert.Equal("bleakwoods_d3", result.NextMap);
        Assert.Equal(goal, result.Current);
    }

    [Fact]
    public void PortalFromC2UsesItsSpecificGate()
    {
        var goal = QuestCatalog.Find(Beacon)! with { Id = "test", Steps = [new("Visit", "bellroot_d2")] };
        var route = QuestCatalog.Route(goal, "bellroot_c2", Journal(Edgar, "south-gate-dispatch", "town-road-ledger"));
        Assert.NotEqual("bellroot_d2", route.NextMap);
        Assert.Equal("bellroot_d2", QuestCatalog.Route(goal, "bellroot_c2", Journal(Edgar, Beacon)).NextMap);
    }

    [Fact]
    public void OnlyCompletedEntriesOpenGatesAndReadyRoutesBackToTheGiver()
    {
        var goal = QuestCatalog.Find(Edgar)!;
        var journal = Journal(Edgar, "town-road-ledger", "south-gate-dispatch", Beacon);
        var entries = new Dictionary<string, QuestEntry>(journal.Entries) { [Puppet] = new(QuestStatus.Ready, [1]) };
        var result = QuestCatalog.Route(goal, "bellroot_h2", new(new QuestJournalUpdated(entries)));
        Assert.Equal(QuestMarkerKind.Return, result.Marker!.Kind);
        Assert.Equal("Nathaniel", result.Marker.Label);
        Assert.Equal("town-road-ledger", QuestCatalog.Route(goal, "shikaakwa_b3", new(new QuestJournalUpdated(new Dictionary<string, QuestEntry>()))).Current.Id);
    }
}
