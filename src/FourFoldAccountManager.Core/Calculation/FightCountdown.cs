namespace FourFoldAccountManager.Core.Calculation;

public sealed record FightCountdown(
    FightArea Area,
    int StartIndex,
    long Fights,
    long CompletedRuns,
    int FinalIndex,
    int Floor,
    int FightOnFloor,
    long XpPerRun,
    double? SecondsRemaining)
{
    public static FightCountdown? Calculate(ExperienceProjection projection, FightOptions options,
        FightProgress? progress = null)
    {
        var area = options.AreaId is null ? progress?.Area : FightCatalog.Find(options.AreaId);
        if (area is null || !projection.IsValid || projection.RemainingXp <= 0 ||
            projection.TargetLevel > XpCalculatorTargets.MaxTargetLevel ||
            options.Players < 1 || options.Players > area.MaxPlayers)
            return null;

        var encounters = area.Encounters;
        var count = encounters.Count;
        var start = options.AreaId is null ? progress!.NextIndex : 0;
        if (start < 0 || start >= count) return null;

        // Rotate once to the next fight, then skip whole cycles with division. Even a goal thousands of
        // levels away in a low-XP dungeon needs only one pass over the area.
        var cumulative = new long[count + 1];
        for (var i = 0; i < count; i++)
        {
            var encounter = encounters[(start + i) % count];
            cumulative[i + 1] = cumulative[i] + encounter.Xp(options.Players, options.DoubleXp);
        }

        var runXp = cumulative[count];
        if (runXp <= 0) return null;

        // XP carries over, but each fight awards at most one level. Reaching any intermediate level
        // still requires one more victory per subsequent level, even if XP is already sufficient.
        long fights = 0;
        long required = (long)projection.RemainingXp;
        for (var i = projection.Transitions.Count - 1; i >= 0; i--)
        {
            var cycles = (required - 1) / runXp;
            var remainder = required - cycles * runXp;
            var low = 1;
            var high = count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (cumulative[middle] < remainder) low = middle + 1;
                else high = middle;
            }

            var transition = projection.Transitions[i];
            fights = Math.Max(fights, cycles * count + low + projection.TargetLevel - transition.ToLevel);
            required -= (long)transition.XpRequired;
        }

        var final = (int)((start + fights - 1) % count);
        var floor = encounters[final].Floor;
        var firstOnFloor = final;
        while (firstOnFloor > 0 && encounters[firstOnFloor - 1].Floor == floor) firstOnFloor--;
        var seconds = progress?.Area.Id == area.Id ? progress.SecondsPerFight * fights : null;
        return new(area, start, fights, (start + fights) / count, final, floor,
            final - firstOnFloor + 1, runXp, seconds);
    }
}
