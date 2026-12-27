using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Nations;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Stadiums;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.App;

internal sealed partial class MassEditWindow
{
    MassRow[] Guarded(string field, Func<IEnumerable<MassRow>> plan)
    {
        try { return plan().ToArray(); }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException or ArgumentException or StaleObjectException)
        { return [MassRow.Refused(Loc.S("(every target)"), field, UserMessage.Text(ex))]; }
    }

    MassPlan CoachPlan()
    {
        var session = backend.Session;
        if (!planCoachMatch && !planFields.Any(f => f.ModeIndex != ModeNone &&
            f.Kind is Kind.StaffField or Kind.StaffAttribute or Kind.StaffPersonality or Kind.StaffWage or Kind.StaffDetail))
            return new MassPlan("Coach", 0, []);
        var staff = RefreshTargets(StaffTargets(), p => session.Profile.Staff?.DirectStaffVector == true ? p.StaffAddress : p.Address, p => p.Id,
            session.Staff.Reload, () => session.Staff.LoadAll());
        var rows = new List<MassRow>();
        foreach (var row in planFields.Where(f => f.ModeIndex != ModeNone))
        {
            var mode = row.ModeIndex == ModeSet ? MassEditMode.Set : MassEditMode.Change;
            switch (row.Kind)
            {
                case Kind.StaffField:
                    rows.AddRange(Guarded(row.Label, () => StaffMassEdit.Plan(staff, (StaffMassField)row.Index, mode, (int)row.Number)
                        .Select(c => MassRow.Change(c.Staff.DisplayName, row.Label, c.Before, c.After, () =>
                        {
                            StaffMassEdit.Apply(c, session.Staff, session.StaffWriter);
                            if (c.Field == StaffMassField.CurrentAbility && backend.Freezer?.Staff.Any(f => f.Id == c.Staff.Id) == true &&
                                session.Staff.ReloadSame(c.Staff) is { } written)
                                backend.AcceptFrozenStaffAbility(written);
                            return 1;
                        }, parts: c.Field is StaffMassField.CurrentAbility or StaffMassField.PotentialAbility ? 2 : 3))));
                    break;
                case Kind.StaffAttribute:
                    rows.AddRange(Guarded(row.Label, () => StaffAttributeMassEdit.Plan(staff, (StaffAttribute)row.Index, mode, (int)row.Number, session.StaffWriter)
                        .Select(c => MassRow.Change(c.Staff.DisplayName, row.Label, c.Before, c.After, () =>
                        {
                            StaffAttributeMassEdit.Apply(c, session.Staff, session.StaffWriter);
                            if (backend.Freezer?.Staff.Any(f => f.Id == c.Staff.Id) == true && session.Staff.ReloadSame(c.Staff) is { } written)
                                backend.AcceptFrozenStaffEdit(written, c.Field);
                            return 1;
                        }, ratingScale: session.Profile.Staff!.Attributes[c.Field].Scaled ? session.Profile.AttributeScale : 1))));
                    break;
                case Kind.StaffPersonality:
                    rows.AddRange(Guarded(row.Label, () => StaffPersonalityMassEdit.Plan(staff, (StaffPersonality)row.Index, mode, (int)row.Number)
                        .Select(c => MassRow.Change(c.Staff.DisplayName, row.Label, c.Before, c.After, () => { StaffPersonalityMassEdit.Apply(c, session.Staff, session.StaffWriter); return 1; }))));
                    break;
                case Kind.StaffDetail:
                    rows.AddRange(Guarded(row.Label, () => CoachDetailPlan(staff, row, mode)
                        .Select(c => MassRow.Change(c.AgeDate != null ? $"{c.Staff.DisplayName} (#{c.Staff.Id})" : c.Staff.DisplayName, row.Label,
                            c.AgeDate != null ? $"{c.Before} · {Fm27Editor.Core.Settings.DateSetting.Format(c.Staff.DateOfBirth)}" : ShowDetail(row, c.Before),
                            c.AgeDate != null ? $"{c.After} · {Fm27Editor.Core.Settings.DateSetting.Format(c.BirthDate)}" : ShowDetail(row, c.After),
                            () =>
                            {
                                if (c.AgeDate is { } date && session.ReadGameDate() != date) throw new StaleObjectException("Game date changed since review");
                                StaffDetailsMassEdit.Apply(c, session.Staff);
                                return 1;
                            }, c.BirthDate is { } birth ? (c.Staff.Id, birth) : null))));
                    break;
                case Kind.StaffWage:
                    rows.AddRange(Guarded(row.Label, () => StaffWageMassEdit.Plan(staff, session.StaffContracts, mode, (int)row.Number).Changes
                        .Select(c => MassRow.Change(c.Staff.DisplayName, row.Label, c.Before, c.After, () => { StaffWageMassEdit.Apply(c, session.Staff, session.StaffContracts); return 1; }))));
                    break;
            }
        }
        if (planCoachMatch)
            foreach (var person in staff.Where(p => p.CurrentAbility != p.PotentialAbility))
            {
                if (person.PotentialAbility is < 1 or > 200 || person.CurrentAbility is < 1 or > 200)
                {
                    rows.Add(MassRow.Refused(person.DisplayName, "Current Ability", Loc.S("Value is outside the allowed range")));
                    continue;
                }
                rows.Add(MassRow.Change(person.DisplayName, "Current Ability", person.CurrentAbility, person.PotentialAbility, () =>
                {
                    if (session.Staff.ReloadSame(person)?.PotentialAbility != person.PotentialAbility)
                        throw new StaleObjectException("Potential ability changed");
                    StaffMassEdit.Apply(new(person, StaffMassField.CurrentAbility, person.CurrentAbility, person.PotentialAbility), session.Staff, session.StaffWriter);
                    if (session.Staff.ReloadSame(person) is { } written) backend.AcceptFrozenStaffAbility(written);
                    return 1;
                }));
            }
        return new MassPlan("Coach", staff.Count, rows);
    }

    MassPlan ClubPlan()
    {
        var session = backend.Session;
        var clubs = ClubTargets();
        var rows = new List<MassRow>();
        ILookup<ulong, StadiumRecord>? stadiums = null;
        // Only this scope's rows: every scope's fields share one list, and an index means a different field in each.
        foreach (var row in planFields.Where(f => f.ModeIndex != ModeNone && f.Kind is Kind.ClubField or Kind.StadiumField))
        {
            var mode = row.ModeIndex == ModeSet ? MassEditMode.Set : MassEditMode.Change;
            if (row.Kind == Kind.StadiumField)
            {
                stadiums ??= session.Stadiums.LoadAll().Where(s => s.Owner != null).ToLookup(s => s.Owner!.Address);
                foreach (var club in clubs)
                {
                    var matches = stadiums[club.Address];
                    if (matches.FirstOrDefault() is not { } stadium || matches.Skip(1).Any())
                    {
                        rows.Add(MassRow.Refused(club.DisplayName, row.Label, matches.Any()
                            ? Loc.T("Several stadiums. Edit one directly.", "Có nhiều sân. Hãy chọn sân để sửa trực tiếp.")
                            : Loc.T("No stadium linked to this club", "Không có sân liên kết với CLB này")));
                        continue;
                    }
                    rows.AddRange(Guarded(row.Label, () => StadiumMassEdit.Plan([club], [stadium], (StadiumField)row.Index, mode, row.Number, row.Min, row.Max,
                        session.Memory, session.Profile, session.ModuleBase)
                        .Select(c => MassRow.Change(c.Club.DisplayName, row.Label, Money(row, c.Before), Money(row, c.After),
                            () => { StadiumMassEdit.Apply(c, session.Memory, session.Profile, session.ModuleBase); return 1; }))));
                }
                continue;
            }
            rows.AddRange(Guarded(row.Label, () => ClubMassEdit.Plan(clubs, (ClubField)row.Index, mode, row.Number, row.Min, row.Max, session.Memory, session.Profile, session.ModuleBase)
                .Select(c => MassRow.Change(c.Club.DisplayName, row.Label, c.Before, c.After,
                    () => { ClubMassEdit.Apply(c, session.Memory, session.Profile, session.ModuleBase); backend.AcceptFrozenClubEdit(c.Club, c.Field); return 1; }))));
        }
        return new MassPlan("Club", clubs.Count, rows);
    }

    /// <summary>Club money in the review is written in the display currency, as on the club screen.</summary>
    static object Money(FieldInput row, long value) =>
        ClubFieldInfo.All.FirstOrDefault(m => (int)m.Field == row.Index)?.DisplayKind == ClubDisplayKind.Money
            ? Fm27Editor.Core.Settings.CurrencySetting.Format(value) : value;

    MassPlan NationPlan()
    {
        var session = backend.Session;
        var nations = NationTargets();
        var rows = new List<MassRow>();
        // Only this scope's rows: every scope's fields share one list, and an index means a different field in each.
        foreach (var row in planFields.Where(f => f.ModeIndex != ModeNone && f.Kind == Kind.NationField))
        {
            var field = (NationField)row.Index;
            var mode = row.ModeIndex == ModeSet ? MassEditMode.Set : MassEditMode.Change;
            rows.AddRange(Guarded(row.Label, () => NationMassEdit.Plan(nations, session.NationFields, field, mode, row.Number)
                .Select(c => MassRow.Change(c.Nation.DisplayName, row.Label, NationLabels.FormatValue(field, c.Before), NationLabels.FormatValue(field, c.After),
                    () => { NationMassEdit.Apply(c, session.NationFields); return 1; }))));
        }
        return new MassPlan("Nation", nations.Count, rows);
    }
}
