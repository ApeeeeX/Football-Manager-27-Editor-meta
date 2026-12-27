using Fm27Editor.App;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public sealed class EuNationalitySearchTests
{
    [Theory]
    [InlineData("France", ForeignQuotaStatus.Exempt)]
    [InlineData("Ireland", ForeignQuotaStatus.Exempt)]
    [InlineData("Czech Republic", ForeignQuotaStatus.Exempt)]
    [InlineData("Portugal", ForeignQuotaStatus.Exempt)]
    [InlineData("England", ForeignQuotaStatus.Unknown)]
    [InlineData("United Kingdom", ForeignQuotaStatus.Unknown)]
    [InlineData("Norway", ForeignQuotaStatus.Exempt)]
    [InlineData("Switzerland", ForeignQuotaStatus.Exempt)]
    [InlineData(null, ForeignQuotaStatus.Unknown)]
    public void RecognizesQuotaExemptions(string? country, ForeignQuotaStatus expected) =>
        Assert.Equal(expected, ForeignRegistrationQuota.Classify(16, [country], complete: true));

    [Fact]
    public void FilterIsOffByDefault()
    {
        var player = new PlayerRecord
        {
            Address = 1, VtableRva = 0, CurrentAbility = 100, PotentialAbility = 120,
            HomeReputation = 0, CurrentReputation = 0, WorldReputation = 0, Height = 180,
            RawAttributes = [], AttributeScale = 5, Positions = [], Personality = [],
            Nationality = new NationInfo(1, "Brazil", null),
        };
        var module = new PlayersModule();
        Assert.True(module.MatchesFilter(player, new PlayerFilter()));
        Assert.False(new PlayerFilter().ForeignQuotaOnly);
        // The general filter defers quota classification to the dedicated search cache.
        Assert.True(module.MatchesFilter(player, new PlayerFilter { ForeignQuotaOnly = true }));
    }
}
