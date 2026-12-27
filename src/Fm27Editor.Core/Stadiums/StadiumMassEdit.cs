using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Stadiums;

/// <summary>
/// Batch edits of the stadium fields a club's ground stores (capacity, pitch size). A club is linked to its ground the
/// same way the editor's stadium screen links the other way: every stadium points at the club that owns it
/// (<c>stadium.owner</c>), so the owner pointer is what maps a club to its stadium here.
/// </summary>
public sealed record StadiumMassChange(ClubEntry Club, ulong Stadium, StadiumField Field, long Before, long After, int StadiumId);

public static class StadiumMassEdit
{
    public static bool IsSupported(OffsetProfile profile, StadiumField field) =>
        profile.Stadium?.Fields.ContainsKey(field) == true;

    public static IReadOnlyList<StadiumMassChange> Plan(IReadOnlyList<ClubEntry> clubs, IReadOnlyList<StadiumRecord> stadiums, StadiumField field,
        MassEditMode mode, long value, long minimum, long maximum, IProcessMemory memory, OffsetProfile profile, ulong moduleBase)
    {
        var offsets = profile.Stadium ?? throw new InvalidOperationException("Profile has no stadium offsets");
        if (!offsets.Fields.TryGetValue(field, out var o)) throw new InvalidOperationException($"{field} is not mapped in this profile");
        var writer = new StadiumWriter(memory, profile, moduleBase);
        var changes = new List<StadiumMassChange>();
        var ids = new HashSet<int>();
        var byOwner = stadiums.Where(s => s.Owner != null).ToLookup(s => s.Owner!.Address);
        foreach (var club in clubs)
        {
            if (club.Id is not > 0 || !ids.Add(club.Id.Value)) throw new ArgumentException("Clubs must have unique positive IDs");
            var matches = byOwner[club.Address];
            if (matches.Skip(1).Any()) throw new InvalidOperationException($"{club.DisplayName}: multiple stadiums, select a stadium directly");
            if (matches.FirstOrDefault() is not { } stadium) continue;
            Require(club, stadium.Address, stadium.Id, memory, profile, moduleBase);
            if (!writer.ReadFields(stadium.Address).TryGetValue(field, out long before))
            {
                // An unticked International size has no value; setting one side alone would leave half a size.
                if (field is StadiumField.InternationalPitchLength or StadiumField.InternationalPitchWidth) continue;
                throw new StaleObjectException($"{club.DisplayName}: {field} is not readable");
            }
            long after = MassEditValue.Resolve(mode, before, value, minimum, maximum);
            if (after < minimum || after > maximum)
                throw new ArgumentOutOfRangeException(nameof(value), after, $"{field} must be between {minimum} and {maximum}");
            _ = ClubFieldAccess.Encode(after, o);
            if (after != before) changes.Add(new(club, stadium.Address, field, before, after, stadium.Id));
        }
        return changes;
    }

    public static void Apply(StadiumMassChange change, IProcessMemory memory, OffsetProfile profile, ulong moduleBase, Action? onWritten = null) =>
        Write(change, memory, profile, moduleBase, change.Before, change.After, onWritten);

    public static void Undo(StadiumMassChange change, IProcessMemory memory, OffsetProfile profile, ulong moduleBase, Action? onWritten = null) =>
        Write(change, memory, profile, moduleBase, change.After, change.Before, onWritten);

    static void Write(StadiumMassChange change, IProcessMemory memory, OffsetProfile profile, ulong moduleBase, long expected, long value, Action? onWritten)
    {
        var offsets = profile.Stadium ?? throw new InvalidOperationException("Profile has no stadium offsets");
        if (!offsets.Fields.ContainsKey(change.Field)) throw new InvalidOperationException("This field cannot be edited as a batch");
        var club = change.Club;
        ulong address = change.Stadium;
        int id = change.StadiumId;
        MemoryWriteBatch.RunGuarded(memory, source => Require(club, address, id, source, profile, moduleBase),
            staged => new StadiumWriter(staged, profile, moduleBase).SetField(address, change.Field, expected, value));
        onWritten?.Invoke();
    }

    static void Require(ClubEntry club, ulong stadium, int id, IProcessMemory memory, OffsetProfile profile, ulong moduleBase)
    {
        var offsets = profile.Stadium ?? throw new InvalidOperationException("Profile has no stadium offsets");
        ClubMassEdit.RequireClub(club, memory, profile, moduleBase);
        new StadiumWriter(memory, profile, moduleBase).CheckIdentity(stadium, id);
        if (memory.ReadUInt64(stadium + (ulong)offsets.Owner) != club.Address)
            throw new StaleObjectException("The stadium owner changed since review");
    }
}
