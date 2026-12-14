using System.Text.Json;
using FourFoldAccountManager.Core.Calculation;

namespace FourFoldAccountManager.Core.Quests;

public enum QuestMarkerKind { Portal, Npc, Dungeon, Return }

// Normalized to the map artwork, origin at the top left. A marker is valid for this scene only.
public sealed record QuestMarker(string Scene, double X, double Y, string Label, QuestMarkerKind Kind = QuestMarkerKind.Portal)
{
    public string? Destination { get; init; }
    public QuestPoint[]? Outline { get; init; }
    public QuestPoint[]? Tiles { get; init; }
}

public sealed record QuestPoint(double X, double Y);
public sealed record QuestPortal(string Target, bool Dungeon, QuestPoint Position, QuestPoint[]? Tiles = null);
public sealed record QuestMap(string Name, QuestPortal[] Portals);
public sealed record Quest(string Id, string Name, string[] Requires, int Xp, int Silver, int Gold, QuestStep[] Steps, string? Unlock)
{
    // Some quest givers, including Father Wildfire, are inside a dungeon.
    public string StartingRegion
    {
        get
        {
            var start = Steps.FirstOrDefault();
            var map = start?.Scene ?? start?.Areas?.FirstOrDefault();
            return map?.Split('_', 2)[0] switch
            {
                "westhills" => "West Hills",
                "fatal" => "Fatal Fortress",
                { Length: > 0 } region => char.ToUpperInvariant(region[0]) + region[1..],
                _ => "Other"
            };
        }
    }

    public string Rewards
    {
        get
        {
            var rewards = new List<string>();
            if (Xp > 0) rewards.Add($"{Xp:N0} XP");
            if (Silver > 0) rewards.Add($"{Silver:N0} silver");
            if (Gold > 0) rewards.Add($"{Gold:N0} gold");
            if (Unlock is not null) rewards.Add(Unlock);
            return rewards.Count > 0 ? string.Join("  ·  ", rewards) : "No rewards listed";
        }
    }
}

public sealed record QuestStep(
    string Label,
    string? Scene = null,
    QuestPoint? Npc = null,
    string? NpcName = null,
    string[]? Areas = null,
    bool Clear = false,
    Dictionary<string, int>? Battles = null,
    int Count = 1)
{
    public QuestPoint[]? Outline { get; init; }
    public int Required => Clear ? FightCatalog.Find(Areas![0])!.Encounters.Count : Count;

    public string Destination => Scene is not null
        ? QuestCatalog.MapName(Scene)
        : FightCatalog.Find(Areas![0])!.Name + (Areas.Length > 1 ? $" or {Areas.Length - 1} more" : "");
}

// Embedded snapshot of FFDB map and quest facts. Refresh with tools/QuestCatalog.py.
public static partial class QuestCatalog
{
    private sealed record Catalog(Dictionary<string, QuestMap> Maps, Quest[] Quests);
    private sealed record Contact(QuestPoint Position, QuestPoint[] Outline);
    private sealed record Calibration(Dictionary<string, Contact> Npcs, QuestPortal[] Portals);
    private static readonly Unlocks Rules = Read<Unlocks>("QuestUnlocks");
    private static readonly Catalog Data = Load();

    public static IReadOnlyList<Quest> All => Data.Quests;
    internal static bool HasEntrance(string? scene, string areaId) =>
        scene is not null && Data.Maps.TryGetValue(scene.Trim().ToLowerInvariant(), out var map) &&
        map.Portals.Any(portal => portal.Dungeon && portal.Target == areaId);

    public static Quest? Find(string? id) => Data.Quests.FirstOrDefault(q => q.Id == id);

    public static string MapName(string scene) => Data.Maps.GetValueOrDefault(scene)?.Name ??
        FightCatalog.Find(scene)?.Name ?? MapNameFromId(scene);

    private static string MapNameFromId(string scene) => string.Join(' ', scene.Split('_').Select(word =>
            word.Length == 0 ? "" : char.ToUpperInvariant(word[0]) + word[1..]));

    // Route only over recorded, directed portals. An arena lobby and its dungeon share the same
    // FFDB id, so the portal kind matters even when its target is the current map.
    public static QuestMarker? NextMarker(QuestStep step, string? scene, bool returning = false)
    {
        if (scene is null || !Data.Maps.ContainsKey(scene)) return null;
        if (step.Scene == scene)
        {
            if (step.Npc is not { } npc) return null;
            return new QuestMarker(scene, npc.X, npc.Y, step.NpcName!, returning ? QuestMarkerKind.Return : QuestMarkerKind.Npc)
            {
                Outline = step.Outline
            };
        }

        var visited = new HashSet<string> { scene };
        var queue = new Queue<(string Scene, QuestPortal? First)>();
        queue.Enqueue((scene, null));
        while (queue.TryDequeue(out var entry))
        {
            foreach (var portal in Data.Maps[entry.Scene].Portals)
            {
                var first = entry.First ?? portal;
                if (portal.Dungeon ? step.Areas?.Contains(portal.Target) == true : portal.Target == step.Scene)
                {
                    return new QuestMarker(scene, first.Position.X, first.Position.Y,
                        first.Dungeon ? "Enter" : MapName(first.Target),
                        first.Dungeon ? QuestMarkerKind.Dungeon : QuestMarkerKind.Portal)
                    {
                        Destination = MapName(portal.Target),
                        Tiles = first.Tiles
                    };
                }
                if (!portal.Dungeon && Data.Maps.ContainsKey(portal.Target) && visited.Add(portal.Target))
                    queue.Enqueue((portal.Target, first));
            }
        }
        return null;
    }

    private static Catalog Load()
    {
        var catalog = Read<Catalog>("QuestCatalog");
        catalog = catalog with { Quests = [.. catalog.Quests, .. Rules.Quests] };
        var markers = Read<Dictionary<string, Calibration>>("QuestMarkers");
        foreach (var (scene, calibration) in markers)
        {
            if (calibration.Portals.Length == 0) continue;
            var map = catalog.Maps.GetValueOrDefault(scene) ?? new QuestMap(MapNameFromId(scene), []);
            var portals = map.Portals.ToList();
            foreach (var exit in calibration.Portals)
            {
                var index = portals.FindIndex(p => p.Target == exit.Target && p.Dungeon == exit.Dungeon);
                if (index < 0) portals.Add(exit);
                else portals[index] = exit;
            }
            catalog.Maps[scene] = map with { Portals = portals.ToArray() };
        }
        foreach (var quest in catalog.Quests)
        for (var i = 0; i < quest.Steps.Length; i++)
        {
            var step = quest.Steps[i];
            if (step.Scene is { } scene && step.NpcName is { } name &&
                markers.GetValueOrDefault(scene)?.Npcs.GetValueOrDefault(name) is { } contact)
                quest.Steps[i] = step with { Npc = contact.Position, Outline = contact.Outline };
        }
        return catalog;
    }

    private static T Read<T>(string resource)
    {
        using var stream = typeof(QuestCatalog).Assembly.GetManifestResourceStream(
            $"FourFoldAccountManager.Core.Quests.{resource}.json");
        return JsonSerializer.Deserialize<T>(stream!)!;
    }
}
