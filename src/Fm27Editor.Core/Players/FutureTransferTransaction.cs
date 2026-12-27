using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Transfer;

namespace Fm27Editor.Core.Players;

/// <summary>Applies disjoint writes after checking snapshots; restores completed writes if a later write fails.</summary>
public static class FutureTransferTransaction
{
    public static void Apply(IProcessMemory memory, IReadOnlyList<PlannedWrite> guards, IReadOnlyList<PlannedWrite> writes, Action? verify = null, Action? validateRestore = null,
        Action<int>? validateTarget = null)
    {
        // Large Undo groups may contain tens of thousands of fields. Sort for overlap detection only.
        ulong end = 0;
        foreach (var w in writes.OrderBy(w => w.Address))
        {
            if (w.Address == 0 || w.Value.Length == 0 || w.Value.Length != w.Expected.Length)
                throw new ArgumentException("Invalid planned write", nameof(writes));
            if (w.Address < end) throw new ArgumentException("Overlapping planned writes", nameof(writes));
            end = checked(w.Address + (ulong)w.Value.Length);
        }
        foreach (var g in guards) Check(memory, g);
        foreach (var w in writes) Check(memory, w);
        int completed = 0;
        try
        {
            for (int i = 0; i < writes.Count; i++)
            {
                var w = writes[i];
                validateTarget?.Invoke(i);
                Check(memory, w);
                completed++;
                if (!memory.TryWrite(w.Address, w.Value)) throw new MemoryAccessException($"Could not write {w.What}; the failed write may have been partial");
                if (!Matches(memory, w.Address, w.Value))
                    throw new MemoryAccessException($"Could not verify {w.What}");
            }
            // A later write can invalidate a previously verified field.
            if (writes.Count > 1)
                foreach (var w in writes)
                    if (!Matches(memory, w.Address, w.Value))
                        throw new MemoryAccessException($"Final check failed for {w.What}");
            verify?.Invoke();
        }
        catch (Exception error)
        {
            // Reusing an address for a different person is never permission to restore their predecessor's values.
            if (completed > 0)
            {
                try { validateRestore?.Invoke(); }
                catch (Exception changed) { throw new AggregateException("Identity changed; rollback unsafe", error, changed); }
            }
            var rollbackErrors = new List<Exception>();
            for (int i = completed - 1; i >= 0; i--)
            {
                var w = writes[i];
                try
                {
                    validateTarget?.Invoke(i);
                    var current = memory.Read(w.Address, w.Value.Length);
                    if (current.AsSpan().SequenceEqual(w.Expected)) continue;
                    // A failed OS write can leave a mixture of old and new bytes. Do not overwrite unrelated changes.
                    if (current.Where((value, index) => value != w.Value[index] && value != w.Expected[index]).Any() ||
                        !memory.TryWrite(w.Address, w.Expected) ||
                        !Matches(memory, w.Address, w.Expected))
                        throw new MemoryAccessException($"Could not safely restore {w.What}");
                }
                catch (Exception rollback) { rollbackErrors.Add(rollback); }
            }
            if (rollbackErrors.Count != 0) throw new AggregateException("Write failed; rollback incomplete", [error, .. rollbackErrors]);
            throw;
        }
    }

    internal static bool Matches(IProcessMemory memory, ulong address, ReadOnlySpan<byte> expected)
    {
        Span<byte> buffer = expected.Length <= 256 ? stackalloc byte[expected.Length] : new byte[expected.Length];
        if (!memory.TryRead(address, buffer)) throw new MemoryAccessException($"Cannot read {expected.Length} bytes at 0x{address:X}");
        return buffer.SequenceEqual(expected);
    }

    static void Check(IProcessMemory memory, PlannedWrite w)
    {
        if (w.Address == 0 || w.Expected.Length == 0 || !Matches(memory, w.Address, w.Expected))
            throw new StaleObjectException($"{w.What} changed since it was read");
    }
}
