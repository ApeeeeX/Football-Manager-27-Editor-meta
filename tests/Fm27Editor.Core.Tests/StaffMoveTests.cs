using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Tests;

public class StaffMoveTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Department_reallocation_invalidates_preview_and_undo_even_if_old_buffer_survives(bool undo)
    {
        var service = new StaffMoveService(memory, profile, Module);
        var plan = service.Plan(member, from, to);
        if (undo) plan = service.Apply(plan);
        const ulong replacement = 0x73000000;
        int length = undo ? 16 : 8;
        var original = memory.Read(ToCoaching, length);
        original.CopyTo(memory.Map(replacement, 32), 0);
        Assert.True(memory.TryWrite(To + 0x78, BitConverter.GetBytes(replacement)));
        Assert.True(memory.TryWrite(To + 0x80, BitConverter.GetBytes(replacement + (ulong)length)));
        Assert.True(memory.TryWrite(To + 0x88, BitConverter.GetBytes(replacement + 32)));
        int before = memory.Writes;
        Assert.Throws<StaleObjectException>(() =>
        {
            if (undo) service.Undo(plan);
            else service.Apply(plan);
        });
        Assert.Equal(before, memory.Writes);
        Assert.Equal(original, memory.Read(replacement, length));
        Assert.Equal(original, memory.Read(ToCoaching, length));
        Assert.Equal(undo ? ToTeam : FromTeam, Q(Contract + 0x10));
    }

    [Fact]
    public void Every_partial_staff_move_failure_restores_all_fields()
    {
        var fault = new WriteFaultMemory(memory);
        var service = new StaffMoveService(fault, profile, Module);
        var plan = service.Plan(member, from, to);
        for (int failure = 1; failure <= plan.Writes.Count; failure++)
        {
            fault.Reset(failure);
            Assert.Throws<MemoryAccessException>(() => service.Apply(plan));
            foreach (var w in plan.Writes) Assert.Equal(w.Expected, memory.Read(w.Address, w.Expected.Length));
        }
    }

    const ulong Module = 0x7000_0000_0000, Staff = 0x1000_0000, Person = Staff + 0x100, Contract = 0x2000_0000;
    const ulong From = 0x3000_0000, To = 0x3001_0000, FromTeam = 0x4000_0000, ToTeam = 0x4001_0000;
    const ulong FromTeams = 0x5000_0000, ToTeams = 0x5001_0000, FromMedical = 0x5002_0000,
        FromCoaching = 0x5003_0000, FromScouting = 0x5004_0000, ToMedical = 0x5005_0000,
        ToCoaching = 0x5006_0000, ToScouting = 0x5007_0000, Other = 0x6000_0000;
    readonly FakeMemory memory = new();
    readonly Fm27Editor.Core.Offsets.OffsetProfile profile = GameSession.BuiltInProfiles().Single(p => p.Build == "27.0.0+2493426 Game Pass");
    readonly StaffRecord member;
    readonly ClubEntry from = new(From, 680, "Manchester United", "Man Utd", 0, []);
    readonly ClubEntry to = new(To, 868, "Paris Saint-Germain", "PSG", 0, []);

    public StaffMoveTests()
    {
        var s = memory.Map(Staff, 0x240);
        TestWorld.Set64(s, 0, Module + 0x4D3B358);
        TestWorld.Set64(s, 0x100, Module + 0x4D3B3C8);
        BitConverter.GetBytes(4293).CopyTo(s, 0x10C);
        TestWorld.Set64(s, 0x1A8, Contract);
        var contract = memory.Map(Contract, 0x60);
        // Paulinho Santos's Game Pass contract bytes. Only process pointers are relocated.
        Convert.FromHexString("F80562DDFA7F000000A3B63472020000003EA72D72020000003EA72D72020000740A0000000002000000000000000000").CopyTo(contract, 0);
        TestWorld.Set64(contract, 0, Module + 0x4AC05F8);
        TestWorld.Set64(contract, 8, Person);
        TestWorld.Set64(contract, 0x10, FromTeam);
        TestWorld.Set64(contract, 0x18, FromTeam);
        // Signed/joined 5 Aug 2026 and expiry 30 Jun 2030, as read from this contract.
        Convert.FromHexString("D93CEA07B500EE07D93CEA07").CopyTo(contract, 0x44);
        var fromClub = memory.Map(From, 0x170);
        var toClub = memory.Map(To, 0x170);
        TestWorld.Set64(fromClub, 0, Module + 0x4C89B68);
        TestWorld.Set64(toClub, 0, Module + 0x4C89B68);
        BitConverter.GetBytes(680).CopyTo(fromClub, 0xC);
        BitConverter.GetBytes(868).CopyTo(toClub, 0xC);
        var fromTeam = memory.Map(FromTeam, 0x800);
        var toTeam = memory.Map(ToTeam, 0x800);
        TestWorld.Set64(fromTeam, 0, Module + 0x4C90A78);
        TestWorld.Set64(toTeam, 0, Module + 0x4C90A78);
        TestWorld.Set64(fromTeam, 0x30, From);
        TestWorld.Set64(toTeam, 0x30, To);
        Vector(fromClub, 0x18, FromTeams, [FromTeam], 1);
        Vector(toClub, 0x18, ToTeams, [ToTeam], 1);
        Vector(fromClub, 0x60, FromMedical, [Other], 3);
        Vector(fromClub, 0x78, FromCoaching, [Other, Staff, Other + 8], 3);
        Vector(fromClub, 0x90, FromScouting, [Other], 3);
        Vector(toClub, 0x60, ToMedical, [Other], 3);
        Vector(toClub, 0x78, ToCoaching, [Other], 3);
        Vector(toClub, 0x90, ToScouting, [Other], 3);
        member = new StaffRecord
        {
            Address = Person, StaffAddress = Staff, Id = 4293, FirstName = "Paulinho", LastName = "Santos",
            Attributes = [], Personality = [], Kind = profile.Staff!.Kinds.Single(k => k.PersonVtableRva == 0x4D3B3C8),
        };
    }

    void Vector(byte[] owner, int offset, ulong address, ulong[] values, int capacity)
    {
        TestWorld.Set64(owner, offset, address);
        TestWorld.Set64(owner, offset + 8, address + (ulong)values.Length * 8);
        TestWorld.Set64(owner, offset + 16, address + (ulong)capacity * 8);
        var data = memory.Map(address, capacity * 8);
        for (int i = 0; i < values.Length; i++) TestWorld.Set64(data, i * 8, values[i]);
    }

    ulong Q(ulong address) => BitConverter.ToUInt64(memory.Read(address, 8));

    [Theory]
    [InlineData("27.2.1+2536568-steam.json", false)]
    [InlineData("27.2.1+2536568-gamepass.json", false)]
    [InlineData("27.2.1+2536568-mac.json", true)]
    public void Squad_manager_and_director_own_different_posts(string file, bool mac)
    {
        var p = Fm27Editor.Core.Offsets.OffsetProfile.LoadFile(Path.Combine(AppContext.BaseDirectory, "offsets", file));
        var kind = p.Staff!.Kinds[0];
        var coach = member with { Address = mac ? Staff : Person, Kind = kind, JobCode = 2, TeamAddress = FromTeam };
        void Put(ulong at, ulong v) => Assert.True(memory.TryWrite(at, BitConverter.GetBytes(v)));
        Put(Staff, Module + kind.StaffVtableRva);
        if (!mac) Put(Person, Module + kind.PersonVtableRva);
        else
        {
            Put(Staff + 0x170, Contract);
            Put(Staff + 0x214, (ulong)coach.Id);
            Put(Contract + 8, Staff + 0x208);
        }
        Put(Contract, Module + p.Contract!.ContractVtableRva);
        foreach (ulong club in new[] { From, To }) Put(club, Module + p.Club!.ClubVtableRva);
        const ulong reserve = 0x41000000, list = 0x55000000;
        memory.Map(reserve, 0x800);
        foreach (ulong t in new[] { FromTeam, ToTeam, reserve }) Put(t, Module + p.Team!.VtableRva);
        Put(reserve + 0x30, To);
        Put(reserve + 0x28, 12);
        memory.Map(list, 16);
        Put(list, ToTeam); Put(list + 8, reserve);
        Put(To + 0x18, list); Put(To + 0x20, list + 16); Put(To + 0x28, list + 16);
        var fault = new WriteFaultMemory(memory);
        var service = new StaffMoveService(fault, p, Module);
        var squads = service.Squads(to);
        Assert.Equal(12, squads[1].Type);
        var day = new DateOnly(2026, 12, 15);
        var hire = service.PlanPosition(coach, from, to, squads[1], 16, day);
        Put(reserve + 0x80, Other);
        Assert.Throws<StaleObjectException>(() => service.Apply(hire));
        Assert.Equal(0, fault.Calls);
        Put(reserve + 0x80, 0);
        for (int i = 1; i <= hire.Writes.Count; i++)
        {
            fault.Reset(i);
            Assert.Throws<MemoryAccessException>(() => service.Apply(hire));
            foreach (var w in hire.Writes) Assert.Equal(w.Expected, memory.Read(w.Address, w.Expected.Length));
        }
        fault.Reset(int.MaxValue);
        var hired = service.Apply(hire);
        Assert.Equal(Staff, Q(reserve + 0x80));
        Assert.Equal(0UL, Q(ToTeam + 0x80));
        Assert.Equal(Staff, Q(ToCoaching + 8));
        Assert.Equal(reserve, Q(Contract + 0x10));
        Assert.Equal(ToTeam, Q(Contract + 0x18));
        var youth = coach with { JobCode = 16, TeamAddress = reserve };
        var promote = service.PlanPosition(youth, to, to, squads[0], 10, day);
        Put(To + 0x148, Other);
        Assert.Throws<StaleObjectException>(() => service.Apply(promote));
        Put(To + 0x148, 0);
        var promoted = service.Apply(promote);
        Assert.Equal(Staff, Q(To + 0x148));
        Assert.Equal(0UL, Q(reserve + 0x80));
        Assert.Equal(ToCoaching + 8, Q(To + 0x80));
        Assert.Equal(10, memory.Read(Contract + 0x26, 1)[0]);
        var director = coach with { JobCode = 10, TeamAddress = ToTeam };
        var back = service.Apply(service.PlanPosition(director, to, from, service.Squads(from)[0], 2, day));
        Assert.Equal(0UL, Q(To + 0x148));
        Assert.Equal(Staff, Q(FromCoaching + 16));
        service.Undo(back);
        service.Undo(promoted);
        service.Undo(hired);
        Assert.Equal(Staff, Q(FromCoaching + 8));
        Assert.Equal(2, memory.Read(Contract + 0x26, 1)[0]);

        var buyer = to with { Teams = [new TeamEntry(ToTeam, To, 0, 0, 0, true)] };
        var po = p.Proposals!;
        const ulong root = 0x61000000;
        TestWorld.Set64(memory.Map(Module + po.ListRootRva, 8), 0, root);
        var manager = memory.Map(root, 0x2000);
        if (po.ManagerVtable is { } vt) TestWorld.Set64(manager, 0, Module + vt);
        Vector(manager, po.ListOffset, 0x62000000, [Other, 0], 2);
        ulong next = 0x63000000;
        ulong Allocate(int size) { next += 0x1000; memory.Map(next, size); return next; }
        var job = coach.Address + (ulong)p.Staff.Job;
        Put(job, 0);
        var signing = new FreeStaffSigning(memory, p, Module);
        var free = coach with { Club = null, TeamAddress = 0 };
        signing.Apply(signing.PlanPosition(free, buyer, squads[0], 10, 1200, day, day.AddYears(2)), Allocate);
        Assert.Equal(Staff, Q(To + 0x148));
        Assert.Equal(ToTeam, Q(Q(job) + 0x10));
        Assert.Equal(10, memory.Read(Q(job) + 0x26, 1)[0]);
    }

    [Theory]
    [InlineData("27.2.1+2536568-steam.json", true)]
    [InlineData("27.2.1+2536568-gamepass.json", false)]
    public void Manager_appointment_requires_a_stable_vacancy_and_rolls_back_every_step(string file, bool coaching)
    {
        var current = Fm27Editor.Core.Offsets.OffsetProfile.LoadFile(Path.Combine(AppContext.BaseDirectory, "offsets", file));
        void Put(ulong at, ulong value) => Assert.True(memory.TryWrite(at, BitConverter.GetBytes(value)));
        var kind = current.Staff!.Kinds[0];
        Put(Staff, Module + kind.StaffVtableRva);
        Put(Person, Module + kind.PersonVtableRva);
        Put(Contract, Module + current.Contract!.ContractVtableRva);
        foreach (var c in new[] { From, To }) Put(c, Module + current.Club!.ClubVtableRva);
        foreach (var t in new[] { FromTeam, ToTeam }) Put(t, Module + current.Team!.VtableRva);
        Put(FromTeam + 0x80, Staff);
        if (!coaching) Put(FromCoaching + 8, Other + 16);
        Assert.True(memory.TryWrite(Contract + 0x26, [16]));
        var manager = member with { Kind = kind, JobCode = 16 };
        var fault = new WriteFaultMemory(memory);
        var service = new StaffMoveService(fault, current, Module);
        var plan = service.Plan(manager, from, to);
        Put(ToTeam + 0x80, Other);
        Assert.Throws<InvalidOperationException>(() => service.Plan(manager, from, to));
        Assert.Throws<StaleObjectException>(() => service.Apply(plan));
        Assert.Equal(0, fault.Calls);
        Put(ToTeam + 0x80, 0);
        Put(From + 0x148, Staff);
        Assert.Throws<InvalidOperationException>(() => service.Plan(manager, from, to));
        Put(From + 0x148, 0);
        for (int i = 1; i <= plan.Writes.Count; i++)
        {
            fault.Reset(i);
            Assert.Throws<MemoryAccessException>(() => service.Apply(plan));
            foreach (var w in plan.Writes) Assert.Equal(w.Expected, memory.Read(w.Address, w.Expected.Length));
        }
        fault.Reset(int.MaxValue);
        var applied = service.Apply(plan);
        Assert.Equal(0UL, Q(FromTeam + 0x80));
        Assert.Equal(Staff, Q(ToTeam + 0x80));
        Assert.Equal(ToTeam, Q(Contract + 0x10));
        Assert.Equal(ToTeam, Q(Contract + 0x18));
        Assert.Equal(coaching ? Staff : 0UL, Q(ToCoaching + 8));
        service.Undo(applied);
        foreach (var w in plan.Writes) Assert.Equal(w.Expected, memory.Read(w.Address, w.Expected.Length));
    }

    [Theory]
    [InlineData("27.2.1+2536568-steam.json", true)]
    [InlineData("27.2.1+2536568-gamepass.json", false)]
    public void Swap_requires_both_managers_and_is_atomic(string file, bool bothCoach)
    {
        var (current, first, other) = SetupManagers(file, bothCoach);
        const ulong second = Staff + 0x10000, contract2 = Contract + 0x10000;
        void Put(ulong at, ulong value) => Assert.True(memory.TryWrite(at, BitConverter.GetBytes(value)));
        VerifySwap(current, first, other, bothCoach, second, contract2, Put);
    }

    [Theory]
    [InlineData("27.2.1+2536568-gamepass.json", false)]
    [InlineData("27.2.1+2536568-gamepass.json", true)]
    [InlineData("27.2.1+2536568-steam.json", true)]
    public void Dismissal_vacates_the_old_post_and_can_sign_a_fresh_contract(string file, bool sign)
    {
        var (current, first, other) = SetupManagers(file, true);
        var buyer = to with { Teams = [new TeamEntry(ToTeam, To, 0, 0, 0, true)] };
        var po = current.Proposals!;
        const ulong root = 0x61000000, list = 0x62000000;
        TestWorld.Set64(memory.Map(Module + po.ListRootRva, 8), 0, root);
        var manager = memory.Map(root, 0x2000);
        if (po.ManagerVtable is { } vt) TestWorld.Set64(manager, 0, Module + vt);
        Vector(manager, po.ListOffset, list, [Other, 0], 2);
        var today = new DateOnly(2026, 12, 15);
        var fault = new WriteFaultMemory(memory);
        var service = new StaffMoveService(fault, current, Module);
        var plan = service.PlanAppointment(first, from, buyer, other, today, 275106, sign ? new DateOnly(2029, 6, 30) : null);
        ulong next = 0x63000000;
        ulong Allocate(int size) { next += 0x1000; memory.Map(next, size); return next; }
        var applied = service.Apply(plan, Allocate);
        Assert.True(applied.DismissIncumbent);
        Assert.Equal(0UL, Q(FromTeam + 0x80));
        Assert.Equal(Staff, Q(ToTeam + 0x80));
        Assert.Equal(0UL, Q(other.Address + 0xA8));
        Assert.Equal(ToCoaching, Q(To + 0x80));
        Assert.Equal(FromCoaching + 16, Q(From + 0x80));
        var job = Q(Person + 0xA8);
        Assert.Equal(ToTeam, Q(job + 0x10));
        if (sign)
        {
            Assert.NotEqual(Contract, job);
            Assert.Equal(FromTeam, Q(Contract + 0x10));
            Assert.Equal(FromTeam, Q(Q(list + 8) + 0x50));
            Assert.Equal(From, Q(Person + 0x108));
            Assert.Equal(To, Q(other.Address + 0x108));
            Assert.Equal("5D7FEA07B500ED075D7FEA07", Convert.ToHexString(memory.Read(job + 0x44, 12)));
        }
        service.Undo(applied);
        foreach (var w in applied.Writes) Assert.Equal(w.Expected, memory.Read(w.Address, w.Expected.Length));
        for (int i = 1; i <= applied.Writes.Count; i++)
        {
            fault.Reset(i);
            Assert.Throws<MemoryAccessException>(() => service.Apply(plan, Allocate));
            foreach (var w in plan.Writes) Assert.Equal(w.Expected, memory.Read(w.Address, w.Expected.Length));
            Assert.Equal(0UL, Q(list + 8));
            Assert.Equal(Contract, Q(Person + 0xA8));
        }
    }

    (Fm27Editor.Core.Offsets.OffsetProfile, StaffRecord, StaffRecord) SetupManagers(string file, bool bothCoach)
    {
        var current = Fm27Editor.Core.Offsets.OffsetProfile.LoadFile(Path.Combine(AppContext.BaseDirectory, "offsets", file));
        var kind = current.Staff!.Kinds[0];
        const ulong second = Staff + 0x10000, contract2 = Contract + 0x10000;
        void Put(ulong at, ulong value) => Assert.True(memory.TryWrite(at, BitConverter.GetBytes(value)));
        memory.Map(second, 0x240);
        memory.Map(contract2, 0x60);
        StaffRecord Manager(ulong address, ulong contract, ulong team, int id)
        {
            Put(address, Module + kind.StaffVtableRva);
            Put(address + 0x100, Module + kind.PersonVtableRva);
            Put(address + 0x10C, (ulong)id);
            Put(address + 0x1A8, contract);
            Put(contract, Module + current.Contract!.ContractVtableRva);
            Put(contract + 8, address + 0x100);
            Put(contract + 0x10, team);
            Put(contract + 0x18, team);
            Assert.True(memory.TryWrite(contract + 0x26, [16]));
            Put(team, Module + current.Team!.VtableRva);
            Put(team + 0x80, address);
            return member with { Address = address + 0x100, StaffAddress = address, Id = id, Kind = kind, JobCode = 16 };
        }
        Put(From, Module + current.Club!.ClubVtableRva);
        Put(To, Module + current.Club!.ClubVtableRva);
        var first = Manager(Staff, Contract, FromTeam, 4293);
        var other = Manager(second, contract2, ToTeam, 4294);
        if (bothCoach) Put(ToCoaching, second);
        return (current, first, other);
    }

    void VerifySwap(Fm27Editor.Core.Offsets.OffsetProfile current, StaffRecord first, StaffRecord other,
        bool bothCoach, ulong second, ulong contract2, Action<ulong, ulong> Put)
    {
        var fault = new WriteFaultMemory(memory);
        var service = new StaffMoveService(fault, current, Module);
        var plan = service.PlanSwap(first, from, other, to, new DateOnly(2026, 12, 15));
        Put(second + 0x10C, 9000);
        Assert.Throws<StaleObjectException>(() => service.Apply(plan));
        Assert.Equal(0, fault.Calls);
        Put(second + 0x10C, 4294);
        for (int i = 1; i <= plan.Writes.Count; i++)
        {
            fault.Reset(i);
            Assert.Throws<MemoryAccessException>(() => service.Apply(plan));
            foreach (var w in plan.Writes) Assert.Equal(w.Expected, memory.Read(w.Address, w.Expected.Length));
        }
        fault.Reset(int.MaxValue);
        service.Apply(plan);
        Assert.Equal(second, Q(FromTeam + 0x80));
        Assert.Equal(Staff, Q(ToTeam + 0x80));
        Assert.Equal(FromTeam, Q(contract2 + 0x10));
        Assert.Equal(ToTeam, Q(Contract + 0x18));
        Assert.Equal(Staff, Q(ToCoaching + (bothCoach ? 0UL : 8UL)));
        Assert.Equal(bothCoach ? second : Other + 8, Q(FromCoaching + 8));
        Assert.Equal("5D7FEA07", Convert.ToHexString(memory.Read(Person + 0x11C, 4)));
        service.Undo(plan);
        foreach (var w in plan.Writes) Assert.Equal(w.Expected, memory.Read(w.Address, w.Expected.Length));
    }

    [Fact]
    public void Move_and_undo_preserve_real_contract_and_change_both_teams_and_department()
    {
        var service = new StaffMoveService(memory, profile, Module);
        var original = memory.Read(Contract, 0x60);
        var plan = service.Plan(member, from, to);
        Assert.Equal(new[] { "Coaching" }, plan.Departments);
        service.Apply(plan);
        Assert.Equal(ToTeam, Q(Contract + 0x10));
        Assert.Equal(ToTeam, Q(Contract + 0x18));
        Assert.Equal(FromCoaching + 16, Q(From + 0x80));
        Assert.Equal(new[] { Other, Other + 8, 0UL }, new[] { Q(FromCoaching), Q(FromCoaching + 8), Q(FromCoaching + 16) });
        Assert.Equal(ToCoaching + 16, Q(To + 0x80));
        Assert.Equal(Staff, Q(ToCoaching + 8));
        service.Undo(plan);
        Assert.Equal(original, memory.Read(Contract, 0x60));
        Assert.Equal(FromCoaching + 24, Q(From + 0x80));
        Assert.Equal(new[] { Other, Staff, Other + 8 }, new[] { Q(FromCoaching), Q(FromCoaching + 8), Q(FromCoaching + 16) });
        Assert.Equal(ToCoaching + 8, Q(To + 0x80));
        Assert.Equal(0UL, Q(ToCoaching + 8));
    }

    [Fact]
    public void A_new_role_and_wage_move_the_staff_to_that_roles_department_and_undo_restores_everything()
    {
        var service = new StaffMoveService(memory, profile, Module);
        var original = memory.Read(Contract, 0x60);
        var plan = service.Plan(member, from, to, newJob: 12, newWage: 5000);   // 12 = a medical role
        Assert.Equal(new[] { "Medical" }, plan.Departments);
        service.Apply(plan);
        Assert.Equal(12, memory.Read(Contract + 0x26, 1)[0]);
        Assert.Equal(5000, BitConverter.ToInt32(memory.Read(Contract + 0x20, 4)));
        Assert.Equal(ToTeam, Q(Contract + 0x10));
        Assert.Equal(new[] { Other, Other + 8, 0UL }, new[] { Q(FromCoaching), Q(FromCoaching + 8), Q(FromCoaching + 16) });   // left the coaching list
        Assert.Equal(Staff, Q(ToMedical + 8));                                                                                   // joined the medical list
        Assert.Equal(ToMedical + 16, Q(To + 0x68));
        Assert.Equal(ToCoaching + 8, Q(To + 0x80));                                                                              // coaching list untouched
        service.Undo(plan);
        Assert.Equal(original, memory.Read(Contract, 0x60));
        Assert.Equal(ToMedical + 8, Q(To + 0x68));
        Assert.Equal(new[] { Other, Staff, Other + 8 }, new[] { Q(FromCoaching), Q(FromCoaching + 8), Q(FromCoaching + 16) });
    }

    [Fact]
    public void A_role_a_move_cannot_give_is_refused_before_any_write()
    {
        var service = new StaffMoveService(memory, profile, Module);
        int writes = memory.Writes;
        Assert.Throws<InvalidOperationException>(() => service.Plan(member, from, to, newJob: 16));   // 16 = Manager
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Plan(member, from, to, newWage: -1));
        Assert.Equal(writes, memory.Writes);
    }

    [Fact]
    public void Refuses_changed_team_before_any_write()
    {
        var service = new StaffMoveService(memory, profile, Module);
        var plan = service.Plan(member, from, to);
        Assert.True(memory.TryWrite(FromTeam + 0x88, BitConverter.GetBytes(Person)));
        int writes = memory.Writes;
        Assert.Throws<StaleObjectException>(() => service.Apply(plan));
        Assert.Equal(writes, memory.Writes);
        Assert.Equal(FromTeam, Q(Contract + 0x10));
    }

    [Fact]
    public void Uses_verified_empty_allocator_spare_and_undoes_capacity()
    {
        // FMLibre's FM27 allocator witnesses: 19 pointers (152 bytes) occupy a 160-byte block.
        const ulong buffer = 0x5010_0000;
        var bytes = memory.Map(buffer, 160);
        for (int i = 0; i < 19; i++) TestWorld.Set64(bytes, i * 8, Other + (ulong)i * 8);
        Assert.True(memory.TryWrite(To + 0x78, BitConverter.GetBytes(buffer)));
        Assert.True(memory.TryWrite(To + 0x80, BitConverter.GetBytes(buffer + 152)));
        Assert.True(memory.TryWrite(To + 0x88, BitConverter.GetBytes(buffer + 152)));
        var service = new StaffMoveService(memory, profile, Module);
        var plan = service.Plan(member, from, to);
        service.Apply(plan);
        Assert.Equal(Staff, Q(buffer + 152));
        Assert.Equal(buffer + 160, Q(To + 0x80));
        Assert.Equal(buffer + 160, Q(To + 0x88));
        service.Undo(plan);
        Assert.Equal(0UL, Q(buffer + 152));
        Assert.Equal(buffer + 152, Q(To + 0x80));
        Assert.Equal(buffer + 152, Q(To + 0x88));
        // A spare already in use is never written: the move goes to a new buffer from the game heap instead
        // (Man Utd's Coaching vector, Steam and Game Pass 27.1.0, 19/11/2026).
        Assert.True(memory.TryWrite(buffer + 152, BitConverter.GetBytes(1UL)));
        var grown = service.Plan(member, from, to);
        Assert.Single(grown.Growth);
        Assert.Throws<InvalidOperationException>(() => service.Apply(grown));
        const ulong fresh = 0x5020_0000;
        var applied = service.Apply(grown, size => { memory.Map(fresh, size); return fresh; });
        Assert.Equal(fresh, Q(To + 0x78));
        Assert.Equal(fresh + 160, Q(To + 0x80));
        for (int i = 0; i < 19; i++) Assert.Equal(Other + (ulong)i * 8, Q(fresh + (ulong)i * 8));
        Assert.Equal(Staff, Q(fresh + 152));
        Assert.Equal(1UL, Q(buffer + 152));
        service.Undo(applied);
        Assert.Equal(buffer, Q(To + 0x78));
        Assert.Equal(buffer + 152, Q(To + 0x80));
        Assert.Equal(buffer + 152, Q(To + 0x88));
    }

    [Fact]
    public void Technical_director_can_keep_an_existing_scouting_role_but_not_acquire_it_by_move()
    {
        var service = new StaffMoveService(memory, profile, Module);
        Assert.Throws<InvalidOperationException>(() => service.Plan(member, from, to, newJob: 88));
        Assert.True(memory.TryWrite(Contract + 0x26, [88]));
        Assert.Throws<InvalidOperationException>(() => service.Plan(member, from, to));
        Assert.True(memory.TryWrite(FromScouting, BitConverter.GetBytes(Staff)));
        var plan = service.Plan(member, from, to);
        Assert.Equal(new[] { "Coaching", "Scouting" }, plan.Departments);
        service.Apply(plan);
        Assert.Equal(Staff, Q(ToScouting + 8));
        Assert.Equal(88, memory.Read(Contract + 0x26, 1)[0]);
    }

    [Theory]
    [InlineData("27.2.1+2536568-mac.json")]
    [InlineData("27.2.1+2536568-touch-mac.json")]
    public void Mac_direct_staff_can_move_into_an_empty_coaching_department(string file)
    {
        var mac = Fm27Editor.Core.Offsets.OffsetProfile.LoadFile(Path.Combine(AppContext.BaseDirectory, "offsets", file));
        var kind = mac.Staff!.Kinds[0];
        Assert.True(mac.Staff.DirectStaffVector);
        Assert.Equal(0, kind.DirectPersonDelta);
        var coach = member with { Address = Staff, Kind = kind };
        void Put(ulong address, ulong value) => Assert.True(memory.TryWrite(address, BitConverter.GetBytes(value)));
        Put(Staff, Module + kind.StaffVtableRva);
        Put(Staff + 0x170, Contract);
        Assert.True(memory.TryWrite(Staff + 0x214, BitConverter.GetBytes(coach.Id)));
        Put(Contract, Module + mac.Contract!.ContractVtableRva);
        Put(Contract + 8, Staff + 0x208);
        foreach (var club in new[] { From, To }) Put(club, Module + mac.Club!.ClubVtableRva);
        foreach (var team in new[] { FromTeam, ToTeam }) Put(team, Module + mac.Team!.VtableRva);
        Assert.True(memory.TryWrite(To + 0x78, new byte[24]));
        var service = new StaffMoveService(memory, mac, Module);
        var plan = service.Plan(coach, from, to);
        Assert.Single(plan.Growth);
        const ulong fresh = 0x5020_0000;
        var moved = service.Apply(plan, size => { memory.Map(fresh, size); return fresh; });
        Assert.Equal(Staff, Q(fresh));
        Assert.Equal(ToTeam, Q(Contract + 0x10));
        Assert.Equal(Staff + 0x208, Q(Contract + 8));
        service.Undo(moved);
        Assert.Equal(new byte[24], memory.Read(To + 0x78, 24));
        Assert.Equal(FromTeam, Q(Contract + 0x10));
    }

    [Theory]
    [InlineData("27.2.1+2536568-gamepass.json", true)]
    [InlineData("27.2.1+2536568-steam.json", false)]
    public void Signing_free_staff_appends_without_replacing_an_existing_offer(string file, bool full)
    {
        var p = Fm27Editor.Core.Offsets.OffsetProfile.LoadFile(Path.Combine(AppContext.BaseDirectory, "offsets", file));
        var kind = p.Staff!.Kinds[0];
        var person = Staff + (ulong)kind.PersonVectorPersonDelta;
        var free = member with { Address = person, Kind = kind };
        void Put(ulong address, ulong value) => Assert.True(memory.TryWrite(address, BitConverter.GetBytes(value)));
        Put(Staff, Module + kind.StaffVtableRva);
        Put(person, Module + kind.PersonVtableRva);
        Assert.True(memory.TryWrite(person + (ulong)p.Staff.Id, BitConverter.GetBytes(member.Id)));
        Put(person + (ulong)p.Staff.Job, 0);
        Put(To, Module + p.Club!.ClubVtableRva);
        Put(ToTeam, Module + p.Team!.VtableRva);
        var buyer = to with { Teams = [new TeamEntry(ToTeam, To, 0, 0, 0, true)] };
        const ulong root = 0x61000000, list = 0x62000000;
        var po = p.Proposals!;
        TestWorld.Set64(memory.Map(Module + po.ListRootRva, 8), 0, root);
        var manager = memory.Map(root, 0x2000);
        if (po.ManagerVtable is { } vt) TestWorld.Set64(manager, 0, Module + vt);
        Vector(manager, po.ListOffset, list, [Other, Other + 8], full ? 2 : 3);
        var service = new FreeStaffSigning(memory, p, Module);
        var today = new DateOnly(2026, 12, 15);
        var plan = service.Plan(free, buyer, 2, 1000, today, today.AddYears(2));
        Assert.Equal(2, plan.OfferId);
        Put(list, Other + 16);
        Assert.Throws<StaleObjectException>(() => service.Apply(plan, _ => throw new Exception("Unexpected allocation")));
        Put(list, Other);
        ulong next = 0x63000000;
        service.Apply(plan, size => { next += 0x1000; memory.Map(next, size); return next; });
        ulong header = root + (ulong)po.ListOffset;
        ulong data = Q(header);
        Assert.Equal(data + 24, Q(header + 8));
        Assert.Equal(Other, Q(data));
        Assert.Equal(Other + 8, Q(data + 8));
        Assert.NotEqual(0UL, Q(data + 16));
        Assert.Equal(ToTeam, Q(Q(person + (ulong)p.Staff.Job) + 0x10));
    }

    [Fact]
    public void Empty_departments_allow_movement_and_restore_the_null_header_on_undo()
    {
        Assert.True(memory.TryWrite(From + 0x60, new byte[24]));
        Assert.True(memory.TryWrite(To + 0x78, new byte[24]));
        var service = new StaffMoveService(memory, profile, Module);
        var plan = service.Plan(member, from, to);
        Assert.Single(plan.Growth);
        const ulong fresh = 0x5020_0000;
        var moved = service.Apply(plan, size => { memory.Map(fresh, size); return fresh; });
        Assert.Equal(Staff, Q(fresh));
        Assert.Equal(fresh + 8, Q(To + 0x80));
        service.Undo(moved);
        Assert.Equal(new byte[24], memory.Read(To + 0x78, 24));
        Assert.Equal(Staff, Q(FromCoaching + 8));
    }

    [Fact]
    public void A_partially_null_department_is_not_empty()
    {
        Assert.True(memory.TryWrite(From + 0x60, new byte[8]));
        var service = new StaffMoveService(memory, profile, Module);
        Assert.Throws<InvalidOperationException>(() => service.Plan(member, from, to));
    }

    [Fact]
    public void Dates_move_to_game_day_and_preserve_flags_and_expiry()
    {
        var service = new StaffMoveService(memory, profile, Module);
        var plan = service.Plan(member, from, to, new DateOnly(2027, 1, 10));
        service.Apply(plan);
        Assert.Equal("0A3CEB07B500EE070A3CEB07", Convert.ToHexString(memory.Read(Contract + 0x44, 12)));
        service.Undo(plan);
        Assert.Equal("D93CEA07B500EE07D93CEA07", Convert.ToHexString(memory.Read(Contract + 0x44, 12)));
    }

    [Fact]
    public void Moves_and_undoes_every_department_that_contains_staff()
    {
        Assert.True(memory.TryWrite(FromMedical + 8, BitConverter.GetBytes(Staff)));
        Assert.True(memory.TryWrite(From + 0x68, BitConverter.GetBytes(FromMedical + 16)));
        var service = new StaffMoveService(memory, profile, Module);
        var plan = service.Plan(member, from, to);
        Assert.Equal(new[] { "Medical", "Coaching" }, plan.Departments);
        service.Apply(plan);
        Assert.Equal(Staff, Q(ToMedical + 8));
        Assert.Equal(Staff, Q(ToCoaching + 8));
        Assert.Equal(0UL, Q(FromMedical + 8));
        Assert.Equal(Other + 8, Q(FromCoaching + 8));
        service.Undo(plan);
        Assert.Equal(Staff, Q(FromMedical + 8));
        Assert.Equal(Staff, Q(FromCoaching + 8));
        Assert.Equal(0UL, Q(ToMedical + 8));
        Assert.Equal(0UL, Q(ToCoaching + 8));
    }
}
