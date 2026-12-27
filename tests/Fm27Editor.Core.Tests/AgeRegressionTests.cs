using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Tests;

public class AgeRegressionTests
{
    // Independent calendar examples. Do not use the editor's date conversion to build expectations.
    [Theory]
    [InlineData("steam", 0x4EE6638, 0x294, 0x310)]
    [InlineData("gamepass", 0x4AF8408, 0x294, 0x310)]
    [InlineData("mac", 0x56C35E8, 0x394, 0x2D0)]
    [InlineData("touch-mac", 0x5834F60, 0x2E4, 0x220)]
    public void Mixed_squad_ages_follow_the_person_across_birthdays_and_address_reuse(
        string platform, int vtable, int id, int dob)
    {
        var profile = Offsets.OffsetProfile.LoadFile(Path.Combine(AppContext.BaseDirectory,
            "offsets", $"27.2.1+2536568-{platform}.json"));
        var memory = new FakeMemory();
        var repo = new PlayerRepository(memory, profile, TestWorld.ModuleBase);
        var writer = new PlayerWriter(memory, profile, TestWorld.ModuleBase);
        var today = new DateOnly(2026, 12, 15);
        int[] ages = [75, 33, 45, 49, 51, 53, 67];
        var plans = new List<PlayerAgeMassEdit>();
        for (int i = 0; i < ages.Length; i++)
        {
            var row = memory.Map(TestWorld.Mainoo + (ulong)i * 0x1000, 0x700);
            TestWorld.Set64(row, 0, TestWorld.ModuleBase + (ulong)vtable);
            BitConverter.GetBytes(1000 + i).CopyTo(row, id);
            int year = (i % 2 == 0 ? 2026 : 2025) - ages[i];
            var born = new DateOnly(year, 12, 15 + i % 2);
            TestWorld.Set16(row, dob, (short)born.DayOfYear);
            TestWorld.Set16(row, dob + 2, (short)year);
            var player = repo.Reload(TestWorld.Mainoo + (ulong)i * 0x1000)!;
            Assert.Equal(ages[i], player.AgeOn(today));
            plans.Add(PlayerAgeMassEdit.Plan(player, today, MassEditMode.Set, 19)!);
        }
        var stale = plans[3];
        Assert.True(memory.TryWrite(stale.Player.Address + (ulong)id, BitConverter.GetBytes(9999)));
        int before = memory.Writes;
        Assert.Throws<StaleObjectException>(() => stale.Apply(repo, writer, today));
        Assert.Equal(before, memory.Writes);
        foreach (var plan in plans.AsEnumerable().Reverse().Where(p => p != stale))
            plan.Apply(repo, writer, today);
        var fresh = new PlayerRepository(memory, profile, TestWorld.ModuleBase);
        for (int i = 0; i < ages.Length; i++)
        {
            var person = fresh.Reload(plans[i].Player.Address)!;
            Assert.Equal(i == 3 ? 9999 : 1000 + i, person.Id);
            if (i == 3) { Assert.Equal(stale.Player.DateOfBirth, person.DateOfBirth); continue; }
            Assert.Equal(i % 2 == 0 ? new DateOnly(2007, 12, 15) : new DateOnly(2006, 12, 16), person.DateOfBirth);
            Assert.Equal(19 + i % 2, person.AgeOn(today.AddDays(1)));
        }
    }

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
