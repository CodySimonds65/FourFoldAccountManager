using System.IO;
using System.Windows;
using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Data;
using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Models;
using FourFoldAccountManager.Core.Panel;
using FourFoldAccountManager.Desktop.Plugins;
using FourFoldAccountManager.Desktop.Views;
using Xunit;

namespace FourFoldAccountManager.Desktop.Tests.Plugins;

public sealed class ArenaSelectionTests
{
    [Theory]
    [InlineData("coldwoods_arena", "coldwoods_arena", 1)]
    [InlineData("coldwoods_arena", "coldwoods_arena", 21)]
    [InlineData("bellroot_a4_dungeon_01", "bellroot_a4", 1)]
    public void MissedBattleShowsExitTimeWithoutSavingAPersonalBest(string areaId, string exit, int missed) => WpfTestHost.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory("fourfold-missed-");
        try
        {
            using var runs = new ArenaPlugin(new LocalDataPaths(folder.FullName));
            var account = AccountProfile.Create("Runner");
            var id = account.Id;
            runs.SetAccounts([account]);
            runs.SetEnabled(true);
            runs.SelectAccount(id, "Scout");
            runs.OnLiveEvent(new LiveStatus("active", null));
            var start = DateTimeOffset.UtcNow.AddMinutes(-1);
            var area = FightCatalog.Find(areaId)!;
            var panel = Assert.IsType<ArenaPanel>(runs.Panel);
            for (var i = 0; i < area.Encounters.Count; i++)
            {
                if (i == missed) continue;
                var at = start.AddSeconds(2 * i);
                runs.OnLiveEvent(LiveFeedPayloads.Location(id, area.Encounters[i].Id, at));
                runs.OnLiveEvent(new LiveBattleStarted(id, 2, at));
                runs.OnLiveEvent(new LiveBattleResult(id, 1, 5, 10, false, 2, "Scout", null,
                    new StatGains(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), at.AddSeconds(1)));
                if (area.IsArena && i == 3)
                {
                    runs.Opened();
                    Assert.Contains("Floor 2", panel.ProgressText.Text);
                }
            }

            runs.OnLiveEvent(LiveFeedPayloads.Location(id, exit, start.AddSeconds(50)));
            runs.Opened();
            Assert.Equal("0:50.00", panel.ClockText.Text);
            Assert.Contains($"{area.Encounters.Count - 1} / {area.Encounters.Count} wins", panel.ProgressText.Text);
            Assert.Empty(panel.HistoryList.Items);
            Assert.True(panel.PartyPicker.IsEnabled);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    });

    [Fact]
    public void ArenaClockKeepsRunningOnTheLastFloorUntilTheLobbyLoads() => WpfTestHost.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory("fourfold-arena-exit-");
        try
        {
            using var runs = new ArenaPlugin(new LocalDataPaths(folder.FullName));
            var account = AccountProfile.Create("Runner");
            var id = account.Id;
            runs.SetAccounts([account]);
            runs.SetEnabled(true);
            runs.SelectAccount(id, "Scout");
            runs.OnLiveEvent(new LiveStatus("active", null));
            var at = DateTimeOffset.UtcNow.AddMinutes(-1);
            var arena = FightCatalog.Find("coldwoods_arena")!;
            foreach (var fight in arena.Encounters)
            {
                runs.OnLiveEvent(LiveFeedPayloads.Location(id, fight.Id, at));
                runs.OnLiveEvent(new LiveBattleStarted(id, 2, at));
                at = at.AddSeconds(1);
                runs.OnLiveEvent(new LiveBattleResult(id, 1, 5, 10, false, 2, "Scout", null,
                    new StatGains(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), at));
                at = at.AddSeconds(1);
            }
            runs.OnLiveEvent(LiveFeedPayloads.Location(id, arena.Id + "_dungeon", at));
            runs.Opened();
            var panel = Assert.IsType<ArenaPanel>(runs.Panel);
            Assert.Contains("arena entrance portal", panel.StatusText.Text);
            Assert.Empty(panel.HistoryList.Items);
            Assert.False(panel.PartyPicker.IsEnabled);
            runs.OnLiveEvent(LiveFeedPayloads.Location(id, arena.Id, at.AddSeconds(6)));
            runs.Opened();
            Assert.Equal("0:50.00", panel.BestText.Text);
            Assert.True(panel.PartyPicker.IsEnabled);
            Assert.Equal(9, panel.SplitList.Items.Count);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    });

    [Fact]
    public void TabAndGridChangesFollowTheGameWithoutRestartingEitherTimer() => WpfTestHost.Run(() =>
    {
        var folder = Directory.CreateTempSubdirectory("fourfold-run-selection-");
        try
        {
            using var runs = new ArenaPlugin(new LocalDataPaths(folder.FullName));
            var first = AccountProfile.Create("First");
            var second = AccountProfile.Create("Second");
            var panel = Assert.IsType<ArenaPanel>(runs.Panel);
            runs.SetAccounts([first, second]);
            runs.ClassFor = id => id == first.Id ? "Scout" : "Charmer";
            var pickerRequests = 0;
            runs.AccountSelectionRequested += _ => pickerRequests++;
            runs.SetEnabled(true);
            runs.OnLiveEvent(new LiveStatus("active", null));
            var at = DateTimeOffset.UtcNow.AddMinutes(-1);
            void Win(Guid id, string scene, int start, int end, int xp)
            {
                runs.OnLiveEvent(LiveFeedPayloads.Location(id, scene, at.AddSeconds(start)));
                runs.OnLiveEvent(new LiveBattleStarted(id, 2, at.AddSeconds(start)));
                runs.OnLiveEvent(new LiveBattleResult(id, xp, 5, 10, false, 2, runs.ClassFor(id), null,
                    new StatGains(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), at.AddSeconds(end)));
            }

            var tabs = PanelTabPolicy.Add(PanelTabPolicy.Add(
                PanelSettings.Default with { Layout = PanelLayout.Tabs }, first.Id), second.Id);
            runs.FollowGame(tabs, first.Id);
            panel.PartyPicker.SelectedItem = 2;
            Win(first.Id, "bellroot_a4_battle_01", 0, 10, 11);
            Win(second.Id, "bleakwoods_d4_battle_01", 3, 12, 22);
            runs.Opened();
            Assert.Equal(second.Id, panel.AccountPicker.SelectedValue);
            Assert.Equal("1 / 2 wins", panel.ProgressText.Text);
            Assert.Equal("Charmer · 2P", panel.CategoryText.Text);

            tabs = PanelTabPolicy.Step(tabs, -1);
            runs.FollowGame(tabs, second.Id);
            Assert.Equal(first.Id, panel.AccountPicker.SelectedValue);
            Assert.Equal("1 / 3 wins", panel.ProgressText.Text);
            Assert.Contains("11 XP", panel.RewardText.Text);
            Assert.Equal("Scout · 1P", panel.CategoryText.Text);
            Win(second.Id, "bleakwoods_d4_battle_02", 15, 23, 33);
            runs.RefreshClass();
            Assert.Equal(first.Id, panel.AccountPicker.SelectedValue);
            Assert.Equal(Visibility.Visible, panel.CancelButton.Visibility);

            runs.FollowGame(PanelTabPolicy.Close(tabs, 0), first.Id);
            Assert.Equal(second.Id, panel.AccountPicker.SelectedValue);
            Assert.Empty(panel.HistoryList.Items);
            Assert.Equal("Exit · 2 / 2 wins", panel.ProgressText.Text);
            runs.OnLiveEvent(LiveFeedPayloads.Location(second.Id, "bleakwoods_d4", at.AddSeconds(27)));
            runs.Opened();
            Assert.Equal("0:24.00", panel.BestText.Text);
            Assert.Equal(3, panel.SplitList.Items.Count);
            Assert.Contains("55 XP", panel.RewardText.Text);
            runs.FollowGame(PanelSettings.Default, first.Id);
            Win(first.Id, "bellroot_a4_battle_02", 25, 30, 10);
            Win(first.Id, "bellroot_a4_battle_03", 32, 40, 20);
            runs.Opened();
            Assert.Equal(first.Id, panel.AccountPicker.SelectedValue);
            Assert.Empty(panel.HistoryList.Items);
            runs.OnLiveEvent(LiveFeedPayloads.Location(first.Id, "bellroot_a4", at.AddSeconds(45)));
            runs.Opened();
            Assert.Equal("0:45.00", panel.BestText.Text);
            Assert.Equal(4, panel.SplitList.Items.Count);
            Assert.Equal(0, pickerRequests);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    });
}
