using System.Text.Json.Serialization;
using FourFoldAccountManager.Core.Calculation;

namespace FourFoldAccountManager.Core.Timing;

// Splits are cumulative milliseconds. Best segments are individual floor (or dungeon fight) times.
public sealed record ArenaRun(DateTimeOffset FinishedAt, long[] Splits, long Xp, long Silver)
{
    [JsonIgnore]
    public long Total => Splits[^1];

    public long Segment(int index) => Splits[index] - (index == 0 ? 0 : Splits[index - 1]);
}

// Older archives omit EndsAtExit. Keep their reward-only records available for browsing.
public sealed record ArenaCategory(Guid AccountId, string AreaId, string ClassName, int PartySize, bool EndsAtExit = false);

public sealed record ArenaHistory(ArenaCategory Category, ArenaRun PersonalBest, long[] BestSegments, ArenaRun[] Recent)
{
    public const int HistoryLimit = 10;

    public static ArenaHistory Record(ArenaCategory category, ArenaRun run, ArenaHistory? previous)
    {
        var segments = new long[run.Splits.Length];
        for (var i = 0; i < segments.Length; i++)
            segments[i] = Math.Min(run.Segment(i), previous?.BestSegments[i] ?? long.MaxValue);

        var best = previous is null || run.Total < previous.PersonalBest.Total ? run : previous.PersonalBest;
        return new ArenaHistory(category, best, segments, [run, .. (previous?.Recent ?? []).Take(HistoryLimit - 1)]);
    }

    // Assume the remaining floors take as long as they did in the personal best.
    public long ProjectedFinish(IReadOnlyList<long> splits) => splits.Count == 0
        ? PersonalBest.Total
        : splits[^1] + (PersonalBest.Total - PersonalBest.Splits[splits.Count - 1]);

    public static int[] Stages(FightArea area) => area.IsArena
        ? area.Encounters.Select(encounter => encounter.Floor).Distinct().ToArray()
        : Enumerable.Range(1, area.Encounters.Count).ToArray();
}
