using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Players;

/// <summary>The same date is displayed in review, written and checked after the change.</summary>
public sealed record PlayerAgeMassEdit(PlayerRecord Player, DateOnly Today, DateOnly BirthDate, int Age)
{
    /// <summary>Player-coaches can appear in both catalogues. Match the physical date as well as the ID.</summary>
    public static HashSet<int> SharedBirthDates(IEnumerable<PlayerRecord> players, IEnumerable<StaffRecord> staff,
        Offsets.OffsetProfile profile)
    {
        if (profile.Staff is not { } offsets) return [];
        var dates = staff.Where(s => s.Id > 0)
            .Select(s => (s.Id, Date: checked(s.Address + (ulong)offsets.DateOfBirth))).ToHashSet();
        return players.Where(p => p.Id is > 0 && dates.Contains((p.Id.Value,
                checked(p.Address + (ulong)profile.PlayerOffset(p.VtableRva, profile.Fields.DateOfBirth)))))
            .Select(p => p.Id!.Value).ToHashSet();
    }

    public static PlayerAgeMassEdit? Plan(PlayerRecord player, DateOnly today, MassEditMode mode, long value)
    {
        if (player.Id is not > 0 || player.DateOfBirth is not { } born || player.AgeOn(today) is not { } before)
            throw new InvalidOperationException("Missing player ID or birth date");
        int age = (int)MassEditValue.Resolve(mode, before, value, 14, 100);
        if (before == age) return null;
        var date = StaffDetailsMassEdit.BornForAge(born, age, today);
        if (date.Year is < 1900 or > 2100 || StaffDetailsMassEdit.AgeOn(date, today) != age)
            throw new ArgumentOutOfRangeException(nameof(value), "Birth date is outside the supported range");
        return new(player, today, date, age);
    }

    public void Apply(PlayerRepository players, PlayerWriter writer, DateOnly? currentDate)
    {
        if (currentDate != Today || Player.Id is not > 0 || Player.DateOfBirth is not { } born ||
            StaffDetailsMassEdit.BornForAge(born, Age, Today) != BirthDate)
            throw new StaleObjectException("Game date or reviewed birth date changed");
        writer.ApplyPage(Player, page => page.Writer.SetDateOfBirth(Player, BirthDate), () =>
        {
            var fresh = players.Reload(Player.Address);
            if (fresh is null || fresh.Id != Player.Id || fresh.DateOfBirth != BirthDate || fresh.AgeOn(Today) != Age)
                throw new StaleObjectException("Age did not match review after writing");
        });
    }
}
