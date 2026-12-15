using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Calculation;

namespace FourFoldAccountManager.Core.Quests;

// The journal, location and pending victory belong to a single game session.
public sealed class QuestTracker(QuestStore store)
{
    private readonly Dictionary<Guid, string> _locations = [];
    private readonly Dictionary<Guid, string> _entrances = [];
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
            // Manual advancement requires distinct, named rooms. Discard anonymous
            // journal credits and accept a complete set of known wins.
            if (manual && quest.Steps.ElementAtOrDefault(progress.Step) is { Clear: true } clear)
            {
                var known = progress.WonBattles?.Length ?? 0;
                progress = known == clear.Required ? progress.Next(quest) : progress with { Count = known };
            }
            store.Track(id, quest, progress, pinned: !followLatest, manual: manual);
        }
        Changed?.Invoke(id);
    }

    public QuestRoute? Route(Guid id)
    {
        if (store.Active(id) is not { } quest) return null;
        var progress = store.Get(id, quest);
        var scene = Scene(id);
        var from = _entrances.GetValueOrDefault(id);
        if (Synced(id)) return QuestCatalog.Route(quest, scene, _journals[id], progress, from);
        var step = quest.Steps.ElementAtOrDefault(progress.Step);
        var marker = step is null ? null : QuestCatalog.NextMarker(step, scene, progress.Step == quest.Steps.Length - 1, from);
        return new QuestRoute(quest, progress, marker);
    }

    public QuestMarker? Marker(Guid id) => Route(id)?.Marker;

    public void Observe(object data)
    {
        switch (data)
        {
            case LiveLocation location:
                Locate(location);
                Changed?.Invoke(location.AccountId);
                break;
            case LiveBattleStarted start:
                // Some battles run in the dungeon scene without loading a named encounter.
                if (FightCatalog.Find(Scene(start.AccountId)) is { IsArena: false } dungeon &&
                    Scene(start.AccountId) == dungeon.Id)
                    _pendingBattles[start.AccountId] = dungeon.Id;
                break;
            case LiveBattleResult result when _pendingBattles.Remove(result.AccountId, out var battle):
                var id = result.AccountId;
                if (store.Active(id) is not { } quest) break;
                var progress = store.Get(id, quest);
                // Server counts already include battle rewards. Only partial room clears need local detail.
                var synced = Synced(id);
                if (synced && quest.Steps.ElementAtOrDefault(progress.Step)?.Clear != true) break;
                var next = progress.Win(quest, battle, awaitJournal: synced);
                if (next == progress) break;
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

    private void Locate(LiveLocation location)
    {
        var id = location.AccountId;
        _locations.Remove(id, out var previous);
        _entrances.Remove(id, out var entrance);
        _pendingBattles.Remove(id, out var pending);
        if (string.IsNullOrWhiteSpace(location.Scene)) return;

        var scene = location.Scene.Trim().ToLowerInvariant();
        // Instanced scenes can append a copy number. Strip it only for known encounters and dungeons.
        var copy = scene.LastIndexOf("__inst", StringComparison.Ordinal);
        if (copy > 0 && int.TryParse(scene.AsSpan(copy + 6), out _) && FightCatalog.Find(scene[..copy]) != null)
            scene = scene[..copy];
        _locations[id] = scene;
        if (QuestCatalog.Entrance(scene, location.SpawnNumber, scene == previous ? entrance : previous) is { } source)
            _entrances[id] = source;

        if (location.InBattle)
        {
            _pendingBattles[id] = scene == "battle" && FightCatalog.Find(previous) is { IsArena: false } dungeon
                ? dungeon.Id : scene;
            return;
        }

        // A return to the dungeon can arrive before the reward for the fight just won.
        if (pending != null && FightCatalog.Find(pending) is { } area && FightCatalog.Find(scene) == area)
            _pendingBattles[id] = pending;
        CheckDeparture(id, scene);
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
        _entrances.Remove(id);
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
