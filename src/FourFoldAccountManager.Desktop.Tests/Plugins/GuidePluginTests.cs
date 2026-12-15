using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Data;
using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Models;
using FourFoldAccountManager.Core.Plugins;
using FourFoldAccountManager.Core.Quests;
using FourFoldAccountManager.Desktop.Plugins;
using FourFoldAccountManager.Desktop.Services;
using FourFoldAccountManager.Desktop.Views;
using Xunit;

namespace FourFoldAccountManager.Desktop.Tests.Plugins;

public sealed class GuidePluginTests
{
    [Fact]
    public void QuestPickerGroupsByGiverAndBrowsingKeepsTheTrackedQuest() => WpfTestHost.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory("fourfold-regions-");
        try
        {
            using var panel = new QuestPlugin(new LocalDataPaths(folder.FullName));
            var first = AccountProfile.Create("First");
            var second = AccountProfile.Create("Second");
            panel.SetAccounts([first, second]);
            panel.SetEnabled(true);
            panel.SelectAccount(first.Id);
            var picker = panel.QuestPicker;
            string[] Groups() => picker.Items.Groups!.Cast<CollectionViewGroup>().Select(g => (string)g.Name).ToArray();
            Assert.Equal("All regions", panel.RegionPicker.SelectedItem);
            Assert.Equal(["Bellroot", "Bleakwoods", "Coldwoods", "Shikaakwa", "Summerville", "West Hills"], Groups());
            Assert.Equal(QuestCatalog.All.Count, picker.Items.Count);
            Assert.Null(picker.SelectedValue);
            Assert.Equal("Summerville", QuestCatalog.Find("wildfire-ember-watch")!.StartingRegion);
            Assert.Equal("Bellroot", QuestCatalog.Find("rosies-map-2")!.StartingRegion);

            var lucette = QuestCatalog.Find("gervais-last-lantern")!;
            var tsula = QuestCatalog.Find("tsulas-path")!;
            panel.RegionPicker.SelectedItem = "Coldwoods";
            Assert.Equal(["Coldwoods"], Groups());
            Assert.Equal(QuestCatalog.All.Count(q => q.StartingRegion == "Coldwoods"), picker.Items.Count);
            Assert.True(panel.FollowLatest.IsChecked);
            picker.SelectedValue = lucette;
            Assert.False(panel.FollowLatest.IsChecked);
            panel.RegionPicker.SelectedItem = "Bleakwoods";
            Assert.Equal(["Tracking · Coldwoods", "Bleakwoods"], Groups());
            Assert.Equal(lucette, picker.SelectedValue);
            Assert.Equal("Talk to Gervais", panel.Objective.Text);
            panel.SelectAccount(second.Id);
            Assert.Null(picker.SelectedValue);
            Assert.Equal(["Bleakwoods"], Groups());
            panel.SelectAccount(first.Id);
            Assert.Equal(lucette, picker.SelectedValue);
            picker.SelectedValue = tsula;
            Assert.Equal(["Bleakwoods"], Groups());
            Assert.Equal(tsula, picker.SelectedValue);
            panel.RegionPicker.SelectedIndex = 0;
            Assert.Equal(tsula, picker.SelectedValue);
            Assert.Equal(QuestCatalog.All.Count, picker.Items.Count);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    });

    [Fact]
    public void JournalFollowsLatestPerAccountAndThePickerPinsWithoutDisablingProgress() => WpfTestHost.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory("fourfold-journal-");
        try
        {
            using var panel = new QuestPlugin(new LocalDataPaths(folder.FullName));
            var first = AccountProfile.Create("First");
            var second = AccountProfile.Create("Second");
            var intro = QuestCatalog.Find("town-road-ledger")!;
            var hunt = QuestCatalog.Find("grimalkin-sweep")!;
            panel.SetAccounts([first, second]);
            panel.SetEnabled(true);
            panel.SelectAccount(first.Id);
            panel.OnLiveEvent(new LiveStatus("active", null));
            panel.OnLiveEvent(LiveFeedPayloads.Location(first.Id, "shikaakwa_b3", DateTimeOffset.UnixEpoch));
            var snapshot = new QuestJournal(new QuestJournalUpdated(new Dictionary<string, QuestEntry>
            {
                [intro.Id] = new(QuestStatus.InProgress, [0]),
                [hunt.Id] = new(QuestStatus.InProgress, [2])
            }));
            panel.ApplyJournal(first.Id, snapshot);
            panel.ApplyJournal(second.Id, snapshot);
            Assert.Equal(hunt, panel.QuestPicker.SelectedValue);
            Assert.True(panel.FollowLatest.IsChecked);
            Assert.Equal(Visibility.Collapsed, panel.StepControls.Visibility);
            panel.QuestPicker.SelectedIndex = 1;
            Assert.Equal(intro, panel.QuestPicker.SelectedValue);
            Assert.False(panel.FollowLatest.IsChecked);
            Assert.Equal(QuestMarkerKind.Portal, panel.GetMarker(first.Id)!.Kind);
            snapshot = new QuestJournal(new QuestJournalUpdated(new Dictionary<string, QuestEntry>
            {
                [intro.Id] = new(QuestStatus.Ready, [1]),
                [hunt.Id] = new(QuestStatus.InProgress, [4])
            }), snapshot);
            panel.ApplyJournal(first.Id, snapshot);
            Assert.Equal(QuestMarkerKind.Return, panel.GetMarker(first.Id)!.Kind);
            panel.SelectAccount(second.Id);
            Assert.True(panel.FollowLatest.IsChecked);
            Assert.Contains("2 of 8", panel.Destination.Text);
            panel.SelectAccount(first.Id);
            panel.ApplyJournal(first.Id, new QuestJournal(new QuestJournalUpdated(new Dictionary<string, QuestEntry>
            {
                [intro.Id] = new(QuestStatus.Completed, [1]),
                [hunt.Id] = new(QuestStatus.InProgress, [5])
            }), snapshot));
            Assert.Equal("COMPLETE", panel.StepNumber.Text);
            Assert.Null(panel.GetMarker(first.Id));
            panel.FollowLatest.IsChecked = true;
            panel.FollowLatest.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Assert.Equal(hunt, panel.QuestPicker.SelectedValue);
            Assert.Contains("5 of 8", panel.Destination.Text);
            panel.RegionPicker.SelectedItem = "Coldwoods";
            Assert.True(panel.FollowLatest.IsChecked);
            Assert.Equal(hunt, panel.QuestPicker.SelectedValue);
            var lucette = QuestCatalog.Find("gervais-last-lantern")!;
            panel.ApplyJournal(first.Id, new QuestJournal(new QuestJournalUpdated(new Dictionary<string, QuestEntry>
            {
                [lucette.Id] = new(QuestStatus.InProgress, [0])
            })));
            Assert.Equal(lucette, panel.QuestPicker.SelectedValue);
            Assert.True(panel.FollowLatest.IsChecked);
            panel.ManualSteps.IsChecked = true;
            panel.ManualSteps.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Assert.Equal(Visibility.Visible, panel.StepControls.Visibility);
            Assert.False(panel.FollowLatest.IsChecked);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    });

    [Fact]
    public void QuestOverlayShowsTheDestinationNextTileAndLiveChecklistPerAccount() => WpfTestHost.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory("fourfold-quest-card-");
        try
        {
            using var panel = new QuestPlugin(new LocalDataPaths(folder.FullName));
            var id = Guid.NewGuid();
            var other = Guid.NewGuid();
            panel.SetEnabled(true);
            panel.OnLiveEvent(new LiveStatus("active", null));
            var entries = QuestCatalog.All.ToDictionary(q => q.Id, _ => new QuestEntry(QuestStatus.Completed, []));
            entries["enchanted-challenge"] = new(QuestStatus.InProgress, [0, 1, 0, 0, 0, 0]);
            panel.ApplyJournal(id, new QuestJournal(new QuestJournalUpdated(entries)));
            panel.OnLiveEvent(LiveFeedPayloads.Location(id, "shikaakwa_b3", DateTimeOffset.UnixEpoch));
            var card = panel.GetCard(id, "First");
            Assert.Equal("Enchanted Challenge", card.Summary);
            Assert.StartsWith("Bellroot G2", card.Destination);
            Assert.Equal("Next · Bellroot A4", card.Guidance);
            Assert.Equal(8, card.Steps.Length);
            Assert.True(card.Steps[2].Done);
            Assert.Equal("Defeat Enchanted Agloolik", Assert.Single(card.Steps, step => step.Current).Label);
            Assert.Empty(panel.GetCard(other, "Second").Steps);

            var frame = new OverlayCardFrame { CardData = card };
            frame.Measure(new Size(288, 236));
            frame.Arrange(new Rect(0, 0, 288, 236));
            frame.UpdateLayout();
            Assert.False(frame.IsHitTestVisible);
            Assert.Contains(card.Guidance, VisibleText(frame));
            Assert.Contains("Defeat Enchanted Agloolik", VisibleText(frame));

            static IEnumerable<string> VisibleText(DependencyObject element)
            {
                if (element is TextBlock text) yield return text.Text;
                for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); i++)
                    foreach (var value in VisibleText(System.Windows.Media.VisualTreeHelper.GetChild(element, i)))
                        yield return value;
            }

            panel.OnLiveEvent(LiveFeedPayloads.Location(id, "bellroot_g2", DateTimeOffset.UnixEpoch));
            Assert.Equal("Enter the marked portal.", panel.GetCard(id, "First").Guidance);
            entries["enchanted-challenge"] = new(QuestStatus.Ready, [1, 1, 1, 1, 1, 1]);
            panel.ApplyJournal(id, new QuestJournal(new QuestJournalUpdated(entries)));
            var turnIn = panel.GetCard(id, "First");
            Assert.Equal("Shikaakwa B3", turnIn.Destination);
            Assert.True(turnIn.Steps[^1].Current);
            Assert.Empty(panel.GetCard(other, "Second").Steps);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    });

    [Fact]
    public void OneCaveClearUpdatesTheRunAndReturnMarkerForOnlyItsAccount() => WpfTestHost.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory("fourfold-guides-");
        try
        {
            using var timer = new TimerCoordinator();
            var plugins = new BuiltInPluginSet(timer, new LocalDataPaths(folder.FullName));
            using var runs = plugins.Arena;
            using var quests = plugins.Quests;
            Assert.Equal(BuiltInPlugins.All, plugins.All.Select(p => p.Descriptor));
            var first = AccountProfile.Create("First");
            var second = AccountProfile.Create("Second");
            var id = first.Id;
            var at = DateTimeOffset.UnixEpoch;
            void Deliver(object item)
            {
                runs.OnLiveEvent(item);
                quests.OnLiveEvent(item);
            }

            runs.SetAccounts([first, second]);
            quests.SetAccounts([first, second]);
            runs.SetEnabled(true);
            quests.SetEnabled(true);
            Deliver(new LiveStatus("active", null));
            runs.SelectAccount(id, "Scout");
            quests.SelectAccount(id);
            quests.QuestPicker.SelectedValue = QuestCatalog.Find("town-road-ledger");
            Deliver(LiveFeedPayloads.Location(id, "shikaakwa_b3", at));
            Assert.Equal(QuestMarkerKind.Npc, quests.GetMarker(id)!.Kind);
            quests.AdvanceButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(QuestMarkerKind.Portal, quests.GetMarker(id)!.Kind);
            Deliver(LiveFeedPayloads.Location(id, "bellroot_a4", at));
            Assert.Equal(QuestMarkerKind.Dungeon, quests.GetMarker(id)!.Kind);

            foreach (var fight in FightCatalog.Find("bellroot_a4_dungeon_01")!.Encounters)
            {
                Deliver(LiveFeedPayloads.Location(id, fight.Id, at));
                Deliver(new LiveBattleStarted(id, 2, at));
                at = at.AddSeconds(10);
                Deliver(new LiveBattleEnded(id, at));
                Deliver(new LiveBattleResult(id, fight.Xp(1, false), 5, 10, false, 2, "Scout", null,
                    new StatGains(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), at));
                at = at.AddSeconds(1);
            }

            runs.Opened();
            var panel = Assert.IsType<ArenaPanel>(runs.Panel);
            Assert.Empty(panel.HistoryList.Items);
            Assert.Contains("Exit the dungeon", panel.StatusText.Text);
            Assert.Equal(3, panel.SplitList.Items.Count);
            Deliver(LiveFeedPayloads.Location(id, "bellroot_a4", at));
            runs.Opened();
            Assert.Equal("0:33.00", panel.BestText.Text);
            Assert.Equal(4, panel.SplitList.Items.Count);
            Deliver(LiveFeedPayloads.Location(id, "shikaakwa_b3", at));
            Assert.Equal(QuestMarkerKind.Return, quests.GetMarker(id)!.Kind);
            runs.SelectAccount(second.Id, "Scout");
            quests.SelectAccount(second.Id);
            Deliver(LiveFeedPayloads.Location(second.Id, "shikaakwa_b3", at));
            Assert.Null(quests.GetMarker(second.Id));
            Assert.Empty(panel.HistoryList.Items);
            quests.SetEnabled(false);
            Assert.Null(quests.GetMarker(id));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    });
}
