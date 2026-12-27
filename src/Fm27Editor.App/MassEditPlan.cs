namespace Fm27Editor.App;


/// <summary>
/// One line of a mass edit's review table: who, which field, the value before and after. <see cref="Apply"/> performs just this
/// line (and returns how many values it wrote); a line with a <see cref="Problem"/> cannot be applied and is shown crossed out.
/// </summary>
internal sealed class MassRow
{
    public required string Name { get; init; }
    public required string Field { get; init; }
    public string FieldDisplay => Loc.S(Field);
    public string Before { get; init; } = "";
    public string After { get; init; } = "";
    public string? Problem { get; init; }
    public Func<int>? Apply { get; init; }
    bool include;
    public bool Include
    {
        get => include;
        set
        {
            if (include == value) return;
            include = value;
            if (CanApply) Owner?.ChangeSelection(value);
        }
    }
    internal MassPlan? Owner { get; set; }
    public int RatingScale { get; init; }
    public int Parts { get; init; } = 1;

    public bool CanApply => Problem is null && Apply is not null;
    public (int Id, DateOnly Date)? Birth { get; init; }
    public bool SharedBirth { get; internal set; }
    public string Note => Problem ?? (SharedBirth ? Loc.T("Also a player or coach · one birth date", "Kiêm cầu thủ/HLV · chung ngày sinh") : "");

    public static MassRow Change(string name, string field, object before, object after, Func<int> apply, (int Id, DateOnly Date)? birth = null, int ratingScale = 0, int parts = 1) =>
        new() { RatingScale = ratingScale, Parts = parts, Birth = birth, Name = name, Field = field, Before = before.ToString() ?? "", After = after.ToString() ?? "", Apply = apply, Include = true };

    public static MassRow Refused(string name, string field, string problem) => new() { Name = name, Field = field, Problem = problem };

    /// <summary>One line standing for an action on many people (a preset, a clause) that has no single before and after.</summary>
    public static MassRow Action(string name, string field, string after, Func<int> apply) =>
        new() { Name = name, Field = field, Before = "", After = after, Apply = apply, Include = true };
}

/// <summary>What one scope (Player, Coach, Club, Nation) would change; the review window shows one table per plan.</summary>
internal sealed class MassPlan
{
    public string Scope { get; }
    public int Targets { get; }
    public IReadOnlyList<MassRow> Rows { get; }
    public int Selected { get; private set; }
    public int Fields { get; }

    public MassPlan(string scope, int targets, IReadOnlyList<MassRow> rows)
    {
        Scope = scope;
        Targets = targets;
        Rows = rows;
        var names = new HashSet<string>();
        foreach (var row in rows)
        {
            row.Owner = this;
            names.Add(row.Field);
            if (row.Include && row.CanApply) Selected++;
        }
        Fields = names.Count;
    }

    internal void ChangeSelection(bool selected) => Selected += selected ? 1 : -1;

    public static void ResolveSharedBirths(List<MassPlan> plans, HashSet<int> shared)
    {
        var ages = plans.SelectMany(plan => plan.Rows).Where(r => r.Birth is { } b && shared.Contains(b.Id))
            .GroupBy(r => r.Birth!.Value.Id);
        var refused = new Dictionary<MassRow, string>();
        foreach (var group in ages)
        {
            var first = group.First();
            bool conflict = group.Any(r => r.Birth != first.Birth);
            foreach (var row in group)
            {
                if (conflict)
                    refused[row] = Loc.T("Different ages for one person. Choose one age in Player or Coach.",
                        "Hai tuổi khác nhau cho cùng một người. Chỉ đặt tuổi ở Cầu thủ hoặc HLV.");
                else if (row != first)
                    refused[row] = Loc.T("Already listed under Player. Both roles share this birth date.",
                        "Đã có bên Cầu thủ. Hai vai trò dùng chung ngày sinh.");
                else row.SharedBirth = true;
            }
        }
        if (refused.Count == 0) return;
        for (int i = 0; i < plans.Count; i++)
        {
            var plan = plans[i];
            plans[i] = new MassPlan(plan.Scope, plan.Targets, plan.Rows.Select(row =>
                refused.TryGetValue(row, out var reason) ? MassRow.Refused(row.Name, row.Field, reason) : row).ToArray());
        }
    }


    /// <summary>"1,234 players, 3 fields, 3,702 changes" for the table's header line.</summary>
    public string Summary(string noun) => Loc.F("{0:N0} {1}, {2:N0} field(s), {3:N0} change(s) selected", Targets, noun, Fields, Selected);
}
