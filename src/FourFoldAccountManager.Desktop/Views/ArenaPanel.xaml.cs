using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Models;
using FourFoldAccountManager.Core.Timing;

namespace FourFoldAccountManager.Desktop.Views;

public partial class ArenaPanel : UserControl
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private DateTimeOffset? _start;
    private bool _updating;

    public ArenaPanel()
    {
        InitializeComponent();
        PartyPicker.ItemsSource = Enumerable.Range(1, 10);
        AccountPicker.SelectionChanged += (_, _) =>
        {
            if (!_updating && AccountPicker.SelectedValue is Guid id)
                AccountSelectionRequested?.Invoke(id);
        };
        PartyPicker.SelectionChanged += (_, _) =>
        {
            if (!_updating && PartyPicker.SelectedItem is int size) PartyChanged?.Invoke(size);
        };
        HistoryPicker.SelectionChanged += (_, _) =>
        {
            if (!_updating && HistoryPicker.SelectedItem is HistoryOption option)
                CategorySelected?.Invoke(option.Category);
        };
        CancelButton.Click += (_, _) => StopRequested?.Invoke();
        _clock.Tick += (_, _) => UpdateTime();
        IsVisibleChanged += (_, _) => _clock.IsEnabled = IsVisible && _start.HasValue;
    }

    internal void StopClock()
    {
        _clock.Stop();
        _start = null;
    }

    public event Action<Guid>? AccountSelectionRequested;
    public event Action<int>? PartyChanged;
    public event Action<ArenaCategory?>? CategorySelected;
    public event Action? StopRequested;

    public void SetAccounts(IEnumerable<AccountProfile> accounts, Guid? selected)
    {
        _updating = true;
        AccountPicker.ItemsSource = accounts;
        AccountPicker.SelectedValue = selected;
        _updating = false;
    }

    private static string Format(long ms) => TimerFormat.Format(TimeSpan.FromMilliseconds(ms));
    private static string Rewards(long xp, long silver) => $"{xp:N0} XP · {silver:N0} silver";
    private void UpdateTime()
    {
        if (_start is { } start) ClockText.Text = TimerFormat.Format(DateTimeOffset.UtcNow - start);
    }

    public void Show(Guid? account, int party, string? className, string status, bool storageError,
        ArenaRunTracker? tracker, FightArea? area, ArenaHistory? history, IEnumerable<ArenaCategory> categories,
        ArenaCategory? selected)
    {
        _start = tracker?.StartedAt;
        var running = _start.HasValue;
        _updating = true;
        AccountPicker.SelectedValue = account;
        PartyPicker.SelectedItem = party;
        PartyPicker.IsEnabled = account.HasValue && !running && selected is null;
        var options = categories.Select(key => new HistoryOption(key,
            $"{FightCatalog.Find(key.AreaId)?.Name} · {key.ClassName} · {key.PartySize}p" +
            (key.EndsAtExit ? "" : " · Final reward"))).ToList();
        options.Insert(0, new HistoryOption(null, "Follow current run"));
        HistoryPicker.ItemsSource = options;
        HistoryPicker.SelectedItem = options.FirstOrDefault(item => item.Category == selected) ?? options[0];
        HistoryPicker.IsEnabled = !running && options.Count > 1;
        _updating = false;

        AreaText.Text = area?.Name ?? "Ready to time";
        CategoryText.Text = string.IsNullOrWhiteSpace(className) ? "" : $"{className} · {party}P";
        CancelButton.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        var last = history?.Recent[0];
        var partial = selected is null ? tracker?.LastPartial : null;
        ClockText.Text = last is null ? "0:00.00" : Format(last.Total);
        _clock.IsEnabled = running && IsVisible;
        UpdateTime();
        if (running && area is not null && tracker is not null)
        {
            var floor = tracker.AwaitingExit ? "Exit · " :
                area.IsArena ? $"Floor {tracker.NextFloor} · " : "";
            ProgressText.Text = $"{floor}{tracker.Wins} / {area.Encounters.Count} wins";
            RewardText.Text = Rewards(tracker.Xp, tracker.Silver);
        }
        else if (partial is not null)
        {
            ClockText.Text = TimerFormat.Format(partial.Elapsed);
            ProgressText.Text = $"Incomplete · {partial.Wins} / {partial.Area.Encounters.Count} wins";
            RewardText.Text = Rewards(partial.Xp, partial.Silver);
        }
        else
        {
            ProgressText.Text = last is null ? "Waiting for a full run" :
                last.Total == history!.PersonalBest.Total ? "Last run · Personal best" : "Last run";
            RewardText.Text = last is null ? "" : Rewards(last.Xp, last.Silver);
        }
        StatusText.Text = status;
        StorageWarning.Visibility = storageError ? Visibility.Visible : Visibility.Collapsed;
        BestText.Text = history is null ? "—" : Format(history.PersonalBest.Total);
        IdealText.Text = history is null ? "—" : Format(history.BestSegments.Sum());
        var showProjection = running && tracker?.Missed == 0 && history is not null;
        ProjectionText.Visibility = showProjection ? Visibility.Visible : Visibility.Collapsed;
        if (showProjection)
            ProjectionText.Text = $"Projected finish   {Format(history!.ProjectedFinish(tracker!.Splits))}";

        var savedSplits = partial is null ? last?.Splits : null;
        RenderSplits(area, running ? tracker!.Splits : savedSplits ?? [], history);
        HistoryNote.Text = history is null ? "Complete a run to record your first time." :
            history.Recent.Length == 1 ? "Most recent clear" : $"Last {history.Recent.Length} clears";
        HistoryList.ItemsSource = history?.Recent.Select(run => new
        {
            When = run.FinishedAt.ToLocalTime().ToString("MMM d, HH:mm"),
            Total = Format(run.Total),
            Rewards = Rewards(run.Xp, run.Silver)
        });
    }

    private void RenderSplits(FightArea? area, IReadOnlyList<long> splits, ArenaHistory? history)
    {
        SplitPanel.Visibility = splits.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (area is null || splits.Count == 0) return;
        StageTitle.Text = area.IsArena ? "Floor" : "Fight";
        var stages = ArenaHistory.Stages(area);
        SplitList.ItemsSource = splits.Select((split, index) =>
        {
            var delta = split - history?.PersonalBest.Splits[index];
            var brush = delta switch { < 0 => "Brush.AccentGreen", > 0 => "Brush.Danger", _ => "Brush.TextMuted" };
            return new
            {
                Stage = index == stages.Length ? "Exit" : stages[index].ToString(),
                Split = Format(split),
                Delta = delta is null ? "—" : (delta < 0 ? "−" : "+") + Format(Math.Abs(delta.Value)),
                Color = (Brush)FindResource(brush),
                Best = history is null ? "—" : Format(history.BestSegments[index])
            };
        }).ToArray();
        SplitScroll.ScrollToEnd();
    }

    private sealed record HistoryOption(ArenaCategory? Category, string Label);
}
