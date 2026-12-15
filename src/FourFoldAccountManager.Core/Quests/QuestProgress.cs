using FourFoldAccountManager.Core.Calculation;

namespace FourFoldAccountManager.Core.Quests;

public sealed record QuestProgress(int Step = 0, int Count = 0, string[]? WonBattles = null,
    int[]? DefeatedAhead = null)
{
    public bool Done(int index) => index < Step || DefeatedAhead?.Contains(index) == true;

    public QuestProgress Next(Quest quest)
    {
        var next = Math.Min(Step + 1, quest.Steps.Length);
        while (next < quest.Steps.Length && Done(next)) next++;
        var later = DefeatedAhead?.Where(i => i > next).ToArray();
        return new QuestProgress(next, DefeatedAhead: later is { Length: > 0 } ? later : null);
    }

    public QuestProgress Back() => new(Math.Max(0, Step - 1));

    // A list of one-of-each targets can be hunted in any order, even in the same encounter.
    // Stop at a conversation or a counted objective. Those quests have ordered steps.
    public IEnumerable<int> LaterHunts(Quest quest)
    {
        if (quest.Steps[Step] is not { Battles: not null, Count: 1 }) yield break;
        for (var i = Step + 1; i < quest.Steps.Length; i++)
        {
            if (quest.Steps[i] is not { Battles: not null, Count: 1 }) yield break;
            yield return i;
        }
    }

    // Only a known battle's reward counts. An end without a reward can be an escape.
    // Rooms can be cleared in any order. Count each room once for clears, but allow repeat
    // kills for monster hunts that span multiple runs.
    public QuestProgress Win(Quest quest, string battle, bool awaitJournal = false)
    {
        if (Step >= quest.Steps.Length) return this;
        var objective = quest.Steps[Step];
        if (objective.Clear)
        {
            var area = FightCatalog.Find(objective.Areas![0])!;
            if (awaitJournal && Count >= area.Encounters.Count) return this;
            // A generic battle in this dungeon confirms a win but no particular room.
            // Only show it with a live journal, which still has to confirm the clear.
            if (awaitJournal && !area.IsArena && battle == area.Id) return this with { Count = Count + 1 };
            if (WonBattles?.Contains(battle) == true || !area.Encounters.Any(fight => fight.Id == battle)) return this;
            string[] wins = [.. WonBattles ?? [], battle];
            if (awaitJournal) return new QuestProgress(Step, Count + 1, wins);
            return wins.Length == area.Encounters.Count ? Next(quest) : new QuestProgress(Step, wins.Length, wins);
        }
        var matched = LaterHunts(quest).Where(i => !Done(i) && quest.Steps[i].Battles!.ContainsKey(battle)).ToArray();
        var progress = matched.Length == 0 ? this : this with { DefeatedAhead = [.. DefeatedAhead ?? [], .. matched] };
        if (objective.Battles?.TryGetValue(battle, out var credit) != true) return progress;
        var count = Count + credit;
        return count >= objective.Required ? progress.Next(quest) : progress with { Count = count };
    }
}
