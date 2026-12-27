using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

internal sealed partial class MassEditWindow
{
    void AddContractActions(Action<string, string, Func<PlayerRecord, int>> perPlayer)
    {
        var session = backend.Session;
        if (planContractStatus > 0 && session.ReadGameDate() is { } today)
        {
            int choice = planContractStatus;
            string after = Loc.S(choice switch { 1 => "Expired", 2 => "Expiring in 6 Months", _ => "Expiring in 1 Year" });
            perPlayer("Contract", after, player =>
            {
                if (session.Contracts.Read(player) is not { } details) return 0;
                if (choice == 1) session.Contracts.MakeExpire(player, today);
                else session.Contracts.SetExpiry(player, details, today.AddMonths(choice == 2 ? 6 : 12));
                return 1;
            });
        }
        if (planContractType > 0)
        {
            var (type, label) = planContractType switch
            {
                1 => (ContractType.PartTime, "Part-Time"),
                2 => (ContractType.FullTime, "Full-Time"),
                3 => (ContractType.Amateur, "Amateur"),
                4 => (ContractType.Youth, "Youth"),
                _ => (ContractType.NonContract, "Non-Contract"),
            };
            perPlayer("Contract Type", Loc.S(label), player =>
            {
                var details = session.Contracts.Read(player);
                if (details?.Type is not { } before || before == type) return 0;
                session.Contracts.SetType(player, details, type);
                return 1;
            });
        }
        if (planClauseType > 0)
        {
            short code = ReleaseClauses[planClauseType - 1];
            int fee = planClauseFee;
            bool remove = planRemoveClause;
            perPlayer(ContractLabels.Term(code), remove ? Loc.S("Remove") : Loc.F("Set to {0:N0}", fee), player =>
            {
                var details = session.Contracts.Read(player);
                if (details is null) return 0;
                var term = details.Terms.FirstOrDefault(t => t.Type == code);
                if (remove)
                {
                    if (term is null) return 0;
                    session.Contracts.RemoveTerm(player, details, term.Index);
                }
                else if (term is null) session.Contracts.AddTerm(player, details, code, fee, -1, session.AllocateGameBlock);
                else if (term.Value != fee) session.Contracts.SetTerm(player, details, term.Index, fee, term.Parameter);
                else return 0;
                return 1;
            });
        }
    }
}
