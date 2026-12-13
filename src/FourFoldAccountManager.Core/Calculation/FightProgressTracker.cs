using FourFoldAccountManager.Core.LiveFeed;

namespace FourFoldAccountManager.Core.Calculation;

public sealed record FightProgress(FightArea Area, int NextIndex, double? SecondsPerFight);

// The scene gives a precise starting point even when a character joins a run in progress. Only a
// reward advances the cursor. A battle end on its own can also mean an escape or a loss.
public sealed class FightProgressTracker
{
    private readonly Dictionary<Guid, FightProgress> _current = [];
    private readonly Dictionary<Guid, Dictionary<string, Pace>> _paces = [];

    public FightProgress? Get(Guid accountId) => _current.GetValueOrDefault(accountId);

    public void Reset(Guid accountId)
    {
        _current.Remove(accountId);
        _paces.Remove(accountId);
    }

    public void Clear()
    {
        _current.Clear();
        _paces.Clear();
    }

    public void Observe(object? data)
    {
        switch (data)
        {
            case LiveStatus { State: not "active" }:
                Clear();
                break;
            case LiveDisconnect end:
                Reset(end.AccountId);
                break;
            case LiveSession start:
                Reset(start.AccountId);
                break;
            case LiveLocation location:
                Locate(location);
                break;
            case LiveBattleResult result when Get(result.AccountId) is { } progress:
                var pace = _paces[result.AccountId][progress.Area.Id];
                pace.Won(result.At);
                _current[result.AccountId] = progress with
                {
                    NextIndex = (progress.NextIndex + 1) % progress.Area.Encounters.Count,
                    SecondsPerFight = pace.Average
                };
                break;
        }
    }

    private void Locate(LiveLocation location)
    {
        var id = location.AccountId;
        if (FightCatalog.Find(location.Scene) is not { } area)
        {
            // A generic battle scene belongs to the area the account just left.
            if (!location.InBattle) _current.Remove(id);
            return;
        }

        var current = Get(id);
        var next = current?.Area == area ? current.NextIndex : 0;
        var scene = location.Scene!.Trim();
        // If we joined mid-arena and only the room is known, start at its first encounter.
        // Returning to the same room between fights must preserve the advanced cursor.
        var roomPrefix = scene + "_battle_";
        var alreadyInRoom = current?.Area == area &&
            (area.Encounters[next].Id.StartsWith(roomPrefix, StringComparison.OrdinalIgnoreCase) ||
             area.Encounters[next == 0 ? area.Encounters.Count - 1 : next - 1]
                 .Id.StartsWith(roomPrefix, StringComparison.OrdinalIgnoreCase));
        for (var i = 0; i < area.Encounters.Count; i++)
        {
            var encounter = area.Encounters[i].Id;
            if (!encounter.Equals(scene, StringComparison.OrdinalIgnoreCase) &&
                (alreadyInRoom || !encounter.StartsWith(roomPrefix, StringComparison.OrdinalIgnoreCase))) continue;
            next = i;
            break;
        }

        if (!_paces.TryGetValue(id, out var byArea)) _paces[id] = byArea = [];
        if (!byArea.TryGetValue(area.Id, out var pace)) byArea[area.Id] = pace = new Pace();
        _current[id] = new FightProgress(area, next, pace.Average);
    }

    // Win-to-win times include walking and re-entry. Discard long breaks and limit old samples
    // so the estimate adapts when a player changes class or party.
    private sealed class Pace
    {
        private readonly Queue<double> _intervals = [];
        private DateTimeOffset? _lastWin;
        public double? Average => _intervals.Count == 0 ? null : _intervals.Average();

        public void Won(DateTimeOffset at)
        {
            if (_lastWin is { } last && (at - last).TotalSeconds is > 0 and <= 300 and var seconds)
            {
                _intervals.Enqueue(seconds);
                if (_intervals.Count > 12) _intervals.Dequeue();
            }
            _lastWin = at;
        }
    }
}
