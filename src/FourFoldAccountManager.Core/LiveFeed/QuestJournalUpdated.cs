using System.Text.Json;
using FourFoldAccountManager.Core.Quests;

namespace FourFoldAccountManager.Core.LiveFeed;

public enum QuestStatus { Unavailable, InProgress, Ready, Completed }

public sealed record QuestEntry(QuestStatus Status, int[] Counts)
{
    public bool Active => Status is QuestStatus.InProgress or QuestStatus.Ready;
}

// A complete snapshot for the built-in helper only. Keep catalog IDs and progress, never the JSON.
public sealed record QuestJournalUpdated(IReadOnlyDictionary<string, QuestEntry> Entries, bool Reset = false) : GameEvent
{
    internal static QuestJournalUpdated Read(ref MirrorReader reader)
    {
        var json = reader.ReadString(32768) ?? throw new MirrorFormatException();
        var reset = reader.ReadByte();
        if (reset > 1) throw new MirrorFormatException();
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("entries", out var entries) ||
                entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() > 256)
                throw new MirrorFormatException();

            var known = new Dictionary<string, QuestEntry>();
            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("id", out var id) ||
                    id.ValueKind != JsonValueKind.String) throw new MirrorFormatException();
                var quest = QuestCatalog.Find(id.GetString()?.ToLowerInvariant());
                if (quest is null) continue;
                if (!entry.TryGetProperty("status", out var status) || Number(status) > (int)QuestStatus.Completed)
                    throw new MirrorFormatException();
                var state = (QuestStatus)status.GetInt32();
                int[] counts = [];
                if (entry.TryGetProperty("counts", out var values) && values.ValueKind != JsonValueKind.Null)
                {
                    if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() > 64)
                        throw new MirrorFormatException();
                    counts = values.EnumerateArray().Select(Number).ToArray();
                }
                if (state == QuestStatus.InProgress && counts.Length != quest.Steps.Length - 2 ||
                    !known.TryAdd(quest.Id, new QuestEntry(state, counts)))
                    throw new MirrorFormatException();
            }
            return new QuestJournalUpdated(known, reset == 1);
        }
        catch (JsonException)
        {
            throw new MirrorFormatException();
        }
        catch (InvalidOperationException)
        {
            throw new MirrorFormatException();
        }
    }

    private static int Number(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) && n >= 0
            ? n : throw new MirrorFormatException();
}
