using System.Windows.Input;
using System.Windows.Threading;
using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Models;
using FourFoldAccountManager.Core.Plugins;
using FourFoldAccountManager.Desktop.Plugins.Web;
using FourFoldAccountManager.Desktop.Services.LiveFeed;

namespace FourFoldAccountManager.Desktop;

// The live game feed: built once, switched on or off from Settings, read by plugins.
public partial class MainWindow
{
    private LiveGameFeed _liveFeed = null!;
    private DispatcherTimer? _liveRedraw;
    private readonly FightProgressTracker _fightProgress = new();
    private bool _runsEnabled;
    private bool _questsEnabled;
    private (Guid? Id, string? ClassName) _arenaSelection;

    // Starts off; MainWindow_Loaded switches it to the saved setting. Panels created before then are remembered and
    // tapped when it switches on.
    private void InitializeLiveFeed()
    {
        _liveFeed = new LiveGameFeed(
            _browserSessions, _xpTracker, PostLiveEvent, Dispatcher,
            TimeProvider.System);
        _liveFeed.QuestJournalChanged += (accountId, journal) =>
        {
            if (!_shutdownStarted && _questsEnabled) _plugins.Quests.ApplyJournal(accountId, journal);
        };
        // A live XP/hr falls while the account idles; redraw the panel and cards so it shows, not only at each poll.
        _liveRedraw = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
        {
            // Rebuilding the rows under a press would lose the click or close its menu; the next tick catches up.
            if (!_shutdownStarted && _xpTracker.HasLiveAccount &&
                Mouse.LeftButton != MouseButtonState.Pressed && Mouse.RightButton != MouseButtonState.Pressed)
            {
                RefreshTrackerRows();
            }
        }, Dispatcher);
    }

    private void SelectArenaAccount(AccountProfile? account)
    {
        var className = account is null ? null : _xpTracker.GetLatestSnapshot(account.Id)?.ActiveClassName;
        var selection = (account?.Id, className);
        if (_arenaSelection == selection) return;
        _arenaSelection = selection;
        _plugins.Arena.SelectAccount(account?.Id, className);
    }

    private void ApplyGuideSettings()
    {
        Apply(BuiltInPlugins.ArenaId, ref _runsEnabled, _plugins.Arena.SetEnabled, _plugins.Arena.OnLiveEvent);
        Apply(BuiltInPlugins.QuestsId, ref _questsEnabled, _plugins.Quests.SetEnabled, _plugins.Quests.OnLiveEvent);

        void Apply(string id, ref bool active, Action<bool> setEnabled, Action<object> deliver)
        {
            var enabled = PluginLayoutPolicy.IsEnabled(_panelSettings, id);
            var starting = enabled && !active;
            active = enabled;
            setEnabled(enabled);
            if (!starting) return;
            deliver(_liveFeed.GetStatus());
            foreach (var accountId in _openAccountIds)
            {
                if (_liveFeed.GetLocation(accountId) is { } location)
                    deliver(location);
                if (id == BuiltInPlugins.QuestsId && _liveFeed.GetQuestJournal(accountId) is { } journal)
                    _plugins.Quests.ApplyJournal(accountId, journal);
            }
        }
    }

    // LiveGameFeed dispatches these on the UI thread, after posting the XP change for a win.
    private void PostLiveEvent(string name, object? data)
    {
        if (_shutdownStarted) return;
        _communityPlugins.PostEvent(name, data);
        if (data is null or LiveSkillResult) return;
        _fightProgress.Observe(data);
        if (_runsEnabled) _plugins.Arena.OnLiveEvent(data);
        if (_questsEnabled) _plugins.Quests.OnLiveEvent(data);
        if (data is LiveLocation or LiveBattleResult or LiveStatus or LiveDisconnect or LiveSession)
            QueuePluginCardRefresh();
    }

    private void EndGuideSession(Guid accountId)
    {
        if (_shutdownStarted) return;
        // Closing a view can remove the feed tap before a socket-close event arrives.
        _fightProgress.Reset(accountId);
        var end = LiveFeedPayloads.Disconnected(accountId, DateTimeOffset.UtcNow);
        if (_runsEnabled) _plugins.Arena.OnLiveEvent(end);
        if (_questsEnabled) _plugins.Quests.OnLiveEvent(end);
    }

    private void RefreshQuestMarker(Guid accountId)
    {
        foreach (var slot in _slotCards)
            if (AccountIdFor(slot.SlotIndex) == accountId)
                slot.Guide.Show(slot.View, _questsEnabled ? _plugins.Quests.GetMarker(accountId) : null);
    }

    // One line for Settings: the state, then the counts the feed must earn before the XP tracker relies on it.
    private string LiveFeedSummary()
    {
        var status = _liveFeed.GetStatus();
        var counters = _liveFeed.GetCounters();
        var state = status.State switch
        {
            "active" => "Active",
            "off" => "Off",
            _ => $"Unavailable: {status.Reason}"
        };
        return $"{state} · {counters.Frames:N0} frames · {counters.Recognized:N0} events · " +
               $"{counters.Dropped:N0} dropped · {counters.Failures:N0} errors · XP checks: " +
               $"{counters.Matched:N0} matched, {counters.Mismatched:N0} mismatched, {counters.Skipped:N0} skipped";
    }

    LiveLocation? IPluginHostData.GetLocation(Guid accountId) => _liveFeed.GetLocation(accountId);

    LiveStatus IPluginHostData.GetLiveStatus() => _liveFeed.GetStatus();
}
