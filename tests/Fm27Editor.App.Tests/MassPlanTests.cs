using Fm27Editor.App;

namespace Fm27Editor.App.Tests;

public class MassPlanTests
{
    sealed record Target(ulong Address, int Id, int Age);

    [Theory]
    [InlineData(2007, 1)]
    [InlineData(2006, 0)]
    public void A_shared_birthday_is_written_once_or_refused_on_conflict(int coachYear, int expected)
    {
        int writes = 0;
        MassRow Birth(int year) => MassRow.Change("Alex", "Age", 33, 2026 - year, () => ++writes,
            (123, new DateOnly(year, 2, 28)));
        List<MassPlan> plans = [new("Player", 1, [Birth(2007)]), new("Coach", 1, [Birth(coachYear)])];
        MassPlan.ResolveSharedBirths(plans, [123]);
        Assert.Equal(expected, plans.Sum(p => p.Selected));
        Assert.False(plans[1].Rows[0].CanApply);
        Assert.NotEmpty(plans[1].Rows[0].Note);
        foreach (var row in plans.SelectMany(p => p.Rows).Where(r => r.Include && r.CanApply))
        {
            Assert.True(row.SharedBirth);
            row.Apply!();
        }
        Assert.Equal(expected, writes);
    }

    [Fact]
    public void Review_refreshes_values_without_broadening_a_selection_or_reusing_an_address()
    {
        Target[] all = [new(1, 7, 19), new(2, 8, 29)];
        IReadOnlyList<Target> Refresh(params Target[] rows) => MassEditWindow.RefreshTargets(rows, t => t.Address,
            t => t.Id, at => all.Single(t => t.Address == at), () => all);
        Assert.Empty(Refresh());
        Assert.Equal(19, Assert.Single(Refresh(new Target(1, 7, 33))).Age);
        Assert.Single(Refresh(Enumerable.Repeat(all[0], 1001).ToArray()));
        Assert.Throws<Fm27Editor.Core.Players.StaleObjectException>(() => Refresh(new Target(1, 42, 19)));
    }

    [Fact]
    public void The_summary_counts_targets_fields_and_only_the_changes_that_will_be_written()
    {
        var applied = 0;
        var rows = new List<MassRow>
        {
            MassRow.Change("A", "Condition", 6000, 7000, () => { applied++; return 1; }),
            MassRow.Change("B", "Condition", 6000, 7000, () => { applied++; return 1; }),
            MassRow.Change("C", "Sharpness", 5000, 9000, () => { applied++; return 1; }),
            MassRow.Refused("D", "Condition", "Condition must be between 5000 and 10000"),
        };
        rows.Add(new MassRow { Name = "E", Field = "Condition", Problem = "refused but ticked", Include = true });   // a ticked line that cannot be written
        rows[1].Include = false;                                    // the player left out in the review table
        var plan = new MassPlan("Player", 5, rows);
        Assert.Equal(2, plan.Selected);                             // A and C: B is unticked, D is refused
        Assert.Equal(2, plan.Fields);                               // Condition and Sharpness
        Assert.Equal("5 players, 2 field(s), 2 change(s) selected", plan.Summary("players"));
        Assert.False(rows[3].CanApply);
        Assert.False(rows[3].Include);
        Assert.Equal("Condition must be between 5000 and 10000", rows[3].Note);
        foreach (var row in rows.Where(r => r.Include && r.CanApply)) row.Apply!();
        Assert.Equal(2, applied);
    }

    [Fact]
    public void An_action_line_stands_for_all_targets_and_has_no_before_value()
    {
        var row = MassRow.Action("1,234 players", "Preset", "All-in-one", () => 1234);
        Assert.Equal("", row.Before);
        Assert.Equal("All-in-one", row.After);
        Assert.True(row.CanApply && row.Include);
        Assert.Equal(1234, row.Apply!());
    }
}
