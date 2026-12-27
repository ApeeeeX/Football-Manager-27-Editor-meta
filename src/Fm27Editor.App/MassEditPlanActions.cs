using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

internal sealed partial class MassEditWindow
{
    /// <summary>Give each target its own checkbox, cancellation point and diagnostic context.</summary>
    void AddPlayerActions(List<MassRow> rows, IReadOnlyList<PlayerRecord> players)
    {
        var session = backend.Session;
        void PerPlayer(string field, string description, Func<PlayerRecord, int> apply)
        {
            foreach (var player in players)
            {
                var name = $"{player.DisplayName} (#{player.Id})";
                if (player.Id is not > 0)
                {
                    rows.Add(MassRow.Refused(name, field, Loc.T("Missing player ID", "Thiếu ID cầu thủ")));
                    continue;
                }
                rows.Add(MassRow.Action(name, field, description, () =>
                {
                    var fresh = session.Players.Reload(player.Address);
                    if (fresh == null || fresh.Id != player.Id) throw new StaleObjectException("Player changed since review");
                    return apply(fresh);
                }));
            }
        }
        if (planInjuryClear)
            PerPlayer("Injuries", Loc.S("Remove every injury"), player =>
            {
                int count = 0;
                foreach (var injury in session.ReadInjuries(player)) { session.RemoveInjury(player, injury); count++; }
                return count;
            });
        if (planInjuryType is { } injuryTypeChoice)
            PerPlayer("Injuries", Loc.F("Add {0}", Loc.S(injuryTypeChoice.Name ?? "")), player =>
            {
                if (session.InjuryTemplate(player, players) is not { } template) return 0;
                session.AddInjury(player, template, injuryTypeChoice, InjuryTreatment.None);
                return 1;
            });
        if (planPresetAll)
            PerPlayer("Preset", Loc.S("All-in-one"), player => { session.AllInOne(player); return 1; });
        else if (planPresetTu)
            PerPlayer("Preset", Loc.S("Tactical Understanding"), player => { session.TacticalUnderstanding(player); return 1; });
        if (planMoveStates.Any(s => s != 0))
        {
            ulong on = 0, off = 0;
            for (int i = 0; i < planMoveStates.Length; i++)
            {
                if (planMoveStates[i] == 2) on |= 1UL << i;
                else if (planMoveStates[i] == 1) off |= 1UL << i;
            }
            var moves = new PreferredMovesAccess(session.Memory, session.Profile, session.ModuleBase);
            PerPlayer("Preferred Moves", Loc.F("{0:N0} on, {1:N0} off", System.Numerics.BitOperations.PopCount(on), System.Numerics.BitOperations.PopCount(off)), player =>
            {
                if (moves.Read(player) is not { } before) return 0;
                ulong next = ((before & PreferredMovesAccess.Editable) | on) & ~off;
                if (next == (before & PreferredMovesAccess.Editable)) return 0;
                moves.Set(player, before, next);
                return 1;
            });
        }
        if (planPlayerMatch)
            foreach (var p in players.Where(p => p.CurrentAbility != p.PotentialAbility))
            {
                if (p.PotentialAbility is < 1 or > 200 || p.CurrentAbility is < 1 or > 200)
                {
                    rows.Add(MassRow.Refused(p.DisplayName, "Current Ability", Loc.S("Value is outside the allowed range")));
                    continue;
                }
                rows.Add(MassRow.Change(p.DisplayName, "Current Ability", p.CurrentAbility, p.PotentialAbility, () =>
                {
                    if (session.Players.Reload(p.Address)?.PotentialAbility != p.PotentialAbility)
                        throw new StaleObjectException("Potential ability changed");
                    PlayerQualityMassEdit.Apply(new(p, PlayerQuality.CurrentAbility, p.CurrentAbility, p.PotentialAbility), session.Players, session.Writer);
                    return 1;
                }));
            }
        AddContractActions(PerPlayer);
    }
}
