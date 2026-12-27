using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App.Tests;

public class ReviewSafetyTests
{
    [Theory]
    [InlineData(AppLanguage.English, "vacant post", "first team", "job centre")]
    [InlineData(AppLanguage.Vietnamese, "ghế trống", "đội một", "Trung tâm việc làm")]
    public void Transfer_refusals_suggest_a_next_step(AppLanguage language, string vacancy, string squad, string human)
    {
        LanguageSetting.Set(language);
        try
        {
            Assert.Contains(vacancy, UserMessage.Text(new InvalidOperationException("Manager position already occupied")));
            Assert.Contains(squad, UserMessage.Text(new InvalidOperationException("Cannot verify reserve team membership")));
            Assert.Contains(human, UserMessage.Text(new InvalidOperationException("Human managers and unusual staff objects cannot be moved")));
        }
        finally { LanguageSetting.Set(AppLanguage.English); }
    }

    [Theory]
    [InlineData(AppLanguage.English, "Review mass edit", "Report a bug", "Missing player ID")]
    [InlineData(AppLanguage.Vietnamese, "Xem lại chỉnh sửa hàng loạt", "Báo lỗi", "Thiếu ID")]
    public void Review_at_minimum_width_shows_localized_controls_and_reasons(AppLanguage language, string title, string report, string error)
    {
        AvaloniaTestThread.Run(() =>
        {
            LanguageSetting.Set(language);
            var host = new MainWindow();
            string reason = UserMessage.Text(new InvalidOperationException("Missing player ID or birth date"));
            var plan = new MassPlan("Player", 2, [
                MassRow.Change("A", "Age", "33 · 16-12-1992", "19 · 16-12-2006", () => 1),
                MassRow.Refused("B", "Age", reason)]);
            var window = new MassEditReviewWindow([plan], (_, _, _) => Task.FromResult(1), host);
            try
            {
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                window.Show();
                window.UpdateLayout();
                Assert.Equal(title, window.Title);
                Assert.StartsWith(error, reason);
                var text = window.GetLogicalDescendants().OfType<TextBlock>().ToList();
                Assert.Contains(text, t => t.Text == report);
                Assert.Contains(text, t => t.Text?.Contains(reason) == true);
                foreach (var button in window.GetLogicalDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content is string))
                    Assert.True(button.Bounds.Width + 1 >= button.DesiredSize.Width - button.Margin.Left - button.Margin.Right, $"Clipped: {button.Content}");
                Assert.Equal(1, plan.Selected);
            }
            finally { window.Close(); host.Close(); LanguageSetting.Set(AppLanguage.English); }
        });
    }

    [Fact]
    public void Every_known_vision_objective_has_a_Vietnamese_translation()
    {
        LanguageSetting.Set(AppLanguage.Vietnamese);
        try
        {
            foreach (var name in ClubVisionTypes.All.Values.Concat(ContractLabels.Terms.Values).Concat(RelationCatalog.All.Select(t => t.Name)))
                Assert.True(name != Loc.S(name), $"Missing Vietnamese: {name}");
            foreach (var value in Enum.GetValues<PlayingTime>())
            {
                string translated = ContractLabels.Of(value);
                LanguageSetting.Set(AppLanguage.English);
                string english = ContractLabels.Of(value);
                LanguageSetting.Set(AppLanguage.Vietnamese);
                Assert.True(english != translated, $"Missing Vietnamese: {english}");
            }
            Assert.NotEqual("Connect to the game to search nations.", Loc.S("Connect to the game to search nations."));
            Assert.Equal("Bảng Anh", Loc.S("Pound Sterling"));
            Assert.DoesNotContain("InvalidOperationException", UserMessage.For(new InvalidOperationException("unmapped internal detail")));
        }
        finally { LanguageSetting.Set(AppLanguage.English); }
    }

    [Fact]
    public void Large_term_amounts_cannot_overflow_the_move_now_restriction()
    {
        var terms = new TransferTerms(1_000_000_000, 12, 1_000_000_000, 1, 1_000_000_000, 1, 0, 0, 0, 0, 0, 0, false, 0);
        Assert.True(terms.RequiresScheduledTransfer);
        Assert.False((terms with { Instalments = 0, LeagueApps = 0, InternationalApps = 0, SellOn = 20 }).RequiresScheduledTransfer);
    }

    [Fact]
    public void Unrecorded_undo_path_refuses_a_changed_save()
    {
        var edits = new EditService(null!, null!) { Blocked = () => true };
        bool ran = false;
        Assert.Throws<SaveChangedException>(() => edits.ExecuteUnrecorded(() => ran = true));
        Assert.False(ran);
    }

    [Fact]
    public void Percentage_editor_shows_the_value_not_the_unused_parameter()
    {
        Assert.True(ContractLabels.TermHasValue(3));
        Assert.Null(ContractLabels.TermParameter(3));
        Assert.False(ContractTermRules.IsMoney(3));
    }

    [Fact]
    public void Mass_edit_has_a_visible_report_action_and_change_by_age_starts_at_zero()
    {
        AvaloniaTestThread.Run(() =>
        {
            var host = new MainWindow();
            var window = new MassEditWindow(host);
            try
            {
                window.Show();
                var items = window.GetLogicalDescendants().ToArray();
                Assert.Contains(items.OfType<TextBlock>(), text => text.Text == Loc.T("Report a bug", "Báo lỗi"));
                var age = items.OfType<Grid>().First(g => g.Children.OfType<TextBlock>().Any(t =>
                    t.Text?.StartsWith(Loc.S("Age") + " ") == true));
                var mode = age.Children.OfType<ComboBox>().Single();
                var value = age.Children.OfType<NumericUpDown>().Single();
                mode.SelectedIndex = 2;
                Assert.Equal(0m, value.Value);
                Assert.Equal(-86m, value.Minimum);
                mode.SelectedIndex = 1;
                Assert.Equal(14m, value.Minimum);
                Assert.Equal(100m, value.Maximum);
            }
            finally { window.Close(); host.Close(); }
        });
    }

    [Fact]
    public void Changing_selection_cannot_start_a_second_mass_edit_while_writing()
    {
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        MassEditReviewWindow? window = null;
        int calls = 0;
        AvaloniaTestThread.Run(() =>
        {
            var plan = new MassPlan("Nation", 1, [MassRow.Change("England", "Youth Rating", 100, 90, () => 1)]);
            window = new MassEditReviewWindow([plan], (_, _, _) => { calls++; return completion.Task; });
            window.Show();
            var buttons = window.GetLogicalDescendants().OfType<Button>().ToArray();
            var apply = buttons.Single(b => Equals(b.Content, Loc.F("Apply {0}", Loc.S("Nation"))));
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, calls);
            var confirm = window.GetLogicalDescendants().OfType<CheckBox>().First();
            confirm.IsChecked = true; // Previously Refresh re-enabled Apply here.
            Assert.False(apply.IsEnabled);
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); // Reentry guard must also protect programmatic events.
            Assert.Equal(1, calls);
        });
        completion.SetResult(1);
        AvaloniaTestThread.Run(() => { });
    }
}
