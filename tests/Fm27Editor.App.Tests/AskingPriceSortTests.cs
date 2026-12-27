using Fm27Editor.App;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public sealed class AskingPriceSortTests
{
    [Theory]
    [InlineData(true, "3,2,1,4")]
    [InlineData(false, "1,2,3,4")]
    public void SortsNumericallyWithUnknownPricesLast(bool descending, string expected)
    {
        static PlayerRecord Player(ulong id, long? price) => new()
        {
            Address = id, VtableRva = 0, CurrentAbility = 100, PotentialAbility = 120,
            HomeReputation = 0, CurrentReputation = 0, WorldReputation = 0, Height = 180,
            RawAttributes = [], AttributeScale = 5, Positions = [], Personality = [], AskingPrice = price,
        };
        var players = new[] { Player(2, 20), Player(4, null), Player(3, 100), Player(1, 5) };
        var sorted = new PlayersModule().FilterAndSort(players, new PlayerFilter(), new PlayerSortSpec(PlayerSortKey.AskingPrice, descending));
        Assert.Equal(expected, string.Join(",", sorted.Select(p => p.Address)));
    }
}
