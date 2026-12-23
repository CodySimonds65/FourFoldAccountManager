using System.Windows;
using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Data;
using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Models;
using FourFoldAccountManager.Core.Panel;
using FourFoldAccountManager.Core.Plugins;
using FourFoldAccountManager.Core.Timing;
using FourFoldAccountManager.Desktop.Views;

namespace FourFoldAccountManager.Desktop.Plugins;

public sealed class ArenaPlugin : IFourFoldPlugin, IDisposable
{
    private readonly ArenaPanel _view = new();
    private readonly ArenaStore _store;
    private readonly Dictionary<Guid, ArenaRunTracker> _timers = [];
    private Guid? _selected;
    private string? _className;
    private ArenaCategory? _browse;
    private bool _enabled;
    private LiveStatus _feed = new("off", null);

    public ArenaPlugin(LocalDataPaths paths)
    {
        _store = new ArenaStore(paths);
        _view.AccountSelectionRequested += id => AccountSelectionRequested?.Invoke(id);
        _view.PartyChanged += party =>
        {
            if (_selected is { } id && _timers.GetValueOrDefault(id)?.StartedAt is null)
                _store.SetPartySize(id, party);
            Render();
        };
        _view.CategorySelected += key =>
        {
            _browse = key;
            Render();
        };
        _view.StopRequested += () =>
        {
            if (_selected is { } id && _timers.TryGetValue(id, out var timer))
                timer.Cancel("Run discarded. Timing resumes on the next run.");
            Render();
        };
    }

    public PluginDescriptor Descriptor => BuiltInPlugins.Arena;
    public FrameworkElement Panel => _view;
    public FrameworkElement? SettingsPage => null;
    public event Action<Guid>? AccountSelectionRequested;
    public void Opened() => Render();
    public void SetAccounts(IEnumerable<AccountProfile> accounts) => _view.SetAccounts(accounts, _selected);

    internal Func<Guid, string?> ClassFor { get; set; } = _ => null;

    // The account list can point at a different profile from the game in front.
    internal void FollowGame(PanelSettings settings, Guid? fallback)
    {
        var id = settings.Layout == PanelLayout.Tabs
            ? PanelTabPolicy.AccountIdAt(settings, settings.ActiveTab) ?? fallback
            : fallback;
        if (id != _selected) SelectAccount(id, id is { } account ? ClassFor(account) : null);
    }

    internal void RefreshClass()
    {
        if (_selected is not { } id) return;
        var name = ClassFor(id);
        if (name is not null && name != _className) SelectAccount(id, name);
    }

    public void SelectAccount(Guid? accountId, string? className)
    {
        if (_selected != accountId) _browse = null;
        _selected = accountId;
        _className = className;
        Render();
    }

    public void RemoveAccount(Guid id)
    {
        _timers.Remove(id);
        _store.RemoveAccount(id);
        if (id == _selected) SelectAccount(null, null);
    }

    public void SetEnabled(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        if (!enabled) _timers.Clear();
        Render();
    }

    public void OnLiveEvent(object data)
    {
        if (!_enabled) return;
        Guid id;
        switch (data)
        {
            case LiveStatus status:
                _feed = status;
                if (status.State != "active") _timers.Clear();
                Render();
                return;
            case LiveSession session:
                id = session.AccountId;
                _timers.Remove(id);
                break;
            case LiveDisconnect disconnect:
                id = disconnect.AccountId;
                _timers.Remove(id);
                break;
            case LiveLocation location:
                id = location.AccountId;
                if (!_timers.TryGetValue(id, out var timer)) _timers[id] = timer = new ArenaRunTracker();
                if (timer.Move(location) is { } completed)
                {
                    var key = new ArenaCategory(id, completed.AreaId, completed.ClassName, _store.PartySize(id), EndsAtExit: true);
                    _store.Record(key, completed.Run);
                    if (id == _selected) _className = completed.ClassName;
                }
                break;
            case LiveBattleStarted start when _timers.TryGetValue(start.AccountId, out var active):
                id = start.AccountId;
                active.StartBattle(start.At);
                if (id == _selected && active.StartedAt.HasValue) _browse = null;
                break;
            case LiveBattleResult result when _timers.TryGetValue(result.AccountId, out var current):
                id = result.AccountId;
                current.Reward(result);
                break;
            default:
                return;
        }
        if (id == _selected && (_view.IsVisible || data is LiveDisconnect or LiveSession)) Render();
    }

    private void Render()
    {
        var id = _selected.GetValueOrDefault();
        var timer = _timers.GetValueOrDefault(id);
        var party = _browse?.PartySize ?? _store.PartySize(id);
        var categories = _store.Categories.Where(key => key.AccountId == id)
            .OrderByDescending(key => _store.Get(key)!.Recent[0].FinishedAt).ToArray();
        var area = _browse is not null ? FightCatalog.Find(_browse.AreaId) : timer?.LastPartial?.Area ?? timer?.Area;
        var name = _browse?.ClassName ?? timer?.LastPartial?.ClassName ?? timer?.ClassName ?? _className;
        var key = _browse ?? categories.FirstOrDefault(candidate => candidate.EndsAtExit && candidate.PartySize == party &&
            (area is null || area.Id == candidate.AreaId) &&
            (name is null ? timer?.StartedAt is null :
                string.Equals(candidate.ClassName, name, StringComparison.OrdinalIgnoreCase)));
        var history = key is null ? null : _store.Get(key);
        area ??= FightCatalog.Find(key?.AreaId);
        var status = _selected is null ? "Choose an account." :
            _feed.State == "off" ? "Turn on the live game feed in Settings, then reconnect the account." :
            _feed.State != "active" ? "The live game feed is unavailable." :
            timer is null ? "Waiting for a live location. Open or reconnect this account." :
            _browse is not null ? "Viewing past results. The next live run will appear automatically." :
            timer.Missed > 0 ? "Missed one or more fights. Timing continues through the exit without updating records." :
            timer.AwaitingExit ? (timer.Area!.IsArena
                ? "All fights won. Return through the arena entrance portal to finish."
                : "All fights won. Exit the dungeon to finish.") :
            timer.StartedAt is not null ? "Timing from the first fight through the exit portal." :
            timer.Notice ?? "Set party size before the first fight. Arenas and dungeons are timed automatically.";
        _view.Show(_selected, party, name ?? key?.ClassName, status, _store.StorageError, timer, area, history, categories, _browse);
    }

    public void Dispose()
    {
        _view.StopClock();
        _store.Dispose();
    }
}
