using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Tests;

public class AgeRegressionTests
{
    [Theory]
    [InlineData(1993, 7, 29, 19, 2007, 7, 29)]
    [InlineData(1986, 12, 18, 19, 2006, 12, 18)]
    [InlineData(2001, 12, 15, 45, 1981, 12, 15)]
    [InlineData(2000, 2, 29, 19, 2007, 2, 28)]
    [InlineData(2000, 2, 29, 18, 2008, 2, 29)]
    public void Reviewed_age_survives_the_real_writer_and_reader(int y, int m, int d, int age, int ey, int em, int ed)
    {
        var w = new TestWorld();
        var repo = new PlayerRepository(w.Memory, w.Profile, TestWorld.ModuleBase);
        var writer = new PlayerWriter(w.Memory, w.Profile, TestWorld.ModuleBase);
        var today = new DateOnly(2026, 12, 15);
        var born = new DateOnly(y, m, d);
        Assert.True(w.Memory.TryWrite(TestWorld.Mainoo + 0x294, BitConverter.GetBytes(12345)));
        Assert.True(w.Memory.TryWrite(TestWorld.Mainoo + 0x310, [.. BitConverter.GetBytes((short)born.DayOfYear), .. BitConverter.GetBytes((short)y)]));
        var other = w.Bytes(TestWorld.Yamal + 0x310, 4);
        var player = repo.Reload(TestWorld.Mainoo)!;
        var change = PlayerAgeMassEdit.Plan(player, today, MassEditMode.Set, age)!;
        Assert.Equal(new DateOnly(ey, em, ed), change.BirthDate);
        int writes = w.Memory.Writes;
        Assert.Throws<StaleObjectException>(() => change.Apply(repo, writer, today.AddDays(1)));
        Assert.Equal(writes, w.Memory.Writes);
        change.Apply(repo, writer, today);
        var actual = repo.Reload(player.Address)!;
        Assert.Equal(new DateOnly(ey, em, ed), actual.DateOfBirth);
        Assert.Equal(age, actual.AgeOn(today));
        Assert.Null(PlayerAgeMassEdit.Plan(actual, today, MassEditMode.Set, age));
        Assert.Throws<StaleObjectException>(() => change.Apply(repo, writer, today));
        var delta = PlayerAgeMassEdit.Plan(actual, today, MassEditMode.Change, -2)!;
        delta.Apply(repo, writer, today);
        Assert.Equal(age - 2, repo.Reload(player.Address)!.AgeOn(today));
        Assert.Equal(other, w.Bytes(TestWorld.Yamal + 0x310, 4));
    }

    [Fact]
    public void Age_round_trips_across_birthdays_leap_days_and_limits()
    {
        foreach (int year in new[] { 2024, 2025, 2026, 2028 })
        foreach (var day in new[] { (1,1), (2,27), (2,28), (3,1), (12,31) })
        foreach (var birthday in new[] { (1,1), (2,28), (2,29), (3,1), (12,31) })
        for (int age = 14; age <= 100; age++)
        {
            var today = new DateOnly(year, day.Item1, day.Item2);
            var born = new DateOnly(2000, birthday.Item1, birthday.Item2);
            var result = StaffDetailsMassEdit.BornForAge(born, age, today);
            Assert.Equal(age, StaffDetailsMassEdit.AgeOn(result, today));
            Assert.Equal(born.Month, result.Month);
            if (birthday != (2,29)) Assert.Equal(born.Day, result.Day);
        }
    }
}
