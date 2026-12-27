using Fm27Editor.Core.History;
using Fm27Editor.Core.Memory;

namespace Fm27Editor.Core.Tests;

/// <summary>
/// The edit history. Expected values are worked by hand: what a save wrote and what it replaced. The tests stand in for
/// WindowsProcessMemory.OnWrite by recording each write the way that hook does (old bytes, new bytes).
/// </summary>
[Collection("DateSetting")]
public class ChangeJournalTests
{
    const ulong At = 0x5000_0000;

    readonly FakeMemory _m = new();
    readonly ChangeJournal _j = new();

    public ChangeJournalTests() => _m.Map(At, 0x100);

    [Fact]
    public void Same_name_different_people_and_other_sessions_cannot_share_undo()
    {
        using (_j.Begin("Player", "Alex", "Page save", target: 1)) Write(At, 11);
        using (_j.Begin("Player", "Alex", "Page save", target: 2)) Write(At + 1, 12);
        Assert.Equal(2, _j.Groups.Count);
        var unrelated = new ChangeJournal();
        Assert.False(unrelated.Undo(_j.Groups[0].Entries.Single(), _m, out _));
        Assert.Single(unrelated.Undo(_j.Groups[1], _m).Errors);
        Assert.Equal(new byte[] { 11, 12 }, _m.Read(At, 2));
        Assert.Empty(_j.Undo(_j.Groups[1], _m).Errors);
        Assert.Equal(new byte[] { 11, 0 }, _m.Read(At, 2));
    }

    [Fact]
    public void Separate_reviews_and_a_game_side_change_are_never_merged()
    {
        using (_j.Begin("Mass edit", "Player", "Age")) Write(At, 19);
        using (_j.Begin("Mass edit", "Player", "Age")) Write(At, 21);
        Assert.Equal(2, _j.Groups.Count);
        Assert.Empty(_j.Undo(_j.Groups[1], _m).Errors);
        Assert.Equal(19, _m.Read(At, 1)[0]);

        using (_j.Begin("Player", "A", "Page save")) Write(At, 15);
        Assert.True(_m.TryWrite(At, [12]));
        using (_j.Begin("Player", "A", "Page save")) Write(At, 18);
        Assert.Equal(4, _j.Groups.Count);
        Assert.Empty(_j.Undo(_j.Groups[3], _m).Errors);
        Assert.Equal(12, _m.Read(At, 1)[0]);
    }

    void Write(ulong address, params byte[] value)
    {
        var before = _m.Read(address, value.Length);
        Assert.True(_m.TryWrite(address, value));
        _j.Record(address, before, value);
    }

    [Fact]
    public void A_group_keeps_what_each_write_replaced_and_merges_repeated_writes_to_one_value()
    {
        _m.TryWrite(At, [10]);
        using (_j.Begin("Player", "Jamal Baptiste", "Page save"))
        {
            Write(At, 12);
            Write(At, 14);
        }
        var group = Assert.Single(_j.Groups);
        var entry = Assert.Single(group.Entries);
        Assert.Equal((byte)10, entry.Before[0]);
        Assert.Equal((byte)14, entry.After[0]);
        Assert.Equal("10", entry.BeforeText);
        Assert.Equal("14", entry.AfterText);
    }

    [Fact]
    public void Values_read_as_what_they_are_not_as_raw_numbers()
    {
        // Worked by hand: day 60 of 2026 is 1 March (31 + 28 + 1); bytes 11 22 33 are B, G, R so the colour is #332211; 0x3FC00000 is 1.5f.
        var layout = Fm27Editor.Core.Settings.DateSetting.Layout;
        Fm27Editor.Core.Settings.DateSetting.SettingPathOverride = Path.Combine(Path.GetTempPath(), "fm27-date-journal-" + Guid.NewGuid().ToString("N") + ".txt");   // never the player's own file
        try
        {
            Fm27Editor.Core.Settings.DateSetting.Set(Fm27Editor.Core.Settings.DateLayout.YearMonthDay);
            Assert.Equal("2026-03-01", ChangeEntry.Format([60, 0, 0xEA, 0x07], new ChangeLabel("d", Kind: ChangeValueKind.Date)));
            Fm27Editor.Core.Settings.DateSetting.Set(Fm27Editor.Core.Settings.DateLayout.DayMonthYear);      // the history follows the player's date format
            Assert.Equal("01-03-2026", ChangeEntry.Format([60, 0, 0xEA, 0x07], new ChangeLabel("d", Kind: ChangeValueKind.Date)));
        }
        finally { Fm27Editor.Core.Settings.DateSetting.Set(layout); Fm27Editor.Core.Settings.DateSetting.SettingPathOverride = null; }
        Assert.Equal("#332211", ChangeEntry.Format([0x11, 0x22, 0x33], new ChangeLabel("c", Kind: ChangeValueKind.Colour)));
        Assert.Equal("1.5", ChangeEntry.Format([0x00, 0x00, 0xC0, 0x3F], new ChangeLabel("f", Kind: ChangeValueKind.Float)));
        Assert.Equal("-1", ChangeEntry.Format([0xFF], new ChangeLabel("s", Kind: ChangeValueKind.Signed)));
    }

    [Fact]
    public void A_multi_value_write_shows_only_the_parts_that_changed_and_flags_show_the_boxes()
    {
        _m.TryWrite(At, [12, 45, 14, 3, 12]);
        string[] parts = ["Rating", "Max Age", "Min Age", "", "Knowledge"];
        using (_j.Begin("Nation", "France", "Page save", (a, _) => a == At ? new ChangeLabel("Preference", Kind: ChangeValueKind.Signed, PartNames: parts) : null)) Write(At, 14, 45, 14, 3, 12);
        var preference = _j.Groups[0].Entries[0];
        Assert.Equal("Rating 12", preference.BeforeText);
        Assert.Equal("Rating 14", preference.AfterText);

        // bit 1 (value 2) is "Has Heating": 0b101 -> 0b111 switches it on and nothing else.
        _m.TryWrite(At + 0x20, [5]);
        string[] bits = ["Is Covered", "Has Heating", "", "", "", "", "", ""];
        using (_j.Begin("Stadium", "Stade", "Page save", (a, _) => a == At + 0x20 ? new ChangeLabel("Options", Kind: ChangeValueKind.Flags, PartNames: bits) : null)) Write(At + 0x20, 7);
        var flags = _j.Groups[1].Entries[0];
        Assert.Equal("Has Heating off", flags.BeforeText);
        Assert.Equal("Has Heating on", flags.AfterText);
    }

    [Fact]
    public void A_writer_can_announce_how_its_bytes_read_and_the_journal_uses_it()
    {
        _m.TryWrite(At, [1, 2, 3]);
        using (_j.Begin("Nation", "France", "Page save"))
        using (ChangeContext.Describe(new ChangeLabel("Home Shirt Background", Kind: ChangeValueKind.Colour))) Write(At, 0x11, 0x22, 0x33);
        var entry = _j.Groups[0].Entries[0];
        Assert.Equal("Home Shirt Background", entry.Name);
        Assert.Equal("#030201", entry.BeforeText);
        Assert.Equal("#332211", entry.AfterText);
    }

    [Fact]
    public void A_write_put_back_to_its_old_value_inside_one_group_leaves_nothing()
    {
        _m.TryWrite(At, [10]);
        using (_j.Begin("Player", "X", "Page save")) { Write(At, 12); Write(At, 10); }
        Assert.Empty(_j.Groups);
    }

    [Fact]
    public void Writes_outside_a_group_or_into_memory_the_editor_allocated_are_not_recorded()
    {
        Write(At, 1);
        _j.NoteAllocation(At + 0x80, 0x40);
        using (_j.Begin("Club", "Man Utd", "Page save")) { Write(At + 0x80, 5); }
        Assert.Empty(_j.Groups);
    }

    [Fact]
    public void Undo_restores_the_old_bytes_and_is_refused_when_the_game_changed_the_value_since()
    {
        _m.TryWrite(At, [3, 0]);
        using (_j.Begin("Nation", "Brazil", "Page save")) Write(At, 9, 0);
        var entry = _j.Groups[0].Entries[0];

        Assert.True(_m.TryWrite(At, [7, 0]));   // the game moved on
        Assert.False(_j.Undo(entry, _m, out var error));
        Assert.Equal("The value changed since this edit", error);
        Assert.Equal((byte)7, _m.Read(At, 1)[0]);

        Assert.True(_m.TryWrite(At, [9, 0]));
        Assert.True(_j.Undo(entry, _m, out _));
        Assert.Equal([(byte)3, (byte)0], _m.Read(At, 2));
        Assert.True(entry.Undone);
        Assert.False(_j.Undo(entry, _m, out var again));
        Assert.Equal("Already undone", again);
    }

    [Fact]
    public void Undoing_a_group_with_a_stale_entry_refuses_every_write()
    {
        _m.TryWrite(At, [1]); _m.TryWrite(At + 4, [2]); _m.TryWrite(At + 8, [3]);
        using (_j.Begin("Competition", "Premier League", "Page save")) { Write(At, 11); Write(At + 4, 22); Write(At + 8, 33); }
        Assert.True(_m.TryWrite(At + 4, [99]));   // changed by the game after the save

        var (restored, errors) = _j.Undo(_j.Groups[0], _m);
        Assert.Equal(0, restored);
        Assert.Single(errors);
        Assert.Equal([(byte)11, (byte)99, (byte)33], [_m.Read(At, 1)[0], _m.Read(At + 4, 1)[0], _m.Read(At + 8, 1)[0]]);
    }

    [Fact]
    public void Group_undo_partial_write_failure_restores_the_complete_after_state()
    {
        _m.TryWrite(At, [1, 2]); _m.TryWrite(At + 4, [3, 4]);
        using (_j.Begin("Player", "Move", "Transfer")) { Write(At, 10, 20); Write(At + 4, 30, 40); }
        var group = _j.Groups.Single();
        Assert.False(_j.Undo(group.Entries[0], _m, out _));
        var fault = new WriteFaultMemory(_m) { Failure = 2 };
        var (restored, errors) = _j.Undo(group, fault);
        Assert.Equal(0, restored);
        Assert.Single(errors);
        Assert.Equal(new byte[] { 10, 20 }, _m.Read(At, 2));
        Assert.Equal(new byte[] { 30, 40 }, _m.Read(At + 4, 2));
        Assert.All(group.Entries, e => Assert.False(e.Undone));
        var success = _j.Undo(group, _m);
        Assert.Equal(2, success.Restored);
        Assert.Empty(success.Errors);
        Assert.Equal(new byte[] { 1, 2 }, _m.Read(At, 2));
    }

    [Fact]
    public void Saves_of_the_same_thing_within_the_window_are_one_group_other_things_are_separate()
    {
        using (_j.Begin("Player", "Cooper", "Page save")) Write(At, 1);
        using (_j.Begin("Player", "Cooper", "Page save")) Write(At + 4, 2);
        using (_j.Begin("Player", "Baptiste", "Page save")) Write(At + 8, 3);
        Assert.Equal(2, _j.Groups.Count);
        Assert.Equal(2, _j.Groups[0].Entries.Count);
        Assert.Equal("Baptiste", _j.Groups[1].Entity);
    }

    [Fact]
    public void A_scope_opened_inside_another_joins_it_and_the_outer_names_the_group()
    {
        using (_j.Begin("Club", "Man Utd", "Page save"))
        {
            using (_j.Begin("Player", "Inner", "Heal")) Write(At, 1);
            Write(At + 4, 2);
        }
        var group = Assert.Single(_j.Groups);
        Assert.Equal("Man Utd", group.Entity);
        Assert.Equal(2, group.Entries.Count);
    }

    [Fact]
    public void Labels_come_from_the_labeler_and_attributes_show_in_display_units()
    {
        _m.TryWrite(At, [55]);
        using (_j.Begin("Player", "Baptiste", "Page save", (address, _) => address == At ? new ChangeLabel("First Touch", 5) : null)) Write(At, 60);
        var entry = _j.Groups[0].Entries[0];
        Assert.Equal("First Touch", entry.Name);
        Assert.Equal("11", entry.BeforeText);
        Assert.Equal("12", entry.AfterText);
    }

    [Fact]
    public void A_write_nothing_names_takes_the_name_of_the_action_that_made_it()
    {
        using (_j.Begin("Club", "Man City", "Sponsor: Total")) Write(At, 1, 0, 0, 0);
        using (_j.Begin("Club", "Man City", "Debt: Dates")) { Write(At + 8, 5); Write(At + 12, 6); }
        Assert.Equal("Sponsor: Total", _j.Groups[0].Entries[0].Name);
        Assert.Equal(["Debt: Dates (1)", "Debt: Dates (2)"], _j.Groups[1].Entries.Select(e => e.Name));
    }

    [Fact]
    public void A_write_takes_the_name_its_writer_announced_and_the_outermost_announcement_wins()
    {
        using (_j.Begin("Player", "Diomande", "Destroy"))
        {
            using (ChangeContext.Describe("Morale")) Write(At, 3);
            using (ChangeContext.Describe("Condition")) { using (ChangeContext.Describe("inner")) Write(At + 4, 5); }
            Write(At + 8, 7);
        }
        Assert.Equal(["Morale", "Condition", "Destroy"], _j.Groups[0].Entries.Select(e => e.Name));
        Assert.Null(ChangeContext.Current);
    }

    [Fact]
    public void A_write_holding_several_numbers_is_shown_as_each_of_them()
    {
        _m.TryWrite(At, [150, 0, 170, 0]);
        using (_j.Begin("Staff", "X", "Page save", (a, _) => new ChangeLabel("Current / Potential Ability", 1, 2))) Write(At, 160, 0, 180, 0);
        var entry = _j.Groups[0].Entries[0];
        Assert.Equal("150 / 170", entry.BeforeText);
        Assert.Equal("160 / 180", entry.AfterText);
    }

    [Fact]
    public void Unlabelled_changes_are_named_by_address_and_size()
    {
        using (_j.Begin("Other", "x", "Page save")) Write(At + 0x10, 1, 2, 3, 4);
        Assert.Equal($"0x{At + 0x10:X} (4 bytes)", _j.Groups[0].Entries[0].Name);
    }

    [Fact]
    public void Display_label_does_not_replace_the_writer_guard()
    {
        using (_j.Begin("Player", "A", "Edit", (_, _) => new ChangeLabel("Pace")))
        using (ChangeContext.Describe(new ChangeLabel("Raw", ValidateUndo: m =>
        {
            if (m.ReadUInt64(At + 16) != 0) throw new InvalidOperationException("Wrong player");
        }))) Write(At, 75);
        var group = Assert.Single(_j.Groups);
        Assert.Equal("Pace", group.Entries.Single().Name);
        Assert.True(_m.TryWrite(At + 16, [9]));
        Assert.Single(_j.Undo(group, _m).Errors);
        Assert.False(_j.Undo(group.Entries.Single(), _m, out _));
        Assert.Equal(75, _m.Read(At, 1)[0]);
    }

    [Fact]
    public void Overlapping_changes_and_guarded_dependencies_restore_in_reverse_order()
    {
        using (_j.Begin("Club", "A", "Edit"))
        {
            using (ChangeContext.Describe(new ChangeLabel("First", ValidateUndo: m =>
            {
                if (m.Read(At + 5, 1)[0] != 0) throw new InvalidOperationException();
            }))) Write(At, 11, 12);
            Write(At + 1, 21, 22);
            Write(At + 5, 31);
        }
        Assert.Equal(3, _j.Undo(_j.Groups.Single(), _m).Restored);
        Assert.Equal(new byte[6], _m.Read(At, 6));
    }

    [Fact]
    public void Disjoint_fields_can_still_depend_on_a_previously_undone_pointer()
    {
        using (_j.Begin("Club", "A", "Edit"))
        {
            using (ChangeContext.Describe(new ChangeLabel("First", ValidateUndo: m =>
            {
                if (m.ReadUInt64(At + 8) != 0) throw new InvalidOperationException();
            }))) Write(At, 44);
            Write(At + 12, 22);
        }
        Assert.Equal(2, _j.Undo(_j.Groups.Single(), _m).Restored);
        Assert.Equal(new byte[16], _m.Read(At, 16));
    }

    sealed class TrackingMemory(IProcessMemory inner) : IProcessMemory
    {
        public int Reads, Writes;
        public Action? AfterWrite;
        public bool TryRead(ulong at, Span<byte> bytes) { Reads++; return inner.TryRead(at, bytes); }
        public bool TryWrite(ulong at, ReadOnlySpan<byte> bytes)
        {
            Writes++;
            bool result = inner.TryWrite(at, bytes);
            AfterWrite?.Invoke();
            return result;
        }
    }

    [Fact]
    public void Recheck_next_owner_after_the_game_changes_it_during_undo()
    {
        using (_j.Begin("Mass edit", "Players", "Age"))
        {
            using (ChangeContext.Describe(new ChangeLabel("A", ValidateUndo: m =>
            {
                if (m.ReadUInt64(At + 24) != 0) throw new InvalidOperationException();
            }))) Write(At, 19);
            Write(At + 8, 21);
        }
        var changed = new TrackingMemory(_m) { AfterWrite = () => _m.TryWrite(At + 24, [9]) };
        var group = _j.Groups.Single();
        Assert.Single(_j.Undo(group, changed).Errors);
        Assert.Equal(19, _m.Read(At, 1)[0]);
        Assert.Equal(21, _m.Read(At + 8, 1)[0]);
        Assert.All(group.Entries, e => Assert.False(e.Undone));
    }

    [Fact]
    public void Large_guarded_undo_bounds_reads_and_checks_every_restored_value()
    {
        const int count = 10000;
        var data = _m.Map(At + 4096, count * 32);
        using (_j.Begin("Mass edit", "Players", "Pace"))
            for (int i = 0; i < count; i++)
            {
                ulong address = At + 4096 + (ulong)i * 32;
                int id = i + 1;
                BitConverter.TryWriteBytes(data.AsSpan(i * 32), (long)id);
                data[i * 32 + 20] = 75;
                using var name = ChangeContext.Describe(new ChangeLabel("Player", ValidateUndo: m =>
                {
                    if (m.ReadUInt64(address) != (ulong)id || m.ReadUInt64(address + 8) != 0)
                        throw new InvalidOperationException();
                }));
                _j.Record(address + 20, [66], [75]);
            }
        var tracked = new TrackingMemory(_m);
        Assert.Equal(count, _j.Undo(_j.Groups.Single(), tracked).Restored);
        Assert.Equal(count, tracked.Writes);
        Assert.InRange(tracked.Reads, 1, 8 * count);
        for (int i = 0; i < count; i++) Assert.Equal(66, data[i * 32 + 20]);
    }

    [Fact]
    public void Undo_all_uses_confirmed_revision_counts_fields_and_notifies_once()
    {
        using (_j.Begin("Club", "A", "Edit")) Write(At, 4);
        var old = _j.ReviewUndo();
        using (_j.Begin("Club", "B", "Edit")) { Write(At + 8, 1); Write(At + 12, 2); }
        using (_j.Begin("Club", "C", "Edit")) Write(At, 7);
        Assert.Throws<Players.StaleObjectException>(() => _j.UndoAll(old.Revision, _m));
        Assert.Equal(7, _m.Read(At, 1)[0]);
        Assert.True(_m.TryWrite(At + 8, [99]));
        int notifications = 0;
        _j.Changed += () => notifications++;
        var review = _j.ReviewUndo();
        Assert.Equal(4, review.Pending);
        var undo = _j.UndoAll(review.Revision, _m);
        Assert.Equal(2, undo.Restored);
        Assert.Equal(2, undo.Refused);
        Assert.Contains("B", undo.Error);
        Assert.Equal(0, _m.Read(At, 1)[0]);
        Assert.Equal(2, _m.Read(At + 12, 1)[0]);
        Assert.Equal(1, notifications);
        Assert.Equal(2, _j.ReviewUndo().Pending);
    }

    [Fact]
    public void Stop_between_groups_never_leaves_half_a_group_undone()
    {
        using (_j.Begin("Club", "A", "Edit")) Write(At, 4);
        using (_j.Begin("Club", "B", "Edit")) { Write(At + 8, 1); Write(At + 12, 2); }
        using var stop = new CancellationTokenSource();
        var memory = new TrackingMemory(_m) { AfterWrite = stop.Cancel };
        var undo = _j.UndoAll(_j.ReviewUndo().Revision, memory, stop.Token);
        Assert.Equal(2, undo.Restored);
        Assert.Equal(0, undo.Refused);
        Assert.Equal(1, _j.ReviewUndo().Pending);
        Assert.Equal(4, _m.Read(At, 1)[0]);
        Assert.Equal(0, _m.Read(At + 8, 1)[0]);
        Assert.Equal(0, _m.Read(At + 12, 1)[0]);
    }

    [Fact]
    public void Failed_write_stops_undo_all_before_older_groups_and_preserves_their_pending_state()
    {
        using (_j.Begin("Squad Preset", "Players", "Fitness")) Write(At, 3);
        using (_j.Begin("Squad Preset", "Players", "Fitness")) Write(At + 8, 7, 6);
        Assert.Equal(2, _j.Groups.Count);
        var fault = new WriteFaultMemory(_m) { Failure = 1 };
        var undo = _j.UndoAll(_j.Revision, fault);
        Assert.Equal(0, undo.Restored);
        Assert.Equal(1, undo.Refused);
        Assert.Equal(2, _j.ReviewUndo().Pending);
        Assert.Equal(3, _m.Read(At, 1)[0]);
        Assert.Equal(new byte[] { 7, 6 }, _m.Read(At + 8, 2));
    }

    [Fact]
    public void Merged_page_changes_after_confirmation_are_not_undone()
    {
        using (_j.Begin("Club", "A", "Edit")) Write(At, 4);
        var group = _j.Groups.Single();
        long revision = _j.Revision;
        using (_j.Begin("Club", "A", "Edit")) Write(At, 6);
        Assert.Single(_j.Undo(group, _m, revision).Errors);
        Assert.Equal(6, _m.Read(At, 1)[0]);
    }
}
