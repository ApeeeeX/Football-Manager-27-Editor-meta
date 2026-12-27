using System.Buffers;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Transfer;

namespace Fm27Editor.Core.History;

/// <summary>Reuse history buffers for independent fields. Overlapping fields need the reverse-order overlay.</summary>
internal static class UndoTransaction
{
    public static void Restore(IProcessMemory memory, ChangeEntry[] entries)
    {
        // The live write observer would otherwise walk the stack for each restored field.
        using var context = ChangeContext.Describe("Undo");
        var sorted = (ChangeEntry[])entries.Clone();
        Array.Sort(sorted, static (a, b) => a.Address.CompareTo(b.Address));
        for (int i = 1; i < sorted.Length; i++)
            if (sorted[i].Address - sorted[i - 1].Address < (ulong)sorted[i - 1].After.Length)
            {
                RestoreOverlay(memory, entries);
                return;
            }

        var writes = new PlannedWrite[entries.Length];
        var reader = new GuardReader(memory, sorted);
        var ranges = new (int Start, int End)[entries.Length];
        try
        {
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                writes[i] = new(entry.Address, entry.After, entry.Before, entry.Label?.Name ?? "Undo value");
                var check = entry.Label?.ValidateUndo;
                if (check is null) continue;
                // Multi-field pages often use one guard for every field.
                if (i > 0 && check == entries[i - 1].Label?.ValidateUndo)
                    ranges[i] = ranges[i - 1];
                else
                {
                    int start = reader.Reads.Count;
                    check(reader);
                    if (reader.DependsOnWrite) throw new NeedsOverlayException();
                    ranges[i] = (start, reader.Reads.Count);
                }
            }
        }
        catch (NeedsOverlayException)
        {
            RestoreOverlay(memory, entries);
            return;
        }

        // Recheck each owner just before touching that row, including any recovery after partial failure.
        FutureTransferTransaction.Apply(memory, [], writes, validateTarget: index =>
        {
            var (start, end) = ranges[index];
            for (int i = start; i < end; i++) reader.Recheck(i);
        });
    }

    sealed class NeedsOverlayException : Exception;

    sealed class GuardReader(IProcessMemory memory, ChangeEntry[] sorted) : IProcessMemory
    {
        // Keep compact snapshots in a contiguous buffer instead of allocating a record and array for each ID and pointer.
        readonly ArrayBufferWriter<byte> snapshots = new();
        public readonly List<(ulong Address, int Offset, int Length)> Reads = [];
        public bool DependsOnWrite { get; private set; }

        public void Recheck(int index)
        {
            var (address, offset, length) = Reads[index];
            if (!FutureTransferTransaction.Matches(memory, address, snapshots.WrittenSpan.Slice(offset, length)))
                throw new StaleObjectException("Undo target changed since review");
        }

        public bool TryRead(ulong address, Span<byte> buffer)
        {
            if (buffer.IsEmpty) return true;
            // A guard that depends on another field in this undo must see the staged values.
            ulong end = checked(address + (ulong)buffer.Length);
            int lo = 0, hi = sorted.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (sorted[mid].Address < end) lo = mid + 1;
                else hi = mid;
            }
            if (lo > 0 && checked(sorted[lo - 1].Address + (ulong)sorted[lo - 1].After.Length) > address)
            {
                DependsOnWrite = true;
                throw new NeedsOverlayException();
            }
            if (!memory.TryRead(address, buffer)) return false;
            Reads.Add((address, snapshots.WrittenCount, buffer.Length));
            snapshots.Write(buffer);
            return true;
        }

        public bool TryWrite(ulong address, ReadOnlySpan<byte> data) => throw new InvalidOperationException("Undo guards are read-only");
    }

    static void RestoreOverlay(IProcessMemory memory, ChangeEntry[] entries) =>
        MemoryWriteBatch.Run(memory, staged =>
        {
            foreach (var entry in entries)
            {
                entry.Label?.ValidateUndo?.Invoke(staged);
                if (!staged.Read(entry.Address, entry.After.Length).AsSpan().SequenceEqual(entry.After))
                    throw new StaleObjectException("The value changed since this edit");
                if (!staged.TryWrite(entry.Address, entry.Before)) throw new MemoryAccessException("Could not undo the edit");
            }
        });
}
