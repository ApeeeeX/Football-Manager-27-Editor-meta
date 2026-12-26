using Fm27Editor.Core.Game;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Clubs;

public enum ClubProjectKind { StadiumExpansion, FacilityUpgrade }

public sealed record ClubProjectQueueOffsets(int Vector, int Club, int Date, int? Stadium, uint? Vtable)
{
    /// <summary>How to add an expansion row of the game's own shape; null where unmeasured.</summary>
    public ClubProjectRowOffsets? NewRow { get; init; }
}

/// <summary>Fields of a stadium expansion row besides club, stadium and completion date: the row size, the start date, the
/// seats added and the stadium's capacity and seating capacity when the works began.</summary>
public sealed record ClubProjectRowOffsets(int Size, int StartDate, int AddedSeats, int Capacity, int SeatingCapacity)
{
    /// <summary>Use a game's own row for layouts whose remaining fields need to be copied.</summary>
    public bool CopyTemplate { get; init; } = true;
}
/// <summary>
/// The game's table of pending stadium changes (<c>db::DATABASE_TABLE&lt;db::STADIUM_CHANGE&gt;</c>), the record that
/// actually finishes a capacity change. Windows Steam 27.1.0, 18/12/2026: moving Wrexham's completion date (+0x34)
/// to the game date removed the row on the next day and STōK Cae Ras went from 10,859 to its +0x3C target of 18,500;
/// moving only the finance manager's expansion row, or +0x30, did not. The CE preset "Complete Active Board
/// Requests" writes this table as well as the finance manager queues.
/// </summary>
public sealed record StadiumChangeOffsets(uint TableRoot, uint TableVtable, int Vector, uint Vtable, int Stadium, int Date)
{
    public StadiumChangeFilterOffsets? Filter { get; init; }

    /// <summary>Rows that move a club's team to a new ground; null where unmeasured.</summary>
    public StadiumMoveOffsets? Move { get; init; }
}

/// <summary>
/// A stadium change of kind <see cref="Kind"/> moves the club's team to the new ground at <see cref="NewStadium"/> on its date,
/// which is also held at <see cref="SecondDate"/>. FM Touch 27.1.0, BRA (Estádio Nabi Abi Chedid, 4-5 March 2028): with the
/// new ground's construction row, its capacity change (kind 2) and this row (kind 1, team +0x18, old ground +0x20, new
/// ground +0x28, dates +0x30/+0x34/+0x38) moved to today, the game moved the team to the 20,000 seat ground the next day
/// and removed both changes; moving only the construction row finished the works without the move.
/// </summary>
public sealed record StadiumMoveOffsets(byte Kind, int NewStadium, int SecondDate);

public sealed record StadiumChangeFilterOffsets(int Kind, byte ExpansionKind, int Flags, byte AppliedBit);

public sealed record StadiumBoardRequestOffsets(int HolderType, int Requests, int Vector, int RequestType, int Flags,
    int TargetDate, int CompletedDate)
{
    /// <summary>How to close a request whose project was finished; null where unmeasured.</summary>
    public BoardRequestCloseOffsets? Close { get; init; }
}

/// <summary>
/// FM Touch 27.1.0, Man Utd, 24/11/2026: the Board Requests screen shows an open request as Completed once its target date
/// has come, its finance row is gone and the planning flag (bit 0 of <see cref="PlanningFlag"/>, set on an approved stadium
/// expansion before works start) is clear; the game writes nothing to the request. The expansion outcome text
/// "Added #1 seats" takes its number from <see cref="Outcome"/> (-1 until set).
/// </summary>
public sealed record BoardRequestCloseOffsets(int PlanningFlag, int Outcome);

public sealed record ClubProjectOffsets(uint ManagerRoot, uint ManagerVtable, ClubProjectQueueOffsets Expansions, ClubProjectQueueOffsets Upgrades,
    int? StadiumPlans = null, int? StadiumPlanExpiry = null, StadiumBoardRequestOffsets? BoardRequests = null)
{
    public StadiumChangeOffsets? StadiumChanges { get; init; }
}

/// <summary>A scheduled project. <paramref name="ChangeDateAddress"/> is the stadium change that completes an
/// expansion (0 when the build has no stadium change table or the expansion has none).</summary>
public sealed record ClubProject(ClubProjectKind Kind, ulong Address, ulong DateAddress, uint RawDate, DateOnly ScheduledDate,
    ulong ChangeDateAddress = 0, uint ChangeRawDate = 0, ulong MoveRow = 0, uint MoveRawDate = 0);
public sealed record StadiumPlan(DateOnly? ExpiryDate, DateOnly? ReviewDate = null, ulong DateAddress = 0, uint Raw = 0)
{
    public bool CanExpire(DateOnly today) => DateAddress != 0 && ExpiryDate > today.AddDays(1);
}
public sealed record ClubProjectOverview(DateOnly Today, IReadOnlyList<ClubProject> Scheduled, StadiumPlan? Planning,
    DateOnly? AnnouncedExpansionDate = null);

/// <summary>Projects and stadium plans owned by the club's finance manager.</summary>
public sealed class ClubProjects(IProcessMemory memory, OffsetProfile profile, ulong moduleBase)
{
    const int DayMask = 0x1FF;
    const int MaxQueueBytes = 8 * 20000;
    const uint InactiveStadiumPlanDate = (1900u << 16) | 1u;
    const ushort ExpandGroundRequest = 3000, BuildGroundRequest = 3001;
    public bool IsSupported => profile.Club is { Id: not null, Projects: not null } && profile.Stadium is not null;

    public IReadOnlyList<ClubProject> Read(ClubEntry club)
    {
        using var reads = new BulkReadScope(memory);
        return Read(reads.Memory, club, ReadToday(reads.Memory));
    }

    public ClubProjectOverview ReadOverview(ClubEntry club)
    {
        using var reads = new BulkReadScope(memory);
        var source = reads.Memory;
        var today = ReadToday(source);
        var (layout, manager) = ReadManager(source, club);
        var scheduled = ReadScheduled(source, club, today, layout, manager);
        var planning = ReadStadiumPlan(source, club, layout, manager);
        var (expansionDate, reviewDate) = layout.BoardRequests is { } requests
            ? new ClubListReader(source, profile, moduleBase).ReadStadiumBoardRequests(club.Address, requests, today)
            : (null, null);
        if (reviewDate is not null) planning = planning is null ? new(null, reviewDate) : planning with { ReviewDate = reviewDate };
        if (scheduled.Any(project => project.Kind == ClubProjectKind.StadiumExpansion)) expansionDate = null;
        return new(today, scheduled, planning, expansionDate);
    }

    public (StadiumPlan Plan, DateOnly Today)? ReadPlanExpiry(ClubEntry club)
    {
        var (layout, manager) = ReadManager(memory, club);
        var plan = ReadStadiumPlan(memory, club, layout, manager);
        return plan?.ExpiryDate is null ? null : (plan, ReadToday(memory));
    }

    static StadiumPlan? ReadStadiumPlan(IProcessMemory source, ClubEntry club, ClubProjectOffsets layout, ulong manager)
    {
        if (layout.StadiumPlans is not { } vector) return null;
        StadiumPlan? found = null;
        var pointers = ReadQueuePointers(source, manager, vector);
        for (int i = 0; i < pointers.Length; i += 8)
        {
            ulong row = BitConverter.ToUInt64(pointers, i);
            if (row == 0 || source.ReadUInt64(row) != club.Address) continue;
            if (layout.StadiumPlanExpiry is not { } dateField) return new(null);
            uint raw = BitConverter.ToUInt32(source.Read(row + (ulong)dateField, 4));
            // FM clears a closed plan to 1 Jan 1900 before removing its queue entry.
            if ((raw & 0xFFFF01FFu) == InactiveStadiumPlanDate) continue;
            if (found is not null) return new(null); // Cannot safely pick between multiple plans.
            found = new(DecodeDate(raw), DateAddress: row + (ulong)dateField, Raw: raw);
        }
        return found;
    }

    public void ExpireStadiumPlan(ClubEntry club, StadiumPlan plan, DateOnly today)
    {
        MemoryWriteBatch.Run(memory, staged =>
        {
            ValidatePlan(staged, club, plan, today, plan.Raw);
            if (!staged.TryWrite(plan.DateAddress, BitConverter.GetBytes(WithDate(plan.Raw, today.AddDays(1)))))
                throw new MemoryAccessException("Could not set the stadium plan expiry");
        });
    }

    public void ValidateExpiryUndo(IProcessMemory source, ClubEntry club, StadiumPlan plan, DateOnly today) =>
        ValidatePlan(source, club, plan, today, WithDate(plan.Raw, today.AddDays(1)));

    void ValidatePlan(IProcessMemory source, ClubEntry club, StadiumPlan plan, DateOnly today, uint expected)
    {
        var (layout, manager) = ReadManager(source, club);
        var current = ReadStadiumPlan(source, club, layout, manager);
        if (ReadToday(source) != today || !plan.CanExpire(today) || DecodeDate(plan.Raw) != plan.ExpiryDate ||
            current?.DateAddress != plan.DateAddress || current.Raw != expected)
            throw new StaleObjectException("The stadium plan or game date changed since review");
    }

    public void BringForward(ClubEntry club, ClubProject project, DateOnly today) => BringForward(club, [project], today);

    public void BringForward(ClubEntry club, IReadOnlyList<ClubProject> projects, DateOnly today)
    {
        MemoryWriteBatch.Run(memory, staged =>
        {
            if (ReadToday(staged) != today) throw new StaleObjectException("The game date changed since the projects were reviewed");
            var current = Read(staged, club, today).ToHashSet();
            foreach (var project in projects)
            {
                if (project.ScheduledDate <= today) throw new StaleObjectException("This project is already due");
                if (!current.Remove(project)) throw new StaleObjectException("The club project changed since it was reviewed");
                if (project.DateAddress != 0 &&
                    !staged.TryWrite(project.DateAddress, BitConverter.GetBytes(WithDate(project.RawDate, today))))
                    throw new MemoryAccessException("Could not set the project completion date");
                if (project.ChangeDateAddress != 0 &&
                    !staged.TryWrite(project.ChangeDateAddress, BitConverter.GetBytes(WithDate(project.ChangeRawDate, today))))
                    throw new MemoryAccessException("Could not set the stadium change completion date");
                if (project.MoveRow != 0 && profile.Club?.Projects?.StadiumChanges is { Move: { } move } changes)
                    foreach (int field in new[] { changes.Date, move.SecondDate })
                    {
                        ulong at = project.MoveRow + (ulong)field;
                        uint raw = BitConverter.ToUInt32(staged.Read(at, 4));
                        if (!staged.TryWrite(at, BitConverter.GetBytes(WithDate(raw, today))))
                            throw new MemoryAccessException("Could not set the stadium move date");
                    }
                CloseBoardRequest(staged, club, project.Kind, project.ScheduledDate, today, ReadAddedSeats(staged, project));
            }
        });
    }

    int? ReadAddedSeats(IProcessMemory source, ClubProject project) =>
        project.Kind == ClubProjectKind.StadiumExpansion && profile.Club?.Projects?.Expansions.NewRow is { } shape
            ? BitConverter.ToInt32(source.Read(project.Address + (ulong)shape.AddedSeats, 4)) : null;

    /// <summary>
    /// Closes the open board request that the project fulfils: its target date is the project's due date (and, for a stadium
    /// expansion, its type is expand or build ground). Moves the target to today, clears the planning flag and, for an
    /// expansion whose outcome number is unset, records the seats added. Does nothing where the close fields are unmeasured.
    /// </summary>
    void CloseBoardRequest(IProcessMemory staged, ClubEntry club, ClubProjectKind kind, DateOnly due, DateOnly today, int? seats)
    {
        if (profile.Club?.Projects?.BoardRequests is not { Close: { } close } offsets) return;
        foreach (var (address, row) in new ClubListReader(staged, profile, moduleBase).ReadBoardRequests(club.Address, offsets))
        {
            if (!ClubListReader.IsOpenBoardRequest(row, offsets) ||
                DecodeDate(BitConverter.ToUInt32(row, offsets.TargetDate)) != due ||
                (BitConverter.ToUInt16(row, offsets.RequestType) is ExpandGroundRequest or BuildGroundRequest)
                    != (kind == ClubProjectKind.StadiumExpansion))
                continue;
            if (!staged.TryWrite(address + (ulong)offsets.TargetDate,
                    BitConverter.GetBytes(WithDate(BitConverter.ToUInt32(row, offsets.TargetDate), today))) ||
                !staged.TryWrite(address + (ulong)close.PlanningFlag, [(byte)(row[close.PlanningFlag] & ~1)]) ||
                (seats is > 0 && BitConverter.ToInt32(row, close.Outcome) == -1 &&
                 !staged.TryWrite(address + (ulong)close.Outcome, BitConverter.GetBytes(seats.Value))))
                throw new MemoryAccessException("Could not close the board request");
        }
    }

    public bool CanFinishAnnounced => profile.Club?.Projects?.Expansions is { NewRow: not null, Stadium: not null }
        && profile.Competition?.ClubSwap is not null && profile.Stadium is not null;

    /// <summary>
    /// Finishes an approved stadium expansion that has not started (shown as "Announced"): adds an expansion row due today
    /// for this club's home ground. Rows are only added into the queue's spare capacity.
    /// </summary>
    public void FinishAnnouncedExpansion(ClubEntry club, DateOnly today, Func<int, ulong> allocate)
    {
        if (!CanFinishAnnounced) throw new NotSupportedException("Finishing announced projects is unavailable on this game build");
        var stadiumLayout = profile.Stadium!;
        var (layout, manager) = ReadManager(memory, club);
        var queue = layout.Expansions;
        var shape = queue.NewRow!;
        if (ReadToday(memory) != today) throw new StaleObjectException("The game date changed since the projects were reviewed");
        var overview = ReadOverview(club);
        if (overview.AnnouncedExpansionDate is not { } announced) throw new StaleObjectException("The club has no announced stadium expansion");
        if (club.FirstTeam is not { } team) throw new StaleObjectException("The club has no senior team");
        ulong home = memory.ReadUInt64(team.Address + (ulong)profile.Competition!.ClubSwap!.TeamStadium);
        if (home == 0 || memory.ReadUInt64(home) != moduleBase + stadiumLayout.VtableRva) throw new StaleObjectException("The home ground is unavailable");

        ulong header = memory.ReadUInt64(manager + (ulong)queue.Vector);
        var vector = memory.Read(header, 24);
        ulong begin = BitConverter.ToUInt64(vector), end = BitConverter.ToUInt64(vector, 8), capacity = BitConverter.ToUInt64(vector, 16);
        if (begin == 0 || end < begin || capacity < end || (end - begin) % 8 != 0 || capacity - begin > MaxQueueBytes)
            throw new StaleObjectException("The club projects queue is invalid");

        // The Steam Mac constructor clears the other fields for a plain expansion.
        var row = shape.CopyTemplate
            ? ReadExpansionTemplate(queue, shape.Size, begin, end, stadiumLayout.VtableRva)
            : new byte[shape.Size];

        var fields = new Stadiums.StadiumWriter(memory, profile, moduleBase).ReadFields(home);
        int seats = (int)fields.GetValueOrDefault(Stadiums.StadiumField.Capacity);
        int seating = (int)fields.GetValueOrDefault(Stadiums.StadiumField.SeatingCapacity, seats);
        int added = (int)Math.Max(1000, fields.GetValueOrDefault(Stadiums.StadiumField.ExpansionCapacity) - seats);
        uint date = WithDate(BitConverter.ToUInt32(row, queue.Date), today);
        BitConverter.GetBytes(club.Address).CopyTo(row, queue.Club);
        BitConverter.GetBytes(home).CopyTo(row, queue.Stadium!.Value);
        BitConverter.GetBytes(date).CopyTo(row, queue.Date);
        BitConverter.GetBytes(date).CopyTo(row, shape.StartDate);
        BitConverter.GetBytes(added).CopyTo(row, shape.AddedSeats);
        BitConverter.GetBytes(seats).CopyTo(row, shape.Capacity);
        BitConverter.GetBytes(seating).CopyTo(row, shape.SeatingCapacity);

        ulong block = allocate(shape.Size);
        if (block == 0 || !memory.TryWrite(block, row)) throw new MemoryAccessException("Could not write the expansion row");
        // A full queue moves to a larger pointer array outside the game's allocator, as club vision rows do.
        ulong buffer = 0;
        int used = (int)(end - begin), grown = used + 16 * 8;
        if (end + 8 > capacity)
        {
            buffer = allocate(grown);
            var pointers = memory.Read(begin, used);
            if (buffer == 0 || !memory.TryWrite(buffer, pointers) || !memory.Read(buffer, used).AsSpan().SequenceEqual(pointers))
                throw new MemoryAccessException("Could not copy the club projects queue");
        }
        MemoryWriteBatch.Run(memory, staged =>
        {
            if (staged.ReadUInt64(manager + (ulong)queue.Vector) != header ||
                !staged.Read(header, vector.Length).AsSpan().SequenceEqual(vector) ||
                (buffer != 0 && !staged.Read(begin, used).AsSpan().SequenceEqual(memory.Read(buffer, used))))
                throw new StaleObjectException("The club projects queue changed");
            var head = new byte[24];
            ulong slot = buffer == 0 ? end : buffer + (ulong)used;
            BitConverter.GetBytes(buffer == 0 ? begin : buffer).CopyTo(head, 0);
            BitConverter.GetBytes(slot + 8).CopyTo(head, 8);
            BitConverter.GetBytes(buffer == 0 ? capacity : buffer + (ulong)grown).CopyTo(head, 16);
            if (!staged.TryWrite(slot, BitConverter.GetBytes(block)) || !staged.TryWrite(header, head))
                throw new MemoryAccessException("Could not add the expansion row");
            CloseBoardRequest(staged, club, ClubProjectKind.StadiumExpansion, announced, today, added);
        });
    }

    byte[] ReadExpansionTemplate(ClubProjectQueueOffsets queue, int size, ulong begin, ulong end, uint stadiumVtable)
    {
        for (ulong slot = begin; slot < end; slot += 8)
        {
            ulong row = memory.ReadUInt64(slot);
            if (row == 0 || memory.ReadUInt64(row + (ulong)queue.Club) == 0) continue;
            ulong venue = memory.ReadUInt64(row + (ulong)queue.Stadium!.Value);
            if (venue != 0 && memory.ReadUInt64(venue) == moduleBase + stadiumVtable)
                return memory.Read(row, size);
        }
        throw new InvalidOperationException("The game has no expansion row to copy yet");
    }

    public void ValidateUndo(IProcessMemory source, ClubEntry club, ClubProject project, DateOnly appliedDate)
    {
        var written = project with
        {
            RawDate = project.DateAddress == 0 ? project.RawDate : WithDate(project.RawDate, appliedDate),
            ChangeRawDate = project.ChangeDateAddress == 0 ? 0 : WithDate(project.ChangeRawDate, appliedDate),
            MoveRawDate = project.MoveRow == 0 ? 0 : WithDate(project.MoveRawDate, appliedDate),
            ScheduledDate = appliedDate,
        };
        if (!Read(source, club, DateOnly.MinValue).Contains(written))
            throw new StaleObjectException("The club project is no longer in the queue");
    }

    static uint WithDate(uint raw, DateOnly date) => (raw & 0xFE00u) | (uint)date.DayOfYear | ((uint)date.Year << 16);

    DateOnly ReadToday(IProcessMemory source) => GameClock.Read(source, profile, moduleBase)
        ?? throw new InvalidOperationException("Game date is unavailable");

    IReadOnlyList<ClubProject> Read(IProcessMemory source, ClubEntry club, DateOnly today)
    {
        var (layout, manager) = ReadManager(source, club);
        return ReadScheduled(source, club, today, layout, manager);
    }

    (ClubProjectOffsets Layout, ulong Manager) ReadManager(IProcessMemory source, ClubEntry club)
    {
        if (profile.Club is not { Projects: { } layout, Id: { } clubId } c)
            throw new NotSupportedException("Club projects are unavailable on this game build");
        if (club.Id is not > 0 || source.ReadUInt64(club.Address) != moduleBase + c.ClubVtableRva ||
            BitConverter.ToInt32(source.Read(club.Address + (ulong)clubId, 4)) != club.Id)
            throw new StaleObjectException("The club changed since it was read");

        ulong manager = source.ReadUInt64(moduleBase + layout.ManagerRoot);
        if (manager == 0 || source.ReadUInt64(manager) != moduleBase + layout.ManagerVtable)
            throw new StaleObjectException("The finance manager is unavailable");
        return (layout, manager);
    }

    IReadOnlyList<ClubProject> ReadScheduled(IProcessMemory source, ClubEntry club, DateOnly today, ClubProjectOffsets layout, ulong manager)
    {
        var stadium = profile.Stadium ?? throw new NotSupportedException("Club projects are unavailable on this game build");
        var result = new List<ClubProject>();
        var changes = ReadStadiumChanges(source, club, today, layout, stadium);
        var moves = ReadStadiumMoves(source, today, layout, stadium);
        ReadQueue(layout.Expansions, ClubProjectKind.StadiumExpansion);
        ReadQueue(layout.Upgrades, ClubProjectKind.FacilityUpgrade);
        // A change left without its finance queue row (FM drops the row once it is due) still finishes the works.
        foreach (var change in changes.Where(c => c.Owned))
        {
            int moved = moves.FindIndex(m => m.Venue == change.Venue && m.Date == change.Date);
            result.Add(new(ClubProjectKind.StadiumExpansion, change.Row, 0, 0, change.Date, change.DateAddress, change.Raw,
                moved >= 0 ? moves[moved].Row : 0, moved >= 0 ? moves[moved].Raw : 0));
        }
        return result.OrderBy(project => project.ScheduledDate).ToArray();

        void ReadQueue(ClubProjectQueueOffsets queue, ClubProjectKind kind)
        {
            var pointers = ReadQueuePointers(source, manager, queue.Vector);
            for (int i = 0; i < pointers.Length; i += 8)
            {
                ulong address = BitConverter.ToUInt64(pointers, i);
                if (address == 0 || source.ReadUInt64(address + (ulong)queue.Club) != club.Address) continue;
                if (queue.Vtable is { } vt && source.ReadUInt64(address) != moduleBase + vt)
                    throw new StaleObjectException("The facility upgrade record is invalid");
                ulong venue = 0;
                if (queue.Stadium is { } at)
                {
                    venue = source.ReadUInt64(address + (ulong)at);
                    if (venue == 0 || source.ReadUInt64(venue) != moduleBase + stadium.VtableRva)
                        throw new StaleObjectException("The stadium expansion record is invalid");
                }
                ulong dateAddress = address + (ulong)queue.Date;
                uint raw = BitConverter.ToUInt32(source.Read(dateAddress, 4));
                if (DecodeDate(raw) is not { } date || date < today) continue;
                // The change that finishes this expansion is the one for the same stadium on the same day.
                int match = venue == 0 ? -1 : changes.FindIndex(c => c.Venue == venue && c.Date == date);
                // A new ground also has the change that moves the team there on the same day.
                int moved = venue == 0 ? -1 : moves.FindIndex(m => m.Venue == venue && m.Date == date);
                var (moveRow, moveRaw) = moved >= 0 ? (moves[moved].Row, moves[moved].Raw) : (0UL, 0u);
                if (match >= 0)
                {
                    var change = changes[match];
                    changes.RemoveAt(match);
                    result.Add(new(kind, address, dateAddress, raw, date, change.DateAddress, change.Raw, moveRow, moveRaw));
                }
                else
                    result.Add(new(kind, address, dateAddress, raw, date, MoveRow: moveRow, MoveRawDate: moveRaw));
            }
        }
    }

    /// <summary>Pending stadium changes; <c>Owned</c> marks stadiums the club owns.</summary>
    List<(ulong Venue, bool Owned, ulong Row, ulong DateAddress, uint Raw, DateOnly Date)> ReadStadiumChanges(
        IProcessMemory source, ClubEntry club, DateOnly today, ClubProjectOffsets layout, Stadiums.StadiumOffsets stadium)
    {
        var found = new List<(ulong, bool, ulong, ulong, uint, DateOnly)>();
        if (layout.StadiumChanges is not { } t) return found;
        ulong table = source.ReadUInt64(moduleBase + t.TableRoot);
        if (table == 0 || source.ReadUInt64(table) != moduleBase + t.TableVtable)
            throw new StaleObjectException("The stadium change table is unavailable");
        var pointers = ReadQueuePointers(source, table, t.Vector);
        for (int i = 0; i < pointers.Length; i += 8)
        {
            ulong row = BitConverter.ToUInt64(pointers, i);
            if (row == 0) continue;
            if (source.ReadUInt64(row) != moduleBase + t.Vtable) throw new StaleObjectException("The stadium change record is invalid");
            if (t.Filter is { } filter &&
                (source.Read(row + (ulong)filter.Kind, 1)[0] != filter.ExpansionKind ||
                 (source.Read(row + (ulong)filter.Flags, 1)[0] & filter.AppliedBit) != 0)) continue;
            ulong venue = source.ReadUInt64(row + (ulong)t.Stadium);
            if (venue == 0 || source.ReadUInt64(venue) != moduleBase + stadium.VtableRva) continue;
            bool owned = source.ReadUInt64(venue + (ulong)stadium.Owner) == club.Address;
            ulong dateAddress = row + (ulong)t.Date;
            uint raw = BitConverter.ToUInt32(source.Read(dateAddress, 4));
            if (DecodeDate(raw) is { } date && date >= today) found.Add((venue, owned, row, dateAddress, raw, date));
        }
        return found;
    }

    /// <summary>Pending changes that move a team to a new ground, keyed by that ground.</summary>
    List<(ulong Venue, ulong Row, uint Raw, DateOnly Date)> ReadStadiumMoves(
        IProcessMemory source, DateOnly today, ClubProjectOffsets layout, Stadiums.StadiumOffsets stadium)
    {
        var found = new List<(ulong, ulong, uint, DateOnly)>();
        if (layout.StadiumChanges is not { Move: { } move, Filter: { } filter } t) return found;
        ulong table = source.ReadUInt64(moduleBase + t.TableRoot);
        if (table == 0 || source.ReadUInt64(table) != moduleBase + t.TableVtable)
            throw new StaleObjectException("The stadium change table is unavailable");
        var pointers = ReadQueuePointers(source, table, t.Vector);
        for (int i = 0; i < pointers.Length; i += 8)
        {
            ulong row = BitConverter.ToUInt64(pointers, i);
            if (row == 0 || source.ReadUInt64(row) != moduleBase + t.Vtable ||
                source.Read(row + (ulong)filter.Kind, 1)[0] != move.Kind) continue;
            ulong venue = source.ReadUInt64(row + (ulong)move.NewStadium);
            if (venue == 0 || source.ReadUInt64(venue) != moduleBase + stadium.VtableRva) continue;
            uint raw = BitConverter.ToUInt32(source.Read(row + (ulong)t.Date, 4));
            if (DecodeDate(raw) is { } date && date >= today) found.Add((venue, row, raw, date));
        }
        return found;
    }

    static byte[] ReadQueuePointers(IProcessMemory source, ulong manager, int vectorField)
    {
        ulong vector = source.ReadUInt64(manager + (ulong)vectorField);
        var header = source.Read(vector, 24);
        ulong begin = BitConverter.ToUInt64(header), end = BitConverter.ToUInt64(header, 8), capacity = BitConverter.ToUInt64(header, 16);
        if (begin == 0 && end == 0 && capacity == 0) return [];
        if (begin == 0 || begin % 8 != 0 || end < begin || capacity < end || (capacity - begin) % 8 != 0 ||
            capacity - begin > MaxQueueBytes || (end - begin) % 8 != 0)
            throw new StaleObjectException("The club projects queue is invalid");
        return begin == end ? [] : source.Read(begin, checked((int)(end - begin)));
    }

    static DateOnly? DecodeDate(uint raw)
    {
        int year = (int)(raw >> 16), day = (int)(raw & DayMask);
        return year is >= 1901 and <= 2300 && day >= 1 && day <= (DateTime.IsLeapYear(year) ? 366 : 365)
            ? new DateOnly(year, 1, 1).AddDays(day - 1) : null;
    }
}
