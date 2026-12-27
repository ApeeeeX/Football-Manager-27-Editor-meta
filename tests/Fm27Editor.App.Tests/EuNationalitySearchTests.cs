using Fm27Editor.App;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public sealed class EuNationalitySearchTests
{
    [Theory]
    [InlineData("France", true)]
    [InlineData("Ireland", true)]
    [InlineData("Czech Republic", true)]
    [InlineData("Portugal", true)]
    [InlineData("England", false)]
    [InlineData("United Kingdom", false)]
    [InlineData("Norway", false)]
    [InlineData("Switzerland", false)]
    [InlineData(null, false)]
    public void RecognizesEuMemberCountries(string? country, bool expected) =>
        Assert.Equal(expected, EuNationalities.Contains(country));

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
        Assert.False(module.MatchesFilter(player, new PlayerFilter { EuNationalsOnly = true }));
    }
}
