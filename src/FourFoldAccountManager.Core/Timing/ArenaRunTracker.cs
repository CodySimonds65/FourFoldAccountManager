using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.LiveFeed;

namespace FourFoldAccountManager.Core.Timing;

// One game panel. The clock runs from the first battle start through the final reward, including
// walking between fights. Merely entering or waiting in an arena lobby doesn't start the clock.
public sealed class ArenaRunTracker
{
    private readonly List<long> _splits = [];
    private readonly HashSet<string> _cleared = new(StringComparer.OrdinalIgnoreCase);
    private FightArea? _location;
    private int? _roomFloor;
    private FightEncounter? _encounter;
    private FightEncounter? _pending;
    private DateTimeOffset? _battleStarted;
    private DateTimeOffset? _lastReward;

    public FightArea? Area { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public string? ClassName { get; private set; }
    public int Wins { get; private set; }
    public long Xp { get; private set; }
    public long Silver { get; private set; }
    public IReadOnlyList<long> Splits => _splits;
    public string? Notice { get; private set; }

    public void Move(LiveLocation location)
    {
        var area = FightCatalog.Find(location.Scene);
        // Some fights have no specific scene id. Keep the area that led into the battle.
        _location = area ?? (location.InBattle ? _location : null);
        _encounter = area?.Encounters.FirstOrDefault(e =>
            string.Equals(e.Id, location.Scene?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!location.InBattle || area is not null)
        {
            // The room number in a scene id need not equal the floor number (Summerville).
            _roomFloor = area?.IsArena == true && !location.InBattle
                ? area.Encounters.FirstOrDefault(e =>
                    e.Id.StartsWith(location.Scene?.Trim() + "_battle_", StringComparison.OrdinalIgnoreCase))?.Floor
                : null;
        }
        if (StartedAt.HasValue && _location?.Id != Area?.Id)
            Cancel("Left the area before the final win.");
        if (StartedAt is null) Area = _location;
    }

    public void StartBattle(DateTimeOffset at)
    {
        if (_location is not { } area || at <= _lastReward) return;
        var floor = _encounter?.Floor ?? _roomFloor;
        if (StartedAt.HasValue && floor.HasValue && floor != area.Encounters[Wins].Floor)
            Cancel("Floor changed before all fights were won.");
        if (StartedAt is null)
        {
            Area = area;
            if (floor.HasValue && floor != area.Encounters[0].Floor)
            {
                Notice = "Enter on the first floor to time a full run.";
                return;
            }
            Notice = null;
            StartedAt = at;
        }
        _pending = _encounter;
        _battleStarted = at;
    }

    public ArenaRun? Reward(LiveBattleResult result)
    {
        // A battle end can be a loss or an escape. Only one reward following a start counts.
        if (StartedAt is not { } start || Area is not { } area ||
            _battleStarted is not { } battle || result.At < battle || result.At <= _lastReward)
            return null;

        _battleStarted = null;
        _lastReward = result.At;
        if (string.IsNullOrWhiteSpace(result.ClassName) ||
            (ClassName is not null && !string.Equals(ClassName, result.ClassName, StringComparison.OrdinalIgnoreCase)))
        {
            Cancel("A run needs one class from start to finish.");
            return null;
        }

        // A player can choose the order of fights on a floor. Never advance twice for a named fight.
        if (_pending is not null && !_cleared.Add(_pending.Id))
        {
            Cancel("Repeated fight. Start a new run.");
            return null;
        }

        ClassName = result.ClassName;
        Xp += result.ExpGained;
        Silver += result.SilverGained;
        Wins++;
        var complete = Wins == area.Encounters.Count;
        // Flat dungeons have just one floor, so use a split per fight there.
        if (!area.IsArena || complete || area.Encounters[Wins - 1].Floor != area.Encounters[Wins].Floor)
            _splits.Add((result.At - start).Ticks / TimeSpan.TicksPerMillisecond);

        if (!complete) return null;
        var run = new ArenaRun(result.At, _splits.ToArray(), Xp, Silver);
        Cancel(null);
        return run;
    }

    public void Cancel(string? reason)
    {
        StartedAt = _battleStarted = null;
        _pending = null;
        Notice = reason;
        Wins = 0;
        Silver = Xp = 0;
        ClassName = null;
        _cleared.Clear();
        _splits.Clear();
    }
}
