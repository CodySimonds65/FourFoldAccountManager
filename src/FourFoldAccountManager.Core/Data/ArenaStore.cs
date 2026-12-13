using System.Text.Json;
using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Timing;

namespace FourFoldAccountManager.Core.Data;

// UI-thread owned. Only completed runs and the user's party choice go to disk.
public sealed class ArenaStore : IDisposable
{
    private readonly PluginSnapshotWriter _writer;
    private readonly Dictionary<ArenaCategory, ArenaHistory> _records = [];
    private readonly Dictionary<Guid, int> _parties = [];
    private readonly bool _readFailed;

    public ArenaStore(LocalDataPaths paths)
    {
        var path = Path.Combine(paths.DataRoot, "arena-speedruns.json");
        _writer = new PluginSnapshotWriter(path);
        if (!File.Exists(path)) return;

        try
        {
            using var stream = File.OpenRead(path);
            var file = JsonSerializer.Deserialize<Archive>(stream, AtomicJsonFile.Options);
            if (file is not { Version: 1, Records: not null, Parties: not null })
            {
                _readFailed = true;
                return;
            }

            foreach (var (id, size) in file.Parties)
                if (size is >= 1 and <= 10) _parties[id] = size;

            foreach (var history in file.Records)
                if (Valid(history)) _records[history.Category] = history;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Don't overwrite an existing archive we couldn't read.
            _readFailed = true;
        }
    }

    public bool StorageError => _readFailed || _writer.Failed;
    public IEnumerable<ArenaCategory> Categories => _records.Keys;
    public ArenaHistory? Get(ArenaCategory category) => _records.GetValueOrDefault(category);
    public int PartySize(Guid accountId) => _parties.GetValueOrDefault(accountId, 1);

    public void SetPartySize(Guid accountId, int size)
    {
        if (size is < 1 or > 10) throw new ArgumentOutOfRangeException(nameof(size));
        _parties[accountId] = size;
        Save();
    }

    public void Record(ArenaCategory category, ArenaRun run)
    {
        _records[category] = ArenaHistory.Record(category, run, Get(category));
        Save();
    }

    public void RemoveAccount(Guid accountId)
    {
        var keys = Categories.Where(key => key.AccountId == accountId).ToArray();
        foreach (var key in keys) _records.Remove(key);
        if (_parties.Remove(accountId) || keys.Length > 0) Save();
    }

    private void Save()
    {
        if (_readFailed) return;
        _writer.Save(new Archive(1, [.. _records.Values], new(_parties)));
    }

    public void Dispose() => _writer.Dispose();

    private static bool Valid(ArenaHistory? entry)
    {
        if (entry?.Category is not { AccountId: var accountId, PartySize: >= 1 and <= 10 } key ||
            accountId == Guid.Empty || string.IsNullOrWhiteSpace(key.ClassName) ||
            FightCatalog.Find(key.AreaId) is not { } area ||
            entry.Recent is not { Length: > 0 and <= ArenaHistory.HistoryLimit } || entry.BestSegments is null)
            return false;

        var count = ArenaHistory.Stages(area).Length + (key.EndsAtExit ? 1 : 0);
        bool ValidRun(ArenaRun? run) =>
            run is { Splits: not null, Xp: >= 0, Silver: >= 0 } && run.Splits.Length == count &&
            run.Splits[0] >= 0 && run.Splits.SequenceEqual(run.Splits.Order()) && run.Total <= TimeSpan.MaxValue.TotalMilliseconds;

        return entry.BestSegments.Length == count && ValidRun(entry.PersonalBest) && entry.Recent.All(ValidRun) &&
               entry.BestSegments.Select((value, i) => value >= 0 && value <= entry.PersonalBest.Segment(i)).All(ok => ok);
    }

    private sealed record Archive(int Version, ArenaHistory[] Records, Dictionary<Guid, int> Parties);
}
