using Fm27Editor.Core.Players;
using Fm27Editor.Core.Transfer;

namespace Fm27Editor.Core.Memory;

/// <summary>Stages a compound operation, including overlapping writes, then validates and commits it with rollback.
/// Reads see staged writes. This is not a lock on the game's own threads.</summary>
public sealed class MemoryWriteBatch(IProcessMemory memory, bool coalesceAdjacentWrites = true) : IProcessMemory
{
    readonly Dictionary<ulong, byte> original = [];
    readonly Dictionary<ulong, byte> pending = [];
    readonly List<ulong> order = [];
    readonly HashSet<ulong> writeStarts = [];

    public bool TryRead(ulong address, Span<byte> destination)
    {
        Span<byte> bytes = destination.Length <= 256 ? stackalloc byte[destination.Length] : new byte[destination.Length];
        if (!memory.TryRead(address, bytes)) return false;
        for (int i = 0; i < bytes.Length; i++)
        {
            ulong at = checked(address + (ulong)i);
            if (original.TryGetValue(at, out byte before) && before != bytes[i])
                throw new StaleObjectException("Game data changed while preparing the edit");
            original.TryAdd(at, bytes[i]);
            destination[i] = pending.GetValueOrDefault(at, bytes[i]);
        }
        return true;
    }

    public bool TryWrite(ulong address, ReadOnlySpan<byte> data)
    {
        Span<byte> before = data.Length <= 256 ? stackalloc byte[data.Length] : new byte[data.Length];
        if (!TryRead(address, before)) return false;
        if (!coalesceAdjacentWrites) writeStarts.Add(address);
        for (int i = 0; i < data.Length; i++)
        {
            ulong at = checked(address + (ulong)i);
            if (!pending.ContainsKey(at)) order.Add(at);
            pending[at] = data[i];
        }
        return true;
    }

    public void Commit() => Commit(null);

    public void Commit(Action? verify, Action? validateRestore = null)
    {
        // Preserve first-write order (initialize buffers before publishing their pointers).
        var writes = new List<PlannedWrite>();
        for (int i = 0; i < order.Count;)
        {
            ulong start = order[i];
            int end = i + 1;
            while (end < order.Count && order[end] == order[end - 1] + 1 && !writeStarts.Contains(order[end])) end++;
            var expected = new byte[end - i];
            var values = new byte[end - i];
            for (int j = i; j < end; j++)
            {
                expected[j - i] = original[order[j]];
                values[j - i] = pending[order[j]];
            }
            writes.Add(new(start, expected, values, "compound edit"));
            i = end;
        }
        var guards = new List<PlannedWrite>();
        var keys = original.Keys.ToArray();
        Array.Sort(keys);
        for (int i = 0; i < keys.Length;)
        {
            int end = i + 1;
            while (end < keys.Length && keys[end] == keys[end - 1] + 1) end++;
            var expected = new byte[end - i];
            for (int j = i; j < end; j++) expected[j - i] = original[keys[j]];
            guards.Add(new(keys[i], expected, [], "compound edit snapshot"));
            i = end;
        }
        FutureTransferTransaction.Apply(memory, guards, writes, verify, validateRestore);
    }

    /// <summary>Keep the same owner through preflight, write verification, failure recovery and history undo.</summary>
    public static void RunGuarded(IProcessMemory memory, Action<IProcessMemory> validate, Action<IProcessMemory> prepare,
        bool coalesceAdjacentWrites = false)
    {
        var batch = new MemoryWriteBatch(memory, coalesceAdjacentWrites);
        validate(batch);
        prepare(batch);
        using var scope = History.ChangeContext.GuardUndo(validate);
        void CheckOwner() => validate(memory);
        batch.Commit(CheckOwner, CheckOwner);
    }

    public static T Run<T>(IProcessMemory memory, Func<IProcessMemory, T> prepare)
    {
        var batch = new MemoryWriteBatch(memory);
        T result = prepare(batch);
        batch.Commit();
        return result;
    }
    public static void Run(IProcessMemory memory, Action<IProcessMemory> prepare) =>
        Run(memory, staged => { prepare(staged); return true; });
}
