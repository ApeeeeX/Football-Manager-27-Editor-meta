using Fm27Editor.Core.Game;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Diagnostics;

namespace Fm27Editor.App;

public enum ConnectionStatus { Disconnected, UnsupportedBuild, Connected }
public sealed record ConnectionState(ConnectionStatus Status, string Message);
public interface IEditorBackend
{
    ConnectionState State { get; }
    DateOnly? GameDate { get; }
    event EventHandler? StateChanged;
    Task ConnectAsync(CancellationToken ct);
    PlayerRepository Players { get; }
    IEditService Edits { get; }
}

public sealed class EditorBackend : IEditorBackend, IDisposable
{
    GameSession? session;
    internal LoadedGameData? Data { get; private set; }
    public FreezeRunner? Freezer { get; private set; }
    public string? FreezeError { get; private set; }
    static string FreezePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "frozen.json");
    public GameSession Session => session ?? throw new InvalidOperationException("Not connected");
    public ConnectionState State { get; private set; } = new(ConnectionStatus.Disconnected, "Disconnected");
    public DateOnly? GameDate => session?.ReadGameDate();
    public event EventHandler? StateChanged;
    public PlayerRepository Players => session?.Players ?? throw new InvalidOperationException("Not connected");
    public IEditService Edits { get; private set; } = null!;
    /// <summary>True when the game loaded another save than the one the editor read: every write is refused until Load Game reads it again.</summary>
    public bool SaveChanged { get; set; }
    public async Task ConnectAsync(CancellationToken ct)
    {
        Data = null;
        Freezer = null;
        FreezeError = null;
        session?.Dispose(); session = null;
        try
        {
            // The app stays unprivileged; make sure the on-demand helper is installed before the first attach.
            // On every launch after the first this only checks the installed files and the socket.
            if (OperatingSystem.IsMacOS())
                await Task.Run(MacElevation.EnsureHelperInstalled, ct);

            var attached = await Task.Run(() => GameSession.Attach(GameSession.LoadProfiles(Path.Combine(AppContext.BaseDirectory, "offsets")), true), ct);
            session = attached;
            SaveChanged = false;
            // The window owns the complete load barrier; catalogue reads and shared initialization follow this attach.
            var journal = new ChangeJournal { DescribeFailure = UserMessage.For };
            journal.Restored += entries =>
            {
                if (!ReferenceEquals(session, attached) || Freezer is not { } freezer) return;
                try { freezer.AcceptUndo(entries); }
                catch (Exception ex) { StopFreezer(ex.Message); FlightRecorder.Current?.Log("freezer", ex.ToString()); }
            };
            var recorder = FlightRecorder.Current;
            recorder?.Log("game", $"attached {attached.Profile.Build}; writable {attached.CanWrite}");
            if (attached.Memory is Fm27Editor.Core.Memory.IMemoryWriteObserver observer)
            {
                observer.OnWrite = (address, before, after) =>
                {
                    journal.Record(address, before, after);
                    recorder?.Write(address, before, after, attached.ModuleBase, attached.Game.ModuleEnd, ChangeContext.Current ?? ChangeContext.CallerName());
                };
                observer.OnAllocate = journal.NoteAllocation;
            }
            Edits = new EditService(attached.Writer, attached.Players, AcceptFrozenEdit, journal, p => PlayerChangeLabels.For(attached.Profile, p.Address, p.VtableRva)) { Blocked = () => SaveChanged || !ReferenceEquals(session, attached) };
            State = new(ConnectionStatus.Connected, attached.CanWrite ? attached.Profile.Build :
                $"{attached.Profile.Build} ({(attached.HasVerifiedWrites ? "limited editing" : "read-only")})");
        }
        catch (UnsupportedBuildException ex) { State = new(ConnectionStatus.UnsupportedBuild, UserMessage.For(ex)); FlightRecorder.Current?.Log("game", "unsupported build: " + ex.Message); }
        catch (Exception ex) when (ex is not OperationCanceledException) { State = new(ConnectionStatus.Disconnected, UserMessage.For(ex)); FlightRecorder.Current?.Log("game", "not connected: " + ex.Message); }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
    internal async Task<LoadedGameData> LoadDataAsync(GameLoadReport report, CancellationToken ct)
    {
        var current = Session;
        var loaded = await Task.Run(() => LoadedGameData.Read(current, report), ct);
        if (!ReferenceEquals(session, current)) throw new InvalidOperationException("The game connection changed while loading");
        return Data = loaded;
    }

    internal void InitializeFreezer(LoadedGameData data)
    {
        if (!ReferenceEquals(session, data.Session)) throw new InvalidOperationException("The game connection changed while loading");
        if (!data.Session.CanWrite) return;
        try { Freezer = new FreezeRunner(data.Session, FreezePath, data.Players, data.Clubs, data.Staff); }
        catch (Exception ex) { FreezeError = ex.Message; throw; }
    }

    public void TickFreezer()
    {
        if (SaveChanged || Freezer is not { } freezer || (freezer.Players.Count == 0 && freezer.Clubs.Count == 0 && freezer.Staff.Count == 0)) return;
        try { Edits.TryTick(() => freezer.Tick()); }
        catch (Exception ex) { Freezer = null; FreezeError = ex.Message; }
    }

    public void StopFreezer(string reason) { Freezer = null; FreezeError = reason; }

    public void AcceptFrozenEdit(PlayerRecord player, string field)
    {
        if (Freezer is not { } freezer || !Enum.TryParse<PlayerAttribute>(field, out var attribute)) return;
        try { freezer.AcceptPlayerEdit(player, attribute); }
        catch (Exception ex) { Freezer = null; FreezeError = ex.Message; }
    }

    public void AcceptFrozenStaffEdit(Fm27Editor.Core.Staff.StaffRecord staff, Fm27Editor.Core.Staff.StaffAttribute attribute)
    {
        if (Freezer is not { } freezer) return;
        try { freezer.AcceptStaffEdit(staff, attribute); }
        catch (Exception ex) { Freezer = null; FreezeError = ex.Message; }
    }

    public void AcceptFrozenStaffAbility(Fm27Editor.Core.Staff.StaffRecord staff)
    {
        if (Freezer is not { } freezer) return;
        try { freezer.AcceptStaffAbilityEdit(staff); }
        catch (Exception ex) { Freezer = null; FreezeError = ex.Message; }
    }

    public void AcceptFrozenClubEdit(ClubEntry club, ClubField field)
    {
        if (field != ClubField.Balance || Freezer is not { } freezer ||
            freezer.Clubs.FirstOrDefault(c => c.Id == club.Id) is not { } existing) return;
        try { freezer.SetClub(club, existing.Mode); }
        catch (Exception ex) { Freezer = null; FreezeError = ex.Message; }
    }

    public void Dispose() { Data = null; Freezer = null; session?.Dispose(); session = null; }
}

/// <summary>A write was refused because the game now holds another save than the one the editor read.</summary>
public sealed class SaveChangedException() : Exception("A different save is loaded in the game. Press Load Game first.");

public sealed record EditRecord(ulong Entity, string Field, int OldValue, int NewValue, DateTimeOffset Time, bool Succeeded, string? Error)
{
    internal int? PlayerId { get; init; }
    internal uint Vtable { get; init; }
    internal byte? RawBefore { get; init; }
    internal byte? RawAfter { get; init; }
}
public interface IEditService
{
    IReadOnlyList<EditRecord> History { get; }
    PlayerRecord Apply(PlayerRecord player, FieldDescriptor<PlayerRecord> field, int value);
    PlayerRecord ApplyPage(PlayerRecord player, IReadOnlyDictionary<FieldDescriptor<PlayerRecord>, int> values,
        Action<PlayerPage>? extra = null, string title = "Page save") => throw new NotSupportedException("Page edits require a transactional editor");
    PlayerRecord Undo(PlayerRecord player, FieldDescriptor<PlayerRecord> field, EditRecord record);
    void Execute(Action action);

    /// <summary>The session's edit history; null for a service that keeps none.</summary>
    ChangeJournal? Journal => null;

    /// <summary>How many writes the history has recorded; unchanged across an action means the action wrote nothing.</summary>
    long WriteCount => Journal?.Writes ?? -1;

    /// <summary>Opens a history group (joining one already open); writes made until it is disposed are recorded under it.</summary>
    IDisposable Group(string kind, string entity, string title, Func<ulong, int, ChangeLabel?>? labeler = null) => NoGroup.Instance;

    /// <summary>Runs <paramref name="action"/> as one recorded save of <paramref name="entity"/> (a player, a club, a nation...).</summary>
    void Execute(string kind, string entity, string title, Action action, Func<ulong, int, ChangeLabel?>? labeler = null)
    {
        using (Group(kind, entity, title, labeler)) Execute(action);
    }

    /// <summary>Remembers how to name the bytes of <paramref name="entity"/> so its later saves show field names in the history.</summary>
    void RegisterLabels(string kind, string entity, Func<ulong, int, ChangeLabel?> labeler) { }

    /// <summary>Says what the user is editing now; a write made outside a named group is recorded under it instead of "Other".</summary>
    Func<(string Kind, string Entity)?>? ContextProvider { get => null; set { } }

    /// <summary>Runs <paramref name="action"/> without recording it (the freezer's ticks).</summary>
    void ExecuteUnrecorded(Action action) => Execute(action);
    void TryTick(Action action) => ExecuteUnrecorded(action);
}

sealed class NoGroup : IDisposable
{
    public static readonly NoGroup Instance = new();
    public void Dispose() { }
}
public sealed class EditService(PlayerWriter writer, PlayerRepository players, Action<PlayerRecord, string>? onApplied = null, ChangeJournal? journal = null, Func<PlayerRecord, Func<ulong, int, ChangeLabel?>?>? playerLabels = null) : IEditService
{
    readonly object gate = new();
    /// <summary>When it returns true every write is refused (the game holds another save than the one read).</summary>
    public Func<bool>? Blocked { get; init; }
    void CheckAllowed() { if (Blocked?.Invoke() == true) throw new SaveChangedException(); }
    readonly List<EditRecord> history = [];
    public IReadOnlyList<EditRecord> History { get { lock (gate) return history.ToArray(); } }
    public ChangeJournal? Journal => journal;
    readonly Dictionary<(string, string), Func<ulong, int, ChangeLabel?>> labelers = [];
    public void RegisterLabels(string kind, string entity, Func<ulong, int, ChangeLabel?> labeler) { lock (labelers) labelers[(kind, entity)] = labeler; }
    // Bulk scopes are synchronous. Hold the same re-entrant gate for their whole lifetime so a
    // background write cannot join an unrelated history group between two records.
    public IDisposable Group(string kind, string entity, string title, Func<ulong, int, ChangeLabel?>? labeler = null)
    {
        if (journal is null) return NoGroup.Instance;
        Monitor.Enter(gate);
        try { return new LockedGroup(gate, journal.Begin(kind, entity, title, labeler ?? labelers.GetValueOrDefault((kind, entity)))); }
        catch { Monitor.Exit(gate); throw; }
    }

    sealed class LockedGroup(object gate, IDisposable group) : IDisposable
    {
        bool disposed;
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { group.Dispose(); }
            finally { Monitor.Exit(gate); }
        }
    }

    public Func<(string Kind, string Entity)?>? ContextProvider { get; set; }
    public void Execute(Action action)
    {
        CheckAllowed();
        var (kind, entity) = ContextProvider?.Invoke() ?? ("Other", "Edits");
        lock (gate) { CheckAllowed(); using (Group(kind, entity, "Edit")) action(); }
    }
    // A timer on the UI thread must never wait behind a long edit or Undo.
    public void TryTick(Action action)
    {
        if (!Monitor.TryEnter(gate)) return;
        try { CheckAllowed(); action(); }
        finally { Monitor.Exit(gate); }
    }
    public void ExecuteUnrecorded(Action action) { lock (gate) { CheckAllowed(); action(); } }
    public void Execute(string kind, string entity, string title, Action action, Func<ulong, int, ChangeLabel?>? labeler = null)
    {
        lock (gate)
        {
            CheckAllowed();
            using var scope = Group(kind, entity, title, labeler);
            try { action(); }
            catch (Exception ex)
            {
                FlightRecorder.Current?.Log("edit", $"{kind} {title} failed: {ex}");
                throw;
            }
        }
    }

    public PlayerRecord Apply(PlayerRecord player, FieldDescriptor<PlayerRecord> field, int value) =>
        ApplyPage(player, new Dictionary<FieldDescriptor<PlayerRecord>, int> { [field] = value });

    public PlayerRecord ApplyPage(PlayerRecord player, IReadOnlyDictionary<FieldDescriptor<PlayerRecord>, int> values,
        Action<PlayerPage>? extra = null, string title = "Page save") =>
        Commit(player, values, extra, title, null);

    static byte? Raw(PlayerRecord p, FieldDescriptor<PlayerRecord> f) =>
        f.Kind == FieldKind.Rating20 && f.Group is not ("Personality" or "Positions") &&
        Enum.TryParse<PlayerAttribute>(f.Id, out var attribute) ? p.Raw(attribute) : null;

    PlayerRecord Commit(PlayerRecord player, IReadOnlyDictionary<FieldDescriptor<PlayerRecord>, int> values,
        Action<PlayerPage>? extra, string title, byte? restore)
    {
        lock (gate)
        {
            CheckAllowed();
            var labels = playerLabels?.Invoke(player);
            var validate = writer.UndoGuard(player);
            ChangeLabel Label(ulong address, int size)
            {
                var label = labels?.Invoke(address, size) ?? ChangeContext.CurrentLabel ?? new ChangeLabel(ChangeContext.Current ?? title);
                return label with { ValidateUndo = validate + label.ValidateUndo };
            }

            var changes = values.Select(k => (Field: k.Key, Before: k.Key.Read(player), After: k.Value)).ToArray();
            PlayerRecord fresh = null!;
            void Record(Exception? error)
            {
                foreach (var (field, before, after) in changes)
                    history.Add(new(player.Address, field.Id, before, after, DateTimeOffset.Now, error is null, error?.Message)
                    {
                        PlayerId = player.Id, Vtable = player.VtableRva, RawBefore = Raw(player, field),
                        RawAfter = error is null ? Raw(fresh, field) : null
                    });
            }

            using var scope = journal?.Begin("Player", player.DisplayName, title, Label, player.Address);
            var log = FlightRecorder.Current;
            log?.Log("edit", $"begin {title} playerId={player.Id} " + string.Join(", ", changes.Select(c => $"{c.Field.Id}={c.Before}->{c.After}")));
            try
            {
                writer.ApplyPage(player, page =>
                {
                    foreach (var (field, _, value) in changes)
                    {
                        if (field.Write is null) throw new InvalidOperationException("Field is read-only");
                        if (restore is { } raw)
                            page.Writer.SetAttributeRaw(player, Enum.Parse<PlayerAttribute>(field.Id), raw);
                        else field.Write(page.Writer, player, value);
                    }
                    extra?.Invoke(page);
                    CheckAllowed();
                }, () =>
                {
                    fresh = players.Reload(player.Address) ?? throw new StaleObjectException("Player no longer exists");
                    fresh.GameDate = player.GameDate;
                    if (fresh.Id != player.Id || fresh.VtableRva != player.VtableRva)
                        throw new StaleObjectException("Player identity changed during save");
                    foreach (var (field, _, value) in changes)
                        if (field.Read(fresh) != value || (restore.HasValue && Raw(fresh, field) != restore))
                            throw new StaleObjectException($"Player field verification failed: {field.Id} expected {value}, read {field.Read(fresh)}");
                });
            }
            catch (Exception ex)
            {
                Record(ex);
                log?.Log("edit", $"failed {title} playerId={player.Id} {ex}");
                throw;
            }
            Record(null);
            log?.Log("edit", $"verified {title} playerId={player.Id} fields={changes.Length}");
            foreach (var (field, _, _) in changes) onApplied?.Invoke(fresh, field.Id);
            return fresh;
        }
    }

    public PlayerRecord Undo(PlayerRecord player, FieldDescriptor<PlayerRecord> field, EditRecord record)
    {
        lock (gate)
        {
            if (!record.Succeeded || !history.Any(r => ReferenceEquals(r, record)) || record.Entity != player.Address ||
                record.PlayerId != player.Id || record.Vtable != player.VtableRva || record.Field != field.Id ||
                field.Read(player) != record.NewValue || Raw(player, field) != record.RawAfter)
                throw new StaleObjectException("Cannot undo: the value or player has changed");
            return Commit(player, new Dictionary<FieldDescriptor<PlayerRecord>, int> { [field] = record.OldValue },
                null, "Undo", record.RawBefore);
        }
    }
}
