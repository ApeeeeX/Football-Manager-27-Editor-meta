using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Offsets;

namespace Fm27Editor.Core.Players;

/// <summary>One player page, including the fields stored outside the main player record.</summary>
public sealed class PlayerPage
{
    readonly IProcessMemory memory;
    readonly OffsetProfile profile;
    readonly ulong moduleBase;
    Dictionary<PlayerField, long>? targets;
    internal PlayerPage(IProcessMemory memory, OffsetProfile profile, ulong moduleBase, PlayerRecord player)
    {
        this.memory = memory;
        this.profile = profile;
        this.moduleBase = moduleBase;
        Player = player;
        Writer = new(memory, profile, moduleBase);
    }

    public PlayerRecord Player { get; }
    public PlayerWriter Writer { get; }
    public PlayerOriginWriter Origin => new(memory, profile, moduleBase);
    public RelationshipWriter Relations => new(memory, profile, moduleBase);

    public void Set(PlayerField field, long expected, long value)
    {
        targets ??= [];
        if (targets.TryGetValue(field, out var previous) && previous == value) return;
        new PlayerFieldAccess(memory, profile, moduleBase).Set(Player, field, expected, value);
        targets.Add(field, value);
    }

    internal void Verify(IProcessMemory source)
    {
        if (targets is null) return;
        var live = new PlayerFieldAccess(source, profile, moduleBase);
        foreach (var (field, value) in targets)
            if (live.Read(Player, field) != value)
                throw new StaleObjectException($"Player field verification failed: {field}");
    }
}
