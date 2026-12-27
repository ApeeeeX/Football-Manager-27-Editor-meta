using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Transfer;

namespace Fm27Editor.Core.Staff;

public sealed record StaffMoveGuard(ulong Address, byte[] Bytes, string What);
/// <summary>A full destination department that moves to a fresh game-heap buffer when the plan is applied.</summary>
public sealed record StaffDepartmentGrowth(ulong Header, ulong Item, string Name);
public sealed record StaffMovePlan(StaffRecord Staff, ClubEntry From, ClubEntry To, ulong Contract, ulong DestinationTeam,
    IReadOnlyList<string> Departments, IReadOnlyList<StaffMoveGuard> Guards, IReadOnlyList<PlannedWrite> Writes)
{
    public byte? NewJob { get; init; }
    public StaffRecord? OtherManager { get; init; }
    public bool DismissIncumbent { get; init; }
    internal FreeStaffSigningPlan? Signing { get; init; }
    internal ulong NewContract { get; init; }
    internal ulong SellerTeam { get; init; }
    public DateOnly? ReviewedDate { get; init; }
    public int? NewWage { get; init; }
    public IReadOnlyList<StaffDepartmentGrowth> Growth { get; init; } = [];
}

/// <summary>
/// Moves an ordinary staff member between club department vectors. A full destination grows into the allocator spare
/// the profile's <c>staffAllocationClasses</c> prove empty; without those classes (macOS, where every department vector is
/// exactly full) it moves to a fresh buffer from <c>allocate</c>, which must be the game's own heap.
/// </summary>
public sealed class StaffMoveService(IProcessMemory memory, OffsetProfile profile, ulong moduleBase)
{
    ContractOffsets C => profile.Contract ?? throw new InvalidOperationException("No contract offsets");
    ClubOffsets K => profile.Club ?? throw new InvalidOperationException("No club offsets");
    TeamOffsets T => profile.Team ?? throw new InvalidOperationException("No team offsets");
    StaffOffsets S => profile.Staff ?? throw new InvalidOperationException("No staff offsets");

    public sealed record Squad(ulong Address, bool First, int Type, int Index);

    // The player catalogue can omit empty reserve and academy squads.
    public IReadOnlyList<Squad> Squads(ClubEntry club)
    {
        if (K.Lists is not { } lists || memory.ReadUInt64(club.Address) != moduleBase + K.ClubVtableRva)
            throw new StaleObjectException("Club identity changed");
        var v = FutureTransferVectorSnapshot.Capture(memory, club.Address + (ulong)lists.Teams, 8, 128);
        var items = v.Items;
        var result = new List<Squad>();
        for (int i = 0; i < v.Count; i++)
        {
            ulong team = BitConverter.ToUInt64(items, i * 8);
            if (team == 0 || memory.ReadUInt64(team) != moduleBase + T.VtableRva ||
                memory.ReadUInt64(team + (ulong)C.TeamClub) != club.Address)
                throw new StaleObjectException("Club team changed");
            result.Add(new(team, i == 0, S.SquadType is { } type ? memory.Read(team + (ulong)type, 1)[0] : -1, i));
        }
        return result;
    }

    ulong Post(byte job, ulong club, ulong team) => job switch
    {
        16 => team + (ulong)(S.Allowances?.TeamManager ?? throw new InvalidOperationException("Manager slot unavailable")),
        10 => club + (ulong)(S.ClubFootballDirector ?? throw new InvalidOperationException("Director slot unavailable")),
        _ => 0
    };

    // An empty slot alone cannot establish the layout on a new platform.
    public bool HasDirectorEvidence(IEnumerable<StaffRecord> rows)
    {
        if (S.ClubFootballDirector is not { } offset) return false;
        foreach (var row in rows)
        {
            if (row.JobCode != 10 || row.Club is not { } club || row.StaffAddress == 0) continue;
            try
            {
                if (memory.ReadUInt64(club.Address + (ulong)offset) == row.StaffAddress &&
                    new StaffRepository(memory, profile, moduleBase).ReloadSame(row) is { JobCode: 10 } current &&
                    current.Club?.Address == club.Address) return true;
            }
            catch (MemoryAccessException) { }
        }
        return false;
    }

    public StaffRecord? Holder(ClubEntry club, Squad squad, byte role)
    {
        var slot = Post(role, club.Address, squad.Address);
        if (slot == 0) return null;
        var address = memory.ReadUInt64(slot);
        if (address == 0) return null;
        var person = new StaffRepository(memory, profile, moduleBase).Reload(address);
        if (person == null || person.StaffAddress != address || person.JobCode != role ||
            person.Club?.Address != club.Address || (role == 16 && person.TeamAddress != squad.Address))
            throw new InvalidOperationException("Shared staff post");
        return person;
    }

    public StaffMovePlan PlanPosition(StaffRecord staff, ClubEntry from, ClubEntry to, Squad squad, byte role,
        DateOnly today, int? wage = null, StaffRecord? dismiss = null)
    {
        if (dismiss != null && (role is not (10 or 16) || dismiss.StaffAddress == staff.StaffAddress ||
            dismiss.JobCode != role || (role == 16 && dismiss.TeamAddress != squad.Address)))
            throw new StaleObjectException("Manager appointment changed");
        var move = PlanOne(staff, from, to, today, role, wage, dismiss, Appointment.Move, selected: squad);
        if (dismiss == null) return move;
        var leave = PlanOne(dismiss, to, from, today, null, null, staff, Appointment.Dismiss, selected: squad);
        return move with
        {
            OtherManager = dismiss, DismissIncumbent = true,
            Guards = [.. move.Guards, .. leave.Guards],
            Writes = [.. leave.Writes, .. move.Writes]
        };
    }

    // The fast club catalogue is seeded from players. Staff may work at a club with no loaded players.
    public ClubEntry ResolveEmployer(StaffRecord staff)
    {
        ValidateStaff(staff);
        if (staff.Club is not { Address: > 0 } club || K.Id is not { } idAt ||
            memory.ReadUInt64(club.Address) != moduleBase + K.ClubVtableRva)
            throw new StaleObjectException("Staff employer is unavailable");
        int id = BitConverter.ToInt32(memory.Read(club.Address + (ulong)idAt, 4));
        if (id <= 0) throw new StaleObjectException("Invalid staff employer");
        // Plan verifies the contract and reads both team lists directly before making any edits.
        return new(club.Address, id, club.Name, club.ShortName, 0, [], club.Gender);
    }

    public bool HasManagerVacancy(ClubEntry club)
    {
        if (S.Allowances is not { } slots || club.FirstTeam is not { } team) return false;
        Span<byte> bytes = stackalloc byte[8];
        return memory.TryRead(team.Address + (ulong)slots.TeamManager, bytes) && BitConverter.ToUInt64(bytes) == 0;
    }

    public StaffMovePlan Plan(StaffRecord staff, ClubEntry from, ClubEntry to, DateOnly? gameDate = null, byte? newJob = null, int? newWage = null)
        => PlanOne(staff, from, to, gameDate, newJob, newWage, null);

    public StaffRecord? CurrentManager(ClubEntry club)
    {
        if (S.Allowances is not { } slots || club.FirstTeam is not { } team) return null;
        var address = memory.ReadUInt64(team.Address + (ulong)slots.TeamManager);
        if (address == 0) return null;
        return new StaffRepository(memory, profile, moduleBase).Reload(address)
            ?? throw new InvalidOperationException("Manager position already occupied");
    }

    public StaffMovePlan PlanSwap(StaffRecord staff, ClubEntry from, StaffRecord incumbent, ClubEntry to, DateOnly? date, int? wage = null)
    {
        if (staff.StaffAddress == incumbent.StaffAddress) throw new StaleObjectException("Manager appointment changed");
        var outward = PlanOne(staff, from, to, date, null, wage, incumbent);
        var inward = PlanOne(incumbent, to, from, date, null, null, staff);
        return outward with
        {
            OtherManager = incumbent,
            Guards = [.. outward.Guards, .. inward.Guards],
            Writes = [.. outward.Writes, .. inward.Writes],
            Growth = [.. outward.Growth, .. inward.Growth]
        };
    }

    public bool CanCreateManagerContract => S.Allowances != null && profile.Proposals != null &&
        profile.FutureTransfers != null && C.PlayerJoinedClub.HasValue && profile.Relations != null;

    public StaffMovePlan PlanAppointment(StaffRecord staff, ClubEntry from, ClubEntry to, StaffRecord? dismiss,
        DateOnly today, int? wage = null, DateOnly? expiry = null)
    {
        if (dismiss?.StaffAddress == staff.StaffAddress) throw new StaleObjectException("Manager appointment changed");
        var appointment = PlanOne(staff, from, to, today, null, wage, dismiss, Appointment.Hire, expiry);
        if (dismiss == null) return appointment;
        var departure = PlanOne(dismiss, to, from, today, null, null, staff, Appointment.Dismiss);
        return appointment with
        {
            OtherManager = dismiss, DismissIncumbent = true,
            Guards = [.. appointment.Guards, .. departure.Guards],
            Writes = [.. departure.Writes, .. appointment.Writes]
        };
    }

    enum Appointment { Move, Hire, Dismiss }

    StaffMovePlan PlanOne(StaffRecord staff, ClubEntry from, ClubEntry to, DateOnly? gameDate, byte? newJob, int? newWage, StaffRecord? counterpart,
        Appointment action = Appointment.Move, DateOnly? expiry = null, Squad? selected = null)
    {
        ValidateStaff(staff);
        bool position = selected != null;
        bool dismissing = action == Appointment.Dismiss;
        if (newJob is { } wanted && !SupportedJob(wanted) && !(position && wanted is 10 or 16 or 38 or 46 or 62 or 86 or 88))
            throw new InvalidOperationException("That role cannot be given by a move");
        if (staff.Kind.Manager || staff.Kind.StaffPart != S.Kinds[0].StaffPart) throw new InvalidOperationException("Human managers and unusual staff objects cannot be moved");
        bool internalMove = from.Address == to.Address;
        if (internalMove && !position) throw new InvalidOperationException("Staff already belongs to that club");
        var guards = new List<StaffMoveGuard>();
        var writes = new List<PlannedWrite>();
        var growth = new List<StaffDepartmentGrowth>();
        byte[] Capture(ulong address, int length, string what)
        {
            var bytes = memory.Read(address, length);
            guards.Add(new(address, bytes, what));
            return bytes;
        }
        ulong contract = memory.ReadUInt64(staff.Address + (ulong)S.Job);
        if (contract == 0 || memory.ReadUInt64(contract) != moduleBase + C.ContractVtableRva)
            throw new InvalidOperationException("Staff has no readable contract");
        int owner = C.Owner ?? throw new InvalidOperationException("No contract owner offset");
        int jobAt = C.Job ?? throw new InvalidOperationException("No contract job offset");
        int seniorAt = C.SeniorTeam ?? throw new InvalidOperationException("No contract senior team offset");
        var contractBytes = Capture(contract, Math.Max(Math.Max(C.JoinedDate + 4, (C.Started ?? 0) + 4),
            Math.Max(jobAt + 2, Math.Max(seniorAt + 8, Math.Max(owner + 8, C.Wage + 4)))), "contract");
        ulong contractOwner = BitConverter.ToUInt64(contractBytes, owner);
        ulong employer = BitConverter.ToUInt64(contractBytes, C.Team);
        ulong senior = BitConverter.ToUInt64(contractBytes, seniorAt);
        byte job = contractBytes[jobAt];
        // Existing department members can keep these roles. Do not offer them as new jobs.
        bool retainDepartment = job is 38 or 46 or 62 or 86 or 88 && (position || newJob is null);
        bool manager = job == 16;
        byte targetRole = newJob ?? job;
        if (position && (staff.JobCode != job || staff.TeamAddress != employer)) throw new StaleObjectException("Staff contract changed");
        if (manager && !position && newJob != null) throw new InvalidOperationException("Choose another position");
        if (!position && (counterpart != null || action != Appointment.Move) && !manager) throw new StaleObjectException("Manager appointment changed");
        if (contractOwner != staff.Address + (ulong)S.JobPersonAnchor || employer == 0 || senior == 0)
            throw new StaleObjectException("Staff contract owner or team changed");
        if (!manager && !(position && job == 10) && !SupportedJob(job) && !retainDepartment)
            throw new InvalidOperationException("Staff contract or job is not supported");
        if (memory.ReadUInt64(employer) != moduleBase + T.VtableRva || memory.ReadUInt64(senior) != moduleBase + T.VtableRva ||
            memory.ReadUInt64(employer + (ulong)C.TeamClub) != from.Address || memory.ReadUInt64(senior + (ulong)C.TeamClub) != from.Address)
            throw new StaleObjectException("Staff contract teams no longer belong to the source club");
        int gender = K.Gender ?? throw new InvalidOperationException("No club gender offset");
        int teamList = K.Lists?.Teams ?? throw new InvalidOperationException("No club teams offset");
        int idOffset = K.Id ?? throw new InvalidOperationException("No club id offset");
        foreach (var club in new[] { from, to })
        {
            if (club.Id is not > 0 || memory.ReadUInt64(club.Address) != moduleBase + K.ClubVtableRva ||
                BitConverter.ToInt32(memory.Read(club.Address + (ulong)idOffset, 4)) != club.Id)
                throw new StaleObjectException("Club identity changed");
            if (memory.Read(club.Address + (ulong)gender, 1)[0] != 0)
                throw new InvalidOperationException("Only men's clubs are supported");
        }
        var fromClub = Capture(from.Address, 0x170, "source club");
        var toClub = Capture(to.Address, 0x170, "destination club");
        Vector ReadVector(ulong headerAddress, string what, int max = 1024)
        {
            var header = Capture(headerAddress, 24, what + " header");
            ulong begin = BitConverter.ToUInt64(header, 0), end = BitConverter.ToUInt64(header, 8), cap = BitConverter.ToUInt64(header, 16);
            if (begin == 0 && end == 0 && cap == 0) return new(headerAddress, 0, 0, 0, []);
            if (begin == 0 || end < begin || cap < end || (end - begin) % 8 != 0 || (cap - begin) % 8 != 0 || (cap - begin) / 8 > (ulong)max)
                throw new InvalidOperationException($"Invalid {what} vector");
            byte[] items = begin == end ? [] : Capture(begin, checked((int)(end - begin)), what + " entries");
            return new(headerAddress, begin, end, cap, items);
        }
        var fromTeams = ReadVector(from.Address + (ulong)teamList, "source teams", 128);
        var toTeams = ReadVector(to.Address + (ulong)teamList, "destination teams", 128);
        var sourceTeams = fromTeams.Pointers();
        var destinationTeams = toTeams.Pointers();
        if (sourceTeams.Length == 0 || destinationTeams.Length == 0 || sourceTeams.Distinct().Count() != sourceTeams.Length ||
            destinationTeams.Distinct().Count() != destinationTeams.Length || !sourceTeams.Contains(employer) || !sourceTeams.Contains(senior))
            throw new InvalidOperationException("Invalid club team membership");
        ulong destinationTeam = destinationTeams[0];
        foreach (var (teams, club) in new[] { (sourceTeams, from), (destinationTeams, to) })
            foreach (ulong team in teams)
                if (team == 0 || memory.ReadUInt64(team) != moduleBase + T.VtableRva ||
                    BitConverter.ToUInt64(Capture(team + (ulong)C.TeamClub, 8, "team club")) != club.Address)
                    throw new StaleObjectException("Club team changed");
        // A club or team can also hold a direct role pointer which department edits would leave behind.
        int managerSlot = -1;
        if (selected != null)
        {
            if (!dismissing)
            {
                destinationTeam = selected.Address;
                if (selected.Index < 0 || selected.Index >= destinationTeams.Length || destinationTeams[selected.Index] != destinationTeam ||
                    selected.First != (selected.Index == 0)) throw new StaleObjectException("Club team changed");
                if (!selected.First && targetRole is 10 or 38 or 44 or 62 or 64 or 86 or 88)
                    throw new InvalidOperationException("Club-wide role");
                if (internalMove && employer == destinationTeam && job == targetRole && newWage == null)
                    throw new InvalidOperationException("Choose another position");
            }
            ulong oldSlot = Post(job, from.Address, employer);
            ulong newSlot = dismissing ? 0 : Post(targetRole, to.Address, destinationTeam);
            if (manager) managerSlot = S.Allowances!.TeamManager;
            if (oldSlot != 0)
            {
                var current = Capture(oldSlot, 8, "current post");
                if (BitConverter.ToUInt64(current) != staff.StaffAddress ||
                    (dismissing && oldSlot != Post(job, from.Address, selected.Address)))
                    throw new StaleObjectException("Manager appointment changed");
                if (!dismissing && oldSlot != newSlot) writes.Add(new(oldSlot, current, new byte[8], "release post"));
            }
            if (newSlot != 0 && oldSlot != newSlot)
            {
                var incumbent = Capture(newSlot, 8, "destination post");
                if (BitConverter.ToUInt64(incumbent) != (counterpart?.StaffAddress ?? 0))
                    throw new InvalidOperationException("Position occupied");
                writes.Add(new(newSlot, incumbent, BitConverter.GetBytes(staff.StaffAddress), "appoint staff"));
            }
        }
        else if (manager)
        {
            if (to.FirstTeam is { } first && first.Address != destinationTeam)
                throw new StaleObjectException("Manager appointment changed");
            managerSlot = S.Allowances?.TeamManager ?? throw new InvalidOperationException("Manager slot unavailable");
            if (employer != sourceTeams[0] || senior != employer)
                throw new InvalidOperationException("Not a first-team manager");
            var oldSlot = employer + (ulong)managerSlot;
            var newSlot = destinationTeam + (ulong)managerSlot;
            var current = Capture(oldSlot, 8, "current manager");
            var vacancy = Capture(newSlot, 8, "manager vacancy");
            if (BitConverter.ToUInt64(current) != staff.StaffAddress)
                throw new StaleObjectException("Manager appointment changed");
            if (BitConverter.ToUInt64(vacancy) != (counterpart?.StaffAddress ?? 0))
                throw new InvalidOperationException("Manager position already occupied");
            // A swap plans the other appointment separately against the same snapshot.
            if (counterpart is null || action == Appointment.Hire) writes.Add(new(oldSlot, current, new byte[8], "release manager"));
            if (action != Appointment.Dismiss) writes.Add(new(newSlot, vacancy, current, "appoint manager"));
        }
        bool HoldsStaff(byte[] bytes, int ignore = -1) => Enumerable.Range(0, bytes.Length / 8).Any(i =>
        {
            if (i * 8 == ignore) return false;
            ulong ptr = BitConverter.ToUInt64(bytes, i * 8);
            return ptr == staff.StaffAddress || ptr == staff.Address;
        });
        if (HoldsStaff(fromClub, position && job == 10 ? S.ClubFootballDirector!.Value : -1)) throw new InvalidOperationException("Source club directly references this staff member");
        foreach (ulong team in sourceTeams)
        {
            // The scan can span the next squad. Exempt only the exact appointment we already verified.
            ulong known = managerSlot >= 0 ? employer + (ulong)managerSlot : 0;
            int ignore = known >= team && known - team < 0x800 ? (int)(known - team) : -1;
            if (HoldsStaff(Capture(team, 0x800, "source team"), ignore))
                throw new InvalidOperationException("Source team directly references this staff member");
        }
        if (BitConverter.ToUInt64(Capture(staff.Address + (ulong)S.Job, 8, "staff contract pointer")) != contract)
            throw new StaleObjectException("Staff contract changed");
        Capture(staff.Address + (ulong)S.Id, 4, "staff identity");
        var departments = new[]
        {
            ("Medical", K.MedicalStaff), ("Coaching", K.CoachingStaff), ("Scouting", K.ScoutingStaff),
        };
        // Where the staff member sits now (read from the source club) and where the new role belongs at the destination.
        var active = new List<string>();
        var sourceEntries = new Dictionary<string, (Vector Vector, int Index)>();
        foreach (var (name, offset) in departments)
        {
            if (offset is not { } at) throw new InvalidOperationException("Missing staff department offset");
            var source = ReadVector(from.Address + (ulong)at, "source " + name);
            var entries = source.Pointers();
            int[] indices = Enumerable.Range(0, entries.Length).Where(i => entries[i] == staff.StaffAddress).ToArray();
            if (indices.Length > 1) throw new InvalidOperationException("Staff appears more than once in a department");
            if (indices.Length == 0) continue;
            active.Add(name);
            sourceEntries[name] = (source, indices[0]);
        }
        if (!manager && job != 10 && active.Count == 0) throw new InvalidOperationException("Staff is not in any supported source department");
        if (manager && active.Any(name => name != "Coaching"))
            throw new InvalidOperationException("Source club directly references this staff member");
        if (retainDepartment && !active.Contains(job switch { 38 or 46 => "Medical", 62 => "Coaching", _ => "Scouting" }))
            throw new InvalidOperationException("Staff role does not match its department");
        var targets = action != Appointment.Move || (position && (targetRole == 10 || targetRole == 16 && selected!.First)) ? new List<string>() :
            newJob is { } role ? new List<string> { DepartmentOf(role) } : active;
        bool replaceCoachingSlot = false;
        foreach (var name in targets)
        {
            if (internalMove && active.Contains(name)) continue;
            int at = departments.Single(d => d.Item1 == name).Item2 ?? throw new InvalidOperationException("Missing staff department offset");
            var destination = ReadVector(to.Address + (ulong)at, "destination " + name);
            var destinationEntries = destination.Pointers();
            if (destinationEntries.Contains(staff.StaffAddress)) throw new InvalidOperationException("Destination already contains this staff member");
            int slot = counterpart == null ? -1 : Array.IndexOf(destinationEntries, counterpart.StaffAddress);
            if (counterpart != null && slot >= 0)
            {
                replaceCoachingSlot = !position;
                writes.Add(new(destination.Begin + (ulong)slot * 8, BitConverter.GetBytes(counterpart.StaffAddress),
                    BitConverter.GetBytes(staff.StaffAddress), "swap coaching slot"));
                continue;
            }
            if (destination.Begin == 0 || (destination.End == destination.Capacity && K.StaffAllocationClasses is null))
            {
                growth.Add(new(destination.Header, staff.StaffAddress, name));
                continue;
            }
            if (destination.End == destination.Capacity)
            {
                var classes = K.StaffAllocationClasses;
                ulong bytes = destination.Capacity - destination.Begin;
                if (classes is null || classes.Count < 2 || classes.Any(x => x <= 0) ||
                    !classes.SequenceEqual(classes.Order()) || bytes <= (ulong)classes[0])
                {
                    // No staff limit: like the IGE and FMRTE, a full department simply grows.
                    growth.Add(new(destination.Header, staff.StaffAddress, name));
                    continue;
                }
                int block = classes.Skip(1).FirstOrDefault(x => (ulong)x >= bytes);
                // The spare is usable only when the size class leaves room and it is still all zero. Otherwise (Man Utd's
                // Coaching vector on Steam and Game Pass 27.1.0, 19/11/2026: spare in use) move to a new buffer from the game heap.
                if (block == 0 || (ulong)block - bytes < 8 ||
                    memory.Read(destination.Capacity, checked(block - (int)bytes)).Any(b => b != 0))
                {
                    growth.Add(new(destination.Header, staff.StaffAddress, name));
                    continue;
                }
                Capture(destination.Capacity, checked(block - (int)bytes), "destination " + name + " allocator spare");
            }
            writes.Add(new(destination.End, memory.Read(destination.End, 8), BitConverter.GetBytes(staff.StaffAddress), "destination " + name + " slot"));
            writes.Add(new(destination.Header + 8,
                [.. BitConverter.GetBytes(destination.End), .. BitConverter.GetBytes(destination.Capacity)],
                [.. BitConverter.GetBytes(destination.End + 8), .. BitConverter.GetBytes(Math.Max(destination.Capacity, destination.End + 8))],
                "destination " + name + " end and capacity"));
        }
        foreach (var (name, (source, index)) in sourceEntries)
        {
            if (replaceCoachingSlot || internalMove && targets.Contains(name) ||
                position && dismissing && job == 16 && !selected!.First && name == "Coaching" &&
                !(internalMove && source.Pointers().Contains(counterpart!.StaffAddress))) continue;
            var entries = source.Pointers();
            int last = entries.Length - 1;
            if (index < last)
                writes.Add(new(source.Begin + (ulong)index * 8, source.Items[(index * 8)..(last * 8)], source.Items[((index + 1) * 8)..], "source " + name + " shift"));
            writes.Add(new(source.Header + 8, BitConverter.GetBytes(source.End), BitConverter.GetBytes(source.End - 8), "source " + name + " end"));
            writes.Add(new(source.End - 8, source.Items[(last * 8)..], new byte[8], "source " + name + " last slot"));
        }
        if ((manager || dismissing || targetRole == 16) && gameDate is { } now)
        {
            bool leaving = action == Appointment.Dismiss;
            void Set(ulong address, byte[] value, string label)
            {
                var before = Capture(address, value.Length, label);
                if (!before.AsSpan().SequenceEqual(value)) writes.Add(new(address, before, value, label));
            }
            if ((!internalMove || dismissing) && S.PreviousTeam is { } lastTeam && S.PreviousClub is { } lastClub)
            {
                Set(staff.StaffAddress + (ulong)lastTeam, BitConverter.GetBytes(employer), "previous team");
                Set(staff.Address + (ulong)lastClub, BitConverter.GetBytes(from.Address), "previous club");
            }
            byte[] today = [.. BitConverter.GetBytes((ushort)(now.DayOfYear | 0x7E00)), .. BitConverter.GetBytes((short)now.Year)];
            if ((leaving || employer != destinationTeam || job != targetRole) &&
                S.ManagerRecord is { } record && S.TenureStart is { } start && S.TenureTeam is { } teamAt)
            {
                var stats = BitConverter.ToUInt64(Capture(staff.StaffAddress + (ulong)record, 8, "manager record"));
                if (stats != 0 && BitConverter.ToUInt64(Capture(stats, 8, "manager record owner")) == staff.Address &&
                    BitConverter.ToUInt64(Capture(stats + (ulong)teamAt, 8, "tenure team")) == employer)
                {
                    bool ended = leaving || targetRole != 16 || selected?.First == false;
                    Set(stats + (ulong)teamAt, BitConverter.GetBytes(ended ? 0UL : destinationTeam), "tenure team");
                    Set(stats + (ulong)start, ended ? [1, 0, 0x6C, 7] : today, "tenure start");
                }
            }
            if (leaving)
            {
                if (C.PlayerJoinedClub is { } at && profile.Relations is { } rel && S.JobPersonAnchor + at > rel.PlayerPerson)
                    Set(staff.Address + (ulong)(S.JobPersonAnchor + at - rel.PlayerPerson), today, "departure date");
                writes.Add(new(staff.Address + (ulong)S.Job, BitConverter.GetBytes(contract), new byte[8], "dismiss manager"));
                return new(staff, from, to, contract, destinationTeam, ["Manager"], guards, writes);
            }
            if (expiry is { } until)
            {
                if (!CanCreateManagerContract) throw new InvalidOperationException("New manager contract unavailable");
                var signing = new FreeStaffSigning(memory, profile, moduleBase).PlanContract(staff, to, 16,
                    newWage ?? BitConverter.ToInt32(contractBytes, C.Wage), now, until, contract);
                if (signing.Team != destinationTeam) throw new StaleObjectException("Manager appointment changed");
                return new(staff, from, to, contract, destinationTeam, ["Manager"], guards, writes)
                    { Signing = signing, SellerTeam = employer, NewWage = signing.Wage, ReviewedDate = now };
            }
        }
        if (newJob is { } changedJob && changedJob != job)
        {
            // The job is one byte; Touch keeps a flag in the byte above it, which this write leaves alone.
            writes.Add(new(contract + (ulong)jobAt, [job], [changedJob], "contract job"));
        }
        if (newWage is { } wage)
        {
            if (wage < 0) throw new ArgumentOutOfRangeException(nameof(newWage), "Wage cannot be negative");
            int oldWage = BitConverter.ToInt32(contractBytes, C.Wage);
            if (wage != oldWage) writes.Add(new(contract + (ulong)C.Wage, BitConverter.GetBytes(oldWage), BitConverter.GetBytes(wage), "contract wage"));
        }
        writes.Add(new(contract + (ulong)C.Team, BitConverter.GetBytes(employer), BitConverter.GetBytes(destinationTeam), "contract team"));
        writes.Add(new(contract + (ulong)seniorAt, BitConverter.GetBytes(senior), BitConverter.GetBytes(destinationTeams[0]), "contract senior team"));
        if (!internalMove && gameDate is { Year: > 1900 and <= 2300 } date && C.Started is { } started)
        {
            // IGE updates the person's club join date separately from the contract dates.
            if ((manager || position) && C.PlayerJoinedClub is { } joined && profile.Relations is { } rel && S.JobPersonAnchor + joined > rel.PlayerPerson)
            {
                var address = staff.Address + (ulong)(S.JobPersonAnchor + joined - rel.PlayerPerson);
                var previous = Capture(address, 4, "manager joined club");
                byte[] today = [.. BitConverter.GetBytes((ushort)(date.DayOfYear | 0x7E00)), .. BitConverter.GetBytes((short)date.Year)];
                if (!previous.AsSpan().SequenceEqual(today)) writes.Add(new(address, previous, today, "manager joined club"));
            }
            foreach (int offset in new[] { started, C.JoinedDate }.Distinct())
            {
                var old = memory.Read(contract + (ulong)offset, 4);
                int day = BitConverter.ToUInt16(old) & 0x1FF, year = BitConverter.ToInt16(old, 2);
                if (year <= 1900 || year > 2300 || day < 1 || day > (DateTime.IsLeapYear(year) ? 366 : 365)) continue;
                ushort raw = BitConverter.ToUInt16(old);
                byte[] value = [.. BitConverter.GetBytes((ushort)((raw & ~0x1FF) | date.DayOfYear)), .. BitConverter.GetBytes((short)date.Year)];
                if (!old.AsSpan().SequenceEqual(value)) writes.Add(new(contract + (ulong)offset, old, value, "contract date"));
            }
        }
        return new(staff, from, to, contract, destinationTeam, targetRole == 16 ? ["Manager", .. targets] : targetRole == 10 ? ["Director of Football"] : targets, guards, writes)
            { NewJob = newJob, NewWage = newWage, Growth = growth, ReviewedDate = gameDate };
    }

    /// <summary>Applies the plan and returns the plan as written; pass that one to <see cref="Undo"/>. A plan with
    /// <see cref="StaffMovePlan.Growth"/> needs <paramref name="allocate"/> (the game's heap) for the new department buffer.</summary>
    public StaffMovePlan Apply(StaffMovePlan plan, Func<int, ulong>? allocate = null)
    {
        if (plan.Signing is { } signing)
        {
            if (allocate == null) throw new InvalidOperationException("New manager contract unavailable");
            var staged = new FreeStaffSigning(memory, profile, moduleBase).Stage(signing, allocate, plan.Contract, plan.SellerTeam);
            plan = plan with
            {
                Signing = null, NewContract = staged.Contract,
                Guards = [.. plan.Guards, .. staged.Guards.Select(g => new StaffMoveGuard(g.Address, g.Expected, g.What))],
                Writes = [.. plan.Writes, .. staged.Writes]
            };
        }
        if (plan.Growth.Count > 0)
        {
            if (allocate is null) throw new InvalidOperationException($"Destination {plan.Growth[0].Name} department is full");
            var grown = new List<PlannedWrite>();
            foreach (var g in plan.Growth)
            {
                var w = FutureTransferVectorSnapshot.Capture(memory, g.Header, 8, 1024).Append(memory, BitConverter.GetBytes(g.Item), allocate);
                grown.Add(w[0] with { What = "destination " + g.Name + " new buffer" });
                grown.Add(w[1] with { What = "destination " + g.Name + " header" });
            }
            plan = plan with { Writes = [.. grown, .. plan.Writes], Growth = [] };
        }
        Change(plan, undo: false);
        return plan;
    }

    public void Undo(StaffMovePlan plan) => Change(plan, undo: true);

    void Change(StaffMovePlan plan, bool undo)
    {
        ValidateStaff(plan.Staff);
        if (plan.OtherManager is { } other) ValidateStaff(other);
        ulong expectedContract = undo && plan.NewContract != 0 ? plan.NewContract : plan.Contract;
        if (memory.ReadUInt64(plan.Staff.Address + (ulong)S.Job) != expectedContract || memory.ReadUInt64(plan.Contract) != moduleBase + C.ContractVtableRva)
            throw new StaleObjectException("Staff contract changed");
        foreach (var guard in plan.Guards)
        {
            var expected = (byte[])guard.Bytes.Clone();
            if (undo) foreach (var write in plan.Writes) Overlay(expected, guard.Address, write.Address, write.Value);
            if (!memory.Read(guard.Address, expected.Length).AsSpan().SequenceEqual(expected))
                throw new StaleObjectException($"{guard.What} changed; nothing written");
        }
        foreach (var write in plan.Writes)
        {
            byte[] expected = undo ? write.Value : write.Expected;
            if (!memory.Read(write.Address, expected.Length).AsSpan().SequenceEqual(expected))
                throw new StaleObjectException($"{write.What} changed; nothing written");
        }
        ValidateStaff(plan.Staff);
        if (memory.ReadUInt64(plan.Contract) != moduleBase + C.ContractVtableRva ||
            memory.ReadUInt64(plan.From.Address) != moduleBase + K.ClubVtableRva ||
            memory.ReadUInt64(plan.To.Address) != moduleBase + K.ClubVtableRva ||
            memory.ReadUInt64(plan.DestinationTeam) != moduleBase + T.VtableRva)
            throw new StaleObjectException("Staff, contract, club or team changed while writing");
        var guards = plan.Guards.Select(g =>
        {
            var expected = (byte[])g.Bytes.Clone();
            if (undo) foreach (var w in plan.Writes) Overlay(expected, g.Address, w.Address, w.Value);
            return new PlannedWrite(g.Address, expected, [], g.What);
        }).Where(g => g.Expected.Length > 0).ToArray();
        var writes = (undo ? plan.Writes.Reverse() : plan.Writes)
            .Select(w => undo ? w with { Expected = w.Value, Value = w.Expected } : w).ToArray();
        var writer = new StaffWriter(memory, profile, moduleBase);
        using var primary = History.ChangeContext.GuardUndo(writer.UndoGuard(plan.Staff));
        using var secondary = plan.OtherManager is { } second ? History.ChangeContext.GuardUndo(writer.UndoGuard(second)) : null;
        FutureTransferTransaction.Apply(memory, guards, writes);
    }

    void ValidateStaff(StaffRecord staff)
    {
        if (staff.Id <= 0 || !S.Kinds.Contains(staff.Kind) || !StaffIdentity.IsCurrent(staff, memory, moduleBase, S) ||
            BitConverter.ToInt32(memory.Read(staff.Address + (ulong)S.Id, 4)) != staff.Id)
            throw new StaleObjectException("Staff identity changed");
    }

    /// <summary>Roles a move can give, with the club department each lives in (measured over every club: staff of a role sit in one department vector).</summary>
    public static readonly byte[] SupportedJobs = [2, 20, 22, 26, 34, 60, 64, 12, 40, 48, 50, 14, 44, 58];
    public static readonly byte[] DepartmentJobs = [.. SupportedJobs, 38, 46, 62, 86, 88];

    public static string DepartmentOf(byte job) => job switch { 12 or 38 or 40 or 46 or 48 or 50 => "Medical", 14 or 44 or 58 or 86 or 88 => "Scouting", _ => "Coaching" };

    static bool SupportedJob(byte job) => job is 2 or 20 or 22 or 26 or 34 or 60 or 64 or 12 or 40 or 48 or 50 or 14 or 44 or 58;

    static void Overlay(byte[] target, ulong targetAddress, ulong sourceAddress, byte[] source)
    {
        ulong start = Math.Max(targetAddress, sourceAddress), end = Math.Min(targetAddress + (ulong)target.Length, sourceAddress + (ulong)source.Length);
        if (start < end) Array.Copy(source, (long)(start - sourceAddress), target, (long)(start - targetAddress), (long)(end - start));
    }

    sealed record Vector(ulong Header, ulong Begin, ulong End, ulong Capacity, byte[] Items)
    {
        public ulong[] Pointers() => Enumerable.Range(0, Items.Length / 8).Select(i => BitConverter.ToUInt64(Items, i * 8)).ToArray();
    }
}
