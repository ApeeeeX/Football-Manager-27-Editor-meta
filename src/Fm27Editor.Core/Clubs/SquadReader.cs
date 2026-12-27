using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Clubs;

/// <summary>Players of one team (squad vector at team + profile team.squad), freshly read, in squad order.</summary>
public sealed class SquadReader(IProcessMemory memory, OffsetProfile profile, ulong moduleBase)
{
    const int MaxSquad = 200;

    /// <summary>Skip non-player entries. For a valid team without readable entries, recheck indexed playing-team links.</summary>
    public IReadOnlyList<PlayerRecord> Read(ulong teamAddress, IReadOnlyList<PlayerRecord>? candidates = null)
    {
        if (profile.Team is not { } t || teamAddress == 0) return [];
        var head = new byte[8];
        if (!memory.TryRead(teamAddress, head) || BitConverter.ToUInt64(head) != moduleBase + t.VtableRva) return [];
        var repository = new PlayerRepository(memory, profile, moduleBase);
        // Share names, clubs and competitions within this read only. The next refresh starts clean.
        var reader = new PlayerReader(memory, profile) { ModuleBase = moduleBase };
        var vector = new byte[16];
        if (!memory.TryRead(teamAddress + (ulong)t.Squad, vector)) return FromPlayingTeam();
        ulong begin = BitConverter.ToUInt64(vector), end = BitConverter.ToUInt64(vector, 8);
        if (begin == 0 || end <= begin || (end - begin) % 8 != 0 || (end - begin) / 8 > MaxSquad) return FromPlayingTeam();
        var pointers = new byte[end - begin];
        if (!memory.TryRead(begin, pointers)) return FromPlayingTeam();
        var squad = new List<PlayerRecord>(pointers.Length / 8);
        for (int i = 0; i < pointers.Length; i += 8)
            if (repository.Reload(BitConverter.ToUInt64(pointers, i), reader) is { } p) squad.Add(p);
        return squad.Count == 0 ? FromPlayingTeam() : squad;

        // The loaded catalogue is only an index. Never display its stale snapshots or
        // infer a playing team from a contract (reserves and loans differ).
        IReadOnlyList<PlayerRecord> FromPlayingTeam()
        {
            if (candidates is null) return [];
            var result = new List<PlayerRecord>();
            var seen = new HashSet<ulong>();
            foreach (var candidate in candidates)
            {
                if (candidate.PlayingTeamAddress != teamAddress || candidate.Id is not > 0 ||
                    !seen.Add(candidate.Address)) continue;
                var fresh = repository.Reload(candidate.Address, reader);
                if (fresh?.PlayingTeamAddress != teamAddress || fresh.Id != candidate.Id) continue;
                result.Add(fresh);
                if (result.Count > MaxSquad) return [];
            }
            return result;
        }
    }
}
