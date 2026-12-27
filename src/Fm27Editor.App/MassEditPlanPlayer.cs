using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

internal sealed partial class MassEditWindow
{
    /// <summary>A line for one person's value; null when the value would not change.</summary>
    MassRow? PerPerson(string name, FieldInput row, MassEditMode mode, long before, Action<long> write)
    {
        try
        {
            long after = Target(row, mode, before);
            return after == before ? null : MassRow.Change(name, row.Label, before, after, () => { write(after); return 1; });
        }
        catch (ArgumentOutOfRangeException ex) { return MassRow.Refused(name, row.Label, UserMessage.Text(ex)); }
    }

    MassPlan PlayerPlan()
    {
        var session = backend.Session;
        if (!planPlayerMatch && !planPresetAll && !planPresetTu && !planInjuryClear && planInjuryType is null &&
            !planMoveStates.Any(s => s != 0) && planContractStatus <= 0 && planContractType <= 0 && planClauseType <= 0 &&
            !planFields.Any(f => f.ModeIndex != ModeNone && f.Kind is Kind.PlayerAttribute or Kind.PlayerQuality or Kind.PlayerPersonality
                or Kind.PlayerPosition or Kind.PlayerWage or Kind.PlayerField or Kind.PlayerScalar or Kind.PlayerDetail))
            return new MassPlan("Player", 0, []);
        var players = RefreshTargets(PlayerTargets(), p => p.Address, p => p.Id,
            session.Players.Reload, () => session.Players.LoadAll());
        var rows = new List<MassRow>();
        foreach (var row in planFields.Where(f => f.ModeIndex != ModeNone))
        {
            var mode = row.ModeIndex == ModeSet ? MassEditMode.Set : MassEditMode.Change;
            switch (row.Kind)
            {
                case Kind.PlayerAttribute:
                    rows.AddRange(Guarded(row.Label, () => PlayerMassEdit.Plan(players, (PlayerAttribute)row.Index, mode, (int)row.Number)
                        .Select(c => MassRow.Change(c.Player.DisplayName, row.Label, c.Before, c.After, () =>
                        {
                            var fresh = PlayerMassEdit.Apply(c, session.Players, session.Writer);
                            if (backend.Freezer?.Players.Any(f => f.Id == fresh.Id) == true)
                                backend.AcceptFrozenEdit(fresh, c.Attribute.ToString());
                            return 1;
                        }, ratingScale: c.Player.AttributeScale))));
                    break;
                case Kind.PlayerQuality:
                    rows.AddRange(Guarded(row.Label, () => PlayerQualityMassEdit.Plan(players, (PlayerQuality)row.Index, mode, (int)row.Number)
                        .Select(c => MassRow.Change(c.Player.DisplayName, row.Label, c.Before, c.After, () => { PlayerQualityMassEdit.Apply(c, session.Players, session.Writer); return 1; }))));
                    break;
                case Kind.PlayerPersonality:
                    rows.AddRange(players.Select(p => PerPerson(p.DisplayName, row, mode, p.PersonalityValue((PersonalityAttribute)row.Index),
                        after => session.Writer.ApplyVerified(p, session.Players, w => w.SetPersonality(p, (PersonalityAttribute)row.Index, (int)after),
                            fresh => fresh.PersonalityValue((PersonalityAttribute)row.Index) == after, row.Label))).OfType<MassRow>());
                    break;
                case Kind.PlayerPosition:
                    rows.AddRange(players.Select(p => PerPerson(p.DisplayName, row, mode, p.Position((PlayerPosition)row.Index),
                        after => session.Writer.ApplyVerified(p, session.Players, w => w.SetPosition(p, (PlayerPosition)row.Index, (int)after),
                            fresh => fresh.Position((PlayerPosition)row.Index) == after, row.Label))).OfType<MassRow>());
                    break;
                case Kind.PlayerWage:
                    rows.AddRange(Guarded(row.Label, () => PlayerWageMassEdit.Plan(players, mode, (int)row.Number)
                        .Select(c => MassRow.Change(c.Player.DisplayName, row.Label, c.Before, c.After, () => { PlayerWageMassEdit.Apply(c, session.Players, session.Contracts); return 1; }))));
                    break;
                case Kind.PlayerField:
                {
                    var access = session.PlayerFields;
                    var field = (PlayerField)row.Index;
                    foreach (var p in players)
                    {
                        if (access.Read(p, field) is not { } before) continue;
                        var line = PerPerson(p.DisplayName, row, mode, before, after => session.Writer.ApplyPage(p, page => page.Set(field, before, after), () => { }));
                        if (line is { Problem: null }) { try { access.ValidateValue(field, long.Parse(line.After)); } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { line = MassRow.Refused(p.DisplayName, row.Label, UserMessage.Text(ex)); } }
                        if (line is not null) rows.Add(line);
                    }
                    break;
                }
                case Kind.PlayerDetail when row.Index == DetailAge:
                {
                    var today = session.ReadGameDate() ?? throw new InvalidOperationException(Loc.S("The in-game date could not be read"));
                    foreach (var p in players)
                    {
                        try
                        {
                            if (PlayerAgeMassEdit.Plan(p, today, mode, row.Number) is not { } change) continue;
                            rows.Add(MassRow.Change($"{p.DisplayName} (#{p.Id})", row.Label,
                                $"{p.AgeOn(today)} · {Fm27Editor.Core.Settings.DateSetting.Format(p.DateOfBirth)}", $"{change.Age} · {Fm27Editor.Core.Settings.DateSetting.Format(change.BirthDate)}",
                                () => { change.Apply(session.Players, session.Writer, session.ReadGameDate()); return 1; }, (p.Id!.Value, change.BirthDate)));
                        }
                        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                        {
                            rows.Add(MassRow.Refused(p.DisplayName, row.Label, UserMessage.Text(ex)));
                        }
                    }
                    break;
                }
                case Kind.PlayerDetail when row.Index == DetailNationality:
                {
                    if (nationChoices.FirstOrDefault(n => n.Id == row.Number) is not { Address: not 0 } nation) { rows.Add(MassRow.Refused(Loc.S("(every target)"), row.Label, Loc.S("Choose a nation"))); break; }
                    var record = new Fm27Editor.Core.Nations.NationRecord(nation.Address, nation.Id, nation.Name, null);
                    foreach (var p in players)
                    {
                        if (p.Nationality is not { } current || current.Address == nation.Address) continue;
                        rows.Add(MassRow.Change(p.DisplayName, row.Label, current.Name ?? "", nation.Name,
                            () => { session.Origin.SetNationality(p, current.Address, record); return 1; }));
                    }
                    break;
                }
                case Kind.PlayerScalar:
                    rows.AddRange(Guarded(row.Label, () => PlayerScalarMassEdit.Plan(players, session.PlayerFields, (PlayerField)row.Index, mode, (int)row.Number)
                        .Select(c => MassRow.Change(c.Player.DisplayName, row.Label, c.Before, c.After, () => { PlayerPresetBatch.Apply(c, session.Players, session.PlayerFields); return 1; }))));
                    break;
            }
        }
        AddPlayerActions(rows, players);
        return new MassPlan("Player", players.Count, rows);
    }
}
