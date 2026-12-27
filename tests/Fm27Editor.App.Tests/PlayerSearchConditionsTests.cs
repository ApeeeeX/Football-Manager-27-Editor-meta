using Fm27Editor.App;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public sealed class PlayerSearchConditionsTests
{
    [Theory]
    [InlineData(false, false, false, false, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, false, false, true)]
    [InlineData(false, false, true, true, true)]
    [InlineData(true, false, true, false, false)]
    public void AndBindsBeforeOr(bool a, bool b, bool c, bool d, bool expected)
    {
        Assert.Equal(expected, PlayerSearchConditions.Evaluate([(false, a), (false, b), (true, c), (false, d)]));
    }

    [Fact]
    public void SplittingPreservesGlobalExclusionsAndSeparatesAttributes()
    {
        var attrs = Enum.GetValues<PlayerAttribute>().Take(2).ToArray();
        var (common, conditions) = PlayerSearchConditions.Split(new PlayerFilter
        {
            ExcludeLoanedPlayers = true, MinAge = 18, MaxAge = 25,
            AttributeThresholds = [new(attrs[0], 12), new(attrs[1], 15)],
            OrConditions = ["Attribute:" + attrs[1]]
        });
        Assert.True(common.ExcludeLoanedPlayers);
        Assert.Empty(common.OrConditions);
        Assert.Equal(3, conditions.Count);
        Assert.Equal("Age", conditions[0].Key);
        Assert.Equal(18, conditions[0].Filter.MinAge);
        Assert.Single(conditions[1].Filter.AttributeThresholds);
        Assert.Single(conditions[2].Filter.AttributeThresholds);
    }
}
