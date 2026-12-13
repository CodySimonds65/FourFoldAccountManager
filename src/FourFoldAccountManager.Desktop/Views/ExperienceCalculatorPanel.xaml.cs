using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Models;
using FourFoldAccountManager.Core.Tracking;

namespace FourFoldAccountManager.Desktop.Views;

public sealed record ExperienceTransitionRow(string LevelText, string XpText);

public partial class ExperienceCalculatorPanel : UserControl
{
    private sealed record AreaChoice(string Id, string Name);
    private FightOptions _options = new();
    private FightProgress? _progress;
    private bool _settingOptions;
    private ExperienceCalculatorState? _state;
    private Guid? _snapshotAccountId;
    private bool _updatingTarget;
    private bool _suppressAccountSelection;
    private readonly DispatcherTimer _targetSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private (Guid AccountId, long? TargetLevel)? _pendingTargetSave;

    public ExperienceCalculatorPanel()
    {
        InitializeComponent();
        AreaPicker.ItemsSource = FightCatalog.Areas.Select(area => new AreaChoice(area.Id, area.Name))
            .Prepend(new AreaChoice("", "Auto · current area")).ToArray();
        PartyPicker.ItemsSource = Enumerable.Range(1, FightCatalog.Areas.Max(area => area.MaxPlayers));
        SetOptions(new FightOptions());
        _targetSaveTimer.Tick += (_, _) => FlushPendingTargetSave();
    }

    public event EventHandler? RefreshRequested;
    public event Action<Guid>? AccountSelectionRequested;

    // Raised once typing pauses; a null level removes the account's saved target.
    public event Action<Guid, long?>? TargetLevelChanged;
    public event Action<Guid, FightOptions>? FightOptionsChanged;

    public void SetAccounts(IEnumerable<AccountProfile> accounts) => AccountPicker.ItemsSource = accounts;

    public void SetSelectedAccount(AccountProfile? account)
    {
        _suppressAccountSelection = true;
        try
        {
            AccountPicker.SelectedValue = account?.Id;
        }
        finally
        {
            _suppressAccountSelection = false;
        }
    }

    public void SetSnapshot(AccountProfile account, PlayerProgressSnapshot snapshot, long? savedTargetLevel = null,
        FightOptions? options = null, FightProgress? progress = null)
    {
        var sameAccount = _snapshotAccountId == account.Id;
        if (!sameAccount)
        {
            // Save what was typed for the previous account before its text is replaced.
            FlushPendingTargetSave();
            SetOptions(options ?? new FightOptions());
        }

        var targetText = sameAccount
            ? TargetLevelBox.Text
            : savedTargetLevel?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _snapshotAccountId = account.Id;
        _progress = progress;
        SetSelectedAccount(account);
        _state = ExperienceCalculatorState.FromSnapshot(snapshot);
        _updatingTarget = true;
        TargetLevelBox.Text = targetText;
        _updatingTarget = false;
        ApplyTarget();
    }

    public void UpdateProgress(Guid accountId, PlayerProgressSnapshot? snapshot, FightProgress? progress)
    {
        if (_snapshotAccountId != accountId) return;
        var moved = _progress != progress;
        _progress = progress;
        if (snapshot is not null && ExperienceCalculatorState.FromSnapshot(snapshot) is { Profile: { } profile } latest &&
            (_state?.Profile is not { } old || latest.ClassName != _state.ClassName || old.Level != profile.Level ||
             old.CurrentXp != profile.CurrentXp || old.NextLevelXp != profile.NextLevelXp))
        {
            _state = latest;
            ApplyTarget();
        }
        else if (moved)
        {
            RenderFights();
        }
    }

    public void ClearSnapshot(string status)
    {
        FlushPendingTargetSave();
        _snapshotAccountId = null;
        _state = null;
        ClassText.Text = string.Empty;
        RemainingText.Text = "—";
        CurrentAbsoluteText.Text = "—";
        TargetAbsoluteText.Text = "—";
        LevelsText.Text = "Levels remaining: —";
        StatusText.Text = status;
        TransitionsControl.ItemsSource = null;
        TargetHint.Text = "to target level";
        _progress = null;
        SetOptions(new FightOptions());
        RenderFights();
        _updatingTarget = true;
        TargetLevelBox.Text = string.Empty;
        _updatingTarget = false;
    }

    public void SetProfileStatus(string status) => StatusText.Text = status;

    private void AccountPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressAccountSelection && AccountPicker.SelectedItem is AccountProfile account)
        {
            AccountSelectionRequested?.Invoke(account.Id);
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke(this, EventArgs.Empty);

    private void Apply_Click(object sender, RoutedEventArgs e) => ApplyTarget();

    private void TargetLevelBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_updatingTarget)
        {
            ApplyTarget();
            ScheduleTargetSave();
        }
    }

    private void ApplyTarget()
    {
        if (_state?.Profile is null)
        {
            Render();
            return;
        }
        if (string.IsNullOrWhiteSpace(TargetLevelBox.Text))
        {
            _state = _state.WithTarget(_state.CurrentLevel + 1);
            Render();
            return;
        }
        if (!long.TryParse(TargetLevelBox.Text.Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out var targetLevel) || targetLevel <= 0)
        {
            _state = _state.WithoutTarget();
            Render();
            StatusText.Text = "Enter a positive target level.";
            return;
        }

        _state = _state.WithTarget(targetLevel);
        Render();
    }

    private void ScheduleTargetSave()
    {
        _targetSaveTimer.Stop();
        _pendingTargetSave = null;
        if (_snapshotAccountId is not { } accountId)
        {
            return;
        }

        var text = TargetLevelBox.Text.Trim();
        if (text.Length == 0)
        {
            _pendingTargetSave = (accountId, null);
        }
        else if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var level) &&
                 level > 0 && level <= XpCalculatorTargets.MaxTargetLevel)
        {
            _pendingTargetSave = (accountId, level);
        }
        else
        {
            // Invalid text never changes the saved target.
            return;
        }

        _targetSaveTimer.Start();
    }

    internal void FlushPendingTargetSave()
    {
        _targetSaveTimer.Stop();
        if (_pendingTargetSave is not { } pending)
        {
            return;
        }

        _pendingTargetSave = null;
        TargetLevelChanged?.Invoke(pending.AccountId, pending.TargetLevel);
    }

    private void Render()
    {
        if (_state is null)
        {
            return;
        }

        ClassText.Text = _state.ClassName is null ? "Active class unavailable" :
            $"{_state.ClassName} · Level {_state.CurrentLevel}";
        RemainingText.Text = TargetReached ? "0" : _state.RemainingXpText;
        CurrentAbsoluteText.Text = _state.CurrentAbsoluteXpText;
        TargetAbsoluteText.Text = _state.TargetAbsoluteXpText;
        LevelsText.Text = _state.IsValid
            ? $"Levels remaining: {_state.LevelsRemaining.ToString("N0", CultureInfo.CurrentCulture)}"
            : "Levels remaining: —";
        StatusText.Text = TargetReached ? "Target reached" : _state.Status;
        TargetHint.Text = _state.IsValid || TargetReached ? $"to level {_state.TargetLevel}" : "to target level";
        TransitionsControl.ItemsSource = _state.Projection?.Transitions.Select(transition =>
            new ExperienceTransitionRow($"Level {transition.FromLevel} → {transition.ToLevel}",
                transition.XpRequired.ToString("N0", CultureInfo.CurrentCulture) + " XP")).ToArray();
        RenderFights();
    }

    private bool TargetReached => _state is { Profile: not null, TargetLevel: > 0 } &&
                                  _state.TargetLevel <= _state.CurrentLevel;

    private void SetOptions(FightOptions options)
    {
        _settingOptions = true;
        _options = options;
        AreaPicker.SelectedValue = options.AreaId ?? "";
        PartyPicker.SelectedItem = options.Players;
        DoubleXp.IsChecked = options.DoubleXp;
        _settingOptions = false;
    }

    private void FightChoice_Changed(object sender, RoutedEventArgs e)
    {
        if (_settingOptions || _snapshotAccountId is not { } accountId ||
            AreaPicker.SelectedValue is not string id || PartyPicker.SelectedItem is not int count)
            return;

        _options = new FightOptions(id.Length == 0 ? null : id, count, DoubleXp.IsChecked == true);
        RenderFights();
        FightOptionsChanged?.Invoke(accountId, _options);
    }

    private void RenderFights()
    {
        FightPanel.IsEnabled = _state?.Profile is not null;
        var projection = _state?.Projection;
        CompareAreas.IsEnabled = projection is { IsValid: true } && projection.RemainingXp > 0;
        if (CompareAreas.IsExpanded) RenderComparison();
        if (projection is null || !projection.IsValid || projection.RemainingXp <= 0 ||
            FightCountdown.Calculate(projection, _options, _progress) is not { } plan)
        {
            FightTitle.Text = !FightPanel.IsEnabled ? "Waiting for profile…" :
                TargetReached ? "Target reached" :
                projection is null || !projection.IsValid ? "Choose a target level" : "Choose an arena or dungeon";
            FightCount.Text = FightDetail.Text = "";
            FightNote.Text = "Auto follows the live feed. Pick an area to plan from the entrance.";
            return;
        }

        FightTitle.Text = plan.Area.Name;
        FightCount.Text = $"{plan.Fights:N0} {(plan.Fights == 1 ? "fight" : "fights")} left";
        var destination = plan.Area.IsArena
            ? $"Floor {plan.Floor} · fight {plan.FightOnFloor}"
            : $"Fight {plan.FinalIndex + 1} of {plan.Area.Encounters.Count}";
        var runs = plan.CompletedRuns > 0 ? $" · {plan.CompletedRuns:N0} {(plan.CompletedRuns == 1 ? "clear" : "clears")}" : "";
        FightDetail.Text = $"{destination}{runs}";
        var start = _options.AreaId is null ? $"Live from fight {plan.StartIndex + 1}" : "From entrance";
        var eta = plan.SecondsRemaining is { } seconds ? $" · ~{FormatDuration(seconds)}" : "";
        FightNote.Text = $"{start}{eta}\n{plan.XpPerRun:N0} XP per run in catalog order";
    }

    private static string FormatDuration(double seconds)
    {
        var total = (long)Math.Ceiling(seconds);
        if (total < 60) return $"{total}s";
        if (total < 3600) return $"{total / 60}m {total % 60}s";
        return $"{total / 3600:N0}h {total % 3600 / 60}m";
    }

    private void CompareAreas_Expanded(object sender, RoutedEventArgs e) => RenderComparison();

    private void RenderComparison()
    {
        ComparisonList.ItemsSource = _state?.Projection is { IsValid: true } projection
            ? FightCatalog.Areas
                .Select(area => FightCountdown.Calculate(projection, _options with { AreaId = area.Id }))
                .OfType<FightCountdown>().OrderBy(plan => plan.Fights).ThenBy(plan => plan.Area.Name).ToArray()
            : null;
    }

    private void ComparisonList_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ComparisonList.SelectedItem is FightCountdown selected)
        {
            CompareAreas.IsExpanded = false;
            ComparisonList.SelectedIndex = -1;
            AreaPicker.SelectedValue = selected.Area.Id;
        }
    }
}
