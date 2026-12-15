using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Data;
using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Models;
using FourFoldAccountManager.Core.Plugins;
using FourFoldAccountManager.Core.Quests;
using FourFoldAccountManager.Desktop.Views;

namespace FourFoldAccountManager.Desktop.Plugins;

public partial class QuestPlugin : UserControl, IFourFoldPlugin, IDisposable
{
    private readonly QuestStore _store;
    private readonly QuestTracker _tracker;
    private readonly Dictionary<Guid, QuestOverlayCardData> _cards = [];
    private sealed record Choice(Quest Quest, string Status, string Group);
    private (QuestJournal? Journal, string? Region, Quest? Outside)? _listed;
    private Guid? _accountId;
    private bool _enabled;
    private bool _updating;
    private bool _live;

    public QuestPlugin(LocalDataPaths paths)
    {
        InitializeComponent();
        _store = new QuestStore(paths);
        _tracker = new QuestTracker(_store);
        _tracker.Changed += Update;
        RegionPicker.ItemsSource = QuestCatalog.All.Select(q => q.StartingRegion)
            .Distinct().Order().Prepend("All regions").ToArray();
        RegionPicker.SelectedIndex = 0;
        RegionPicker.SelectionChanged += (_, _) => Render();
        Render();
    }

    public PluginDescriptor Descriptor => BuiltInPlugins.Quests;
    public FrameworkElement Panel => this;
    public FrameworkElement? SettingsPage => null;
    public event Action<Guid>? MarkerChanged;
    public event Action<Guid>? AccountSelectionRequested;

    public void Opened() => Render();
    public void Dispose() => _store.Dispose();

    public void SetEnabled(bool enabled)
    {
        if (enabled == _enabled) return;
        _enabled = enabled;
        _cards.Clear();
        if (!enabled) _tracker.Clear();
        Render();
    }

    public void SetAccounts(IEnumerable<AccountProfile> accounts)
    {
        _updating = true;
        AccountPicker.ItemsSource = accounts;
        AccountPicker.SelectedValue = _accountId;
        _updating = false;
    }

    public void SelectAccount(Guid? accountId)
    {
        if (_accountId == accountId) return;
        _accountId = accountId;
        Render();
    }

    public void RemoveAccount(Guid id)
    {
        _tracker.Forget(id);
        _store.RemoveAccount(id);
        _cards.Remove(id);
        if (_accountId == id) SelectAccount(null);
        MarkerChanged?.Invoke(id);
    }

    public void OnLiveEvent(object data)
    {
        if (data is LiveStatus status)
        {
            _live = status.State == "active";
            _cards.Clear();
            Render();
        }
        if (_enabled) _tracker.Observe(data);
    }

    public QuestMarker? GetMarker(Guid accountId) => _enabled ? _tracker.Marker(accountId) : null;

    // Other overlays refresh several times a second. Only plan a new route when
    // this account's quest, progress or location changes.
    public QuestOverlayCardData GetCard(Guid id, string label)
    {
        if (_cards.TryGetValue(id, out var card) && card.AccountLabel == label) return card;
        var route = _tracker.Route(id);
        return _cards[id] = QuestOverlayCardData.Create(label, route, HintFor(id, route));
    }

    public void ApplyJournal(Guid accountId, QuestJournal journal)
    {
        if (_enabled) _tracker.ApplyJournal(accountId, journal);
    }

    private void Update(Guid id)
    {
        _cards.Remove(id);
        MarkerChanged?.Invoke(id);
        if (id == _accountId) Render();
    }

    private void AccountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && AccountPicker.SelectedItem is AccountProfile account)
            AccountSelectionRequested?.Invoke(account.Id);
    }

    private void QuestChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && _accountId is { } id && QuestPicker.SelectedValue is Quest quest)
            _tracker.Select(id, quest);
    }

    private void FollowChanged(object sender, RoutedEventArgs e)
    {
        if (_accountId is { } id)
            _tracker.Select(id, _store.Active(id), followLatest: FollowLatest.IsChecked == true);
    }

    private void ManualChanged(object sender, RoutedEventArgs e)
    {
        if (_accountId is { } id)
            _tracker.Select(id, _store.Active(id), manual: ManualSteps.IsChecked == true);
    }

    private void Back(object sender, RoutedEventArgs e) => Move(back: true);
    private void Advance(object sender, RoutedEventArgs e) => Move(back: false);

    private void Move(bool back)
    {
        if (_accountId is not { } id || _tracker.Synced(id) || _store.Active(id) is not { } quest) return;
        var progress = _store.Get(id, quest);
        var next = back ? progress.Back() :
            progress.Step == quest.Steps.Length ? new QuestProgress() : progress.Next(quest);
        _store.Track(id, quest, next);
        Update(id);
    }

    private void Stop(object sender, RoutedEventArgs e)
    {
        if (_accountId is not { } id) return;
        _tracker.Select(id, null);
    }

    private void ListQuests(QuestJournal? journal, Quest? tracked)
    {
        var region = RegionPicker.SelectedIndex > 0 ? (string)RegionPicker.SelectedItem : null;
        var outside = region is not null && tracked?.StartingRegion != region ? tracked : null;
        if (_listed == (journal, region, outside)) return;
        _listed = (journal, region, outside);

        // Group order follows first appearance. Put active quests first in journal
        // order, then sort the rest by region and title. Headers aren't selectable.
        var active = journal?.ActiveIds ?? [];
        var choices = active.Select(QuestCatalog.Find).OfType<Quest>()
            .Concat(QuestCatalog.All.Where(q => !active.Contains(q.Id))
                .OrderBy(q => q.StartingRegion).ThenBy(q => q.Name))
            .Where(q => region is null || q.StartingRegion == region);
        if (outside is not null) choices = choices.Prepend(outside);
        var items = choices.Select(q => new Choice(q, journal?.Entries.GetValueOrDefault(q.Id)?.Status switch
        {
            QuestStatus.InProgress => "Active · ",
            QuestStatus.Ready => "Ready · ",
            QuestStatus.Completed => "✓ ",
            _ => ""
        }, q == outside ? $"Tracking · {q.StartingRegion}" : q.StartingRegion)).ToArray();
        var view = new ListCollectionView(items);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Choice.Group)));
        QuestPicker.ItemsSource = view;
    }

    private void Render()
    {
        var id = _accountId.GetValueOrDefault();
        var quest = _store.Active(id);
        var journal = _tracker.Journal(id);
        _updating = true;
        AccountPicker.SelectedValue = _accountId;
        FollowLatest.IsEnabled = _accountId.HasValue;
        FollowLatest.IsChecked = _store.FollowsLatest(id);
        ManualSteps.IsChecked = _store.Manual(id);
        StepControls.Visibility = _tracker.Synced(id) ? Visibility.Collapsed : Visibility.Visible;
        RegionPicker.IsEnabled = _accountId.HasValue;
        ListQuests(journal, quest);
        QuestPicker.IsEnabled = _accountId.HasValue;
        QuestPicker.SelectedValue = quest;
        _updating = false;

        Warning.Visibility = _store.StorageError ? Visibility.Visible : Visibility.Collapsed;
        FeedText.Text = !_live ? "Enable the live game feed in Settings for markers and quest updates."
            : _store.Manual(id) ? "Confirm conversations here. Battle wins still count automatically."
            : journal is null ? "Waiting for the game journal. You can update steps here until it arrives."
            : _store.FollowsLatest(id) ? "Following the latest quest. Choose a quest to pin it."
            : quest is null ? "Tracking paused." : "Pinned to this quest. Steps follow the game journal.";
        Guide.Visibility = quest is null ? Visibility.Collapsed : Visibility.Visible;
        EmptyText.Visibility = quest is null ? Visibility.Visible : Visibility.Collapsed;
        if (quest is null)
        {
            EmptyText.Text = _accountId is null ? "Select an account to begin."
                : !_store.FollowsLatest(id) ? "Choose a quest or turn on Follow latest activity to resume."
                : "Start a quest in game or choose one here to see its route.";
            return;
        }

        var progress = _store.Get(id, quest);
        var current = quest.Steps.ElementAtOrDefault(progress.Step);
        var route = _tracker.Route(id);
        var unlocking = route != null && route.Current != quest;
        var goalProgress = unlocking && current is { Required: > 1 }
            ? $"\n{quest.Name} · {progress.Count} of {current.Required}" : "";
        UnlockPath.Visibility = unlocking ? Visibility.Visible : Visibility.Collapsed;
        UnlockPath.Text = unlocking ? "Unlock order\n" + route!.Chain : "";
        if (unlocking)
        {
            quest = route!.Current;
            progress = route.Progress;
            current = route.Step;
        }
        var complete = current is null;
        StepNumber.Text = complete ? "COMPLETE" : $"STEP {progress.Step + 1} OF {quest.Steps.Length}";
        Objective.Text = current?.Label ?? quest.Name;
        var marker = route?.Marker;
        var destination = marker?.Destination ?? current?.Destination;
        Destination.Text = current switch
        {
            null => "All steps marked complete.",
            { Clear: true } => $"{progress.Count} of {current.Required} battles won",
            { Required: > 1 } => $"{progress.Count} of {current.Required} defeated\n{destination}",
            _ => destination
        };
        Destination.Text += goalProgress;
        Hint.Text = HintFor(id, route);
        Hint.Visibility = string.IsNullOrEmpty(Hint.Text) ? Visibility.Collapsed : Visibility.Visible;
        BackButton.IsEnabled = progress.Step > 0;
        AdvanceButton.Content = complete ? "Restart" : progress.Step == 0 ? "Accepted" :
            progress.Step == quest.Steps.Length - 1 ? "Turned in" : "Next step";
        Checklist.ItemsSource = quest.Steps.Select((step, i) => new
        {
            Symbol = progress.Done(i) ? "✓" : i == progress.Step ? "›" : "○",
            step.Label,
            Color = (Brush)FindResource(progress.Done(i) ? "Brush.AccentGreen" :
                i == progress.Step ? "Brush.AccentGold" : "Brush.TextMuted")
        }).ToArray();
        Rewards.Text = quest.Rewards;
        Requires.Text = quest.Requires.Length == 0 ? "" : "Requires " + string.Join(", ",
            quest.Requires.Select(key => QuestCatalog.Find(key)?.Name ?? key.Replace('-', ' ')));
    }

    private string HintFor(Guid id, QuestRoute? route)
    {
        if (route?.Step is not { } step || !_live) return "";
        if (route.Problem is { } problem) return problem;
        var marker = route.Marker;
        if (_tracker.Scene(id) is not { } scene) return "Waiting for a map change.";
        if (marker is not null)
            return marker.Kind switch
            {
                QuestMarkerKind.Portal => "Take the portal to " + marker.Label + ".",
                QuestMarkerKind.Dungeon => "Enter the marked portal.",
                _ => "Speak to " + marker.Label + " at the marker."
            };
        if (LiveFeedRules.IsBattleScene(scene)) return "In battle";
        if (step.Areas is not null && step.Areas.Contains(FightCatalog.Find(scene)?.Id))
            return step.Battles is null && !step.Clear ? "Speak to the NPC inside." : "Continue fighting here.";
        return "No recorded route from here. Follow the objective manually.";
    }
}
