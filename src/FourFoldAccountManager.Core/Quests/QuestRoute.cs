using FourFoldAccountManager.Core.LiveFeed;
using FourFoldAccountManager.Core.Calculation;

namespace FourFoldAccountManager.Core.Quests;

public sealed record QuestRoute(Quest Current, QuestProgress Progress, QuestMarker? Marker,
    string? Area = null, string? Problem = null, string? NextMap = null)
{
    public QuestStep? Step => Current.Steps.ElementAtOrDefault(Progress.Step);
    public string Chain { get; init; } = Current.Name;
}

public static partial class QuestCatalog
{
    private sealed record Gate(string Target, string[] AnyOf, string? Source, bool MissingScene);
    private sealed record Unlocks(Quest[] Quests, Gate[] Gates);
    private static class GateIndex
    {
        internal static readonly ILookup<string, Gate> ByTarget = Rules.Gates.ToLookup(g => g.Target);
    }

    // Source-specific restrictions replace the default for that destination.
    internal static IEnumerable<string[]> Locked(string source, string target, Func<string, bool> completed)
    {
        var gates = GateIndex.ByTarget[target];
        var specific = gates.Any(g => g.Source == source);
        foreach (var gate in gates)
        {
            if (gate.Source != (specific ? source : null)) continue;
            if (gate.MissingScene) yield return [];
            else if (!gate.AnyOf.Any(completed)) yield return gate.AnyOf;
        }
    }

    public static QuestRoute Route(Quest goal, string? scene, QuestJournal journal, QuestProgress? progress = null)
    {
        var inside = scene != null && !Data.Maps.ContainsKey(scene) && FightCatalog.Find(scene) != null;
        if (inside)
        {
            var area = FightCatalog.Find(scene!)!.Id;
            scene = Data.Maps.FirstOrDefault(pair => pair.Value.Portals.Any(p => p.Dungeon && p.Target == area)).Key;
        }
        var visiting = new HashSet<string>();
        bool Completed(string id) => journal.Entries.GetValueOrDefault(id)?.Status == QuestStatus.Completed;

        QuestRoute Resolve(Quest quest)
        {
            var current = journal.Progress(quest, quest == goal && progress != null ? progress : new());
            var route = new QuestRoute(quest, current, null);
            if (route.Step is not { } step) return route;
            if (!visiting.Add(quest.Id))
                return route with { Problem = "The unlock route loops. Check the quest journal." };
            try
            {
                QuestRoute Prerequisite(IEnumerable<string> options)
                {
                    var candidates = options.Where(id => !visiting.Contains(id))
                        .Select(Find).OfType<Quest>().OrderByDescending(q => journal.Entries.GetValueOrDefault(q.Id)?.Active == true);
                    foreach (var prerequisite in candidates)
                    {
                        var next = Resolve(prerequisite);
                        if (next.Problem == null) return next with { Chain = next.Chain + " → " + quest.Name };
                    }
                    return route with { Problem = "No confirmed unlock route. Check the quest journal." };
                }

                if (current.Step == 0 && quest.Requires.FirstOrDefault(id => !Completed(id)) is { } required)
                    return Prerequisite([required]);
                if (scene == null || !Data.Maps.ContainsKey(scene)) return route;
                if (step.Scene == scene)
                    return route with { Marker = NextMarker(step, scene, current.Step == quest.Steps.Length - 1) };

                // An open detour is always preferable to a locked shortcut. Resolve the last
                // blocked gate first so its own prerequisites can be planned from here.
                var pending = new PriorityQueue<(string Map, QuestPortal? First, string[]? Missing, string? Area), int>();
                var seen = new HashSet<string>();
                pending.Enqueue((scene, null, null, null), 0);
                while (pending.TryDequeue(out var node, out var cost))
                {
                    if (node.Area != null || node.Map == step.Scene)
                    {
                        if (node.Missing != null) return Prerequisite(node.Missing);
                        var first = node.First!;
                        var marker = new QuestMarker(scene, first.Position.X, first.Position.Y,
                            first.Dungeon ? "Enter" : MapName(first.Target),
                            first.Dungeon ? QuestMarkerKind.Dungeon : QuestMarkerKind.Portal)
                            { Destination = MapName(node.Area ?? node.Map), Tiles = first.Tiles };
                        return route with { Marker = marker, Area = node.Area, NextMap = first.Target };
                    }
                    if (!seen.Add(node.Map)) continue;
                    foreach (var portal in Data.Maps[node.Map].Portals)
                    {
                        if (portal.Dungeon ? step.Areas?.Contains(portal.Target) != true :
                            seen.Contains(portal.Target) || !Data.Maps.ContainsKey(portal.Target)) continue;
                        var target = portal.Dungeon && node.Map == portal.Target ? portal.Target + "_dungeon" : portal.Target;
                        var missing = Locked(node.Map, target, Completed).FirstOrDefault();
                        if (missing is { Length: 0 }) continue;
                        pending.Enqueue((portal.Target, node.First ?? portal, missing ?? node.Missing,
                            portal.Dungeon ? portal.Target : null), cost + 1 + (missing == null ? 0 : Data.Maps.Count + 1));
                    }
                }
                return route with { Problem = "No confirmed route from here." };
            }
            finally { visiting.Remove(quest.Id); }
        }
        var result = Resolve(goal);
        return inside ? result with { Marker = null, NextMap = null } : result;
    }
}
