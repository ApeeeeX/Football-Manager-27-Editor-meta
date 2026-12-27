using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public sealed class PageIntegrityTests
{
    readonly TestWorld world = new();
    static FieldDescriptor<PlayerRecord> Field(string id) => PlayerFields.All.Single(f => f.Id == id);

    (EditService Edits, PlayerRepository Repo, PlayerRecord Player) Setup(IProcessMemory? memory = null)
    {
        memory ??= world.Memory;
        var repo = new PlayerRepository(memory, world.Profile, TestWorld.ModuleBase);
        return (new EditService(new PlayerWriter(memory, world.Profile, TestWorld.ModuleBase), repo), repo, repo.Reload(TestWorld.Mainoo)!);
    }

    [Fact]
    public void Wrong_writer_is_detected_and_restored_even_when_the_bytes_stick()
    {
        var (edits, _, player) = Setup();
        var wrong = Field("Crossing") with { Write = (w,p,v) => w.SetAttribute(p, PlayerAttribute.Pace, v) };
        var before = world.Bytes(TestWorld.Mainoo, 0x3C8);
        var draft = new PlayerDraft(player);
        draft.Stage(Field("Height"), 190);
        draft.Stage(wrong, 12);
        Assert.Throws<StaleObjectException>(() => draft.Save(edits));
        Assert.Equal(2, draft.Count);
        Assert.Equal(before, world.Bytes(TestWorld.Mainoo, 0x3C8));
        Assert.Equal(2, edits.History.Count);
        Assert.All(edits.History, item => Assert.False(item.Succeeded));
    }

    [Fact]
    public void Same_display_rating_does_not_hide_changed_bytes_and_undo_keeps_precision()
    {
        var (edits, repo, player) = Setup();
        var pace = Field("Pace");
        var saved = edits.Apply(player, pace, 16);
        var edit = Assert.Single(edits.History);
        Assert.Equal(80, saved.Raw(PlayerAttribute.Pace));
        Assert.True(world.Memory.TryWrite(TestWorld.Mainoo + 0x185, [81]));
        var changed = repo.Reload(player.Address)!;
        Assert.Equal(16, pace.Read(changed));
        Assert.Throws<StaleObjectException>(() => edits.Undo(changed, pace, edit));
        Assert.True(world.Memory.TryWrite(TestWorld.Mainoo + 0x185, [80]));
        Assert.Equal(66, edits.Undo(saved, pace, edit).Raw(PlayerAttribute.Pace));
    }

    [Fact]
    public void A_fault_on_the_second_write_restores_the_first_and_keeps_the_draft()
    {
        var (edits, _, player) = Setup(new FailSecondWrite(world.Memory));
        var draft = new PlayerDraft(player);
        draft.Stage(Field("Crossing"), 12);
        draft.Stage(Field("Pace"), 16);
        Assert.Throws<MemoryAccessException>(() => draft.Save(edits));
        Assert.Equal(45, world.Bytes(TestWorld.Mainoo + 0x15F, 1)[0]);
        Assert.Equal(66, world.Bytes(TestWorld.Mainoo + 0x185, 1)[0]);
        Assert.Equal(2, draft.Count);
    }

    [Theory]
    [InlineData(20260229)]
    [InlineData(20261216)]
    public void Impossible_or_future_birth_date_cannot_commit_other_pending_fields(int birth)
    {
        var (edits, _, player) = Setup();
        player.GameDate = new DateOnly(2026, 12, 15);
        var draft = new PlayerDraft(player);
        draft.Stage(Field("Pace"), 16);
        draft.Stage(Field("Born"), birth);
        Assert.Throws<ArgumentOutOfRangeException>(() => draft.Save(edits));
        Assert.Equal(0, world.Memory.Writes);
    }

    [Fact]
    public void Original_birth_date_edit_then_mass_edit_respects_birthday_and_leap_day()
    {
        Assert.True(world.Memory.TryWrite(TestWorld.Mainoo + 0x294, BitConverter.GetBytes(12345)));
        var (edits, repo, player) = Setup();
        var today = new DateOnly(2026, 12, 15);
        player.GameDate = today;
        var fresh = edits.Apply(player, Field("Born"), 19921216);
        Assert.Equal(33, fresh.AgeOn(today));
        var plan = PlayerAgeMassEdit.Plan(fresh, today, MassEditMode.Set, 19)!;
        Assert.Equal(new DateOnly(2006, 12, 16), plan.BirthDate);
        plan.Apply(repo, new PlayerWriter(world.Memory, world.Profile, TestWorld.ModuleBase), today);
        // 16 December = day 350 in 2006. 350 and 2006 are 0x015E and 0x07D6.
        Assert.Equal(new byte[] { 0x5E, 1, 0xD6, 7 }, world.Bytes(TestWorld.Mainoo + 0x310, 4));
        var leap = edits.Apply(repo.Reload(player.Address)!, Field("Born"), 20040229);
        Assert.Equal(22, leap.AgeOn(today));
        Assert.Equal(new byte[] { 60, 0, 0xD4, 7 }, world.Bytes(TestWorld.Mainoo + 0x310, 4));
    }

    [Fact]
    public void Address_reused_during_verification_never_restores_bytes_into_a_different_player()
    {
        Assert.True(world.Memory.TryWrite(TestWorld.Mainoo + 0x294, BitConverter.GetBytes(12345)));
        var (_, _, player) = Setup();
        var writer = new PlayerWriter(world.Memory, world.Profile, TestWorld.ModuleBase);
        var failure = Assert.Throws<AggregateException>(() => writer.ApplyPage(player,
            page => page.Writer.SetAttribute(player, PlayerAttribute.Pace, 16), () =>
            {
                Assert.True(world.Memory.TryWrite(TestWorld.Mainoo + 0x294, BitConverter.GetBytes(67890)));
                throw new StaleObjectException("Player identity changed");
            }));
        Assert.Equal(2, failure.InnerExceptions.Count);
        Assert.Equal(80, world.Bytes(TestWorld.Mainoo + 0x185, 1)[0]);
    }

    sealed class FailSecondWrite(IProcessMemory inner) : IProcessMemory
    {
        int writes;
        public bool TryRead(ulong address, Span<byte> buffer) => inner.TryRead(address, buffer);
        public bool TryWrite(ulong address, ReadOnlySpan<byte> data) => ++writes != 2 && inner.TryWrite(address, data);
    }
}
