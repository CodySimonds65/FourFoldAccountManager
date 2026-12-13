using System.Globalization;
using FourFoldAccountManager.Core.Calculation;
using FourFoldAccountManager.Core.Tracking;

namespace FourFoldAccountManager.Core.Overlay;

// Text for the full-screen XP calc card: XP and levels left to the saved target, or to the next level.
public sealed record XpCalcCardContent(
    bool IsAvailable,
    string TargetLine,
    string RemainingLine,
    string Status,
    long? TargetLevel)
{
    public const string WaitingStatus = "Waiting for profile…";

    public const string TargetReached = "Target reached";

    public string? FightLine { get; init; }

    public static XpCalcCardContent FromSnapshot(PlayerProgressSnapshot? snapshot, long? savedTargetLevel,
        FightOptions? options = null, FightProgress? progress = null)
    {
        if (snapshot is null)
        {
            return new XpCalcCardContent(false, string.Empty, string.Empty, WaitingStatus, null);
        }

        var state = ExperienceCalculatorState.FromSnapshot(snapshot);
        if (state.Profile is null)
        {
            return new XpCalcCardContent(false, string.Empty, string.Empty, state.Status, null);
        }

        var level = state.CurrentLevel;
        var classLine = string.Create(CultureInfo.InvariantCulture, $"{state.ClassName} {level}");
        // A saved target above the cap can't be used; treat it as if nothing were saved.
        var usableSavedTarget = savedTargetLevel is { } value && value <= XpCalculatorTargets.MaxTargetLevel
            ? value
            : (long?)null;
        if (usableSavedTarget is { } saved && saved > 0 && saved <= level)
        {
            return new XpCalcCardContent(true,
                string.Create(CultureInfo.InvariantCulture, $"{classLine} → {saved}"), TargetReached, string.Empty, saved);
        }

        var target = usableSavedTarget is { } wanted && wanted > level ? wanted : level + 1;
        var targetLine = string.Create(CultureInfo.InvariantCulture, $"{classLine} → {target}");
        var projected = state.WithTarget(target);
        if (!projected.IsValid)
        {
            return new XpCalcCardContent(false, targetLine, string.Empty, projected.Status, target);
        }

        var levels = projected.LevelsRemaining;
        var remaining = string.Create(CultureInfo.InvariantCulture,
            $"{projected.RemainingXpText} XP · {levels} {(levels == 1 ? "level" : "levels")} to go");
        var content = new XpCalcCardContent(true, targetLine, remaining, string.Empty, target);
        if (FightCountdown.Calculate(projected.Projection!, options ?? new FightOptions(), progress) is not { } plan)
            return content;

        var destination = plan.Area.IsArena
            ? $"F{plan.Floor} · fight {plan.FightOnFloor}"
            : $"fight {plan.FinalIndex + 1}";
        return content with
        {
            RemainingLine = $"{projected.RemainingXpText} XP · {plan.Fights:N0} {(plan.Fights == 1 ? "fight" : "fights")}",
            FightLine = $"{plan.Area.Name} · {destination}"
        };
    }
}
