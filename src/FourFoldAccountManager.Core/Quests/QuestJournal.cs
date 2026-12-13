using FourFoldAccountManager.Core.LiveFeed;

namespace FourFoldAccountManager.Core.Quests;

// Full snapshots have no timestamps. Use journal order for ties, then keep the order of observed changes.
public sealed class QuestJournal
{
    public QuestJournal(QuestJournalUpdated snapshot, QuestJournal? previous = null)
    {
        Entries = snapshot.Entries;
        if (snapshot.Reset) previous = null;
        var recent = previous?.ActiveIds.Where(id => Entries.GetValueOrDefault(id)?.Active == true).ToList() ?? [];
        foreach (var (id, entry) in Entries)
        {
            if (!entry.Active) continue;
            var old = previous?.Entries.GetValueOrDefault(id);
            if (old?.Status == entry.Status && entry.Counts.SequenceEqual(old.Counts)) continue;
            recent.Remove(id);
            recent.Insert(0, id);
        }
        ActiveIds = recent;
    }

    public IReadOnlyDictionary<string, QuestEntry> Entries { get; }
    public IReadOnlyList<string> ActiveIds { get; }

    public QuestProgress Progress(Quest quest, QuestProgress current)
    {
        var entry = Entries.GetValueOrDefault(quest.Id);
        if (entry is null || entry.Status == QuestStatus.Unavailable) return new QuestProgress();
        if (entry.Status == QuestStatus.Completed) return new QuestProgress(quest.Steps.Length);
        var turnIn = quest.Steps.Length - 1;
        if (entry.Status == QuestStatus.Ready) return new QuestProgress(turnIn);

        // The giver and turn-in are guide steps only. A clear is one journal objective for the whole area.
        bool Done(int step) => entry.Counts[step - 1] >= quest.Steps[step].Count;
        var index = 1;
        while (index < turnIn && Done(index)) index++;
        if (index == turnIn) return new QuestProgress(turnIn);
        if (quest.Steps[index].Clear)
            return current.Step == index ? current : new QuestProgress(index);
        var progress = new QuestProgress(index, entry.Counts[index - 1]);
        var ahead = progress.LaterHunts(quest).Where(Done).ToArray();
        return ahead.Length == 0 ? progress : progress with { DefeatedAhead = ahead };
    }
}
