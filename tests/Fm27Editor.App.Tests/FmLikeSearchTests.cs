using Fm27Editor.App;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public sealed class FmLikeSearchTests
{
    [Fact]
    public void OpensWithExistingPositionCriteriaAndWithoutForeignQuota()
    {
        AvaloniaTestThread.Run(() =>
        {
            var dialog = new AttributeFilterDialog(new PlayerFilter
            {
                Positions = [PlayerPosition.Goalkeeper],
                PositionMinRating = 12,
                ForeignQuotaOnly = true,
            }, [], fmLike: true);
            try
            {
                Assert.Equal("Player", dialog.SelectedScope);
                Assert.Contains(PlayerPosition.Goalkeeper, dialog.ResultPositionThresholds.Keys);
                Assert.Equal(12, dialog.ResultPositionMinRating);
                Assert.False(dialog.ResultForeignQuotaOnly);
            }
            finally { dialog.Close(); }
        });
    }
}
