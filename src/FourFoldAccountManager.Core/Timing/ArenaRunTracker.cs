using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Quests;

namespace FourFoldAccountManager.Core.Timing;

public sealed record CompletedRun(string AreaId, string ClassName, ArenaRun Run);
public sealed record PartialRun(FightArea Area, string ClassName, TimeSpan Elapsed, int Wins, long Xp, long Silver);

// One game panel. The clock runs from the first battle start through the exit portal, including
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
    public int Missed { get; private set; }
    public PartialRun? LastPartial { get; private set; }
    public long Xp { get; private set; }
    public long Silver { get; private set; }
    public IReadOnlyList<long> Splits => _splits;
    public string? Notice { get; private set; }

    private int Progress => Wins + Missed;
    public bool AwaitingExit => StartedAt.HasValue && Progress == Area?.Encounters.Count;
    public int? NextFloor => StartedAt.HasValue && !AwaitingExit ? Area!.Encounters[Progress].Floor : null;

    public CompletedRun? Move(LiveLocation location)
    {
        var atEntrance = StartedAt.HasValue && Area is { } source && !location.InBattle &&
            (!source.IsArena || !location.InArenaRoom) && QuestCatalog.HasEntrance(location.Scene, source.Id);
        if (Wins > 0 && (AwaitingExit || atEntrance) && location.At < _lastReward) return null;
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
        if (StartedAt is { } start && Area is { } active)
        {
            if (atEntrance && Wins == active.Encounters.Count)
            {
                _splits.Add((location.At - start).Ticks / TimeSpan.TicksPerMillisecond);
                var run = new ArenaRun(location.At, _splits.ToArray(), Xp, Silver);
                var completed = new CompletedRun(active.Id, ClassName!, run);
                Cancel(null);
                Area = _location;
                return completed;
            }
            if (atEntrance && Wins > 0)
            {
                // An early return and a party clear with missed fights look the same to this account.
                var partial = new PartialRun(active, ClassName!, location.At - start, Wins, Xp, Silver);
                Cancel("Incomplete run. Only full clears count toward personal bests.");
                LastPartial = partial;
            }
            else if (atEntrance || _location?.Id != active.Id)
                Cancel(AwaitingExit ? "Left without returning to the entrance." : "Left the area before the final win.");
            else if (location.InBattle && _encounter is not null && !_cleared.Contains(_encounter.Id))
            {
                // During a run a named scene can pair with a reward even if battle.started was missed.
                StartBattle(location.At);
            }
        }
        if (LastPartial is { } last && area is not null && area != last.Area) Cancel(null);
        if (StartedAt is null) Area = _location;
        return null;
    }

    public void StartBattle(DateTimeOffset at)
    {
        if (AwaitingExit || _location is not { } area || at <= _lastReward) return;
        var floor = _encounter?.Floor ?? _roomFloor;
        if (StartedAt.HasValue && floor is { } current)
        {
            // A party can advance without this account receiving every reward. Move the
            // floor cursor forward without inventing wins, XP or missing split times.
            if (current < NextFloor)
                Cancel("Returned to an earlier floor.");
            else
            {
                while (NextFloor < current) Missed++;
            }
        }
        if (StartedAt is null)
        {
            Area = area;
            if (floor.HasValue && floor != area.Encounters[0].Floor)
            {
                Notice = "Enter on the first floor to time a full run.";
                return;
            }
            LastPartial = null;
            Notice = null;
            StartedAt = at;
        }
        _pending = _encounter;
        _battleStarted = at;
    }

    public void Reward(LiveBattleResult result)
    {
        // A battle end can be a loss or an escape. Only one reward following a start counts.
        if (StartedAt is not { } start || Area is not { } area ||
            _battleStarted is not { } battle || result.At < battle || result.At <= _lastReward)
            return;

        _battleStarted = null;
        _lastReward = result.At;
        if (string.IsNullOrWhiteSpace(result.ClassName) ||
            (ClassName is not null && !string.Equals(ClassName, result.ClassName, StringComparison.OrdinalIgnoreCase)))
        {
            Cancel("A run needs one class from start to finish.");
            return;
        }

        // A player can choose the order of fights on a floor. Never advance twice for a named fight.
        if (_pending is not null && !_cleared.Add(_pending.Id))
        {
            Cancel("Repeated fight. Start a new run.");
            return;
        }

        ClassName = result.ClassName;
        Xp += result.ExpGained;
        Silver += result.SilverGained;
        Wins++;
        if (Missed > 0) return;
        var complete = Wins == area.Encounters.Count;
        // Flat dungeons have just one floor, so use a split per fight there.
        if (!area.IsArena || complete || area.Encounters[Wins - 1].Floor != area.Encounters[Wins].Floor)
            _splits.Add((result.At - start).Ticks / TimeSpan.TicksPerMillisecond);
    }

    public void Cancel(string? reason)
    {
        StartedAt = _battleStarted = null;
        _pending = null;
        LastPartial = null;
        Notice = reason;
        Wins = Missed = 0;
        Silver = Xp = 0;
        ClassName = null;
        _cleared.Clear();
        _splits.Clear();
    }
}
