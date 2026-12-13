using FourFoldAccountManager.Core.Calculation;
using Xunit;

namespace FourFoldAccountManager.Core.Tests.Calculation;

public sealed class ClassAverageDefinitionTests
{
    [Theory]
    [InlineData("Charmer", CharacterStat.Hp, 50, 5250)]
    [InlineData("Charmer", CharacterStat.Attack, 5, 60)]
    [InlineData("Charmer", CharacterStat.Magic, 5, 60)]
    [InlineData("Scout", CharacterStat.Hp, 52, 5252)]
    [InlineData("Scout", CharacterStat.Attack, 7, 57)]
    [InlineData("Scout", CharacterStat.Magic, 2, 52)]
    [InlineData("Thaumaturgist", CharacterStat.Hp, 62, 6262)]
    [InlineData("Snow Bandit", CharacterStat.Attack, 6, 76)]
    [InlineData("Snow Bandit", CharacterStat.Sp, 70, 770)]
    public void ClassAveragesPreserveStartingStatsAndApplyOneHundredLevelUps(
        string name, CharacterStat stat, double startingValue, double expected)
    {
        Assert.True(ClassAverageDefinition.TryGet(name, out var definition));
        Assert.Equal(startingValue, definition.Projected(stat, 1));
        Assert.Equal(expected, definition.Projected(stat, 101), 8);
    }
}
