using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Players;

/// <summary>Freeze state for one attached save. The caller serializes this with other game edits.</summary>
public sealed class FreezeRunner
{
    readonly GameSession session;
    readonly string path;
    readonly string key;
    readonly ulong rootBegin;
    readonly List<FrozenPlayer> players;
    readonly List<ClubBalanceFreezer> clubs;
    readonly List<FrozenStaff> staff;

    public IReadOnlyList<FrozenPlayer> Players => players;
    public IReadOnlyList<ClubBalanceFreezer> Clubs => clubs;
    public IReadOnlyList<FrozenStaff> Staff => staff;

    public FreezeRunner(GameSession session, string path, IReadOnlyList<PlayerRecord>? loadedPlayers = null,
        IReadOnlyList<ClubEntry>? loadedClubs = null, IReadOnlyList<StaffRecord>? loadedStaff = null)
    {
        if (!session.CanWrite) throw new InvalidOperationException("Freeze requires a writable game connection");
        this.session = session;
        this.path = path;
        key = FreezeStore.SaveKey(session.Profile, loadedStaff ?? session.Staff.LoadAll());
        rootBegin = CurrentRoot();
        if (rootBegin == 0) throw new StaleObjectException("Player list is not available");
        var saved = FreezeStore.Load(path, key);
        if (saved.Players.Length == 0 && saved.Clubs.Length == 0 && saved.Staff is not { Length: > 0 })
        {
            // Nothing is frozen for this save: reading every player, club and staff member to resolve an empty store
            // made every attach wait for two extra loads.
            players = [];
            clubs = [];
            staff = [];
            CheckSave();
            return;
        }
        var all = loadedPlayers ?? session.Players.LoadAll();
        var allStaff = loadedStaff ?? (session.Profile.Staff is not null ? session.Staff.LoadAll() : []);
        var entries = FreezeStore.Resolve(saved, all, loadedClubs ?? session.LoadClubs(all), allStaff);
        if (entries.Players.Count != saved.Players.Length || entries.Clubs.Count != saved.Clubs.Length ||
            (saved.Staff is not null && entries.Staff.Count != saved.Staff.Length) ||
            saved.Players.Select(p => p.Id).Distinct().Count() != saved.Players.Length ||
            saved.Clubs.Select(c => c.Id).Distinct().Count() != saved.Clubs.Length ||
            (saved.Staff is not null && saved.Staff.Select(s => s.Id).Distinct().Count() != saved.Staff.Length))
            throw new StaleObjectException("Some frozen player, staff or club IDs are missing or ambiguous; freeze was not started");
        players = entries.Players.ToList();
        clubs = entries.Clubs.ToList();
        staff = entries.Staff.ToList();
        CheckSave();
    }

    ulong CurrentRoot() => session.Memory.ReadUInt64(session.ModuleBase + session.Profile.PlayerListRootRva + (ulong)session.Profile.PlayerListBeginOffset);
    void CheckSave()
    {
        if (CurrentRoot() != rootBegin) throw new StaleObjectException("Save changed; reconnect before freezing");
    }

    void Persist() => FreezeStore.Save(path, key, FreezeStore.Snapshot(players, clubs, staff));

    public void SetPlayer(PlayerRecord player, IEnumerable<(PlayerAttribute Attribute, FreezeMode Mode)> attributes)
    {
        CheckSave();
        var current = session.Players.Reload(player.Address);
        if (current?.Id != player.Id || current?.Id is not > 0) throw new StaleObjectException("Player changed");
        var entry = FrozenPlayer.Capture(current, attributes);
        players.RemoveAll(p => p.Id == entry.Id);
        players.Add(entry);
        Persist();
    }

    public void RemovePlayer(int id) { CheckSave(); players.RemoveAll(p => p.Id == id); Persist(); }

    public void SetStaff(StaffRecord staffMember, IEnumerable<(StaffAttribute Attribute, FreezeMode Mode)> attributes)
    {
        CheckSave();
        var current = session.Staff.Reload(staffMember.Address);
        if (current?.Id != staffMember.Id || current?.Id is not > 0) throw new StaleObjectException("Staff changed");
        var entry = FrozenStaff.Capture(current, attributes);
        staff.RemoveAll(s => s.Id == entry.Id);
        staff.Add(entry);
        Persist();
    }

    public void RemoveStaff(int id) { CheckSave(); staff.RemoveAll(s => s.Id == id); Persist(); }

    /// <summary>A deliberate editor change becomes the new frozen value for that attribute.</summary>
    public void AcceptPlayerEdit(PlayerRecord player, PlayerAttribute attribute)
    {
        CheckSave();
        var old = players.FirstOrDefault(p => p.Id == player.Id);
        if (old is not null && old.AcceptEdit(player, attribute)) Persist();
    }

    public void AcceptStaffEdit(StaffRecord staffMember, StaffAttribute attribute)
    {
        CheckSave();
        var old = staff.FirstOrDefault(s => s.Id == staffMember.Id);
        if (old is not null && old.AcceptEdit(staffMember, attribute)) Persist();
    }

    /// <summary>A deliberate editor change becomes the new frozen CA.</summary>
    public void AcceptStaffAbilityEdit(StaffRecord staffMember)
    {
        CheckSave();
        var old = staff.FirstOrDefault(s => s.Id == staffMember.Id);
        if (old is not null && old.AcceptAbilityEdit(staffMember)) Persist();
    }

    public void SetClub(ClubEntry club, FreezeMode mode)
    {
        CheckSave();
        int idOffset = session.Profile.Club?.Id ?? throw new InvalidOperationException("Profile has no club ID");
        if (club.Id is not > 0 || BitConverter.ToInt32(session.Memory.Read(club.Address + (ulong)idOffset, 4)) != club.Id)
            throw new StaleObjectException("Club changed");
        var entry = ClubBalanceFreezer.Capture(club, session.ClubFields, mode);
        clubs.RemoveAll(c => c.Id == entry.Id);
        clubs.Add(entry);
        Persist();
    }

    public void RemoveClub(int id) { CheckSave(); clubs.RemoveAll(c => c.Id == id); Persist(); }

    /// <summary>Accept only the restored fields before the next timer tick. Persist once for an entire Undo All.</summary>
    public void AcceptUndo(IEnumerable<History.ChangeEntry> entries)
    {
        if (players.Count == 0 && staff.Count == 0 && clubs.Count == 0) return;
        CheckSave();
        if (AdoptRestored(entries, players, staff, clubs, session.Memory, session.Profile, session.ModuleBase)) Persist();
    }

    internal static bool AdoptRestored(IEnumerable<History.ChangeEntry> entries, IReadOnlyList<FrozenPlayer> players,
        IReadOnlyList<FrozenStaff> staff, IList<ClubBalanceFreezer> clubs, IProcessMemory memory, Offsets.OffsetProfile profile, ulong moduleBase)
    {
        // Index ranges once, even if several successive saves restored the same field.
        var ranges = entries.Select(e => (Start: e.Address, End: checked(e.Address + (ulong)e.Before.Length))).ToArray();
        Array.Sort(ranges, static (a, b) => a.Start.CompareTo(b.Start));
        for (int i = 1; i < ranges.Length; i++) ranges[i].End = Math.Max(ranges[i].End, ranges[i - 1].End);
        bool Touched(ulong address)
        {
            int lo = 0, hi = ranges.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (ranges[mid].Start <= address) lo = mid + 1;
                else hi = mid;
            }
            return lo > 0 && address < ranges[lo - 1].End;
        }

        bool changed = false;
        var repository = new PlayerRepository(memory, profile, moduleBase);
        foreach (var frozen in players)
        {
            PlayerRecord? current = null;
            foreach (var field in frozen.Fields.ToArray())
            {
                int offset = profile.Attributes[field.Attribute];
                if (!profile.PlayerVtableRvas.Any(vt => Touched(frozen.Address + (ulong)profile.PlayerOffset(vt, offset)))) continue;
                current ??= repository.Reload(frozen.Address) ?? throw new StaleObjectException("Frozen player changed");
                if (Touched(current.Address + (ulong)profile.PlayerOffset(current.VtableRva, offset)))
                    changed |= frozen.AcceptEdit(current, field.Attribute);
            }
        }
        if (profile.Staff is { } layout)
        {
            var records = new StaffRepository(memory, profile, moduleBase);
            foreach (var frozen in staff)
            {
                bool ability = frozen.CurrentAbility.HasValue && Touched(frozen.StaffAddress + (ulong)layout.CurrentAbility);
                var fields = frozen.Fields.Where(f => Touched(frozen.StaffAddress + (ulong)layout.Attributes[f.Attribute].Offset)).ToArray();
                if (!ability && fields.Length == 0) continue;
                var current = records.Reload(frozen.Address);
                if (current == null || current.Id != frozen.Id || current.StaffAddress != frozen.StaffAddress)
                    throw new StaleObjectException("Frozen staff changed");
                if (ability) changed |= frozen.AcceptAbilityEdit(current);
                foreach (var field in fields) changed |= frozen.AcceptEdit(current, field.Attribute);
            }
        }
        var access = new ClubFieldAccess(memory, profile, moduleBase);
        for (int i = 0; i < clubs.Count; i++)
        {
            var club = clubs[i];
            if (access.AddressOf(club.Address, ClubField.Balance) is not { } at || !Touched(at)) continue;
            if (profile.Club?.Id is not { } id || BitConverter.ToInt32(memory.Read(club.Address + (ulong)id, 4)) != club.Id)
                throw new StaleObjectException("Frozen club changed");
            var balance = access.Read(club.Address, ClubField.Balance) ?? throw new StaleObjectException("Club balance is not readable");
            clubs[i] = new ClubBalanceFreezer(club.Id, club.Address, balance, club.Mode);
            changed = true;
        }
        return changed;
    }

    /// <summary>Applies one pass. Any changed save or object stops the pass with a visible error.</summary>
    public int Tick()
    {
        CheckSave();
        var before = FreezeStore.Snapshot(players, clubs, staff);
        int writes = 0;
        foreach (var player in players) { CheckSave(); writes += player.Reconcile(session.Players, session.Writer); }
        foreach (var club in clubs) { CheckSave(); if (club.Reconcile(session.Memory, session.Profile, session.ClubFields)) writes++; }
        foreach (var member in staff) { CheckSave(); writes += member.Reconcile(session.Staff, session.StaffWriter); }
        var after = FreezeStore.Snapshot(players, clubs, staff);
        if (!SameValues(before, after)) FreezeStore.Save(path, key, after);
        return writes;
    }

    static bool SameValues(SavedFreezes a, SavedFreezes b) =>
        a.Players.Length == b.Players.Length && a.Clubs.SequenceEqual(b.Clubs) &&
        SameStaff(a.Staff ?? [], b.Staff ?? []) &&
        a.Players.Zip(b.Players).All(pair => pair.First.Id == pair.Second.Id && pair.First.Fields.SequenceEqual(pair.Second.Fields));

    static bool SameStaff(SavedFrozenStaff[] a, SavedFrozenStaff[] b) =>
        a.Length == b.Length && a.Zip(b).All(pair => pair.First.Id == pair.Second.Id &&
            pair.First.CurrentAbility == pair.Second.CurrentAbility && pair.First.Fields.SequenceEqual(pair.Second.Fields));
}
