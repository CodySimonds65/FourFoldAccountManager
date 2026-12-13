using System.Text.Json;
using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Data;

namespace FourFoldAccountManager.Core.Quests;

// One tracked quest per account. Switching or stopping a route keeps the player's place in it.
// Session locations and markers are deliberately never saved.
public sealed class QuestStore : IDisposable
{
    private sealed record Journal(string? ActiveId, Dictionary<string, QuestProgress> Saved,
        bool Pinned = false, bool Manual = false);
    private readonly Dictionary<Guid, Journal> _accounts = [];
    private readonly PluginSnapshotWriter _writer;
    private readonly bool _readFailed;

    public QuestStore(LocalDataPaths paths)
    {
        var path = Path.Combine(paths.DataRoot, "quest-helper.json");
        _writer = new PluginSnapshotWriter(path);
        try
        {
            if (!File.Exists(path)) return;
            using var stream = File.OpenRead(path);
            var records = JsonSerializer.Deserialize<Dictionary<Guid, Journal>>(stream, AtomicJsonFile.Options);
            if (records is null) throw new JsonException();
            foreach (var (id, journal) in records)
            {
                if (journal?.Saved is null) continue;
                var saved = new Dictionary<string, QuestProgress>();
                foreach (var (key, value) in journal.Saved)
                {
                    if (QuestCatalog.Find(key) is not { } quest || value is not { Step: >= 0, Count: >= 0 } ||
                        value.Step > quest.Steps.Length) continue;
                    var step = quest.Steps.ElementAtOrDefault(value.Step);
                    if (step is null || value.Count >= step.Required)
                        saved[key] = new QuestProgress(value.Step);
                    else if (step.Clear)
                    {
                        var encounters = FightCatalog.Find(step.Areas![0])!.Encounters;
                        var wins = encounters.Where(e => value.WonBattles?.Contains(e.Id) == true)
                            .Select(e => e.Id).Take(value.Count).ToArray();
                        saved[key] = new QuestProgress(value.Step, wins.Length, wins);
                    }
                    else
                    {
                        var defeated = value.LaterHunts(quest).Where(value.Done).ToArray();
                        saved[key] = new QuestProgress(value.Step, value.Count,
                            DefeatedAhead: defeated.Length == 0 ? null : defeated);
                    }
                }

                var active = journal.ActiveId is { } activeId && saved.ContainsKey(activeId) ? activeId : null;
                _accounts[id] = journal with { ActiveId = active, Saved = saved };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _readFailed = true;
        }
    }

    public bool StorageError => _readFailed || _writer.Failed;
    public Quest? Active(Guid id) => QuestCatalog.Find(_accounts.GetValueOrDefault(id)?.ActiveId);
    public bool FollowsLatest(Guid id) => _accounts.GetValueOrDefault(id)?.Pinned != true;
    public bool Manual(Guid id) => _accounts.GetValueOrDefault(id)?.Manual == true;

    public QuestProgress Get(Guid id, Quest quest) =>
        _accounts.GetValueOrDefault(id)?.Saved.GetValueOrDefault(quest.Id) ?? new QuestProgress();

    public void Track(Guid id, Quest quest, QuestProgress progress, bool? pinned = null, bool? manual = null)
    {
        var previous = _accounts.GetValueOrDefault(id);
        var saved = new Dictionary<string, QuestProgress>(previous?.Saved ?? [])
        {
            [quest.Id] = progress
        };
        _accounts[id] = new Journal(quest.Id, saved, pinned ?? previous?.Pinned ?? false, manual ?? previous?.Manual ?? false);
        Save();
    }

    public void Stop(Guid id, bool followLatest = false)
    {
        _accounts[id] = new Journal(null, _accounts.GetValueOrDefault(id)?.Saved ?? [], Pinned: !followLatest);
        Save();
    }

    public void RemoveAccount(Guid id)
    {
        if (_accounts.Remove(id)) Save();
    }

    private void Save()
    {
        if (_readFailed) return;
        _writer.Save(new Dictionary<Guid, Journal>(_accounts));
    }

    public void Dispose() => _writer.Dispose();
}
