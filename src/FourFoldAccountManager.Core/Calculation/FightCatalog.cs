using System.Text.Json;

namespace FourFoldAccountManager.Core.Calculation;

public sealed record FightEncounter(string Id, int Floor, IReadOnlyList<int> XpByPartySize)
{
    public int Xp(int players, bool doubleXp) =>
        XpByPartySize[players - 1] * (doubleXp ? 2 : 1);
}

public sealed record FightArea(string Id, string Name, bool IsArena, IReadOnlyList<FightEncounter> Encounters)
{
    public int MaxPlayers => Encounters[0].XpByPartySize.Count;
}

// One offline snapshot for the countdown, splits and quest objectives. See tools/verify-fights.py.
public static class FightCatalog
{
    public static IReadOnlyList<FightArea> Areas { get; } = Load();
    private static readonly Dictionary<string, FightArea> ByScene = IndexScenes();

    public static FightArea? Find(string? idOrScene) =>
        idOrScene is null ? null : ByScene.GetValueOrDefault(idOrScene.Trim());

    private static IReadOnlyList<FightArea> Load()
    {
        using var stream = typeof(FightCatalog).Assembly.GetManifestResourceStream(
            "FourFoldAccountManager.Core.Calculation.Fights.json");
        return JsonSerializer.Deserialize<FightArea[]>(stream!)!;
    }

    private static Dictionary<string, FightArea> IndexScenes()
    {
        var scenes = new Dictionary<string, FightArea>(StringComparer.OrdinalIgnoreCase);
        foreach (var area in Areas)
        {
            scenes.Add(area.Id, area);
            if (area.IsArena) scenes.Add(area.Id + "_dungeon", area);
            foreach (var encounter in area.Encounters)
            {
                scenes.Add(encounter.Id, area);
                // Arena room scenes omit the battle suffix. For dungeons the same prefix can be
                // an overworld map, or lead to several different caves, so don't alias it.
                var end = encounter.Id.IndexOf("_battle_", StringComparison.Ordinal);
                if (area.IsArena && end > 0)
                    scenes.TryAdd(encounter.Id[..end], area);
            }
        }
        return scenes;
    }
}
