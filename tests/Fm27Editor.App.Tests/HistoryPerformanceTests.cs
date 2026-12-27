using System.Runtime.CompilerServices;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public sealed class HistoryPerformanceTests
{
    [Fact]
    public void History_displays_the_same_ratings_as_the_editor()
    {
        var player = new ChangeLabel("Pace", 5, Kind: ChangeValueKind.PlayerRating);
        var staff = new ChangeLabel("Coaching", 5, Kind: ChangeValueKind.StaffRating);
        Assert.Equal("14", ChangeEntry.Format([69], player));
        Assert.Equal("1", ChangeEntry.Format([1], player));
        Assert.Equal("14", ChangeEntry.Format([69], staff));
        Assert.Equal("150 / 200", ChangeEntry.Format([150, 0, 200, 0], new ChangeLabel("Ability", Parts: 2)));
    }

    [Fact]
    public void Selection_counter_tracks_only_editable_rows_and_does_not_double_count()
    {
        var accepted = MassRow.Change("A", "Age", 33, 19, () => 1);
        var blocked = MassRow.Refused("B", "Age", "Missing birth date");
        var plan = new MassPlan("Player", 2, [accepted, blocked]);
        Assert.Equal(1, plan.Selected);
        blocked.Include = true;
        accepted.Include = false;
        accepted.Include = false;
        Assert.Equal(0, plan.Selected);
        accepted.Include = true;
        Assert.Equal(1, plan.Selected);
        Assert.Equal(1, plan.Fields);
    }

    [Fact]
    public void History_pages_cover_every_entry_once_including_matches_past_the_first_page()
    {
        var journal = new ChangeJournal();
        using (journal.Begin("Mass edit", "Players", "Ratings"))
            for (int i = 0; i < 10000; i++)
            {
                using var label = ChangeContext.Describe(i == 9999 ? "Final player" : "Pace");
                journal.Record(0x10000UL + (ulong)i, [66], [75]);
            }
        using (journal.Begin("Club", "Sheffield", "Balance"))
            journal.Record(0x50000, [10], [11]);
        var groups = journal.Groups;
        var collected = new List<ulong>();
        for (int page = 0; collected.Count < 10001; page++)
        {
            var result = EditHistoryWindow.ReadPage(groups, "", page);
            Assert.Equal(10001, result.Total);
            Assert.Equal(2, result.Saves);
            Assert.InRange(result.Rows.Count, 1, 60);
            collected.AddRange(result.Rows.Select(row => row.Entry.Address));
        }
        Assert.Equal(0x50000UL, collected[0]);
        Assert.Equal(Enumerable.Range(0, 10000).Select(i => 0x10000UL + (ulong)i), collected.Skip(1));
        var hit = Assert.Single(EditHistoryWindow.ReadPage(groups, "Final player", 0).Rows);
        Assert.Equal(0x10000UL + 9999, hit.Entry.Address);
        Assert.Equal(10000, hit.Group.Entries.Count);
    }

    [Fact]
    public void Retaining_undo_does_not_retain_the_player_snapshot_or_staging_page()
    {
        var world = new TestWorld();
        var journal = new ChangeJournal();
        var (snapshot, page) = WriteAndRelease(world, journal);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(snapshot.IsAlive);
        Assert.False(page.IsAlive);
        var entry = Assert.Single(Assert.Single(journal.Groups).Entries);
        Assert.NotNull(entry.Label?.ValidateUndo);
        Assert.True(world.Memory.TryWrite(TestWorld.Mainoo + 0x294, BitConverter.GetBytes(777)));
        Assert.False(journal.Undo(entry, world.Memory, out _));
        Assert.Equal(75, world.Bytes(TestWorld.Mainoo + 0x185, 1)[0]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference, WeakReference) WriteAndRelease(TestWorld world, ChangeJournal journal)
    {
        Assert.True(world.Memory.TryWrite(TestWorld.Mainoo + 0x294, BitConverter.GetBytes(12345)));
        var player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
        var writer = new PlayerWriter(new Observed(world.Memory, journal), world.Profile, TestWorld.ModuleBase);
        using var group = journal.Begin("Mass edit", "Players", "Ratings");
        using var label = ChangeContext.Describe("Pace");
        WeakReference pageReference = null!;
        writer.ApplyPage(player, page =>
        {
            pageReference = new WeakReference(page);
            page.Writer.SetAttribute(player, PlayerAttribute.Pace, 15);
        }, () => { });
        return (new WeakReference(player), pageReference);
    }

    sealed class Observed(IProcessMemory inner, ChangeJournal journal) : IProcessMemory
    {
        public bool TryRead(ulong address, Span<byte> buffer) => inner.TryRead(address, buffer);
        public bool TryWrite(ulong address, ReadOnlySpan<byte> data)
        {
            var before = inner.Read(address, data.Length);
            if (!inner.TryWrite(address, data)) return false;
            journal.Record(address, before, data.ToArray());
            return true;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Club_page_undo_rechecks_id_and_finance_pointer_even_if_old_bytes_still_match(bool replaceFinance)
    {
        const ulong club = 0x53000000, finance = 0x53020000, replacement = 0x53040000;
        var world = new TestWorld();
        var journal = new ChangeJournal();
        var memory = new Observed(world.Memory, journal);
        var c = world.Memory.Map(club, 0x170);
        TestWorld.Set64(c, 0, TestWorld.ModuleBase + 0x4CDA1F8);
        BitConverter.GetBytes(868).CopyTo(c, 0xC);
        TestWorld.Set64(c, 0x150, finance);
        var f = world.Memory.Map(finance, 0x8B0);
        TestWorld.Set64(f, 0, TestWorld.ModuleBase + 0x4CF0CC8);
        BitConverter.GetBytes(1000).CopyTo(f, 0xC);
        var access = new ClubFieldAccess(memory, world.Profile, TestWorld.ModuleBase);
        using (journal.Begin("Club", "Club", "Page save", (_, _) => new ChangeLabel("Balance")))
            access.ApplyBatch(club, 868, [(club, ClubField.Balance, 1000, 1250)]);
        var group = Assert.Single(journal.Groups);
        if (replaceFinance)
        {
            f.CopyTo(world.Memory.Map(replacement, f.Length), 0);
            TestWorld.Set64(c, 0x150, replacement);
        }
        else BitConverter.GetBytes(869).CopyTo(c, 0xC);
        int writes = world.Memory.Writes;
        Assert.Single(journal.Undo(group, memory).Errors);
        Assert.Equal(writes, world.Memory.Writes);
        Assert.Equal(1250, BitConverter.ToInt32(f, 12));
        Assert.Equal(1250L, access.Read(club, ClubField.Balance));
        TestWorld.Set64(c, 0x150, finance);
        BitConverter.GetBytes(868).CopyTo(c, 0xC);
        Assert.Equal(1, journal.Undo(group, memory).Restored);
        Assert.Equal(1000, BitConverter.ToInt32(f, 12));
    }

    [Fact]
    public async Task Timer_skips_busy_writer_and_resumes_on_the_next_tick()
    {
        var world = new TestWorld();
        var service = new EditService(new PlayerWriter(world.Memory, world.Profile, TestWorld.ModuleBase),
            new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase));
        using var release = new ManualResetEventSlim();
        var acquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = Task.Factory.StartNew(() => service.ExecuteUnrecorded(() =>
        {
            acquired.SetResult();
            release.Wait(TimeSpan.FromSeconds(10));
        }), TaskCreationOptions.LongRunning);
        int calls = 0;
        try
        {
            await acquired.Task.WaitAsync(TimeSpan.FromSeconds(5));
            service.TryTick(() => calls++);
            Assert.Equal(0, calls);
        }
        finally { release.Set(); await worker; }
        service.TryTick(() => calls++);
        Assert.Equal(1, calls);
    }
}
