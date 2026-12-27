using System.Runtime.CompilerServices;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public static class PlayerSearchConditions
{
    public sealed record Condition(string Key, PlayerFilter Filter);
    public sealed record SplitResult(PlayerFilter Common, List<Condition> Conditions);
    static readonly ConditionalWeakTable<PlayerFilter, SplitResult> Cache = new();

    public static SplitResult CachedSplit(PlayerFilter filter) =>
        Cache.GetValue(filter, f => { var (common, conditions) = Split(f); return new(common, conditions); });

    public static (PlayerFilter Common, List<Condition> Conditions) Split(PlayerFilter f)
    {
        var conditions = new List<Condition>();
        void Add(string key, PlayerFilter filter) => conditions.Add(new(key, filter));
        if (!string.IsNullOrWhiteSpace(f.NameQuery)) Add("Name", new() { NameQuery = f.NameQuery });
        if (!string.IsNullOrWhiteSpace(f.Division)) Add("League", new() { Division = f.Division });
        if (!string.IsNullOrWhiteSpace(f.Club)) Add("Club", new() { Club = f.Club });
        if (!string.IsNullOrWhiteSpace(f.Nationality)) Add("Nationality", new() { Nationality = f.Nationality });
        var positions = f.Positions.Concat(f.PositionRanges.Keys).Concat(f.PositionThresholds.Keys).Distinct().OrderBy(p => p).ToArray();
        if (positions.Length > 0)
        {
            var positionRanges = positions.ToDictionary(position => position, position =>
                f.PositionRanges.TryGetValue(position, out var savedRange)
                    ? savedRange
                    : new NumericRange(f.PositionThresholds.TryGetValue(position, out int threshold) ? threshold : f.PositionMinRating, 20));
            Add("Positions", new()
            {
                Positions = positions,
                PositionRanges = positionRanges,
                PositionThresholds = positions.ToDictionary(position => position,
                    position => (int)(positionRanges[position].Min ?? f.PositionMinRating)),
                PositionOrConditions = f.PositionOrConditions,
                PositionMinRating = f.PositionMinRating,
                MatchAnyPosition = false
            });
        }
        if (f.MinAge is not null || f.MaxAge is not null) Add("Age", new() { MinAge = f.MinAge, MaxAge = f.MaxAge });
        if (f.MinCa is not null || f.MaxCa is not null) Add("CA", new() { MinCa = f.MinCa, MaxCa = f.MaxCa });
        if (f.MinPa is not null || f.MaxPa is not null) Add("PA", new() { MinPa = f.MinPa, MaxPa = f.MaxPa });
        if (f.ContractStatus is not null) Add("Contract status", new() { ContractStatus = f.ContractStatus });
        foreach (var (key, range) in f.NumericRanges.OrderBy(k => k.Key, StringComparer.Ordinal))
            Add("Range:" + key, new() { NumericRanges = new Dictionary<string, NumericRange> { [key] = range } });
        foreach (var attr in f.AttributeThresholds.OrderBy(a => a.Attribute))
            Add("Attribute:" + attr.Attribute, new() { AttributeThresholds = [attr] });
        if (f.RequiredPreferredMoves != 0) Add("Preferred Moves", new() { RequiredPreferredMoves = f.RequiredPreferredMoves });
        if (f.RoleCode is not null || f.MinRoleScore is not null)
            Add("Role", new() { RoleCode = f.RoleCode, MinRoleScore = f.MinRoleScore });
        var common = f with { OrConditions = [], NameQuery = null, Division = null, Club = null, Nationality = null,
            Positions = [], PositionRanges = new Dictionary<PlayerPosition, NumericRange>(),
            PositionThresholds = new Dictionary<PlayerPosition, int>(), PositionOrConditions = [], MinAge = null, MaxAge = null,
            MinCa = null, MaxCa = null, MinPa = null, MaxPa = null, ContractStatus = null,
            NumericRanges = new Dictionary<string, NumericRange>(), AttributeThresholds = [],
            RequiredPreferredMoves = 0, RoleCode = null, MinRoleScore = null };
        return (common, conditions);
    }

    // AND binds more tightly than OR. The first condition always starts a group.
    public static bool Evaluate(IEnumerable<(bool Or, bool Matches)> conditions)
    {
        bool any = false, group = true, started = false;
        foreach (var (or, matches) in conditions)
        {
            if (started && or) { any |= group; group = true; }
            group &= matches;
            started = true;
        }
        return any || group;
    }
}
