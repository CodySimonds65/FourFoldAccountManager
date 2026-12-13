using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Models;
using FourFoldAccountManager.Core.Tracking;
using FourFoldAccountManager.Desktop.Views;
using Xunit;

namespace FourFoldAccountManager.Desktop.Tests.Views;

public sealed class ExperienceCalculatorTargetTests
{
    [Fact]
    public void LiveCountdownFollowsTheSelectedAccountAndPreservesTheTargetAsXpChanges() => WpfTestHost.Run(() =>
    {
        var (panel, first, second) = CreatePanel();
        var saves = new List<(Guid, FightOptions)>();
        panel.FightOptionsChanged += (id, options) => saves.Add((id, options));
        var area = FightCatalog.Find("bellroot_a4_dungeon_01")!;
        panel.SetSnapshot(first, Snapshot(), progress: new FightProgress(area, 0, null));
        Assert.Equal("3 fights left", panel.FightCount.Text);
        Assert.Equal("to level 3", panel.TargetHint.Text);
        panel.UpdateProgress(second.Id, Snapshot(), null);
        Assert.Equal(area.Name, panel.FightTitle.Text);

        panel.TargetLevelBox.Text = "3";
        panel.UpdateProgress(first.Id, Snapshot(13), new FightProgress(area, 1, 12));
        Assert.Equal("2 fights left", panel.FightCount.Text);
        Assert.Contains("~24s", panel.FightNote.Text);
        Assert.Equal("3", panel.TargetLevelBox.Text);
        Assert.Empty(saves);

        panel.AreaPicker.SelectedValue = "coldwoods_arena";
        panel.PartyPicker.SelectedItem = 2;
        Assert.Equal((first.Id, new FightOptions("coldwoods_arena", 2)), saves.Last());
        Assert.Equal("1 fight left", panel.FightCount.Text);
        panel.SetSnapshot(second, Snapshot());
        Assert.Equal(2, saves.Count);
        Assert.Equal("", panel.AreaPicker.SelectedValue);
        Assert.Equal(1, panel.PartyPicker.SelectedItem);
        Assert.Empty(panel.FightCount.Text);
    });

    [Fact]
    public void ComparisonUsesEveryAreaAndRespectsThePartyAndDoubleXpChoices() => WpfTestHost.Run(() =>
    {
        var (panel, first, _) = CreatePanel();
        panel.SetSnapshot(first, Snapshot(), options: new FightOptions(null, 2, true));
        panel.CompareAreas.IsExpanded = true;
        var rows = panel.ComparisonList.Items.Cast<FightCountdown>().ToArray();
        Assert.Equal(FightCatalog.Areas.Count, rows.Length);
        Assert.Equal(rows.OrderBy(row => row.Fights), rows);
        var cave = rows.Single(row => row.Area.Id == "bellroot_a4_dungeon_01");
        Assert.Equal(2, cave.Fights);
        panel.ComparisonList.SelectedItem = cave;
        Assert.Equal(cave.Area.Id, panel.AreaPicker.SelectedValue);
        Assert.Equal("2 fights left", panel.FightCount.Text);
        panel.ClearSnapshot("Closed");
        Assert.Empty(panel.FightCount.Text);
    });

    [Fact]
    public void InvalidTextKeepsTheSavedTargetAndClearingRemovesIt() => WpfTestHost.Run(() =>
    {
        var (panel, first, _) = CreatePanel();
        var saves = new List<(Guid, long?)>();
        panel.TargetLevelChanged += (accountId, level) => saves.Add((accountId, level));
        panel.SetSnapshot(first, Snapshot(), savedTargetLevel: 3);

        panel.TargetLevelBox.Text = "abc";
        panel.FlushPendingTargetSave();
        Assert.Empty(saves);

        panel.TargetLevelBox.Text = string.Empty;
        panel.FlushPendingTargetSave();
        Assert.Equal([(first.Id, (long?)null)], saves);
    });

    [Fact]
    public void SwitchingAccountsSavesThePendingTargetForThePreviousAccount() => WpfTestHost.Run(() =>
    {
        var (panel, first, second) = CreatePanel();
        var saves = new List<(Guid, long?)>();
        panel.TargetLevelChanged += (accountId, level) => saves.Add((accountId, level));
        panel.SetSnapshot(first, Snapshot());

        panel.TargetLevelBox.Text = "7";
        panel.SetSnapshot(second, Snapshot(), savedTargetLevel: 4);

        Assert.Equal([(first.Id, (long?)7)], saves);
        Assert.Equal("4", panel.TargetLevelBox.Text);
    });

    [Fact]
    public void TypingAboveTheCapSchedulesNoSave() => WpfTestHost.Run(() =>
    {
        var (panel, first, _) = CreatePanel();
        var saves = new List<(Guid, long?)>();
        panel.TargetLevelChanged += (accountId, level) => saves.Add((accountId, level));
        panel.SetSnapshot(first, Snapshot());

        panel.TargetLevelBox.Text = "10000";
        panel.FlushPendingTargetSave();

        Assert.Empty(saves);
    });

    private static (ExperienceCalculatorPanel Panel, AccountProfile First, AccountProfile Second) CreatePanel()
    {
        var panel = new ExperienceCalculatorPanel();
        var first = AccountProfile.Create("First");
        var second = AccountProfile.Create("Second");
        panel.SetAccounts([first, second]);
        return (panel, first, second);
    }

    private static PlayerProgressSnapshot Snapshot(long currentXp = 5) =>
        new("Alice", "Warrior", new Dictionary<string, ClassProfileSnapshot>
        {
            ["Warrior"] = new(2, currentXp, 30, null) { ClassName = "Warrior" }
        }, []);
}
