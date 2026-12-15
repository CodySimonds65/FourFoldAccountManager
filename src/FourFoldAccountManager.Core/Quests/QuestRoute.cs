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

    // Cliffs divide these maps into disconnected sets of exits. The arrival portal
    // determines which set we can use, even when we revisit a map on the other side.
    // Each array is in client spawn order (01, 02, ...). Section zero means
    // we have neither a known spawn nor a matching previous map.
    private static readonly Dictionary<string, (string Exit, int Section)[]> Cliffs = new()
    {
        ["westhills_e2"] = [("westhills_e3", 1), ("westhills_e1", 2), ("westhills_d2", 2)],
        ["bellroot_d3"] = [("bellroot_c3", 1), ("bellroot_d3_dungeon_01", 1), ("bellroot_e3", 2),
            ("bellroot_d2", 2), ("bellroot_d4", 2)],
        ["summerville_e1"] = [("summerville_e2", 1), ("summerville_d1", 2), ("shikaakwa_a3", 2), ("summerville_f1", 2)]
    };

    internal static string? Entrance(string scene, int? spawn, string? previous)
    {
        if (!Cliffs.TryGetValue(scene, out var exits)) return null;
        return spawn is > 0 && spawn <= exits.Length ? exits[spawn.Value - 1].Exit : previous;
    }

    private static int Section(string map, string? from) => Cliffs.TryGetValue(map, out var exits)
        ? Array.Find(exits, exit => exit.Exit == from).Section : 1;

    private sealed record Path(QuestMarker Marker, string NextMap, string? Area, string[]? Missing);

    private static Path? FindPath(QuestStep step, string scene, string? from, Func<string, bool>? completed)
    {
        // Prefer open routes, then regular dungeons over arena floors, then fewer portals.
        // The last blocked gate gives us the prerequisite to resolve from here.
        var pending = new PriorityQueue<(string Map, int Section, QuestPortal? First, string[]? Missing, string? Area),
            (int Locks, bool Arena, int Hops)>();
        var seen = new HashSet<(string, int)>();
        pending.Enqueue((scene, Section(scene, from), null, null, null), default);
        while (pending.TryDequeue(out var node, out var cost))
        {
            if (node.Area != null || node.Map == step.Scene)
            {
                var first = node.First!;
                var marker = new QuestMarker(scene, first.Position.X, first.Position.Y,
                    first.Dungeon ? "Enter" : MapName(first.Target),
                    first.Dungeon ? QuestMarkerKind.Dungeon : QuestMarkerKind.Portal)
                    { Destination = MapName(node.Area ?? node.Map), Tiles = first.Tiles };
                return new Path(marker, first.Target, node.Area, node.Missing);
            }
            if (!seen.Add((node.Map, node.Section))) continue;
            foreach (var portal in Data.Maps[node.Map].Portals)
            {
                if (node.Section != Section(node.Map, portal.Target)) continue;
                if (portal.Dungeon ? step.Areas?.Contains(portal.Target) != true :
                    !Data.Maps.ContainsKey(portal.Target)) continue;
                var section = Section(portal.Target, node.Map);
                if (!portal.Dungeon && seen.Contains((portal.Target, section))) continue;
                var target = portal.Dungeon && node.Map == portal.Target ? portal.Target + "_dungeon" : portal.Target;
                var missing = completed == null ? null : Locked(node.Map, target, completed).FirstOrDefault();
                if (missing is { Length: 0 }) continue;
                var arena = portal.Dungeon && FightCatalog.Find(portal.Target)?.IsArena == true;
                pending.Enqueue((portal.Target, section, node.First ?? portal, missing ?? node.Missing,
                        portal.Dungeon ? portal.Target : null),
                    (cost.Locks + (missing == null ? 0 : 1), arena, cost.Hops + 1));
            }
        }
        return null;
    }

    public static QuestRoute Route(Quest goal, string? scene, QuestJournal journal, QuestProgress? progress = null,
        string? from = null)
    {
        var inside = scene != null && !Data.Maps.ContainsKey(scene) && FightCatalog.Find(scene) != null;
        if (inside)
        {
            var area = FightCatalog.Find(scene!)!.Id;
            from = area;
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

                if (Section(scene, from) == 0)
                    return route with { Problem = "Cliff divides this map. Move to an adjacent tile to resume guidance." };
                var path = FindPath(step, scene, from, Completed);
                if (path is null) return route with { Problem = "No confirmed route from here." };
                if (path.Missing != null) return Prerequisite(path.Missing);
                return route with { Marker = path.Marker, Area = path.Area, NextMap = path.NextMap };
            }
            finally { visiting.Remove(quest.Id); }
        }
        var result = Resolve(goal);
        return inside ? result with { Marker = null, NextMap = null } : result;
    }
}
