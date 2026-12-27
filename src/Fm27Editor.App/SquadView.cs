using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    int selectedSquadTeamIndex;
    ulong squadClubAddress;
    SquadPlayerRow? selectedSquadRow;
    readonly Dictionary<ulong, SquadRulesDraft> squadRuleDrafts = [];

    sealed record SquadRulesDraft(StaffRecord Manager, bool? Registration = null, bool? Numbers = null)
    {
        public int Count => (Registration.HasValue ? 1 : 0) + (Numbers.HasValue ? 1 : 0);
    }

    /// <summary>The name a squad tab uses for the i-th of a club's ordered teams: First team, Reserves, U21, U18 or Team n.</summary>
    static string SquadTeamLabel(IReadOnlyList<TeamEntry> orderedTeams, int i)
    {
        var t = orderedTeams[i];
        if (t.IsFirstTeam) return Loc.S("First team");
        if (orderedTeams.Count == 2) return Loc.S("Reserves");
        if (orderedTeams.Count == 3) return i == 1 ? Loc.S("U21") : Loc.S("U18");
        return Loc.F("Team {0}", i + 1);
    }

    bool HookClubSquadsView(ClubEntry club, IReadOnlyList<TeamEntry> orderedTeams, TeamEntry? activeTeam, ulong teamAddr)
    {
        if (selectedClubSection != ClubSection.Squads)
            return false;

        if (orderedTeams.Count == 0)
        {
            clubEditorPanel.Children.Add(new TextBlock
            {
                Text = Loc.S("No teams available for this club."),
                Foreground = Brush("#94A3B8"),
                FontSize = 13,
                Margin = new Thickness(4, 12, 0, 0),
            });
            return true;
        }

        if (squadClubAddress != club.Address || selectedSquadTeamIndex >= orderedTeams.Count)
        {
            squadClubAddress = club.Address;
            selectedSquadTeamIndex = 0;
            selectedSquadRow = null;
        }

        // Team options use the app's own tab strip (same language as the module row), not bespoke pills.
        var teamPages = new List<(string Title, Control Content)>();
        for (int i = 0; i < orderedTeams.Count; i++)
            teamPages.Add(($"{SquadTeamLabel(orderedTeams, i)} ({orderedTeams[i].SquadCount})", new Panel()));
        var teamBar = UiKit.OptionTabs(teamPages, selectedSquadTeamIndex, index =>
        {
            selectedSquadTeamIndex = index;
            selectedSquadRow = null;
            RenderClubEditor();
        });
        teamBar.Margin = new Thickness(0, 0, 0, 10);
        clubEditorPanel.Children.Add(teamBar);
        var session = backend.Session;
        if (BuildSquadRules(session, club) is { } rules)
            clubEditorPanel.Children.Add(rules);

        var curTeam = orderedTeams[selectedSquadTeamIndex];
        var allLoadedPlayers = backend.Data?.Players ?? rows.OfType<PlayerRecord>().ToList();
        Func<IReadOnlyList<PlayerRecord>> getSquad = () =>
            SquadAdapter.ReadSquad(session, curTeam.Address, allLoadedPlayers);

        Action? refreshSquad = null;

        // Golden Generation is offered on the first team and works on every other team of the club (reserves, U21, U18...).
        Func<IReadOnlyList<PlayerRecord>>? youthPlayers = selectedSquadTeamIndex == 0 && orderedTeams.Count > 1
            ? () => orderedTeams.Skip(1).SelectMany(t => SquadAdapter.ReadSquad(session, t.Address, allLoadedPlayers)).DistinctBy(p => p.Address).ToList()
            : null;
        var layoutGrid = BuildSquadGridAndActions(getSquad, isNation: false, out refreshSquad, youthPlayers, club.Address, curTeam.SquadCount);
        clubEditorPanel.Children.Add(new Border { Margin = new Thickness(8, 0, 0, 0), Child = layoutGrid });
        return true;
    }

    Control? BuildSquadRules(GameSession session, ClubEntry club)
    {
        if (FindHumanClubManager(session, club.Address) is not { ManagerUnlockables: { } flags } manager ||
            (flags.SquadRegistrationAnytime is null && flags.SquadNumbersAnytime is null))
            return null;

        var draft = squadRuleDrafts.GetValueOrDefault(club.Address);
        if (draft is null || draft.Manager.Id != manager.Id || draft.Manager.StaffAddress != manager.StaffAddress)
            draft = new(manager);
        var baseline = draft.Manager.ManagerUnlockables!;
        var fields = new StackPanel { Spacing = 6, Margin = new Thickness(10, 6) };

        void AddRule(string label, bool? original, bool? pending, Func<SquadRulesDraft, bool?, SquadRulesDraft> stage)
        {
            if (original is not { } wasEnabled) return;
            fields.Children.Add(BuildSquadRuleRow(label, pending ?? wasEnabled, session.CanWrite, enabled =>
            {
                draft = stage(draft, enabled == wasEnabled ? null : enabled);
                if (draft.Count == 0) squadRuleDrafts.Remove(club.Address);
                else squadRuleDrafts[club.Address] = draft;
                UpdateClubStatusFromDraft();
            }));
        }

        AddRule("Squad Registration Anytime", baseline.SquadRegistrationAnytime, draft.Registration,
            (current, value) => current with { Registration = value });
        AddRule("Squad Numbers Anytime", baseline.SquadNumbersAnytime, draft.Numbers,
            (current, value) => current with { Numbers = value });
        var card = UiKit.Card("Squad Rules", fields);
        card.Margin = new Thickness(0, 0, 0, 10);
        return card;
    }

    internal static Grid BuildSquadRuleRow(string label, bool enabled, bool editable, Action<bool> stage)
    {
        var choice = new ComboBox
        {
            ItemsSource = new[] { Loc.S("Off"), Loc.S("On") },
            SelectedIndex = enabled ? 1 : 0, Width = 88, MaxDropDownHeight = 120, IsEnabled = editable,
        };
        Avalonia.Automation.AutomationProperties.SetName(choice, Loc.S(label));
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedIndex >= 0) stage(choice.SelectedIndex == 1);
        };
        var name = Loc.BindText(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
        }, label);
        return UiKit.ActionRow(name, choice);
    }

    int SaveSquadRules(GameSession session, ClubEntry club)
    {
        if (!squadRuleDrafts.TryGetValue(club.Address, out var draft)) return 0;
        var manager = FindHumanClubManager(session, club.Address);
        if (manager?.Id != draft.Manager.Id || manager.StaffAddress != draft.Manager.StaffAddress)
            throw new StaleObjectException("The club's manager changed since the squad rules were read.");

        using (ChangeContext.Describe("Squad Rules"))
            session.StaffWriter.SetManagerUnlockables(draft.Manager, null, null, draft.Registration, draft.Numbers);
        squadRuleDrafts.Remove(club.Address);
        return draft.Count;
    }

    Control BuildSquadGridAndActions(
        Func<IReadOnlyList<PlayerRecord>> getSquadPlayers,
        bool isNation,
        out Action refreshSquad,
        Func<IReadOnlyList<PlayerRecord>>? youthPlayers = null,
        ulong? squadClub = null, int? listedCount = null)
    {
        var session = backend.Session;
        var data = backend.Data;
        bool CurrentSave() => !backend.SaveChanged && ReferenceEquals(data, backend.Data) &&
            backend.State.Status == ConnectionStatus.Connected && ReferenceEquals(session, backend.Session);
        IReadOnlyList<PlayerRecord> currentSquadPlayers = [];

        List<SquadPlayerRow> BuildRows(IReadOnlyList<PlayerRecord> players)
        {
            DateOnly? gameDate = session.ReadGameDate();
            var list = new List<SquadPlayerRow>(players.Count);
            foreach (var p in players)
            {
                try { list.Add(BuildRow(p)); }
                catch (Exception ex) when (ex is Core.Memory.MemoryAccessException or StaleObjectException)
                {
                    // One unreadable detail must not hide all teammates.
                    list.Add(new SquadPlayerRow(p, null, "?", SquadFormatters.FormatPositions(p),
                        null, null, "—", UserMessage.For(ex)));
                }
            }
            return list;

            SquadPlayerRow BuildRow(PlayerRecord p)
            {
                var fields = SquadAdapter.ReadAllPlayerFields(session, p);
                long? cond = fields?.TryGetValue(PlayerField.Condition, out long c) == true ? c : null;
                long? price = fields?.TryGetValue(PlayerField.AskingPrice, out long pr) == true ? pr : null;

                var injuries = session.ReadInjuries(p);
                var bans = session.ReadBans(p);
                var unhappy = gameDate is { } today ? session.ReadUnhappiness(p).Where(m => m.IsActive(today)).ToList() : [];
                bool isInjured = injuries.Count > 0;
                bool isBanned = bans.Count > 0;
                bool isFrozen = backend.Freezer?.Players.Any(fp => fp.Id == p.Id) == true;
                string inf = SquadFormatters.FormatInfFlags(p, isInjured, isBanned, unhappy.Count > 0, isFrozen);
                var tips = new List<string>();
                if (isFrozen) tips.Add(Loc.S("Frozen"));
                if (isInjured)
                {
                    tips.Add(string.Join(", ", injuries.Select(injury => !string.IsNullOrEmpty(injury.Name)
                        ? char.ToUpper(injury.Name[0]) + injury.Name[1..]
                        : Loc.S("Injured"))));
                }
                if (isBanned)
                {
                    tips.Add(string.Join(", ", bans.Select(b => b.Matches > 0 ? Loc.F("{0} match ban", b.Matches) : Loc.S("Ban"))));
                }
                if (unhappy.Count > 0) tips.Add(string.Join(", ", unhappy.Select(m => UnhappinessLabels.Motive(m.Motive))));
                string infTip = string.Join("; ", tips);

                string pos = SquadFormatters.FormatPositions(p);
                int? squadNum = SquadAdapter.ReadSquadNumber(session, p);
                return new SquadPlayerRow(p, squadNum, inf, pos, cond, price, "—", infTip);
            }
        }

        List<SquadPlayerRow> squadRows = [];

        var squadGrid = ToolGrid.Create();
        squadGrid.ItemsSource = squadRows;

        Control Header(string text, string tooltip, HorizontalAlignment align = HorizontalAlignment.Center) => ToolGrid.Header(text, tooltip, align);
        DataGridTemplateColumn NumCol(string title, Func<SquadPlayerRow, string> selector, double width, string tooltip) => ToolGrid.Number(title, selector, width, tooltip);

        // Tools act on every ticked player; all are ticked until the user unticks someone.
        var excluded = new HashSet<ulong>();
        Action? updateSelection = null;
        ToolGrid.AddTick<SquadPlayerRow>(squadGrid, excluded, r => r.Player.Address, () => squadRows, () => updateSelection?.Invoke());
        squadGrid.Columns.Add(NumCol("#", r => r.DisplayNumber, 38, "Squad Number"));

        squadGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = Header("Inf", "Status / Injuries / Bans"),
            Width = new DataGridLength(44),
            CellTemplate = new FuncDataTemplate<SquadPlayerRow>((row, _) =>
            {
                var tb = new TextBlock
                {
                    Text = row.InfFlags,
                    Foreground = Brush("#EF4444"),
                    FontWeight = FontWeight.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.None,
                };
                if (!string.IsNullOrEmpty(row.InfTooltip))
                    ToolTip.SetTip(tb, row.InfTooltip);
                return tb;
            }),
        });

        squadGrid.Columns.Add(ToolGrid.StarText<SquadPlayerRow>("Name", r => r.DisplayName, 1.5, 118, "Player Name", "#F1F5F9", bold: true));
        squadGrid.Columns.Add(ToolGrid.StarText<SquadPlayerRow>("Pos", r => r.FormattedPositions, 0.9, 82, "Positions", "#C4B5FD"));
        if (isNation)
            squadGrid.Columns.Add(ToolGrid.StarText<SquadPlayerRow>("Club", r => r.DisplayClub, 1.0, 96, "Club"));
        else
            squadGrid.Columns.Add(ToolGrid.StarText<SquadPlayerRow>("Nat", r => r.DisplayNat, 0.8, 76, "Nationality"));

        squadGrid.Columns.Add(NumCol("CA", r => r.DisplayCa, 46, "Current Ability"));
        squadGrid.Columns.Add(NumCol("PA", r => r.DisplayPa, 44, "Potential Ability"));
        squadGrid.Columns.Add(NumCol("Age", r => r.DisplayAge, 54, "Age"));
        squadGrid.Columns.Add(NumCol("Cond", r => r.DisplayCondition, 74, "Condition (0–10000)"));

        if (!isNation)
        {
            squadGrid.Columns.Add(ToolGrid.Number<SquadPlayerRow>("Price", r => r.DisplayAskingPrice, 86, "Asking Price (£)",
                row => string.IsNullOrEmpty(row.DisplayAskingPrice) ? null : $"£{row.DisplayAskingPrice}"));
        }

        squadGrid.DoubleTapped += (_, e) =>
        {
            if (UiKit.OnRow(e) && squadGrid.SelectedItem is SquadPlayerRow r)
                OpenPlayerFromSquad(r.Player);
        };
        squadGrid.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && squadGrid.SelectedItem is SquadPlayerRow r)
            {
                OpenPlayerFromSquad(r.Player);
                e.Handled = true;
            }
        };
        AttachPlayerContextMenu(squadGrid, item => (item as SquadPlayerRow)?.Player);

        // Header click sorts like the Players table: numbers start high to low, text starts A to Z, a second click reverses.
        // Rows with no value (blank number, no age) stay at the bottom either way.
        var sortKeys = new Dictionary<string, Func<SquadPlayerRow, IComparable?>>
        {
            ["#"] = r => r.SquadNumber is > 0 ? r.SquadNumber.Value : null,
            ["Inf"] = r => r.InfFlags.Length > 0 ? r.InfFlags : null,
            ["Name"] = r => r.DisplayName.ToLowerInvariant(),
            ["Pos"] = r => r.FormattedPositions.Length > 0 ? r.FormattedPositions.ToLowerInvariant() : null,
            ["Club"] = r => r.DisplayClub.ToLowerInvariant(),
            ["Nat"] = r => r.DisplayNat.ToLowerInvariant(),
            ["CA"] = r => r.Player.CurrentAbility,
            ["PA"] = r => r.Player.PotentialAbility,
            ["Age"] = r => r.Player.Age,
            ["Cond"] = r => r.Condition is >= 0 ? r.Condition : null,
            ["Price"] = r => r.AskingPrice is >= 0 ? r.AskingPrice : null,
        };
        void SetRows(List<SquadPlayerRow> rows, HashSet<ulong> selected)
        {
            squadRows = rows;
            ToolGrid.SetItems(squadGrid, squadRows);
            var first = rows.FirstOrDefault(r => selected.Contains(r.Player.Address));
            if (first is not null)
            {
                squadGrid.SelectedItem = first;
                foreach (var r in rows)
                {
                    if (r != first && selected.Contains(r.Player.Address))
                        squadGrid.SelectedItems.Add(r);
                }
            }
            updateSelection?.Invoke();
        }
        ToolGrid.EnableSort(squadGrid, sortKeys);

        // Reading a squad is one memory read per player per field, so it runs in the background and only the
        // newest load is shown; the grid stays empty (and the window responsive) until its rows arrive.
        var notice = new TextBlock { IsVisible = false, TextWrapping = TextWrapping.Wrap,
            Foreground = UiKit.TextSecondary, Margin = new Thickness(0, 0, 0, 6) };
        Control actionsCard = null!;
        int squadLoadVersion = 0;
        async void LoadSquadRows(bool keepSelection)
        {
            int version = ++squadLoadVersion;
            actionsCard.IsEnabled = false;
            var prevSelected = keepSelection
                ? squadGrid.SelectedItems.OfType<SquadPlayerRow>().Select(r => r.Player.Address).ToHashSet()
                : new HashSet<ulong>();
            try
            {
                var loaded = await Task.Run(() =>
                {
                    var players = getSquadPlayers().DistinctBy(p => p.Address).ToArray();
                    return (Players: players, Rows: BuildRows(players));
                });
                if (version != squadLoadVersion || !CurrentSave()) return;
                currentSquadPlayers = loaded.Players;
                SetRows(loaded.Rows, prevSelected);
                actionsCard.IsEnabled = true;
                notice.IsVisible = listedCount.HasValue && listedCount != loaded.Players.Length;
                if (notice.IsVisible)
                    notice.Text = Loc.T($"FM lists {listedCount} squad slots. Squad actions use the {loaded.Players.Length} players shown below.",
                        $"FM liệt kê {listedCount} vị trí trong đội. Thao tác đội hình chỉ áp dụng cho {loaded.Players.Length} cầu thủ hiển thị bên dưới.");
            }
            catch (Exception ex) { if (version == squadLoadVersion && CurrentSave()) status.Text = UserMessage.For(ex); }
        }
        void RefreshSquadLocal() => LoadSquadRows(keepSelection: true);
        refreshSquad = RefreshSquadLocal;

        actionsCard = CreatePlayerActionsPanel(
            player: null,
            isSquadMode: true,
            getSquadPlayers: () => currentSquadPlayers,
            onStatus: msg => status.Text = msg,
            getSelectedPlayers: () => squadRows.Where(r => !excluded.Contains(r.Player.Address)).Select(r => r.Player).ToArray(),
            onApplied: RefreshSquadLocal,
            registerSelectionUpdater: updater => updateSelection = updater,
            getYouthPlayers: youthPlayers,
            squadClub: squadClub);

        squadGrid.SelectionChanged += (_, _) =>
        {
            selectedSquadRow = squadGrid.SelectedItem as SquadPlayerRow;
            updateSelection?.Invoke();
        };

        LoadSquadRows(keepSelection: false);
        DockPanel.SetDock(notice, Dock.Top);
        return new DockPanel { Children = { notice, ToolGrid.WithTools(squadGrid, actionsCard) } };
    }

    async void OpenPlayerFromSquad(PlayerRecord player)
    {
        ulong addr = player.Address;
        int? id = player.Id;

        if (rows.Count == 0 && backend.State.Status == ConnectionStatus.Connected)
            await LoadAsync();

        var target = rows.OfType<PlayerRecord>()
            .FirstOrDefault(p => p.Address == addr || (id is not null && p.Id == id))
            ?? player;

        updating = true;
        selected = target;
        grid.SelectedItem = target;
        updating = false;
        ShowDetailTab(target);
        status.Text = Loc.F("Opened {0}", target.DisplayName);
    }
}
