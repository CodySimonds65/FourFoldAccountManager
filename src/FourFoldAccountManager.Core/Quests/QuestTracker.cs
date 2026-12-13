using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Calculation;

namespace FourFoldAccountManager.Core.Quests;

// The journal, location and pending victory belong to a single game session.
public sealed class QuestTracker(QuestStore store)
{
    private readonly Dictionary<Guid, string> _locations = [];
    private readonly Dictionary<Guid, string> _pendingBattles = [];
    private readonly Dictionary<Guid, QuestJournal> _journals = [];
    public event Action<Guid>? Changed;

    public string? Scene(Guid id) => _locations.GetValueOrDefault(id);
    public QuestJournal? Journal(Guid id) => _journals.GetValueOrDefault(id);
    public bool Synced(Guid id) => !store.Manual(id) && Journal(id) is not null;

    public void ApplyJournal(Guid id, QuestJournal journal)
    {
        _journals[id] = journal;
        if (!store.Manual(id))
        {
            // Save the previous quest's final step before an automatic switch on turn-in.
            var current = store.Active(id);
            if (current is not null) Sync(current);
            if (store.FollowsLatest(id) && QuestCatalog.Find(journal.ActiveIds.FirstOrDefault()) is { } latest &&
                latest != current)
                Sync(latest);
        }
        Changed?.Invoke(id);

        void Sync(Quest quest)
        {
            var saved = store.Get(id, quest);
            var progress = journal.Progress(quest, saved);
            if (quest != store.Active(id) || progress.Step != saved.Step || progress.Count != saved.Count ||
                !(progress.DefeatedAhead ?? []).SequenceEqual(saved.DefeatedAhead ?? []))
                store.Track(id, quest, progress);
        }
    }

    public void Select(Guid id, Quest? quest, bool followLatest = false, bool manual = false)
    {
        var journal = Journal(id);
        if (followLatest)
        {
            manual = false;
            quest = QuestCatalog.Find(journal?.ActiveIds.FirstOrDefault()) ?? quest;
        }
        if (quest is null) store.Stop(id, followLatest);
        else
        {
            var progress = store.Get(id, quest);
            if (journal is not null && !manual) progress = journal.Progress(quest, progress);
            store.Track(id, quest, progress, pinned: !followLatest, manual: manual);
        }
        Changed?.Invoke(id);
    }

    public QuestRoute? Route(Guid id)
    {
        if (!Synced(id) || store.Active(id) is not { } quest) return null;
        return QuestCatalog.Route(quest, Scene(id), _journals[id], store.Get(id, quest));
    }

    public QuestMarker? Marker(Guid id)
    {
        if (Route(id) is { } route) return route.Marker;
        if (store.Active(id) is not { } quest || Scene(id) is not { } scene) return null;
        var step = store.Get(id, quest).Step;
        return step < quest.Steps.Length
            ? QuestCatalog.NextMarker(quest.Steps[step], scene, step == quest.Steps.Length - 1)
            : null;
    }

    public void Observe(object data)
    {
        switch (data)
        {
            case LiveLocation location:
                _locations.Remove(location.AccountId);
                _pendingBattles.Remove(location.AccountId);
                if (!string.IsNullOrWhiteSpace(location.Scene))
                {
                    var scene = location.Scene.Trim().ToLowerInvariant();
                    _locations[location.AccountId] = scene;
                    if (location.InBattle) _pendingBattles[location.AccountId] = scene;
                    else CheckDeparture(location.AccountId, scene);
                }
                Changed?.Invoke(location.AccountId);
                break;
            case LiveBattleResult result when _pendingBattles.Remove(result.AccountId, out var battle):
                var id = result.AccountId;
                if (store.Active(id) is not { } quest) break;
                var progress = store.Get(id, quest);
                // Server counts already include battle rewards. Only partial room clears need local detail.
                if (Synced(id) && quest.Steps.ElementAtOrDefault(progress.Step)?.Clear != true) break;
                var next = progress.Win(quest, battle);
                if (next == progress || Synced(id) && next.Step != progress.Step) break;
                store.Track(id, quest, next);
                Changed?.Invoke(id);
                break;
            case LiveDisconnect disconnect:
                Forget(disconnect.AccountId);
                Changed?.Invoke(disconnect.AccountId);
                break;
            case LiveSession session:
                Forget(session.AccountId);
                Changed?.Invoke(session.AccountId);
                break;
            case LiveStatus { State: not "active" }:
                Clear();
                break;
        }
    }

    private void CheckDeparture(Guid id, string scene)
    {
        if (store.Active(id) is not { } quest) return;
        var progress = store.Get(id, quest);
        if (progress.Count > 0 && quest.Steps.ElementAtOrDefault(progress.Step) is { Clear: true } step &&
            FightCatalog.Find(scene)?.Id != step.Areas![0])
            store.Track(id, quest, new QuestProgress(progress.Step));
    }

    public void Forget(Guid id)
    {
        _journals.Remove(id);
        _locations.Remove(id);
        _pendingBattles.Remove(id);
    }

    public void Clear()
    {
        foreach (var id in _locations.Keys.Union(_journals.Keys).ToArray())
        {
            Forget(id);
            Changed?.Invoke(id);
        }
    }
}
