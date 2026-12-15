using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Data;
using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Quests;
using FourFoldAccountManager.Core.Tests.LiveFeed;
using Xunit;

namespace FourFoldAccountManager.Core.Tests.Quests;

public sealed class QuestTests : IDisposable
{
    private readonly LocalDataPaths _paths = new(Path.Combine(Path.GetTempPath(), $"ffam-quests-{Guid.NewGuid():N}"));
    private readonly Guid _id = Guid.NewGuid();
    private static readonly Quest Intro = QuestCatalog.Find("town-road-ledger")!;

    public void Dispose()
    {
        if (Directory.Exists(_paths.DataRoot)) Directory.Delete(_paths.DataRoot, recursive: true);
    }

    [Fact]
    public void CatalogObjectivesReferToKnownEncountersAndRealTargets()
    {
        Assert.True(QuestCatalog.All.Count >= 50);
        Assert.Equal(QuestCatalog.All.Count, QuestCatalog.All.Select(q => q.Id).Distinct().Count());
        foreach (var quest in QuestCatalog.All)
        {
            Assert.True(quest.Steps.Length >= 3);
            Assert.False(string.IsNullOrWhiteSpace(quest.Rewards));
            foreach (var step in quest.Steps)
            {
                Assert.True(step.Required > 0);
                Assert.False(string.IsNullOrWhiteSpace(step.Destination));
                Assert.NotNull(QuestCatalog.NextMarker(step, "shikaakwa_b3"));
                foreach (var area in step.Areas ?? []) Assert.NotNull(FightCatalog.Find(area));
                foreach (var (battle, credit) in step.Battles ?? [])
                {
                    Assert.Contains(FightCatalog.Find(battle)!.Id, step.Areas!);
                    Assert.True(credit > 0);
                }
                if (step.Npc is not null)
                {
                    var marker = QuestCatalog.NextMarker(step, step.Scene)!;
                    Assert.True(marker.Outline?.Length >= 3);
                    Assert.All(marker.Outline!, p =>
                    {
                        Assert.InRange(p.X, 0, 1);
                        Assert.InRange(p.Y, 0, 1);
                    });
                    Assert.InRange(marker.X, 0, 1);
                    Assert.InRange(marker.Y, 0, 1);
                    Assert.Equal(QuestMarkerKind.Npc, marker.Kind);
                }
            }
        }
    }

    [Fact]
    public void IntroRoutesFromJonaThroughTheCaveAndBack()
    {
        var giver = QuestCatalog.NextMarker(Intro.Steps[0], "shikaakwa_b3")!;
        Assert.Equal("Jona", giver.Label);
        Assert.Equal(.773028, giver.X, 5);
        Assert.Equal(.489963, giver.Y, 5);
        var exit = QuestCatalog.NextMarker(Intro.Steps[1], "shikaakwa_b3")!;
        Assert.Equal("Bellroot A4", exit.Label);
        Assert.Equal(QuestMarkerKind.Portal, exit.Kind);
        Assert.Equal(3, exit.Tiles!.Length);
        Assert.Null(exit.Outline);
        Assert.InRange(exit.X, .9, 1);
        var cave = QuestCatalog.NextMarker(Intro.Steps[1], "bellroot_a4")!;
        Assert.Equal(QuestMarkerKind.Dungeon, cave.Kind);
        Assert.Equal(.612871, cave.X, 5);
        Assert.Equal("Shikaakwa B3", QuestCatalog.NextMarker(Intro.Steps[2], "bellroot_a4")!.Label);
        Assert.Equal(QuestMarkerKind.Return, QuestCatalog.NextMarker(Intro.Steps[2], "shikaakwa_b3", true)!.Kind);
        Assert.Null(QuestCatalog.NextMarker(Intro.Steps[0], "unknown"));
        Assert.Null(QuestCatalog.NextMarker(Intro.Steps[1], null));
    }

    [Fact]
    public void ArenaLobbyIsDistinctFromItsEntranceAndMissingContactsHaveNoInventedPosition()
    {
        var arena = QuestCatalog.Find("hem-bellroot-trials")!.Steps[1];
        Assert.Equal(QuestMarkerKind.Portal, QuestCatalog.NextMarker(arena, "bellroot_f4")!.Kind);
        Assert.Equal(QuestMarkerKind.Dungeon, QuestCatalog.NextMarker(arena, "bellroot_arena")!.Kind);
        var contact = QuestCatalog.Find("rosies-map-2")!.Steps[1];
        Assert.Equal("Tsukanasti", QuestCatalog.NextMarker(contact, "bleakwoods_d4")!.Label);
        Assert.Equal("Bleakwoods I4", QuestCatalog.NextMarker(contact, "coldwoods_d1")!.Label);
        Assert.Equal("Coldwoods D1", QuestCatalog.NextMarker(Intro.Steps[0], "bleakwoods_i4")!.Label);
        var inside = QuestCatalog.Find("wildfire-ember-watch")!.Steps[0];
        Assert.Equal(QuestMarkerKind.Dungeon, QuestCatalog.NextMarker(inside, "summerville_g4")!.Kind);
        Assert.Null(QuestCatalog.NextMarker(inside, "summerville_g4_dungeon_01"));
    }

    [Theory]
    [InlineData("shikaakwa_a3", .328087, .248675)]
    [InlineData("shikaakwa_b2", .464024, .149369)]
    public void TownExitsUseClientTilePositions(string scene, double x, double y)
    {
        var marker = QuestCatalog.NextMarker(new QuestStep("Travel", Scene: scene), "shikaakwa_b3")!;
        Assert.Equal(x, marker.X, 6);
        Assert.Equal(y, marker.Y, 6);
    }

    [Theory]
    [InlineData("bear-invasion", 100000)]
    [InlineData("heart-of-thorns", 100)]
    [InlineData("the-haunted-schoolhouse", 500)]
    [InlineData("charon-chilling-treasure", 0)]
    public void ClientQuestExperienceMatchesTheReward(string id, int xp)
    {
        var quest = QuestCatalog.Find(id)!;
        Assert.Equal(xp, quest.Xp);
        if (xp > 0) Assert.Contains($"{xp:N0} XP", quest.Rewards);
        else Assert.DoesNotContain(" XP", quest.Rewards);
    }

    [Fact]
    public void CliffArrivalUsesTheSpawnAfterTeleportAndForgetsItOnDisconnect()
    {
        using var store = new QuestStore(_paths);
        var tracker = new QuestTracker(store);
        store.Track(_id, QuestCatalog.Find("rosie-trail-markers")!, new QuestProgress(1));
        void Teleport(string spawn)
        {
            var payload = new MirrorWriter().String("bellroot_d3").String(spawn).Bytes(new byte[8]).VarInt(1).Bool(true);
            var batch = MirrorWriter.Batch(MirrorWriter.Rpc(GameMessageDecoder.LoadSceneSignature, payload.ToArray()));
            var scene = Assert.IsType<SceneLoaded>(Assert.Single(GameMessageDecoder.DecodeBatch(batch).Events));
            var location = LiveFeedPayloads.Location(_id, scene, DateTimeOffset.UnixEpoch);
            Assert.DoesNotContain("spawn", System.Text.Json.JsonSerializer.Serialize(location).ToLowerInvariant());
            tracker.Observe(location);
        }
        Teleport("spawn_bellroot_d3_03");
        Assert.Equal("Bellroot D2", tracker.Marker(_id)!.Label);
        Teleport("spawn_bellroot_d3_01__inst2");
        Assert.Equal(QuestMarkerKind.Dungeon, tracker.Marker(_id)!.Kind);
        tracker.Observe(new LiveDisconnect(_id, null, DateTimeOffset.UnixEpoch));
        Teleport("");
        Assert.Null(tracker.Marker(_id));
        tracker.Observe(LiveFeedPayloads.Location(_id, "bellroot_c3", DateTimeOffset.UnixEpoch));
        Teleport("");
        Assert.Equal(QuestMarkerKind.Dungeon, tracker.Marker(_id)!.Kind);
    }

    [Fact]
    public void HeartOfThornsKeepsRoomWinsAcrossLateRewardsUntilJournalConfirmsTheClear()
    {
        using var store = new QuestStore(_paths);
        var tracker = new QuestTracker(store);
        var quest = QuestCatalog.Find("heart-of-thorns")!;
        var journal = Snapshot(null, (quest.Id, new(QuestStatus.InProgress, [1, 0])));
        tracker.ApplyJournal(_id, journal);
        void Move(string scene) => tracker.Observe(LiveFeedPayloads.Location(_id, scene, DateTimeOffset.UnixEpoch));
        Move("westhills_e1_battle_01");
        Move("westhills_e1_dungeon_01");
        tracker.Observe(Reward(_id));
        tracker.Observe(Reward(_id));
        tracker.ApplyJournal(_id, journal);
        Assert.Equal(1, tracker.Route(_id)!.Progress.Count);
        Move("westhills_e1_battle_02__inst2");
        tracker.Observe(Reward(_id));
        Move("westhills_e1_dungeon_01__inst2");
        tracker.ApplyJournal(_id, journal);
        Assert.Equal(2, tracker.Route(_id)!.Progress.Count);
        Assert.Equal(2, store.Get(_id, quest).Step);
        tracker.ApplyJournal(_id, Snapshot(journal, (quest.Id, new(QuestStatus.Ready, [1, 1]))));
        Assert.Equal(3, store.Get(_id, quest).Step);
    }

    [Fact]
    public void GenericWinsRequireTheMatchingDungeonAndCannotConfirmAClear()
    {
        using var store = new QuestStore(_paths);
        var tracker = new QuestTracker(store);
        var quest = QuestCatalog.Find("heart-of-thorns")!;
        tracker.ApplyJournal(_id, Snapshot(null, (quest.Id, new(QuestStatus.InProgress, [1, 0]))));
        void Move(string scene) => tracker.Observe(LiveFeedPayloads.Location(_id, scene, DateTimeOffset.UnixEpoch));
        Move("westhills_e3_dungeon_01");
        Move("battle");
        tracker.Observe(Reward(_id));
        Assert.Equal(0, store.Get(_id, quest).Count);
        Move("westhills_e1_dungeon_01");
        Move("battle");
        tracker.Observe(new LiveBattleEnded(_id, DateTimeOffset.UnixEpoch));
        Assert.Equal(0, store.Get(_id, quest).Count);
        tracker.Observe(Reward(_id));
        tracker.Observe(Reward(_id));
        Assert.Equal(1, store.Get(_id, quest).Count);
        Move("westhills_e1_dungeon_01");
        tracker.Observe(new LiveBattleStarted(_id, 2, DateTimeOffset.UnixEpoch));
        tracker.Observe(Reward(_id));
        Assert.Equal(new QuestProgress(2, 2), store.Get(_id, quest));
        tracker.Select(_id, quest, manual: true);
        Assert.Equal(new QuestProgress(2), store.Get(_id, quest));
        Move("westhills_e1_battle_01");
        tracker.Observe(Reward(_id));
        Assert.Equal(1, store.Get(_id, quest).Count);
        Move("westhills_e1");
        Assert.Equal(new QuestProgress(2), store.Get(_id, quest));
    }

    [Fact]
    public void OnlyWinsInTheExpectedRoomsAdvanceAClear()
    {
        using var store = new QuestStore(_paths);
        var tracker = new QuestTracker(store);
        store.Track(_id, Intro, new QuestProgress(1));
        void Scene(string name) =>
            tracker.Observe(LiveFeedPayloads.Location(_id, name, DateTimeOffset.UnixEpoch));

        Scene("bellroot_a4_battle_01");
        tracker.Observe(new LiveBattleEnded(_id, DateTimeOffset.UnixEpoch));
        tracker.Observe(Reward(Guid.NewGuid()));
        Assert.Equal(0, store.Get(_id, Intro).Count);
        tracker.Observe(Reward(_id));
        tracker.Observe(Reward(_id));
        Assert.Equal(1, store.Get(_id, Intro).Count);
        Scene("bellroot_a4_battle_03");
        tracker.Observe(Reward(_id));
        Assert.Equal(2, store.Get(_id, Intro).Count);
        Scene("bellroot_a4_battle_03");
        tracker.Observe(Reward(_id));
        Assert.Equal(2, store.Get(_id, Intro).Count);
        Scene("bellroot_a4_battle_02");
        tracker.Observe(Reward(_id));
        Assert.Equal(new QuestProgress(2), store.Get(_id, Intro));
        Scene("SHIKAAKWA_B3");
        Assert.Equal(QuestMarkerKind.Return, tracker.Marker(_id)!.Kind);
        tracker.Observe(new LiveStatus("off", null));
        Assert.Null(tracker.Marker(_id));
        Scene("shikaakwa_b3");
        tracker.Observe(new LiveDisconnect(_id, null, DateTimeOffset.UnixEpoch));
        Assert.Null(tracker.Marker(_id));
    }

    [Fact]
    public void ArenaCountsRoomsOnceInAnyOrderAndClearsPartialProgressAfterLeaving()
    {
        using var store = new QuestStore(_paths);
        var tracker = new QuestTracker(store);
        var quest = QuestCatalog.Find("hem-bellroot-trials")!;
        var encounters = FightCatalog.Find("bellroot_arena")!.Encounters;
        store.Track(_id, quest, new QuestProgress(1));
        tracker.Observe(LiveFeedPayloads.Location(_id, encounters[1].Id, DateTimeOffset.UnixEpoch));
        tracker.Observe(Reward(_id));
        tracker.Observe(LiveFeedPayloads.Location(_id, "bellroot_arena_p1", DateTimeOffset.UnixEpoch));
        Assert.Equal(1, store.Get(_id, quest).Count);
        tracker.Observe(LiveFeedPayloads.Location(_id, "bellroot_f4", DateTimeOffset.UnixEpoch));
        Assert.Equal(0, store.Get(_id, quest).Count);

        var progress = store.Get(_id, quest);
        foreach (var encounter in encounters.GroupBy(e => e.Floor).SelectMany(floor => floor.Reverse()))
        {
            progress = progress.Win(quest, encounter.Id);
            Assert.Equal(progress, progress.Win(quest, encounter.Id));
        }
        Assert.Equal(new QuestProgress(2), progress);
    }

    [Fact]
    public void AWinCanCreditTwoHuntsAndSkipEarlierKillsAfterRestart()
    {
        var hunt = QuestCatalog.Find("badger-master")!;
        var progress = new QuestProgress(1).Win(hunt, "westhills_a4_battle_01");
        Assert.True(progress.Done(2));
        Assert.False(progress.Done(1));
        using (var store = new QuestStore(_paths))
            store.Track(_id, hunt, progress);
        using var second = new QuestStore(_paths);
        // The fourth fight contains both the enchanted and iron badgers.
        progress = second.Get(_id, hunt).Win(hunt, "westhills_a4_battle_04");
        Assert.Equal(3, progress.Step);
        Assert.True(progress.Done(4));
        progress = progress.Win(hunt, "westhills_a4_battle_03");
        Assert.Equal(5, progress.Step);
        Assert.Equal(6, progress.Win(hunt, "coldwoods_e5_battle_01").Step);
    }

    [Fact]
    public void DefeatCountsUseCatalogEnemiesAndRespectLocationRestrictions()
    {
        var hunt = QuestCatalog.Find("the-drowned")!;
        var step = new QuestProgress(1);
        Assert.Equal(step, step.Win(hunt, "bellroot_b2_battle_01"));
        foreach (var (scene, credit) in hunt.Steps[1].Battles!)
        {
            Assert.StartsWith("bellroot_a1_", scene);
            Assert.Equal(credit, step.Win(hunt, scene).Count);
        }
        var sweep = QuestCatalog.Find("grimalkin-sweep")!;
        Assert.Equal(3, step.Win(sweep, "coldwoods_a2_battle_01").Count);
        Assert.Equal(new QuestProgress(2), new QuestProgress(1, 7).Win(sweep, "coldwoods_a2_battle_01"));
    }

    [Fact]
    public void AccountAndQuestProgressSurvivesRestartButMarkersNeedFreshLocations()
    {
        var second = Guid.NewGuid();
        var other = QuestCatalog.Find("south-gate-dispatch")!;
        using (var store = new QuestStore(_paths))
        {
            store.Track(_id, Intro, new QuestProgress(1).Win(Intro, "bellroot_a4_battle_02")
                .Win(Intro, "bellroot_a4_battle_01"));
            store.Track(_id, other, new QuestProgress(1));
            store.Track(second, Intro, new QuestProgress(2));
            store.Stop(second);
        }
        using (var store = new QuestStore(_paths))
        {
            Assert.Equal(other, store.Active(_id));
            Assert.Equal(2, store.Get(_id, Intro).Count);
            Assert.Equal(new QuestProgress(2), store.Get(_id, Intro).Win(Intro, "bellroot_a4_battle_03"));
            Assert.Equal(new QuestProgress(2), store.Get(second, Intro));
            Assert.Null(store.Active(second));
            Assert.Null(new QuestTracker(store).Marker(_id));
            store.RemoveAccount(_id);
        }
        using var final = new QuestStore(_paths);
        Assert.Null(final.Active(_id));
        Assert.Equal(new QuestProgress(), final.Get(_id, Intro));
        Assert.Equal(new QuestProgress(2), final.Get(second, Intro));
    }

    private static QuestJournal Snapshot(QuestJournal? previous, params (string Id, QuestEntry Entry)[] entries) =>
        new(new QuestJournalUpdated(entries.ToDictionary(e => e.Id, e => e.Entry)), previous);

    [Fact]
    public void LatestActivityFollowsChangesAcrossReorderingAndFallsBackAfterTurnIn()
    {
        using var store = new QuestStore(_paths);
        var tracker = new QuestTracker(store);
        var hunt = QuestCatalog.Find("grimalkin-sweep")!;
        var started = new QuestEntry(QuestStatus.InProgress, [0]);
        var journal = Snapshot(null, (hunt.Id, started), (Intro.Id, started));
        tracker.ApplyJournal(_id, journal);
        Assert.Equal(Intro, store.Active(_id));
        journal = Snapshot(journal, (Intro.Id, started), (hunt.Id, new(QuestStatus.InProgress, [0])));
        tracker.ApplyJournal(_id, journal);
        Assert.Equal(Intro, store.Active(_id));
        journal = Snapshot(journal, (hunt.Id, new(QuestStatus.InProgress, [3])), (Intro.Id, started));
        tracker.ApplyJournal(_id, journal);
        Assert.Equal(hunt, store.Active(_id));
        tracker.Observe(LiveFeedPayloads.Location(_id, "coldwoods_a2_battle_01", DateTimeOffset.UnixEpoch));
        tracker.Observe(Reward(_id));
        Assert.Equal(3, store.Get(_id, hunt).Count);
        journal = Snapshot(journal, (hunt.Id, new(QuestStatus.Ready, [8])), (Intro.Id, started));
        tracker.ApplyJournal(_id, journal);
        Assert.Equal(2, store.Get(_id, hunt).Step);
        journal = Snapshot(journal, (hunt.Id, new(QuestStatus.Completed, [8])), (Intro.Id, started));
        tracker.ApplyJournal(_id, journal);
        Assert.Equal(Intro, store.Active(_id));
        Assert.Equal(3, store.Get(_id, hunt).Step);
        tracker.Select(_id, hunt);
        Assert.Equal(3, store.Get(_id, hunt).Step);
        Assert.Null(store.Active(Guid.NewGuid()));
    }

    [Fact]
    public void PinFollowsContactsAndSurvivesNewQuestsUntilResumedOrStopped()
    {
        var quest = QuestCatalog.Find("rosies-map-1")!;
        var journal = Snapshot(null, (quest.Id, new(QuestStatus.InProgress, [1, 0, 0])));
        using (var store = new QuestStore(_paths))
        {
            var tracker = new QuestTracker(store);
            tracker.ApplyJournal(_id, journal);
            tracker.Select(_id, quest);
            Assert.Equal(2, store.Get(_id, quest).Step);
        }
        using var saved = new QuestStore(_paths);
        var resumed = new QuestTracker(saved);
        journal = Snapshot(journal, (quest.Id, new(QuestStatus.InProgress, [1, 1, 0])),
            (Intro.Id, new(QuestStatus.InProgress, [0])));
        resumed.ApplyJournal(_id, journal);
        Assert.Equal(quest, saved.Active(_id));
        Assert.Equal(3, saved.Get(_id, quest).Step);
        resumed.Select(_id, quest, manual: true);
        journal = Snapshot(journal, (quest.Id, new(QuestStatus.Completed, [])), (Intro.Id, new(QuestStatus.Ready, [1])));
        resumed.ApplyJournal(_id, journal);
        Assert.Equal(3, saved.Get(_id, quest).Step);
        resumed.Select(_id, quest);
        Assert.Equal(5, saved.Get(_id, quest).Step);
        resumed.Select(_id, quest, followLatest: true);
        Assert.Equal(Intro, saved.Active(_id));
        resumed.Select(_id, null);
        resumed.ApplyJournal(_id, journal);
        Assert.Null(saved.Active(_id));
        resumed.Clear();
        Assert.Null(resumed.Journal(_id));
    }

    [Fact]
    public void JournalPreservesPartialClearsAndCreditsUnorderedHunts()
    {
        using var store = new QuestStore(_paths);
        var tracker = new QuestTracker(store);
        var hunt = QuestCatalog.Find("badger-master")!;
        var journal = Snapshot(null, (hunt.Id, new(QuestStatus.InProgress, [0, 1, 0, 1, 0])),
            (Intro.Id, new(QuestStatus.InProgress, [0])));
        tracker.ApplyJournal(_id, journal);
        tracker.Observe(LiveFeedPayloads.Location(_id, "bellroot_a4_battle_01", DateTimeOffset.UnixEpoch));
        tracker.Observe(Reward(_id));
        tracker.ApplyJournal(_id, journal);
        Assert.Equal(1, store.Get(_id, Intro).Count);
        tracker.Select(_id, hunt);
        Assert.Equal(new[] { 2, 4 }, store.Get(_id, hunt).DefeatedAhead);
        tracker.ApplyJournal(_id, Snapshot(journal));
        Assert.Equal(new QuestProgress(), store.Get(_id, hunt));
        tracker.Observe(new LiveDisconnect(_id, null, DateTimeOffset.UnixEpoch));
        Assert.False(tracker.Synced(_id));
    }

    private static LiveBattleResult Reward(Guid id) => new(id, 10, 5, 100, false, 5, null, null,
        new StatGains(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), DateTimeOffset.UnixEpoch);
}
