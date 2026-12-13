using FourFoldAccountManager.Core.LiveFeed;
using Xunit;

namespace FourFoldAccountManager.Core.Tests.LiveFeed;

public sealed class QuestJournalDecoderTests
{
    [Fact]
    public void JournalKeepsOnlyRecognizedProgressForTheBuiltInHelper()
    {
        Assert.Equal(257704684, MirrorHash.StableHash(GameMessageDecoder.QuestJournalSignature));
        const string json = """
            {"entries":[{"id":"TOWN-ROAD-LEDGER","status":1,"counts":[0],"objectiveVersion":0},
                        {"id":"badger-master","status":2,"counts":[1,1,1,1,1]},
                        {"id":"grimalkin-sweep","status":3},{"id":"future-quest","status":1,"counts":[0]}]}
            """;
        var result = GameMessageDecoder.DecodeBatch(MirrorWriter.Batch(Journal(json, 1)));
        var journal = Assert.IsType<QuestJournalUpdated>(Assert.Single(result.Events));
        Assert.True(journal.Reset);
        Assert.Equal(3, journal.Entries.Count);
        Assert.Equal(QuestStatus.InProgress, journal.Entries["town-road-ledger"].Status);
        Assert.Equal(QuestStatus.Ready, journal.Entries["badger-master"].Status);
        Assert.Equal(QuestStatus.Completed, journal.Entries["grimalkin-sweep"].Status);
        Assert.Null(LiveFeedPayloads.ForPlugins(Guid.NewGuid(), journal, DateTimeOffset.UnixEpoch));
    }

    [Theory]
    [InlineData("bad json")]
    [InlineData("{}")]
    [InlineData("""{"entries":[{"id":"town-road-ledger","status":4}]}""")]
    [InlineData("""{"entries":[{"id":"town-road-ledger","status":1,"counts":[]}]}""")]
    [InlineData("""{"entries":[{"id":"town-road-ledger","status":1,"counts":[-1]}]}""")]
    [InlineData("""{"entries":[{"id":"town-road-ledger","status":2},{"id":"town-road-ledger","status":3}]}""")]
    public void InvalidOptionalJournalDoesNotDisableTheLiveFeed(string json)
    {
        var result = GameMessageDecoder.DecodeBatch(MirrorWriter.Batch(
            Journal(json), Journal("""{"entries":[]}""", 2),
            MirrorWriter.Rpc(GameMessageDecoder.CloseHudSignature, [0])));
        Assert.Equal(0, result.Failures);
        Assert.Equal(2, result.Malformed);
        Assert.IsType<BattleEnded>(Assert.Single(result.Events));
    }

    private static byte[] Journal(string json, byte reset = 0) => MirrorWriter.Rpc(
        GameMessageDecoder.QuestJournalSignature, new MirrorWriter().String(json).Byte(reset).ToArray());
}
