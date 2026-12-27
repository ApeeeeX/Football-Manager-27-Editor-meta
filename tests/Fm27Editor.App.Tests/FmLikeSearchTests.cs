using Avalonia.Controls;
using System.Reflection;
using Fm27Editor.App;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public sealed class FmLikeSearchTests
{
    [Fact]
    public void HeaderRangesAppearImmediatelyAndShowOpenBounds()
    {
        AvaloniaTestThread.Run(() =>
        {
            var dialog = new AttributeFilterDialog(new PlayerFilter(), [], showMca: true, fmLike: true);
            T Field<T>(string name) => (T)typeof(AttributeFilterDialog)
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(dialog)!;
            try
            {
                var conditions = Field<StackPanel>("fmConditionList");
                void Check(string input, string label, string expected)
                {
                    Field<TextBox>(input).Text = "130";
                    var row = conditions.Children.OfType<Grid>().Single(g =>
                        g.Children.OfType<TextBlock>().Any(t => t.Text == label));
                    Assert.Equal(expected, row.Children.OfType<Button>().First().Content);
                }
                Check("minMcaBox", "MCA", ">= 130");
                Check("minCaBox", "CA", ">= 130");
                Check("minPaBox", "PA", ">= 130");
                Field<TextBox>("maxMcaBox").Text = "180";
                var mca = conditions.Children.OfType<Grid>().Single(g =>
                    g.Children.OfType<TextBlock>().Any(t => t.Text == "MCA"));
                Assert.Equal("130 - 180", mca.Children.OfType<Button>().First().Content);
                Field<TextBox>("minAgeBox").Text = "20";
                Assert.Contains(conditions.Children.OfType<Grid>(), g =>
                    g.Children.OfType<TextBlock>().Any(t => t.Text == "Age"));
                Field<TextBox>("minMcaBox").Text = "";
                Field<TextBox>("maxMcaBox").Text = "";
                Assert.DoesNotContain(conditions.Children.OfType<Grid>(), g =>
                    g.Children.OfType<TextBlock>().Any(t => t.Text == "MCA"));
            }
            finally { dialog.Close(); }
        });
    }

    [Fact]
    public void NewFmSearchDefaultsToTwelveForPositions()
    {
        AvaloniaTestThread.Run(() =>
        {
            var dialog = new AttributeFilterDialog(new PlayerFilter(), [], fmLike: true);
            try { Assert.Equal(12, dialog.ResultPositionMinRating); }
            finally { dialog.Close(); }
        });
    }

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
