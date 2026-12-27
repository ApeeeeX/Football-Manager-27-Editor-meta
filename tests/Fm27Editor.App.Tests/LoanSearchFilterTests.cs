using Fm27Editor.App;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public sealed class LoanSearchFilterTests
{
    [Fact]
    public void ExcludesDifferentClubsButKeepsReservesAndUnknownTeams()
    {
        static PlayerRecord Player(ulong playing, ulong contract) => new()
        {
            Address = 1, VtableRva = 0, PlayingTeamAddress = playing, ContractTeamAddress = contract,
            CurrentAbility = 100, PotentialAbility = 120, HomeReputation = 0, CurrentReputation = 0,
            WorldReputation = 0, Height = 180, RawAttributes = [], AttributeScale = 5, Positions = [], Personality = [],
        };
        var module = new PlayersModule();
        var filter = new PlayerFilter
        {
            ExcludeLoanedPlayers = true,
            TeamClubs = new Dictionary<ulong, ulong> { [10] = 100, [11] = 100, [20] = 200 },
        };
        Assert.False(module.MatchesFilter(Player(20, 10), filter));
        Assert.True(module.MatchesFilter(Player(11, 10), filter));
        Assert.True(module.MatchesFilter(Player(30, 10), filter));
        Assert.True(module.MatchesFilter(Player(20, 10), filter with { ExcludeLoanedPlayers = false }));
    }
}
