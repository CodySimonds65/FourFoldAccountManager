using FourFoldAccountManager.Core.Quests;

namespace FourFoldAccountManager.Desktop.Views;

public sealed record QuestCardStep(string Symbol, string Label, bool Current, bool Done);

public sealed record QuestOverlayCardData(string AccountLabel, string Summary, string Destination,
    string Guidance, QuestCardStep[] Steps) : IOverlayCardData
{
    public string Header => OverlayCardText.Header(AccountLabel, Summary, false);

    public static QuestOverlayCardData Create(string label, QuestRoute? route, string hint)
    {
        if (route is null) return new(label, "Quest helper", "No quest tracked", "Choose a quest in Quest helper.", []);
        var progress = route.Progress;
        var steps = route.Current.Steps.Select((step, i) =>
        {
            var current = i == progress.Step;
            var done = progress.Done(i);
            var count = current && step.Required > 1 ? $"  ({progress.Count}/{step.Required})" : "";
            return new QuestCardStep(done ? "✓" : current ? "›" : "○", step.Label + count, current, done);
        }).ToArray();
        var destination = route.Marker?.Destination ?? route.Step?.Destination ?? "Quest complete";
        var guidance = route.Marker is { Kind: QuestMarkerKind.Portal } portal ? $"Next · {portal.Label}" : hint;
        return new(label, route.Chain, destination, guidance, steps);
    }
}
