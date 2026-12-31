using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Players;
using Rectangle = Avalonia.Controls.Shapes.Rectangle;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    MyClubCompositionView myClubView = null!;
    internal LoadedGameData? MyClubLoadedData => backend.Data;
    internal GameSession MyClubSession => backend.Session;
    internal GraphicsCatalog MyClubGraphics => graphics;
    internal bool MyClubMetaEnabled => metaToggle.IsChecked == true;
    internal void ShowMyClubMessage(string message) => status.Text = message;
    internal void OpenMyClubPlayer(PlayerRecord player) => ShowDetailTab(player);
    internal Task ShowMyClubNotice(string heading, string message) => NoticeDialog.Show(this, heading, message);
}

/// <summary>A local team sheet: it reads a club squad, but its positions and presets never write game memory.</summary>
internal sealed class MyClubCompositionView
{
    static readonly DataFormat<string> PlayerDragFormat = DataFormat.CreateStringApplicationFormat("Fm27Editor.MyClub.Player");
    const double PitchWidth = 560, PitchHeight = 760;
    const double MarkerWidth = 90, MarkerHeight = 100;
    const int MaxPitchPlayers = 11;
    const int MaxSubstitutes = 15;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly MyClubPitchSlot[] PitchSlots =
    [
        new(PlayerPosition.Striker, .31, .13), new(PlayerPosition.Striker, .50, .13), new(PlayerPosition.Striker, .69, .13),
        new(PlayerPosition.AttackingMidLeft, .12, .29), new(PlayerPosition.AttackingMidCentral, .31, .29), new(PlayerPosition.AttackingMidCentral, .50, .29), new(PlayerPosition.AttackingMidCentral, .69, .29), new(PlayerPosition.AttackingMidRight, .88, .29),
        new(PlayerPosition.MidfielderLeft, .12, .45), new(PlayerPosition.MidfielderCentral, .31, .45), new(PlayerPosition.MidfielderCentral, .50, .45), new(PlayerPosition.MidfielderCentral, .69, .45), new(PlayerPosition.MidfielderRight, .88, .45),
        new(PlayerPosition.WingBackLeft, .12, .61), new(PlayerPosition.DefensiveMidfielder, .31, .61), new(PlayerPosition.DefensiveMidfielder, .50, .61), new(PlayerPosition.DefensiveMidfielder, .69, .61), new(PlayerPosition.WingBackRight, .88, .61),
        new(PlayerPosition.DefenderLeft, .12, .77), new(PlayerPosition.DefenderCentral, .31, .77), new(PlayerPosition.DefenderCentral, .50, .77), new(PlayerPosition.DefenderCentral, .69, .77), new(PlayerPosition.DefenderRight, .88, .77),
        new(PlayerPosition.Goalkeeper, .50, .93),
    ];
    static readonly FormationChoice[] BasicFormations =
    [
        MakeFormation("4-3-3",
            (PlayerPosition.Goalkeeper, .50, .93), (PlayerPosition.DefenderLeft, .12, .77), (PlayerPosition.DefenderCentral, .31, .77), (PlayerPosition.DefenderCentral, .69, .77), (PlayerPosition.DefenderRight, .88, .77),
            (PlayerPosition.MidfielderCentral, .31, .45), (PlayerPosition.MidfielderCentral, .50, .45), (PlayerPosition.MidfielderCentral, .69, .45),
            (PlayerPosition.AttackingMidLeft, .12, .29), (PlayerPosition.Striker, .50, .13), (PlayerPosition.AttackingMidRight, .88, .29)),
        MakeFormation("4-2-3-1",
            (PlayerPosition.Goalkeeper, .50, .93), (PlayerPosition.DefenderLeft, .12, .77), (PlayerPosition.DefenderCentral, .31, .77), (PlayerPosition.DefenderCentral, .69, .77), (PlayerPosition.DefenderRight, .88, .77),
            (PlayerPosition.DefensiveMidfielder, .31, .61), (PlayerPosition.DefensiveMidfielder, .69, .61),
            (PlayerPosition.AttackingMidLeft, .12, .29), (PlayerPosition.AttackingMidCentral, .50, .29), (PlayerPosition.AttackingMidRight, .88, .29), (PlayerPosition.Striker, .50, .13)),
        MakeFormation("4-4-2",
            (PlayerPosition.Goalkeeper, .50, .93), (PlayerPosition.DefenderLeft, .12, .77), (PlayerPosition.DefenderCentral, .31, .77), (PlayerPosition.DefenderCentral, .69, .77), (PlayerPosition.DefenderRight, .88, .77),
            (PlayerPosition.MidfielderLeft, .12, .45), (PlayerPosition.MidfielderCentral, .31, .45), (PlayerPosition.MidfielderCentral, .69, .45), (PlayerPosition.MidfielderRight, .88, .45),
            (PlayerPosition.Striker, .31, .13), (PlayerPosition.Striker, .69, .13)),
        MakeFormation("3-5-2",
            (PlayerPosition.Goalkeeper, .50, .93), (PlayerPosition.DefenderCentral, .31, .77), (PlayerPosition.DefenderCentral, .50, .77), (PlayerPosition.DefenderCentral, .69, .77),
            (PlayerPosition.WingBackLeft, .12, .61), (PlayerPosition.MidfielderCentral, .31, .45), (PlayerPosition.DefensiveMidfielder, .50, .61), (PlayerPosition.MidfielderCentral, .69, .45), (PlayerPosition.WingBackRight, .88, .61),
            (PlayerPosition.Striker, .31, .13), (PlayerPosition.Striker, .69, .13)),
    ];
    static FormationChoice MakeFormation(string name, params (PlayerPosition Position, double X, double Y)[] slots) =>
        new(name, slots.Select(s => new MyClubPitchSlot(s.Position, s.X, s.Y)).ToArray());
    readonly MainWindow window;
    readonly ComboBox clubPicker = new() { MinWidth = 220, MaxDropDownHeight = 500 };
    readonly ComboBox teamPicker = new() { MinWidth = 150, MaxDropDownHeight = 400 };
    readonly ComboBox presetPicker = new() { MinWidth = 170, MaxDropDownHeight = 400 };
    readonly Button loadPresetButton = new();
    readonly ComboBox formationPicker = new() { MinWidth = 110, MaxDropDownHeight = 300 };
    readonly TextBox presetName = new() { Watermark = "Selection name…", Width = 150 };
    readonly TextBox search = new() { Watermark = "Search players…", Width = 220 };
    readonly Grid rosterSearchRow = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8, Margin = new Thickness(8, 0, 12, 8) };
    readonly DataGrid roster = ToolGrid.Create();
    readonly DataGrid unselectedRoster = ToolGrid.Create();
    readonly DockPanel unselectedPanel = new() { Margin = new Thickness(4, 0, 8, 8), LastChildFill = true };
    readonly StackPanel substituteRows = new() { Spacing = 4 };
    readonly Border substituteDropZone = new() { BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), Padding = new Thickness(8) };
    readonly Canvas pitch = PitchSurface.Create(PitchWidth, PitchHeight);
    readonly Viewbox pitchViewbox;
    readonly Canvas dragSurface = new() { IsHitTestVisible = false };
    readonly TextBlock formationProgress = new() { Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center };
    readonly Button customFormationButton = new();
    readonly Button editFormationButton = new();
    readonly Button clearSelectionButton = new();
    DockPanel formationPanel = new();
    readonly WrapPanel selectionTools = new() { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 5, Margin = new Thickness(8, 4) };
    readonly WrapPanel toolsPanel = new() { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 5, Margin = new Thickness(12, 8) };
    readonly StackPanel formationControlsPanel = new() { Spacing = 8, Margin = new Thickness(8, 2, 12, 8) };
    readonly Grid squadHeader = new() { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto"), ColumnSpacing = 8, Margin = new Thickness(8, 0, 12, 8) };
    readonly Grid pitchAndBench = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
    readonly DockPanel substitutePanel = new() { Width = 230, Margin = new Thickness(0), LastChildFill = true };
    readonly TextBox formationName = new() { Watermark = "Formation name…", Width = 150 };
    readonly List<Control> pitchMarkers = [];
    readonly List<Control> positionSpots = [];
    readonly TextBlock rosterCount = new() { FontSize = 12, Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock emptyState = new() { FontSize = 14, Foreground = UiKit.TextMuted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(24) };
    readonly Border pitchHost;
    readonly Grid contentGrid = new() { RowSpacing = 8, ColumnSpacing = 8 };
    readonly ScrollViewer contentScroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    readonly List<Control> dataPanels = [];
    readonly List<MyClubRosterRow> allRows = [];
    readonly Dictionary<ulong, PitchAssignment> assignments = [];
    readonly Dictionary<string, List<MyClubPresetPlayer>> sessionDrafts = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<int?>> sessionSubstituteDrafts = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<MyClubPitchSlot>> sessionFormationDrafts = new(StringComparer.Ordinal);
    readonly List<MyClubPitchSlot> activeFormationSlots = [];
    int? selectedFormationSlotIndex;
    List<MyClubPitchSlot>? editorBackupSlots;
    List<PitchAssignment> editorBackupPlayers = [];
    PlayerRecord?[] editorBackupSubstitutes = [];
    string? editorBackupPreset;
    readonly PlayerRecord?[] substitutes = new PlayerRecord?[MaxSubstitutes];
    IReadOnlyList<ClubEntry> clubs = [];
    IReadOnlyList<PlayerRecord> teamPlayers = [];
    LoadedGameData? loadedData;
    ClubEntry? selectedClub;
    public ulong? SelectedClubAddress => selectedClub?.Address;
    TeamEntry? selectedTeam;
    PlayerRecord? selectedPlayer;
    Control? draggedMarker;
    Control? draggedFormationSpot;
    Control? dragPreview;
    Control? formationDragPreview;
    bool draggedMarkerMoved;
    bool draggedFormationSpotMoved;
    Point formationPressPoint;
    PlayerRecord? pointerDragPlayer;
    Point pointerDragStart;
    bool pointerDragMoved;
    bool updatingPickers;
    bool showPositionTargets;
    bool buildingFormation;
    bool updatingFormationPicker;
    string? selectedPresetName;
    bool compactLayout;

    internal Control Root { get; }

    sealed record ClubChoice(ClubEntry Club)
    {
        public override string ToString() => Club.DisplayName;
    }
    sealed record TeamChoice(TeamEntry Team, string Name)
    {
        public override string ToString() => Name;
    }
    sealed record PresetChoice(string Name)
    {
        public override string ToString() => Name;
    }
    sealed record FormationChoice(string Name, IReadOnlyList<MyClubPitchSlot> Slots, bool IsSaved = false)
    {
        public override string ToString() => Name;
    }
    sealed record MyClubRosterRow(PlayerRecord Player, IReadOnlyList<PlayerInjury> Injuries, DateOnly? GameDate)
    {
        public string Name => Player.DisplayName;
        public int? Age => Player.Age;
        public string DisplayAge => Age?.ToString(Inv) ?? "—";
        public int Ca => Player.CurrentAbility;
        public int? Mca => McaCalculator.IsGoalkeeper(Player) ? null : ScoutingMetrics.McaRounded(Player);
        public string DisplayMca => Mca?.ToString(Inv) ?? "—";
        public int Pa => Player.PotentialAbility;
        public bool HasInjury => Injuries.Count > 0;
        public string InjuryBadge => HasInjury ? "BLS" : "";
        public string InjuryDuration => Injuries.Count == 0 ? "—" : string.Join(", ", Injuries.Select(injury => FormatInjuryDuration(injury, GameDate)));
        public string Positions => string.Join(", ", Enum.GetValues<PlayerPosition>()
            .Where(p => Player.Position(p) > 10)
            .OrderByDescending(p => Player.Position(p))
            .Select(PositionLabels.Short));

        static string FormatInjuryDuration(PlayerInjury injury, DateOnly? gameDate)
        {
            var maximumDays = Math.Max(injury.MinimumDays, injury.ExtraDays);
            if (injury.Start is { } start && gameDate is { } today)
                maximumDays = Math.Max(0, (int)(start.AddDays(maximumDays).DayNumber - today.DayNumber));
            if (maximumDays > 60)
            {
                var months = Math.Max(1, (int)Math.Ceiling(maximumDays / 30d));
                return $"{months} {(months == 1 ? "month" : "months")}";
            }
            if (maximumDays > 20)
            {
                var weeks = Math.Max(1, (int)Math.Ceiling(maximumDays / 7d));
                return $"{weeks} {(weeks == 1 ? "week" : "weeks")}";
            }
            var days = Math.Max(0, maximumDays);
            return $"{days} {(days == 1 ? "day" : "days")}";
        }
    }
    sealed class PitchAssignment(PlayerRecord player, PlayerPosition position, double x, double y)
    {
        public PlayerRecord Player { get; set; } = player;
        public PlayerPosition Position { get; set; } = position;
        public double X { get; set; } = x;
        public double Y { get; set; } = y;
        public Control? Marker { get; set; }
    }
    sealed record MyClubPitchSlot(PlayerPosition Position, double X, double Y);

    public MyClubCompositionView(MainWindow mainWindow)
    {
        window = mainWindow;
        roster.SelectionMode = DataGridSelectionMode.Single;
        roster.RowHeight = 56;
        pitchViewbox = new Viewbox { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = pitch };
        pitchHost = new Border
        {
            BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = pitchViewbox,
        };
        Root = BuildRoot();
        ConfigureRoster();
        ConfigureUnselectedRoster();
        WireEvents();
        emptyState.Text = Loc.S("Load game data to view this tab.");
        Grid.SetColumnSpan(emptyState, compactLayout ? 3 : 2);
        Grid.SetRowSpan(emptyState, compactLayout ? 2 : 1);
        contentGrid.Children.Add(emptyState);
        UpdateFormationUi();
        RefreshBench();
        RefreshPitch();
        SetUnavailable(true);
    }

    Control BuildRoot()
    {
        var clubLabel = new TextBlock { Text = Loc.S("Club"), Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center };
        var teamLabel = new TextBlock { Text = Loc.S("Team"), Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center };
        var presetLabel = new TextBlock { Text = Loc.S("Selection"), Foreground = UiKit.TextMuted, VerticalAlignment = VerticalAlignment.Center };
        var deleteFormation = new Button { Content = Loc.S("Delete current formation") };
        var saveFormation = new Button { Content = Loc.S("Save formation") };
        customFormationButton.Content = Loc.S("Build formation");
        formationPicker.ItemTemplate = new FuncDataTemplate<FormationChoice>((choice, _) =>
        {
            if (choice is null) return null;
            var item = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
            item.Children.Add(new TextBlock { Text = choice.Name, VerticalAlignment = VerticalAlignment.Center });
            if (choice.IsSaved)
            {
                var deleteTemplate = new Button { Content = "×", Width = 22, Height = 22, MinWidth = 22, Padding = new Thickness(0) };
                ToolTip.SetTip(deleteTemplate, Loc.S("Delete template"));
                deleteTemplate.Click += (_, e) =>
                {
                    e.Handled = true;
                    DeleteFormationTemplate(choice.Name);
                };
                Grid.SetColumn(deleteTemplate, 1);
                item.Children.Add(deleteTemplate);
            }
            return item;
        });
        formationPicker.SelectionBoxItemTemplate = new FuncDataTemplate<FormationChoice>((choice, _) => choice is null
            ? null
            : new TextBlock { Text = choice.Name, VerticalAlignment = VerticalAlignment.Center });
        RefreshFormationPicker();
        formationPicker.SelectionChanged += (_, _) =>
        {
            if (updatingFormationPicker || formationPicker.SelectedItem is not FormationChoice choice) return;
            formationName.Text = choice.IsSaved ? choice.Name : "";
            ApplySelectedFormation();
        };
        customFormationButton.Click += (_, _) =>
        {
            if (activeFormationSlots.Count != MaxPitchPlayers || !activeFormationSlots.Any(s => s.Position == PlayerPosition.Goalkeeper)) return;
            if (buildingFormation && activeFormationSlots.Count == MaxPitchPlayers)
            {
                buildingFormation = false;
                editorBackupSlots = null;
                selectedFormationSlotIndex = null;
                UpdateFormationUi();
                SaveCurrentComposition();
                RefreshPitch();
            }
            else BeginCustomFormation();
        };
        deleteFormation.Click += (_, _) => DeleteFormation();
        saveFormation.Click += (_, _) => SaveFormation();
        var savePreset = new Button { Content = Loc.S("Save selection") };
        var deletePreset = new Button { Content = Loc.S("Delete selection") };
        loadPresetButton.Content = Loc.S("Load selection");
        loadPresetButton.Click += (_, _) => LoadSelectedPreset();
        savePreset.Click += (_, _) => SavePreset();
        deletePreset.Click += (_, _) => DeletePreset();
        toolsPanel.Children.Add(clubLabel); toolsPanel.Children.Add(clubPicker);
        toolsPanel.Children.Add(teamLabel); toolsPanel.Children.Add(teamPicker);
        selectionTools.Children.Add(presetLabel); selectionTools.Children.Add(presetPicker);
        selectionTools.Children.Add(loadPresetButton);
        selectionTools.Children.Add(presetName); selectionTools.Children.Add(savePreset); selectionTools.Children.Add(deletePreset);

        var pitchTitle = new TextBlock { Text = Loc.S("Team composition"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center };
        var pitchHeader = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
        pitchHeader.Children.Add(pitchTitle);
        formationPanel = new DockPanel { MinWidth = 250, Margin = new Thickness(12, 0, 8, 12), LastChildFill = true };
        pitchAndBench.HorizontalAlignment = HorizontalAlignment.Stretch;
        DockPanel.SetDock(pitchHeader, Dock.Top);
        formationPanel.Children.Add(pitchHeader);
        Grid.SetColumn(pitchHost, 0);
        Grid.SetRow(pitchHost, 0);
        pitchAndBench.Children.Add(pitchHost);

        var substituteHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 0, 8, 8) };
        substituteHeader.Children.Add(new TextBlock { Text = Loc.S("Substitutes"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center });
        var addSubstitute = new Button { Content = Loc.S("Add selected") };
        addSubstitute.Click += (_, _) => { if (selectedPlayer is { } player) AddToBench(player); };
        Grid.SetColumn(addSubstitute, 1);
        substituteHeader.Children.Add(addSubstitute);
        DockPanel.SetDock(substituteHeader, Dock.Top);
        substitutePanel.Children.Add(substituteHeader);
        substituteDropZone.Child = new ScrollViewer { Content = substituteRows, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        DragDrop.SetAllowDrop(substituteDropZone, true);
        substituteDropZone.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.TryGetValue(PlayerDragFormat) is not null ? DragDropEffects.Move : DragDropEffects.None;
        });
        substituteDropZone.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(PlayerDragFormat) is { } text && ulong.TryParse(text, NumberStyles.HexNumber, Inv, out ulong address)
                && teamPlayers.FirstOrDefault(p => p.Address == address) is { } player) AddToBench(player);
            e.Handled = true;
        });
        substitutePanel.Children.Add(substituteDropZone);
        Grid.SetColumn(substitutePanel, 1);
        Grid.SetRow(substitutePanel, 0);
        pitchAndBench.Children.Add(substitutePanel);
        formationPanel.Children.Add(pitchAndBench);

        squadHeader.Children.Add(new TextBlock { Text = Loc.S("Squad"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center });
        editFormationButton.Content = Loc.S("Edit formation");
        editFormationButton.Click += (_, _) => BeginCustomFormation();
        Grid.SetColumn(editFormationButton, 1);
        squadHeader.Children.Add(editFormationButton);
        clearSelectionButton.Content = Loc.S("Clear selection");
        clearSelectionButton.Click += (_, _) => ClearSelection();
        Grid.SetColumn(clearSelectionButton, 2);
        squadHeader.Children.Add(clearSelectionButton);
        Grid.SetColumn(rosterCount, 3);
        squadHeader.Children.Add(rosterCount);
        rosterSearchRow.Children.Add(new TextBlock { Text = Loc.S("Search players"), Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(search, 1);
        rosterSearchRow.Children.Add(search);

        formationControlsPanel.Children.Add(new TextBlock { Text = Loc.S("Formations"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary });
        var formationActions = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 5 };
        formationActions.Children.Add(formationPicker);
        formationActions.Children.Add(customFormationButton);
        formationActions.Children.Add(deleteFormation);
        var cancelFormation = new Button { Content = Loc.S("Cancel") };
        cancelFormation.Click += (_, _) => CancelFormationEdit();
        formationActions.Children.Add(cancelFormation);
        formationControlsPanel.Children.Add(formationActions);
        var formationSaveActions = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 5 };
        formationSaveActions.Children.Add(formationName);
        formationSaveActions.Children.Add(saveFormation);
        formationControlsPanel.Children.Add(formationSaveActions);
        formationControlsPanel.Children.Add(formationProgress);
        var rightPanel = new DockPanel { Margin = new Thickness(4, 0, 0, 12), LastChildFill = true };
        DockPanel.SetDock(formationControlsPanel, Dock.Top);
        rightPanel.Children.Add(formationControlsPanel);
        DockPanel.SetDock(selectionTools, Dock.Top);
        rightPanel.Children.Add(selectionTools);
        DockPanel.SetDock(squadHeader, Dock.Top);
        rightPanel.Children.Add(squadHeader);
        DockPanel.SetDock(rosterSearchRow, Dock.Top);
        rightPanel.Children.Add(rosterSearchRow);
        rightPanel.Children.Add(roster);

        var unselectedHeader = new TextBlock
        {
            Text = Loc.S("Unselected players"),
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiKit.TextPrimary,
            Margin = new Thickness(8, 2, 8, 8),
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(unselectedHeader, Dock.Top);
        unselectedPanel.Children.Add(unselectedHeader);
        unselectedPanel.Children.Add(unselectedRoster);

        contentGrid.ColumnDefinitions = new ColumnDefinitions("1*,1.45*");
        contentGrid.RowDefinitions = new RowDefinitions("*");
        Grid.SetColumn(formationPanel, 0); contentGrid.Children.Add(formationPanel);
        Grid.SetColumn(rightPanel, 1); contentGrid.Children.Add(rightPanel);
        void UpdateResponsiveLayout(Size size)
        {
            bool useCompactLayout = size.Width < 1450;
            if (compactLayout == useCompactLayout)
            {
                if (compactLayout) SetCompactRowHeights(contentScroll.Viewport.Height);
                return;
            }
            compactLayout = useCompactLayout;
            if (compactLayout)
            {
                pitchAndBench.Children.Remove(substitutePanel);
                pitchAndBench.ColumnDefinitions = new ColumnDefinitions("*");
                pitchAndBench.RowDefinitions = new RowDefinitions("*");
                pitchAndBench.HorizontalAlignment = HorizontalAlignment.Stretch;
                pitchAndBench.Width = double.NaN;
                substitutePanel.Width = double.NaN;
                substitutePanel.Height = double.NaN;
                pitchHost.Width = double.NaN;
                contentGrid.ColumnDefinitions = new ColumnDefinitions("*,304,281");
                contentScroll.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
                SetCompactRowHeights(contentScroll.Viewport.Height);
                Grid.SetColumn(pitchHost, 0);
                Grid.SetRow(pitchHost, 0);
                Grid.SetColumn(formationPanel, 0);
                Grid.SetRow(formationPanel, 0);
                Grid.SetColumn(substitutePanel, 1);
                Grid.SetRow(substitutePanel, 0);
                contentGrid.Children.Add(substitutePanel);
                Grid.SetColumn(unselectedPanel, 2);
                Grid.SetRow(unselectedPanel, 0);
                contentGrid.Children.Add(unselectedPanel);
                Grid.SetColumn(rightPanel, 0);
                Grid.SetRow(rightPanel, 1);
                Grid.SetColumnSpan(rightPanel, 3);
                Grid.SetColumnSpan(emptyState, 3);
                Grid.SetRowSpan(emptyState, 2);
                if (teamPlayers.Count > 0) ApplyRosterFilter();
            }
            else
            {
                contentGrid.Children.Remove(substitutePanel);
                contentGrid.Children.Remove(unselectedPanel);
                pitchAndBench.Children.Add(substitutePanel);
                pitchAndBench.ColumnDefinitions = new ColumnDefinitions("*,Auto");
                pitchAndBench.RowDefinitions = new RowDefinitions("*");
                pitchAndBench.Width = double.NaN;
                pitchAndBench.HorizontalAlignment = HorizontalAlignment.Stretch;
                substitutePanel.Width = 230;
                substitutePanel.Height = double.NaN;
                pitchHost.Width = double.NaN;
                contentGrid.ColumnDefinitions = new ColumnDefinitions("1*,1.45*");
                contentGrid.RowDefinitions = new RowDefinitions("*");
                contentScroll.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
                roster.Height = double.NaN;
                Grid.SetColumn(pitchHost, 0);
                Grid.SetRow(pitchHost, 0);
                Grid.SetColumn(substitutePanel, 1);
                Grid.SetRow(substitutePanel, 0);
                Grid.SetColumn(formationPanel, 0);
                Grid.SetRow(formationPanel, 0);
                Grid.SetColumn(rightPanel, 1);
                Grid.SetRow(rightPanel, 0);
                Grid.SetColumnSpan(rightPanel, 1);
                Grid.SetColumnSpan(emptyState, 2);
                Grid.SetRowSpan(emptyState, 1);
            }
        }
        void SetCompactRowHeights(double height)
        {
            if (height <= 0 || double.IsInfinity(height)) height = window.Height - 180;
            double formationHeight = Math.Clamp(height * .75, 720, 950);
            contentGrid.RowDefinitions = new RowDefinitions($"{formationHeight.ToString(Inv)},Auto");
        }
        contentScroll.Content = contentGrid;
        contentScroll.SizeChanged += (_, e) => UpdateResponsiveLayout(e.NewSize);
        UpdateResponsiveLayout(contentGrid.Bounds.Width > 0 ? contentGrid.Bounds.Size : new Size(window.Width, window.Height - 180));
        dataPanels.Add(formationPanel);
        dataPanels.Add(rightPanel);
        var page = new DockPanel { Background = UiKit.WindowBg };
        DockPanel.SetDock(toolsPanel, Dock.Top);
        page.Children.Add(toolsPanel);
        page.Children.Add(contentScroll);
        var overlay = new Grid();
        overlay.Children.Add(page);
        overlay.Children.Add(dragSurface);
        return overlay;
    }

    void ConfigureRoster()
    {
        roster.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header("", "Player photo"),
            Width = new DataGridLength(42), MinWidth = 42, CanUserResize = false,
            CellTemplate = new FuncDataTemplate<MyClubRosterRow>((row, _) => row is null ? null : BuildPortrait(row.Player, 34)),
        });
        roster.Columns.Add(Column("Name", nameof(MyClubRosterRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star), 125));
        roster.Columns.Add(Column("Injury", nameof(MyClubRosterRow.InjuryBadge), new DataGridLength(58), 58));
        Numeric("Age", nameof(MyClubRosterRow.DisplayAge), nameof(MyClubRosterRow.Age), 48);
        Numeric("CA", nameof(MyClubRosterRow.Ca), nameof(MyClubRosterRow.Ca), 48);
        if (window.MyClubMetaEnabled)
            Numeric("MCA", nameof(MyClubRosterRow.DisplayMca), nameof(MyClubRosterRow.Mca), 52);
        Numeric("PA", nameof(MyClubRosterRow.Pa), nameof(MyClubRosterRow.Pa), 48);
        roster.Columns.Add(Column("Positions", nameof(MyClubRosterRow.Positions), new DataGridLength(1.25, DataGridLengthUnitType.Star), 125));
        roster.Columns.Add(Column("Injury duration", nameof(MyClubRosterRow.InjuryDuration), new DataGridLength(120), 120));
        if (roster.Columns.LastOrDefault() is { } durationColumn)
            ToolTip.SetTip(durationColumn.Header as Control ?? new TextBlock(), Loc.S("Minimum days + extra days"));
        ToolGrid.EnableSort(roster, new Dictionary<string, Func<MyClubRosterRow, IComparable?>>
        {
            ["Name"] = row => row.Name,
            ["Age"] = row => row.Age,
            ["CA"] = row => row.Ca,
            ["MCA"] = row => row.Mca,
            ["PA"] = row => row.Pa,
            ["Positions"] = row => row.Positions,
            ["Injury"] = row => row.InjuryBadge,
            ["Injury duration"] = row => row.InjuryDuration,
        });

        DataGridTextColumn Column(string title, string property, DataGridLength width, double minWidth) => new()
        {
            Header = ToolGrid.Header(title, title, HorizontalAlignment.Left), Binding = new Binding(property), Width = width, MinWidth = minWidth,
        };
        void Numeric(string title, string property, string sortProperty, double width)
        {
            var col = Column(title, property, new DataGridLength(width), width);
            col.SortMemberPath = sortProperty;
            col.CellStyleClasses.Add("numeric");
            roster.Columns.Add(col);
        }
    }

    void ConfigureUnselectedRoster()
    {
        unselectedRoster.Columns.Clear();
        unselectedRoster.HeadersVisibility = DataGridHeadersVisibility.None;
        unselectedRoster.RowHeight = 80;
        unselectedRoster.SelectionMode = DataGridSelectionMode.Single;
        unselectedRoster.Columns.Add(new DataGridTemplateColumn
        {
            Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 120,
            CellTemplate = new FuncDataTemplate<MyClubRosterRow>((row, _) =>
            {
                if (row is null) return null;
                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
                info.Children.Add(new TextBlock
                {
                    Text = row.Name, FontSize = 13, Foreground = UiKit.TextPrimary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                info.Children.Add(new TextBlock
                {
                    Text = Loc.F("{0} {1}", window.MyClubMetaEnabled ? "MCA" : "CA", window.MyClubMetaEnabled ? row.DisplayMca : row.Ca.ToString(Inv)),
                    FontSize = 12, Foreground = UiKit.TextMuted,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                info.Children.Add(new TextBlock
                {
                    Text = row.Positions, FontSize = 11, Foreground = UiKit.TextMuted,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                var content = new Grid { ColumnDefinitions = new ColumnDefinitions("60,*"), ColumnSpacing = 8 };
                content.Children.Add(BuildPortrait(row.Player, 54));
                Grid.SetColumn(info, 1);
                content.Children.Add(info);
                return content;
            }),
        });
    }

    void WireEvents()
    {
        clubPicker.SelectionChanged += (_, _) => { if (!updatingPickers) SelectClub((clubPicker.SelectedItem as ClubChoice)?.Club); };
        teamPicker.SelectionChanged += (_, _) => { if (!updatingPickers) SelectTeam((teamPicker.SelectedItem as TeamChoice)?.Team); };
        presetPicker.SelectionChanged += (_, _) =>
        {
            if (updatingPickers) return;
            loadPresetButton.IsEnabled = presetPicker.SelectedItem is PresetChoice;
            LoadSelectedPreset();
        };
        search.TextChanged += (_, _) => ApplyRosterFilter();
        WirePlayerGrid(roster);
        WirePlayerGrid(unselectedRoster);
        Root.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (pointerDragPlayer is null || !e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed) return;
            var point = e.GetPosition(Root);
            if (!pointerDragMoved && Math.Abs(point.X - pointerDragStart.X) + Math.Abs(point.Y - pointerDragStart.Y) >= 5)
            {
                pointerDragMoved = true;
                e.Pointer.Capture(Root);
            }
            if (!pointerDragMoved) return;
            ShowDragPreview(pointerDragPlayer, e.GetPosition(dragSurface));
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Root.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (pointerDragPlayer is not { } player) return;
            bool moved = pointerDragMoved;
            pointerDragPlayer = null;
            if (moved) e.Pointer.Capture(null);
            ClearDragPreview();
            if (moved) FinishPlayerDrag(player, e);
            if (moved) e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Root.PointerCaptureLost += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, Root)) return;
            pointerDragPlayer = null;
            ClearDragPreview();
        };
        DragDrop.SetAllowDrop(Root, true);
        Root.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(PlayerDragFormat) is { } text
                && ulong.TryParse(text, NumberStyles.HexNumber, Inv, out ulong address)
                && teamPlayers.FirstOrDefault(p => p.Address == address) is { } player)
            {
                e.DragEffects = DragDropEffects.Move;
                ShowDragPreview(player, e.GetPosition(dragSurface));
            }
        });
        DragDrop.SetAllowDrop(pitch, true);
        pitch.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(PlayerDragFormat) is { } text
                && ulong.TryParse(text, NumberStyles.HexNumber, Inv, out ulong address)
                && teamPlayers.FirstOrDefault(p => p.Address == address) is { } player)
            {
                e.DragEffects = DragDropEffects.Move;
                ShowDragPreview(player, e.GetPosition(dragSurface));
            }
            else e.DragEffects = DragDropEffects.None;
        });
        pitch.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            ClearDragPreview();
            if (e.DataTransfer.TryGetValue(PlayerDragFormat) is not { } addressText
                || !ulong.TryParse(addressText, NumberStyles.HexNumber, Inv, out ulong address)) return;
            var player = teamPlayers.FirstOrDefault(p => p.Address == address);
            if (player is null) return;
            var at = e.GetPosition(pitch);
            showPositionTargets = false;
            Place(player, at.X / PitchWidth, at.Y / PitchHeight, null);
            e.Handled = true;
        });

        pitch.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (draggedMarker is null || !e.GetCurrentPoint(pitch).Properties.IsLeftButtonPressed) return;
            MoveMarker(draggedMarker, e.GetPosition(pitch));
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        pitch.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (draggedMarker is null) return;
            e.Pointer.Capture(null);
            bool moved = draggedMarkerMoved;
            var assignment = assignments.Values.FirstOrDefault(a => ReferenceEquals(a.Marker, draggedMarker));
            draggedMarker = null;
            if (assignment is not null)
            {
                var free = FindFreeCoordinates(assignment.X, assignment.Y, assignment.Player.Address, assignment.Position);
                assignment.X = free.X;
                assignment.Y = free.Y;
                assignment.Position = free.Position;
                if (moved)
                {
                    InvalidateSelectedPreset();
                    SaveCurrentComposition();
                }
                showPositionTargets = !draggedMarkerMoved;
                RefreshPitch();
            }
            draggedMarkerMoved = false;
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
    }

    void WirePlayerGrid(DataGrid source)
    {
        source.SelectionMode = DataGridSelectionMode.Single;
        source.SelectionChanged += (_, _) => SelectPlayer((source.SelectedItem as MyClubRosterRow)?.Player);
        source.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            var visual = source.InputHitTest(e.GetPosition(source)) as Visual;
            var row = visual as DataGridRow ?? visual?.FindAncestorOfType<DataGridRow>();
            if (e.GetCurrentPoint(source).Properties.IsRightButtonPressed)
            {
                source.ContextMenu = row?.DataContext is MyClubRosterRow contextRow ? PlayerMenu(contextRow.Player) : null;
                return;
            }
            if (e.GetCurrentPoint(source).Properties.IsLeftButtonPressed
                && row?.DataContext is MyClubRosterRow item)
            {
                SelectPlayer(item.Player);
                pointerDragPlayer = item.Player;
                pointerDragStart = e.GetPosition(Root);
                pointerDragMoved = false;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    public void RefreshFromCurrentGame()
    {
        var data = window.MyClubLoadedData;
        if (data is null)
        {
            if (loadedData is not null) ClearGameState();
            emptyState.Text = Loc.S("Load game data to view this tab.");
            SetUnavailable(true);
            return;
        }
        if (ReferenceEquals(loadedData, data)) return;

        bool sameSession = loadedData is not null && ReferenceEquals(loadedData.Session, data.Session);
        if (sameSession) SaveCurrentComposition();
        else { sessionDrafts.Clear(); sessionSubstituteDrafts.Clear(); sessionFormationDrafts.Clear(); }
        string? restorePreset = sameSession ? selectedPresetName : null;
        ulong? priorClubAddress = selectedClub?.Address;
        int priorTeamIndex = selectedClub is not null && selectedTeam is not null ? TeamIndex(selectedClub, selectedTeam) : 0;
        loadedData = data;
        clubs = data.Clubs;
        allRows.Clear();
        teamPlayers = [];
        selectedPlayer = null;
        showPositionTargets = false;
        assignments.Clear();
        Array.Clear(substitutes);
        selectedClub = null;
        selectedTeam = null;
        selectedPresetName = null;
        updatingPickers = true;
        clubPicker.ItemsSource = clubs.OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).Select(c => new ClubChoice(c)).ToArray();
        var wantedAddress = sameSession ? priorClubAddress : data.HumanManagers.FirstOrDefault(m => m.Club is not null)?.Club?.Address;
        selectedClub = clubs.FirstOrDefault(c => c.Address == wantedAddress) ?? clubs.FirstOrDefault();
        clubPicker.SelectedItem = selectedClub is null ? null : clubPicker.Items.Cast<ClubChoice>().FirstOrDefault(c => c.Club.Address == selectedClub.Address);
        updatingPickers = false;
        SelectClub(selectedClub);
        if (sameSession && selectedClub?.Teams.ElementAtOrDefault(priorTeamIndex) is { } priorTeam)
            teamPicker.SelectedItem = teamPicker.Items.Cast<TeamChoice>().FirstOrDefault(c => c.Team.Address == priorTeam.Address);
        if (restorePreset is not null && presetPicker.Items.Cast<PresetChoice>().FirstOrDefault(p => p.Name == restorePreset) is { } priorPreset)
        {
            presetPicker.SelectedItem = priorPreset;
            LoadSelectedPreset();
        }
    }

    void ClearGameState()
    {
        loadedData = null;
        clubs = [];
        teamPlayers = [];
        selectedClub = null;
        selectedTeam = null;
        selectedPlayer = null;
        showPositionTargets = false;
        assignments.Clear();
        Array.Clear(substitutes);
        sessionDrafts.Clear();
        sessionSubstituteDrafts.Clear();
        sessionFormationDrafts.Clear();
        activeFormationSlots.Clear();
        buildingFormation = true;
        selectedPresetName = null;
        allRows.Clear();
        updatingPickers = true;
        clubPicker.ItemsSource = null;
        teamPicker.ItemsSource = null;
        presetPicker.ItemsSource = null;
        updatingPickers = false;
        ApplyRosterFilter();
        RefreshBench();
        RefreshPitch();
    }

    void SetUnavailable(bool unavailable)
    {
        toolsPanel.IsVisible = !unavailable;
        foreach (var panel in dataPanels) panel.IsVisible = !unavailable;
        emptyState.IsVisible = unavailable;
        rosterCount.Text = "";
        UpdateFormationUi();
    }

    void SelectClub(ClubEntry? club)
    {
        SaveCurrentComposition();
        selectedClub = club;
        selectedTeam = null;
        selectedPlayer = null;
        activeFormationSlots.Clear();
        buildingFormation = false;
        showPositionTargets = false;
        selectedPresetName = null;
        teamPlayers = [];
        allRows.Clear();
        assignments.Clear();
        Array.Clear(substitutes);
        RefreshBench();
        updatingPickers = true;
        var teams = club?.Teams ?? [];
        teamPicker.ItemsSource = teams.Select((team, index) => new TeamChoice(team, TeamName(teams, index))).ToArray();
        var first = club?.FirstTeam ?? teams.FirstOrDefault();
        selectedTeam = first;
        teamPicker.SelectedItem = first is null ? null : teamPicker.Items.Cast<TeamChoice>().FirstOrDefault(c => c.Team.Address == first.Address);
        updatingPickers = false;
        if (selectedTeam is not null) LoadTeam(selectedTeam);
        else ShowEmpty(Loc.S("No team available for this club."));
        RefreshPresets();
    }

    void SelectTeam(TeamEntry? team)
    {
        if (selectedTeam?.Address == team?.Address) return;
        SaveCurrentComposition();
        selectedTeam = team;
        selectedPlayer = null;
        activeFormationSlots.Clear();
        buildingFormation = false;
        showPositionTargets = false;
        selectedPresetName = null;
        teamPlayers = [];
        allRows.Clear();
        assignments.Clear();
        Array.Clear(substitutes);
        RefreshBench();
        if (team is not null) LoadTeam(team);
        else ShowEmpty(Loc.S("No team available for this club."));
        RefreshPresets();
    }

    void LoadTeam(TeamEntry team)
    {
        try
        {
            teamPlayers = window.MyClubSession.ReadSquad(team.Address);
            allRows.Clear();
            SortRosterRows();
            if (teamPlayers.Count == 0)
            {
                ShowEmpty(Loc.S("No players found for this team."));
                return;
            }
            SetUnavailable(false);
            emptyState.IsVisible = false;
            ApplyRosterFilter();
            RestoreCurrentComposition();
            RefreshBench();
            ApplyRosterFilter();
            UpdateFormationUi();
            RefreshPitch();
        }
        catch (Exception ex)
        {
            teamPlayers = [];
            allRows.Clear();
            ShowEmpty(UserMessage.For(ex));
        }
    }

    static string TeamName(IReadOnlyList<TeamEntry> teams, int index) =>
        teams[index].IsFirstTeam ? Loc.S("First team") : teams.Count == 2 ? Loc.S("Reserves")
        : teams.Count == 3 ? index == 1 ? Loc.S("U21") : Loc.S("U18") : Loc.F("Team {0}", index + 1);

    void ShowEmpty(string message)
    {
        emptyState.Text = message;
        if (!contentGrid.Children.Contains(emptyState)) contentGrid.Children.Add(emptyState);
        SetUnavailable(false);
        emptyState.IsVisible = true;
        rosterCount.Text = "";
    }

    void ApplyRosterFilter()
    {
        var query = MainWindow.Fold(search.Text?.Trim() ?? "");
        var benchAddresses = substitutes.OfType<PlayerRecord>().Select(p => p.Address).ToHashSet();
        IEnumerable<MyClubRosterRow> matches = allRows;
        if (query.Length > 0) matches = matches.Where(r => MainWindow.Fold($"{r.Name} {r.Positions}").Contains(query, StringComparison.Ordinal));
        var allPlayers = matches.ToList();
        var unselectedPlayers = allPlayers
            .Where(r => !assignments.ContainsKey(r.Player.Address) && !benchAddresses.Contains(r.Player.Address))
            .ToList();
        ToolGrid.SetItems(roster, allPlayers);
        ToolGrid.SetItems(unselectedRoster, unselectedPlayers);
        roster.Height = compactLayout ? Math.Max(72, allPlayers.Count * roster.RowHeight + 40) : double.NaN;
        rosterCount.Text = allRows.Count == 0 ? "" : Loc.F("{0:N0} players", allPlayers.Count);
    }

    void SortRosterRows()
    {
        var sorted = window.MyClubMetaEnabled
            ? teamPlayers.OrderByDescending(p => McaCalculator.IsGoalkeeper(p) ? (int?)null : ScoutingMetrics.McaRounded(p))
                .ThenByDescending(p => p.CurrentAbility)
            : teamPlayers.OrderByDescending(p => p.CurrentAbility);
        var gameDate = window.MyClubSession.ReadGameDate();
        allRows.Clear();
        allRows.AddRange(sorted.Select(p => new MyClubRosterRow(p, window.MyClubSession.ReadInjuries(p), gameDate)));
    }

    internal void RefreshMetaPresentation()
    {
        roster.Columns.Clear();
        unselectedRoster.Columns.Clear();
        ConfigureRoster();
        ConfigureUnselectedRoster();
        SortRosterRows();
        if (roster.CollectionView is { } view) view.SortDescriptions.Clear();
        if (teamPlayers.Count > 0) ApplyRosterFilter();
        RefreshBench();
        RefreshPitch();
    }

    void AddToBench(PlayerRecord player, int requestedSlot = -1)
    {
        int existingSlot = Array.FindIndex(substitutes, p => p?.Address == player.Address);
        int targetSlot = requestedSlot >= 0 ? requestedSlot : existingSlot >= 0 ? existingSlot : Array.FindIndex(substitutes, p => p is null);
        if (targetSlot < 0 || targetSlot >= MaxSubstitutes)
        {
            window.ShowMyClubMessage(Loc.F("A selection can contain at most {0} substitutes.", MaxSubstitutes));
            return;
        }
        if (existingSlot == targetSlot) return;
        if (substitutes[targetSlot] is not null)
        {
            if (existingSlot < 0)
            {
                if (assignments.TryGetValue(player.Address, out var starter) && substitutes[targetSlot] is { } replacement)
                {
                    assignments.Remove(player.Address);
                    assignments[replacement.Address] = new(replacement, starter.Position, starter.X, starter.Y);
                    substitutes[targetSlot] = player;
                    InvalidateSelectedPreset();
                    selectedPlayer = null;
                    showPositionTargets = false;
                    RefreshBench();
                    ApplyRosterFilter();
                    SaveCurrentComposition();
                    RefreshPitch();
                    return;
                }
                // The replaced substitute becomes available in the squad list.
                substitutes[targetSlot] = player;
            }
            else (substitutes[existingSlot], substitutes[targetSlot]) = (substitutes[targetSlot], substitutes[existingSlot]);
        }
        else
        {
            if (existingSlot >= 0) substitutes[existingSlot] = null;
            substitutes[targetSlot] = player;
        }
        InvalidateSelectedPreset();
        assignments.Remove(player.Address);
        selectedPlayer = null;
        showPositionTargets = false;
        RefreshBench();
        ApplyRosterFilter();
        SaveCurrentComposition();
        RefreshPitch();
    }

    void RemoveFromBench(int slot)
    {
        if (slot < 0 || slot >= substitutes.Length) return;
        if (substitutes[slot] is null) return;
        InvalidateSelectedPreset();
        substitutes[slot] = null;
        RefreshBench();
        ApplyRosterFilter();
        SaveCurrentComposition();
    }

    void RefreshBench()
    {
        substituteRows.Children.Clear();
        for (int i = 0; i < substitutes.Length; i++)
        {
            int slot = i;
            var player = substitutes[slot];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("38,60,*,Auto"), ColumnSpacing = 8, Height = 80 };
            row.Children.Add(new TextBlock { Text = $"R{slot + 1}", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center });
            var portrait = player is null ? new Border { Width = 54, Height = 54, Background = UiKit.SurfaceAlt, CornerRadius = new CornerRadius(27) } : BuildPortrait(player, 54);
            Grid.SetColumn(portrait, 1);
            row.Children.Add(portrait);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
            info.Children.Add(new TextBlock { Text = player?.DisplayName ?? Loc.S("Empty"), FontSize = 13, Foreground = player is null ? UiKit.TextMuted : UiKit.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis });
            if (player is not null)
            {
                string value = window.MyClubMetaEnabled
                    ? McaCalculator.IsGoalkeeper(player) ? "—" : ScoutingMetrics.McaRounded(player).ToString(Inv)
                    : player.CurrentAbility.ToString(Inv);
                info.Children.Add(new TextBlock { Text = Loc.F("{0} {1}", window.MyClubMetaEnabled ? "MCA" : "CA", value), FontSize = 12, Foreground = UiKit.TextMuted });
                string positions = string.Join(", ", Enum.GetValues<PlayerPosition>()
                    .Where(position => player.Position(position) > 10)
                    .OrderByDescending(position => player.Position(position))
                    .Select(PositionLabels.Short));
                info.Children.Add(new TextBlock { Text = positions, FontSize = 12, Foreground = UiKit.TextMuted, TextTrimming = TextTrimming.CharacterEllipsis });
            }
            Grid.SetColumn(info, 2);
            row.Children.Add(info);
            var slotBorder = new Border
            {
                Background = player is not null && selectedPlayer?.Address == player.Address ? UiKit.Brush("#7038DE") : Brushes.Transparent,
                BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(0, 0, 0, 1), Child = row, Padding = new Thickness(2),
            };
            if (player is not null) slotBorder.ContextMenu = PlayerMenu(player);
            DragDrop.SetAllowDrop(slotBorder, true);
            slotBorder.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                if (e.GetCurrentPoint(slotBorder).Properties.IsRightButtonPressed)
                {
                    return;
                }
                if (player is null || !e.GetCurrentPoint(slotBorder).Properties.IsLeftButtonPressed) return;
                SelectPlayer(player);
                BeginPlayerDrag(player, e);
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            slotBorder.AddHandler(DragDrop.DragOverEvent, (_, e) =>
                e.DragEffects = e.DataTransfer.TryGetValue(PlayerDragFormat) is not null ? DragDropEffects.Move : DragDropEffects.None);
            slotBorder.AddHandler(DragDrop.DropEvent, (_, e) =>
            {
                if (e.DataTransfer.TryGetValue(PlayerDragFormat) is { } text && ulong.TryParse(text, NumberStyles.HexNumber, Inv, out ulong address)
                    && teamPlayers.FirstOrDefault(p => p.Address == address) is { } draggedPlayer) AddToBench(draggedPlayer, slot);
                e.Handled = true;
            });
            substituteRows.Children.Add(slotBorder);
        }
    }

    void SelectPlayer(PlayerRecord? player)
    {
        selectedPlayer = player;
        foreach (var control in substituteRows.Children.OfType<Border>().Select((border, index) => (border, index)))
            control.border.Background = player is not null && substitutes[control.index]?.Address == player.Address
                ? UiKit.Brush("#7038DE") : Brushes.Transparent;
        selectedFormationSlotIndex = null;
        showPositionTargets = player is not null;
        RefreshPitch();
    }

    void Place(PlayerRecord player, double? x, double? y, PlayerPosition? chosenPosition)
    {
        if (activeFormationSlots.Count != MaxPitchPlayers)
        {
            window.ShowMyClubMessage(Loc.S("Choose a formation before placing players."));
            return;
        }
        InvalidateSelectedPreset();
        var desired = chosenPosition is { } pos
            ? NearestPitchSlot(activeFormationSlots, pos, x ?? activeFormationSlots.First(p => p.Position == pos).X, y ?? activeFormationSlots.First(p => p.Position == pos).Y)
            : NearestPitchSlot(x ?? .5, y ?? .5);
        int benchSlot = Array.FindIndex(substitutes, p => p?.Address == player.Address);
        double dropX = (x ?? desired.X) * PitchWidth;
        double dropY = (y ?? desired.Y) * PitchHeight;
        var displaced = assignments.Values.Where(a => a.Player.Address != player.Address)
                .OrderBy(a => Math.Pow(a.X * PitchWidth - dropX, 2) + Math.Pow(a.Y * PitchHeight - dropY, 2))
                .FirstOrDefault(a => Math.Abs(a.X * PitchWidth - dropX) <= MarkerWidth / 2 + 8
                    && Math.Abs(a.Y * PitchHeight - dropY) <= MarkerHeight / 2 + 8);
        if (displaced is not null)
        {
            if (benchSlot >= 0) substitutes[benchSlot] = displaced.Player;
            assignments.Remove(displaced.Player.Address);
            assignments[player.Address] = new(player, displaced.Position, displaced.X, displaced.Y);
            RefreshBench();
            selectedPlayer = player;
            showPositionTargets = false;
            ApplyRosterFilter();
            SaveCurrentComposition();
            RefreshPitch();
            return;
        }
        if (!assignments.ContainsKey(player.Address) && assignments.Count >= MaxPitchPlayers)
        {
            window.ShowMyClubMessage(Loc.F("A composition can contain at most {0} players.", MaxPitchPlayers));
            return;
        }
        var free = FindFreeCoordinates(desired.X, desired.Y, player.Address, chosenPosition);
        var assignment = assignments.GetValueOrDefault(player.Address);
        if (assignment is null) assignments[player.Address] = assignment = new(player, free.Position, free.X, free.Y);
        assignment.Player = player;
        assignment.Position = free.Position;
        assignment.X = free.X;
        assignment.Y = free.Y;
        if (benchSlot >= 0) substitutes[benchSlot] = null;
        RefreshBench();
        selectedPlayer = player;
        showPositionTargets = false;
        ApplyRosterFilter();
        SaveCurrentComposition();
        RefreshPitch();
    }

    (double X, double Y, PlayerPosition Position) FindFreeCoordinates(double x, double y, ulong exceptAddress, PlayerPosition? preferredPosition = null)
    {
        var choices = (preferredPosition is { } position ? activeFormationSlots.Where(p => p.Position == position) : activeFormationSlots)
            .OrderBy(p => Math.Pow((p.X - x) * PitchWidth, 2) + Math.Pow((p.Y - y) * PitchHeight, 2));
        foreach (var slot in choices)
            if (assignments.Values.Where(a => a.Player.Address != exceptAddress)
                .All(a => Math.Abs(slot.X - a.X) * PitchWidth >= MarkerWidth + 4
                    || Math.Abs(slot.Y - a.Y) * PitchHeight >= MarkerHeight + 4))
                return (slot.X, slot.Y, slot.Position);
        var fallback = activeFormationSlots
            .OrderBy(p => Math.Pow((p.X - x) * PitchWidth, 2) + Math.Pow((p.Y - y) * PitchHeight, 2))
            .FirstOrDefault(slot => assignments.Values.Where(a => a.Player.Address != exceptAddress)
                .All(a => Math.Abs(slot.X - a.X) * PitchWidth >= MarkerWidth + 4
                    || Math.Abs(slot.Y - a.Y) * PitchHeight >= MarkerHeight + 4));
        return fallback is null ? (x, y, preferredPosition ?? PlayerPosition.Striker) : (fallback.X, fallback.Y, fallback.Position);
    }

    MyClubPitchSlot NearestPitchSlot(double x, double y) => NearestPitchSlot(activeFormationSlots, null, x, y);

    static MyClubPitchSlot NearestPitchSlot(IReadOnlyList<MyClubPitchSlot> slots, PlayerPosition? position, double x, double y) => slots
        .Where(p => position is null || p.Position == position)
        .MinBy(p => Math.Pow((p.X - x) * PitchWidth, 2) + Math.Pow((p.Y - y) * PitchHeight, 2))!;

    void RefreshPitch()
    {
        foreach (var marker in pitchMarkers) pitch.Children.Remove(marker);
        pitchMarkers.Clear();
        ClearPositionSpots();
        if (buildingFormation) AddFormationChoiceSpots();
        else AddPositionSpots();
        if (!buildingFormation) foreach (var item in assignments.Values)
        {
            var mca = window.MyClubMetaEnabled
                ? McaCalculator.IsGoalkeeper(item.Player) ? "—" : ScoutingMetrics.McaRounded(item.Player).ToString(Inv)
                : item.Player.CurrentAbility.ToString(Inv);
            var text = new StackPanel { Spacing = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(BuildPortrait(item.Player, 50));
            text.Children.Add(new TextBlock { Text = item.Player.DisplayName, FontSize = 13, Foreground = UiKit.TextPrimary, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = MarkerWidth - 8 });
            text.Children.Add(new TextBlock { Text = mca, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, HorizontalAlignment = HorizontalAlignment.Center });
            var marker = new Border
            {
                Width = MarkerWidth, Height = MarkerHeight, Padding = new Thickness(4, 3), CornerRadius = new CornerRadius(5),
                Background = UiKit.Brush("#111827"),
                BorderBrush = UiKit.Brush(selectedPlayer?.Position(item.Position) > 10 ? "#4ADE80" : "#334155"),
                BorderThickness = new Thickness(selectedPlayer?.Position(item.Position) > 10 ? 2 : 1), Child = text,
            };
            marker.ContextMenu = PlayerMenu(item.Player);
            item.Marker = marker;
            marker.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(marker).Properties.IsRightButtonPressed)
                {
                    return;
                }
                if (!e.GetCurrentPoint(marker).Properties.IsLeftButtonPressed) return;
                if (selectedPlayer is { } incoming && incoming.Address != item.Player.Address
                    && !assignments.ContainsKey(incoming.Address))
                {
                    Place(incoming, item.X, item.Y, item.Position);
                    e.Handled = true;
                    return;
                }
                SelectPlayer(item.Player);
                BeginPlayerDrag(item.Player, e);
            };
            Canvas.SetLeft(marker, item.X * PitchWidth - MarkerWidth / 2);
            Canvas.SetTop(marker, item.Y * PitchHeight - MarkerHeight / 2);
            pitch.Children.Add(marker);
            pitchMarkers.Add(marker);
        }
    }

    void ClearPositionSpots()
    {
        foreach (var spot in positionSpots) pitch.Children.Remove(spot);
        positionSpots.Clear();
    }

    void AddPositionSpots()
    {
        ClearPositionSpots();
        if (activeFormationSlots.Count != MaxPitchPlayers) return;
        var chosen = selectedPlayer;
        int insertAt = pitch.Children.Count - pitchMarkers.Count;
        foreach (var spot in activeFormationSlots)
        {
            int rating = chosen?.Position(spot.Position) ?? 0;
            bool playable = showPositionTargets && rating > 10;
            var target = new Button
            {
                Content = PositionLabels.Short(spot.Position),
                Width = 38, Height = 24, MinWidth = 38, MinHeight = 24,
                Padding = new Thickness(1), FontSize = 9.5, FontWeight = FontWeight.SemiBold,
                CornerRadius = new CornerRadius(5),
                Background = UiKit.Brush(playable ? "#174E3C" : "#14231F"),
                Foreground = UiKit.Brush(playable ? "#BBF7D0" : "#6B8B80"),
                BorderBrush = UiKit.Brush(playable ? "#4ADE80" : "#31554A"),
                BorderThickness = new Thickness(playable ? 2 : 1), Opacity = playable ? 1 : .72,
            };
            ToolTip.SetTip(target, Loc.F("{0}: {1}/20", Loc.S(PitchLayout.Positions.First(p => p.Position == spot.Position).Label), rating));
            target.Click += (_, _) =>
            {
                if (selectedPlayer is { } player) Place(player, spot.X, spot.Y, spot.Position);
            };
            int slotIndex = activeFormationSlots.IndexOf(spot);
            WireFormationSpot(target, slotIndex);
            Canvas.SetLeft(target, spot.X * PitchWidth - 19);
            Canvas.SetTop(target, spot.Y * PitchHeight - 12);
            pitch.Children.Insert(insertAt++, target);
            positionSpots.Add(target);
        }
    }

    void AddActiveFormationHandles(ref int insertAt)
    {
        for (int i = 0; i < activeFormationSlots.Count; i++)
        {
            var spot = activeFormationSlots[i];
            if (PitchSlots.Any(candidate => Math.Abs(candidate.X - spot.X) < .001 && Math.Abs(candidate.Y - spot.Y) < .001)) continue;
            bool isSelected = selectedFormationSlotIndex == i;
            var target = new Button
            {
                Content = PositionLabels.Short(spot.Position),
                Width = 38, Height = 24, MinWidth = 38, MinHeight = 24,
                Padding = new Thickness(1), FontSize = 9.5, FontWeight = FontWeight.SemiBold,
                CornerRadius = new CornerRadius(5),
                Background = UiKit.Brush(isSelected ? "#1D4ED8" : "#174E3C"),
                Foreground = UiKit.Brush("#BBF7D0"),
                BorderBrush = UiKit.Brush(isSelected ? "#93C5FD" : "#4ADE80"),
                BorderThickness = new Thickness(isSelected ? 3 : 2),
            };
            ToolTip.SetTip(target, Loc.S("Drag to move this formation position. Right-click to remove it while building."));
            int index = i;
            WireFormationSpot(target, index);
            target.Click += (_, _) =>
            {
                if (selectedFormationSlotIndex is { } source) MoveFormationSlotTo(source, spot);
                else if (selectedPlayer is { } player) Place(player, spot.X, spot.Y, spot.Position);
                else SelectFormationSlot(index);
            };
            Canvas.SetLeft(target, spot.X * PitchWidth - 19);
            Canvas.SetTop(target, spot.Y * PitchHeight - 12);
            pitch.Children.Insert(insertAt++, target);
            positionSpots.Add(target);
        }
    }

    void StartFormationSpotDrag(Control target, int index, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(target).Properties.IsLeftButtonPressed) return;
        if (buildingFormation && index < activeFormationSlots.Count
            && activeFormationSlots[index].Position == PlayerPosition.Goalkeeper)
        {
            window.ShowMyClubMessage(Loc.S("The goalkeeper position cannot be moved."));
            return;
        }
        draggedFormationSpot = target;
        formationPressPoint = e.GetPosition(pitch);
        draggedFormationSpotMoved = false;
        ShowFormationDragPreview(activeFormationSlots[index].Position, e.GetPosition(dragSurface));
        e.Pointer.Capture(target);
    }

    void WireFormationSpot(Control target, int index)
    {
        target.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(target).Properties.IsRightButtonPressed)
            {
                RemoveFormationSlot(index, e);
                return;
            }
            StartFormationSpotDrag(target, index, e);
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        target.AddHandler(InputElement.PointerMovedEvent, (_, e) =>
        {
            if (!ReferenceEquals(draggedFormationSpot, target) || !e.GetCurrentPoint(target).Properties.IsLeftButtonPressed) return;
            var now = e.GetPosition(pitch);
            if (index < activeFormationSlots.Count)
                ShowFormationDragPreview(activeFormationSlots[index].Position, e.GetPosition(dragSurface));
            if (!draggedFormationSpotMoved && Math.Abs(now.X - formationPressPoint.X) + Math.Abs(now.Y - formationPressPoint.Y) < 8) return;
            draggedFormationSpotMoved = true;
            MoveFormationSpot(index, target, now);
            if (index < activeFormationSlots.Count)
                ShowFormationDragPreview(activeFormationSlots[index].Position, e.GetPosition(dragSurface));
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        target.AddHandler(InputElement.PointerReleasedEvent, (_, e) =>
        {
            if (!ReferenceEquals(draggedFormationSpot, target)) return;
            bool moved = draggedFormationSpotMoved;
            if (moved) e.Pointer.Capture(null);
            draggedFormationSpot = null;
            draggedFormationSpotMoved = false;
            ClearFormationDragPreview();
            if (!moved) return;
            selectedFormationSlotIndex = null;
            InvalidateSelectedPreset();
            SaveCurrentComposition();
            RefreshPitch();
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
    }

    void RemoveFormationSlot(int index, PointerPressedEventArgs e)
    {
        if (!buildingFormation || index < 0 || index >= activeFormationSlots.Count) return;
        var spot = activeFormationSlots[index];
        if (spot.Position == PlayerPosition.Goalkeeper)
        {
            window.ShowMyClubMessage(Loc.S("The goalkeeper position cannot be removed."));
            e.Handled = true;
            return;
        }
        InvalidateSelectedPreset();
        activeFormationSlots.RemoveAt(index);
        selectedFormationSlotIndex = null;
        var assigned = assignments.Values.FirstOrDefault(a => Math.Abs(a.X - spot.X) < .001 && Math.Abs(a.Y - spot.Y) < .001);
        if (assigned is not null) assignments.Remove(assigned.Player.Address);
        ApplyRosterFilter();
        UpdateFormationUi();
        SaveCurrentComposition();
        RefreshPitch();
        e.Handled = true;
    }

    void AddFormationChoiceSpots()
    {
        ClearPositionSpots();
        int insertAt = pitch.Children.Count - pitchMarkers.Count;
        foreach (var spot in PitchSlots)
        {
            int activeIndex = activeFormationSlots.FindIndex(p => Math.Abs(p.X - spot.X) < .001 && Math.Abs(p.Y - spot.Y) < .001);
            bool alreadyAdded = activeIndex >= 0;
            bool isSelected = alreadyAdded && selectedFormationSlotIndex == activeIndex;
            int rating = selectedPlayer?.Position(spot.Position) ?? 0;
            bool playable = showPositionTargets && rating > 10;
            var target = new Button
            {
                Content = PositionLabels.Short(spot.Position),
                Width = 38, Height = 24, MinWidth = 38, MinHeight = 24,
                Padding = new Thickness(1), FontSize = 9.5, FontWeight = FontWeight.SemiBold,
                CornerRadius = new CornerRadius(5),
                Background = UiKit.Brush(isSelected ? "#1D4ED8" : alreadyAdded || playable ? "#174E3C" : "#14231F"),
                Foreground = UiKit.Brush(alreadyAdded || playable ? "#BBF7D0" : "#6B8B80"),
                BorderBrush = UiKit.Brush(isSelected ? "#93C5FD" : alreadyAdded || playable ? "#4ADE80" : "#31554A"),
                BorderThickness = new Thickness(isSelected ? 3 : alreadyAdded || playable ? 2 : 1), Opacity = alreadyAdded || playable ? 1 : .82,
            };
            target.Click += (_, _) =>
            {
                if (selectedFormationSlotIndex is { } source && !alreadyAdded) MoveFormationSlotTo(source, spot);
                else if (alreadyAdded && selectedPlayer is { } player) Place(player, spot.X, spot.Y, spot.Position);
                else if (alreadyAdded) SelectFormationSlot(activeIndex);
                else if (activeFormationSlots.Count < MaxPitchPlayers) AddFormationSlot(spot);
            };
            if (alreadyAdded) WireFormationSpot(target, activeIndex);
            Canvas.SetLeft(target, spot.X * PitchWidth - 19);
            Canvas.SetTop(target, spot.Y * PitchHeight - 12);
            pitch.Children.Insert(insertAt++, target);
            positionSpots.Add(target);
        }
        AddActiveFormationHandles(ref insertAt);
    }

    void AddFormationSlot(MyClubPitchSlot slot)
    {
        if (activeFormationSlots.Count >= MaxPitchPlayers
            || activeFormationSlots.Any(p => Math.Abs(p.X - slot.X) < .001 && Math.Abs(p.Y - slot.Y) < .001)) return;
        InvalidateSelectedPreset();
        activeFormationSlots.Add(slot);
        selectedFormationSlotIndex = null;
        if (activeFormationSlots.Count == MaxPitchPlayers) buildingFormation = true;
        UpdateFormationUi();
        SaveCurrentComposition();
        RefreshPitch();
    }

    void UpdateFormationUi()
    {
        formationProgress.Text = buildingFormation && activeFormationSlots.Count == MaxPitchPlayers && !activeFormationSlots.Any(s => s.Position == PlayerPosition.Goalkeeper)
            ? Loc.S("Add a goalkeeper position before confirming")
            : buildingFormation && activeFormationSlots.Count == MaxPitchPlayers
            ? Loc.S("Select a position, then a free zone to move it")
            : buildingFormation
                ? Loc.F("Choose positions: {0}/{1}", activeFormationSlots.Count, MaxPitchPlayers)
                : Loc.F("Formation ready ({0} positions)", activeFormationSlots.Count);
        customFormationButton.Content = Loc.S(activeFormationSlots.Count == MaxPitchPlayers
            ? buildingFormation ? "Confirm" : "Edit formation"
            : buildingFormation ? "Confirm" : "Edit formation");
        bool hasGoalkeeper = activeFormationSlots.Any(s => s.Position == PlayerPosition.Goalkeeper);
        customFormationButton.IsEnabled = !buildingFormation || activeFormationSlots.Count == MaxPitchPlayers && hasGoalkeeper;
        bool hasFormation = activeFormationSlots.Count == MaxPitchPlayers && hasGoalkeeper;
        bool available = teamPlayers.Count > 0;
        bool showPitch = available && (buildingFormation || hasFormation);
        formationPanel.IsVisible = showPitch;
        substitutePanel.IsVisible = hasFormation && !buildingFormation;
        unselectedPanel.IsVisible = available && !buildingFormation;
        if (compactLayout)
        {
            contentGrid.ColumnDefinitions[1].Width = substitutePanel.IsVisible ? new GridLength(304) : new GridLength(0);
            contentGrid.ColumnDefinitions[2].Width = unselectedPanel.IsVisible ? new GridLength(281) : new GridLength(0);
        }
        else
        {
            contentGrid.ColumnDefinitions[0].Width = showPitch ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            contentGrid.ColumnDefinitions[1].Width = new GridLength(1.45, GridUnitType.Star);
        }
        if (pitchAndBench.ColumnDefinitions.Count > 1)
            pitchAndBench.ColumnDefinitions[1].Width = substitutePanel.IsVisible ? GridLength.Auto : new GridLength(0);
        formationControlsPanel.IsVisible = buildingFormation;
        selectionTools.IsVisible = hasFormation && !buildingFormation;
        squadHeader.IsVisible = !buildingFormation;
        rosterSearchRow.IsVisible = !buildingFormation;
        editFormationButton.Content = Loc.S(hasFormation ? "Edit formation" : "Add formation");
        editFormationButton.IsVisible = available && !buildingFormation;
        clearSelectionButton.IsVisible = hasFormation && !buildingFormation;
        roster.IsEnabled = available && !buildingFormation;
        roster.Opacity = 1;
        roster.IsVisible = !buildingFormation;
        unselectedRoster.IsVisible = !buildingFormation;
        search.IsEnabled = available && !buildingFormation;
        if (available && (roster.ItemsSource is null || unselectedRoster.ItemsSource is null)) ApplyRosterFilter();
    }

    void RefreshFormationPicker(string? selectedName = null)
    {
        selectedName ??= (formationPicker.SelectedItem as FormationChoice)?.Name;
        var choices = BasicFormations.Concat(MyClubFormationStore.Read().Select(f =>
            new FormationChoice(f.Name, f.Slots.Select(s => new MyClubPitchSlot(s.Position, s.X, s.Y)).ToArray(), IsSaved: true))).ToArray();
        updatingFormationPicker = true;
        formationPicker.ItemsSource = choices;
        formationPicker.SelectedItem = selectedName is null ? null : choices.FirstOrDefault(c => c.Name == selectedName);
        updatingFormationPicker = false;
    }

    void SaveFormation()
    {
        if (activeFormationSlots.Count != MaxPitchPlayers)
        {
            window.ShowMyClubMessage(Loc.S("Complete all 11 positions before saving the formation."));
            return;
        }
        if (!activeFormationSlots.Any(s => s.Position == PlayerPosition.Goalkeeper))
        {
            window.ShowMyClubMessage(Loc.S("A formation must include a goalkeeper position."));
            return;
        }
        string name = formationName.Text?.Trim() ?? "";
        if (name.Length == 0)
        {
            window.ShowMyClubMessage(Loc.S("Enter a formation name."));
            return;
        }
        if (BasicFormations.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            window.ShowMyClubMessage(Loc.S("Choose a different name from the built-in formations."));
            return;
        }
        try
        {
            var saved = MyClubFormationStore.Read().Where(f => !string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            saved.Add(new(name, activeFormationSlots.Select(s => new MyClubPitchPresetSlot(s.Position, s.X, s.Y)).ToArray()));
            MyClubFormationStore.Write(saved);
            RefreshFormationPicker(name);
            window.ShowMyClubMessage(Loc.S("Formation saved on this computer."));
        }
        catch (Exception ex) { window.ShowMyClubMessage(UserMessage.For(ex)); }
    }

    void DeleteFormationTemplate(string name)
    {
        try
        {
            MyClubFormationStore.Write(MyClubFormationStore.Read()
                .Where(f => !string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)).ToList());
            RefreshFormationPicker();
            window.ShowMyClubMessage(Loc.S("Formation template deleted."));
        }
        catch (Exception ex) { window.ShowMyClubMessage(UserMessage.For(ex)); }
    }

    void ApplySelectedFormation()
    {
        if (formationPicker.SelectedItem is not FormationChoice choice) return;
        InvalidateSelectedPreset();
        SaveCurrentComposition();
        var players = assignments.Values.Select(a => a.Player).ToArray();
        activeFormationSlots.Clear();
        activeFormationSlots.AddRange(choice.Slots);
        assignments.Clear();
        foreach (var player in players.Take(MaxPitchPlayers))
        {
            var free = FindFreeCoordinates(.5, .5, player.Address);
            assignments[player.Address] = new(player, free.Position, free.X, free.Y);
        }
        selectedPlayer = null;
        selectedPresetName = null;
        showPositionTargets = false;
        selectedFormationSlotIndex = null;
        buildingFormation = true;
        UpdateFormationUi();
        SaveCurrentComposition();
        RefreshPitch();
    }

    void BeginCustomFormation()
    {
        SaveCurrentComposition();
        editorBackupSlots = activeFormationSlots.ToList();
        editorBackupPlayers = assignments.Values.Select(a => new PitchAssignment(a.Player, a.Position, a.X, a.Y)).ToList();
        editorBackupSubstitutes = substitutes.ToArray();
        editorBackupPreset = selectedPresetName;
        selectedPlayer = null;
        buildingFormation = true;
        showPositionTargets = false;
        formationPicker.SelectedItem = null;
        UpdateFormationUi();
        SaveCurrentComposition();
        RefreshPitch();
    }

    void CancelFormationEdit()
    {
        activeFormationSlots.Clear();
        if (editorBackupSlots is not null) activeFormationSlots.AddRange(editorBackupSlots);
        assignments.Clear();
        foreach (var a in editorBackupPlayers) assignments[a.Player.Address] = a;
        Array.Clear(substitutes);
        Array.Copy(editorBackupSubstitutes, substitutes, Math.Min(editorBackupSubstitutes.Length, substitutes.Length));
        selectedPresetName = editorBackupPreset;
        editorBackupSlots = null;
        buildingFormation = false;
        selectedFormationSlotIndex = null;
        selectedPlayer = null;
        showPositionTargets = false;
        RefreshPresets();
        ApplyRosterFilter();
        RefreshBench();
        UpdateFormationUi();
        RefreshPitch();
    }

    void DeleteFormation()
    {
        if (selectedClub is not null && selectedTeam is not null)
        {
            try { MyClubWorkspaceStore.Delete(ClubTeamKey(selectedClub, TeamIndex(selectedClub, selectedTeam))); }
            catch (Exception ex) { window.ShowMyClubMessage(UserMessage.For(ex)); return; }
        }
        InvalidateSelectedPreset();
        activeFormationSlots.Clear();
        assignments.Clear();
        selectedFormationSlotIndex = null;
        ApplyRosterFilter();
        SaveCurrentComposition();
        selectedPlayer = null;
        selectedPresetName = null;
        buildingFormation = false;
        editorBackupSlots = null;
        selectedFormationSlotIndex = null;
        showPositionTargets = false;
        formationPicker.SelectedItem = null;
        formationName.Text = "";
        UpdateFormationUi();
        SaveCurrentComposition();
        RefreshPitch();
    }

    void ClearSelection()
    {
        InvalidateSelectedPreset();
        assignments.Clear();
        Array.Clear(substitutes);
        selectedPlayer = null;
        showPositionTargets = false;
        selectedFormationSlotIndex = null;
        ApplyRosterFilter();
        RefreshBench();
        RefreshPitch();
        SaveCurrentComposition();
        RefreshPresets();
    }

    void BeginPlayerDrag(PlayerRecord player, PointerPressedEventArgs e)
    {
        pointerDragPlayer = player;
        pointerDragStart = e.GetPosition(Root);
        pointerDragMoved = false;
        ShowDragPreview(player, e.GetPosition(dragSurface));
        e.Pointer.Capture(Root);
        e.Handled = true;
    }

    ContextMenu PlayerMenu(PlayerRecord player)
    {
        var open = new MenuItem { Header = Loc.S("Open Player") };
        open.Click += (_, _) => window.OpenMyClubPlayer(player);
        return new ContextMenu { Items = { open } };
    }

    void FinishPlayerDrag(PlayerRecord player, PointerEventArgs e)
    {
        static bool Inside(Control control, PointerEventArgs args)
        {
            var point = args.GetPosition(control);
            return control.IsVisible && point.X >= 0 && point.Y >= 0
                && point.X < control.Bounds.Width && point.Y < control.Bounds.Height;
        }
        if (!buildingFormation && Inside(pitch, e))
        {
            var point = e.GetPosition(pitch);
            if (assignments.TryGetValue(player.Address, out var assignment) && assignment.Marker is { } marker)
            {
                draggedMarkerMoved = false;
                MoveMarker(marker, point);
                if (draggedMarkerMoved)
                {
                    InvalidateSelectedPreset();
                    SaveCurrentComposition();
                }
                RefreshPitch();
            }
            else Place(player, point.X / PitchWidth, point.Y / PitchHeight, null);
            return;
        }
        if (!buildingFormation && Inside(substituteDropZone, e))
        {
            int slot = substituteRows.Children.Select((control, index) => (control, index))
                .Where(pair => Inside(pair.control, e)).Select(pair => pair.index).DefaultIfEmpty(-1).First();
            AddToBench(player, slot);
            return;
        }
        DataGrid? targetGrid = Inside(roster, e) ? roster : Inside(unselectedRoster, e) ? unselectedRoster : null;
        if (targetGrid is not null)
        {
            int slot = Array.FindIndex(substitutes, p => p?.Address == player.Address);
            if (slot >= 0)
            {
                var hit = targetGrid.InputHitTest(e.GetPosition(targetGrid)) as Visual;
                var row = hit as DataGridRow ?? hit?.FindAncestorOfType<DataGridRow>();
                if (row?.DataContext is MyClubRosterRow target)
                {
                    substitutes[slot] = target.Player;
                    InvalidateSelectedPreset();
                    selectedPlayer = null;
                    showPositionTargets = false;
                    RefreshBench();
                    ApplyRosterFilter();
                    RefreshPitch();
                    SaveCurrentComposition();
                }
                else RemoveFromBench(slot);
            }
            else if (assignments.Remove(player.Address))
            {
                InvalidateSelectedPreset();
                selectedPlayer = null;
                showPositionTargets = false;
                ApplyRosterFilter();
                RefreshPitch();
                SaveCurrentComposition();
            }
        }
    }

    void ClearDragPreview()
    {
        if (dragPreview is null) return;
        dragSurface.Children.Remove(dragPreview);
        dragPreview = null;
    }

    void ShowFormationDragPreview(PlayerPosition position, Point point)
    {
        if (formationDragPreview is null)
        {
            formationDragPreview = new Border
            {
                Width = 44, Height = 28, CornerRadius = new CornerRadius(5),
                Background = UiKit.Brush("#174E3C"), BorderBrush = UiKit.Brush("#4ADE80"),
                BorderThickness = new Thickness(2), IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = PositionLabels.Short(position), FontSize = 10, FontWeight = FontWeight.Bold,
                    Foreground = UiKit.Brush("#BBF7D0"), HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            dragSurface.Children.Add(formationDragPreview);
        }
        else if (formationDragPreview is Border { Child: TextBlock label })
        {
            label.Text = PositionLabels.Short(position);
        }
        Canvas.SetLeft(formationDragPreview, point.X + 12);
        Canvas.SetTop(formationDragPreview, point.Y + 12);
    }

    void ClearFormationDragPreview()
    {
        if (formationDragPreview is null) return;
        dragSurface.Children.Remove(formationDragPreview);
        formationDragPreview = null;
    }

    void UpdateOccupiedPositionHighlights()
    {
        foreach (var item in assignments.Values)
        {
            if (item.Marker is not Border marker) continue;
            bool playable = selectedPlayer?.Position(item.Position) > 10;
            marker.BorderBrush = UiKit.Brush(playable ? "#4ADE80" : "#334155");
            marker.BorderThickness = new Thickness(playable ? 2 : 1);
        }
    }

    void ShowDragPreview(PlayerRecord player, Point point)
    {
        if (dragPreview is null)
        {
            dragPreview = BuildPortrait(player, 42);
            dragPreview.IsHitTestVisible = false;
            dragSurface.Children.Add(dragPreview);
        }
        Canvas.SetLeft(dragPreview, point.X - 21);
        Canvas.SetTop(dragPreview, point.Y - 21);
    }

    void MoveMarker(Control marker, Point point)
    {
        var assignment = assignments.Values.FirstOrDefault(a => ReferenceEquals(a.Marker, marker));
        if (assignment is null) return;
        var slot = NearestPitchSlot(point.X / PitchWidth, point.Y / PitchHeight);
        if (Math.Abs(assignment.X - slot.X) < .001 && Math.Abs(assignment.Y - slot.Y) < .001) return;
        var occupant = assignments.Values.FirstOrDefault(a => a != assignment
            && Math.Abs(a.X - slot.X) < .001 && Math.Abs(a.Y - slot.Y) < .001);
        if (occupant is not null)
        {
            occupant.X = assignment.X;
            occupant.Y = assignment.Y;
            occupant.Position = assignment.Position;
            if (occupant.Marker is { } otherMarker)
            {
                Canvas.SetLeft(otherMarker, occupant.X * PitchWidth - MarkerWidth / 2);
                Canvas.SetTop(otherMarker, occupant.Y * PitchHeight - MarkerHeight / 2);
            }
        }
        draggedMarkerMoved = true;
        assignment.X = slot.X;
        assignment.Y = slot.Y;
        assignment.Position = slot.Position;
        Canvas.SetLeft(marker, assignment.X * PitchWidth - MarkerWidth / 2);
        Canvas.SetTop(marker, assignment.Y * PitchHeight - MarkerHeight / 2);
    }

    void MoveFormationSpot(int index, Control marker, Point point)
    {
        if (index < 0 || index >= activeFormationSlots.Count) return;
        var destination = PitchSlots
            .OrderBy(p => Math.Pow((p.X * PitchWidth - point.X), 2) + Math.Pow((p.Y * PitchHeight - point.Y), 2))
            .FirstOrDefault(candidate => activeFormationSlots.Select((slot, i) => (slot, i))
                .All(pair => pair.i == index || Math.Abs(pair.slot.X - candidate.X) > .001 || Math.Abs(pair.slot.Y - candidate.Y) > .001));
        if (destination is null) return;
        ReplaceFormationSlot(index, destination);
        if (marker is Button button) button.Content = PositionLabels.Short(destination.Position);
        Canvas.SetLeft(marker, destination.X * PitchWidth - 19);
        Canvas.SetTop(marker, destination.Y * PitchHeight - 12);
    }

    void SelectFormationSlot(int index)
    {
        if (index < 0 || index >= activeFormationSlots.Count) return;
        if (buildingFormation && activeFormationSlots[index].Position == PlayerPosition.Goalkeeper)
        {
            window.ShowMyClubMessage(Loc.S("The goalkeeper position cannot be moved."));
            return;
        }
        selectedFormationSlotIndex = selectedFormationSlotIndex == index ? null : index;
        RefreshPitch();
    }

    void MoveFormationSlotTo(int index, MyClubPitchSlot destination)
    {
        if (index < 0 || index >= activeFormationSlots.Count) return;
        if (buildingFormation && activeFormationSlots[index].Position == PlayerPosition.Goalkeeper)
        {
            window.ShowMyClubMessage(Loc.S("The goalkeeper position cannot be moved."));
            return;
        }
        if (activeFormationSlots.Where((_, i) => i != index).Any(slot =>
            Math.Abs(slot.X - destination.X) < .001 && Math.Abs(slot.Y - destination.Y) < .001))
        {
            window.ShowMyClubMessage(Loc.S("That position is already in the formation."));
            return;
        }
        InvalidateSelectedPreset();
        ReplaceFormationSlot(index, destination);
        selectedFormationSlotIndex = null;
        SaveCurrentComposition();
        RefreshPitch();
    }

    void ReplaceFormationSlot(int index, MyClubPitchSlot destination)
    {
        var old = activeFormationSlots[index];
        var assignment = assignments.Values.FirstOrDefault(a => Math.Abs(a.X - old.X) < .001 && Math.Abs(a.Y - old.Y) < .001);
        activeFormationSlots[index] = destination;
        if (assignment is null) return;
        assignment.X = destination.X;
        assignment.Y = destination.Y;
        assignment.Position = destination.Position;
    }

    Control BuildPortrait(PlayerRecord player, double size)
    {
        var initials = string.Join("", player.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(s => char.ToUpperInvariant(s[0])));
        var fallback = new TextBlock
        {
            Text = initials, FontSize = Math.Max(10, size * .32), FontWeight = FontWeight.SemiBold,
            Foreground = UiKit.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var image = window.MyClubGraphics.Image("person", player.Id, size);
        fallback.IsVisible = image.Source is null;
        image.PropertyChanged += (_, e) =>
        {
            if (e.Property == Image.SourceProperty) fallback.IsVisible = image.Source is null;
        };
        var content = new Grid();
        content.Children.Add(fallback);
        content.Children.Add(image);
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), ClipToBounds = true,
            Background = UiKit.SurfaceAlt, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = content,
        };
    }

    void RefreshPresets()
    {
        if (selectedClub is null || selectedTeam is null)
        {
            updatingPickers = true;
            presetPicker.ItemsSource = null;
            presetPicker.SelectedItem = null;
            loadPresetButton.IsEnabled = false;
            updatingPickers = false;
            return;
        }
        var key = ClubTeamKey(selectedClub, TeamIndex(selectedClub, selectedTeam));
        var options = MyClubPresetStore.Read().Where(p => p.ClubTeamKey == key).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(p => new PresetChoice(p.Name)).ToArray();
        updatingPickers = true;
        presetPicker.ItemsSource = options;
        var current = options.FirstOrDefault(p => p.Name == selectedPresetName);
        presetPicker.SelectedItem = current;
        if (current is null) selectedPresetName = null;
        loadPresetButton.IsEnabled = current is not null;
        updatingPickers = false;
    }

    void InvalidateSelectedPreset()
    {
        selectedPresetName = null;
        loadPresetButton.IsEnabled = false;
        if (presetPicker.SelectedItem is null) return;
        updatingPickers = true;
        presetPicker.SelectedItem = null;
        updatingPickers = false;
    }

    void SaveCurrentComposition()
    {
        if (buildingFormation || selectedClub is null || selectedTeam is null) return;
        var key = ClubTeamKey(selectedClub, TeamIndex(selectedClub, selectedTeam));
        sessionFormationDrafts[key] = activeFormationSlots.Select(s => new MyClubPitchSlot(s.Position, s.X, s.Y)).ToList();
        sessionDrafts[key] = assignments.Values.Where(a => a.Player.Id is not null)
            .Select(a => new MyClubPresetPlayer(a.Player.Id!.Value, a.Position, a.X, a.Y)).ToList();
        sessionSubstituteDrafts[key] = substitutes.Select(p => p?.Id).ToList();
        if (!buildingFormation && activeFormationSlots.Count == MaxPitchPlayers)
        {
            var sheet = new MyClubPreset(key, "", sessionDrafts[key],
                activeFormationSlots.Select(s => new MyClubPitchPresetSlot(s.Position, s.X, s.Y)).ToList(),
                sessionSubstituteDrafts[key]);
            try { MyClubWorkspaceStore.Save(sheet); }
            catch (Exception ex) { window.ShowMyClubMessage(UserMessage.For(ex)); }
        }
    }

    void RestoreCurrentComposition()
    {
        if (selectedClub is null || selectedTeam is null) return;
        var key = ClubTeamKey(selectedClub, TeamIndex(selectedClub, selectedTeam));
        activeFormationSlots.Clear();
        Array.Clear(substitutes);
        // Older versions stored named selections only. Restore the most recently saved
        // valid selection when no local workspace has been recorded yet.
        var workspace = MyClubWorkspaceStore.Read(key);
        if (workspace is { Players.Count: > 0 }
            && workspace.Players.GroupBy(player => (player.X, player.Y)).Any(group => group.Count() > 1))
        {
            var recoverableSelection = MyClubPresetStore.Read().LastOrDefault(preset => preset.ClubTeamKey == key
                && preset.Players.Count >= MaxPitchPlayers
                && preset.Formation is { Count: MaxPitchPlayers } formation
                && formation.Any(slot => slot.Position == PlayerPosition.Goalkeeper)
                && !preset.Players.GroupBy(player => (player.X, player.Y)).Any(group => group.Count() > 1));
            if (recoverableSelection is not null)
            {
                workspace = recoverableSelection;
                selectedPresetName = recoverableSelection.Name;
            }
        }
        if (workspace is null && !sessionFormationDrafts.ContainsKey(key))
        {
            workspace = MyClubPresetStore.Read().LastOrDefault(p => p.ClubTeamKey == key &&
                (p.Formation is { Count: MaxPitchPlayers } f && f.Any(s => s.Position == PlayerPosition.Goalkeeper)
                || p.Formation is null && p.Players.Count >= MaxPitchPlayers &&
                    p.Players.Take(MaxPitchPlayers).Any(s => s.Position == PlayerPosition.Goalkeeper)));
            if (workspace is not null)
            {
                selectedPresetName = workspace.Name;
                if (workspace.Formation is null)
                    workspace = workspace with { Formation = workspace.Players.Take(MaxPitchPlayers)
                        .Select(p => new MyClubPitchPresetSlot(p.Position, p.X, p.Y)).ToList() };
            }
        }
        if (!sessionFormationDrafts.ContainsKey(key) && workspace is { } sheet
            && sheet.Formation is { Count: MaxPitchPlayers } formation
            && formation.Any(s => s.Position == PlayerPosition.Goalkeeper))
        {
            sessionFormationDrafts[key] = formation.Select(s => new MyClubPitchSlot(s.Position, s.X, s.Y)).ToList();
            sessionDrafts[key] = sheet.Players.ToList();
            sessionSubstituteDrafts[key] = sheet.Substitutes?.ToList() ?? [];
        }
        if (sessionFormationDrafts.TryGetValue(key, out var savedFormation))
            activeFormationSlots.AddRange(savedFormation.Take(MaxPitchPlayers));
        buildingFormation = false;
        var byId = teamPlayers.Where(p => p.Id is not null).ToDictionary(p => p.Id!.Value);
        if (sessionSubstituteDrafts.TryGetValue(key, out var substituteIds))
            for (int i = 0; i < Math.Min(substituteIds.Count, MaxSubstitutes); i++)
                if (substituteIds[i] is { } id && byId.TryGetValue(id, out var player)) substitutes[i] = player;
        if (buildingFormation || !sessionDrafts.TryGetValue(key, out var saved)) return;
        foreach (var slot in saved)
            if (byId.TryGetValue(slot.PlayerId, out var player))
            {
                if (assignments.Count >= MaxPitchPlayers) break;
                var free = FindFreeCoordinates(slot.X, slot.Y, player.Address, slot.Position);
                assignments[player.Address] = new(player, slot.Position, free.X, free.Y);
            }
    }

    void SavePreset()
    {
        if (selectedClub is null || selectedTeam is null) return;
        string name = presetName.Text?.Trim() ?? "";
        if (name.Length == 0) { window.ShowMyClubMessage(Loc.S("Enter a selection name.")); return; }
        var key = ClubTeamKey(selectedClub, TeamIndex(selectedClub, selectedTeam));
        var all = MyClubPresetStore.Read().Where(p => !(p.ClubTeamKey == key && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))).ToList();
        var saved = new MyClubPreset(key, name, assignments.Values
            .Where(a => a.Player.Id is not null)
            .Select(a => new MyClubPresetPlayer(a.Player.Id!.Value, a.Position, a.X, a.Y)).ToList(),
            activeFormationSlots.Select(s => new MyClubPitchPresetSlot(s.Position, s.X, s.Y)).ToList(),
            substitutes.Select(p => p?.Id).ToList());
        all.Add(saved);
        try
        {
            MyClubPresetStore.Write(all);
            selectedPresetName = name;
            RefreshPresets();
            presetPicker.SelectedItem = presetPicker.Items.Cast<PresetChoice>().FirstOrDefault(p => p.Name == name);
            window.ShowMyClubMessage(Loc.S("Selection saved on this computer."));
        }
        catch (Exception ex) { window.ShowMyClubMessage(UserMessage.For(ex)); }
    }

    void DeletePreset()
    {
        if (selectedClub is null || selectedTeam is null || presetPicker.SelectedItem is not PresetChoice choice) return;
        var key = ClubTeamKey(selectedClub, TeamIndex(selectedClub, selectedTeam));
        try
        {
            MyClubPresetStore.Write(MyClubPresetStore.Read().Where(p => !(p.ClubTeamKey == key && p.Name == choice.Name)).ToList());
            selectedPresetName = null;
            RefreshPresets();
            window.ShowMyClubMessage(Loc.S("Selection deleted."));
        }
        catch (Exception ex) { window.ShowMyClubMessage(UserMessage.For(ex)); }
    }

    void LoadSelectedPreset()
    {
        if (presetPicker.SelectedItem is not PresetChoice choice || selectedClub is null || selectedTeam is null) return;
        var key = ClubTeamKey(selectedClub, TeamIndex(selectedClub, selectedTeam));
        var preset = MyClubPresetStore.Read().FirstOrDefault(p => p.ClubTeamKey == key && p.Name == choice.Name);
        if (preset is null) return;
        var targetFormation = preset.Formation is { Count: MaxPitchPlayers } savedFormation
            ? savedFormation.Select(s => new MyClubPitchSlot(s.Position, s.X, s.Y)).ToArray()
            : preset.Players.Count >= MaxPitchPlayers
                ? preset.Players.Take(MaxPitchPlayers).Select(p => new MyClubPitchSlot(p.Position, p.X, p.Y)).ToArray()
                : [];
        if (targetFormation.Length != MaxPitchPlayers)
        {
            _ = window.ShowMyClubNotice("Selection unavailable", "This older selection has no full formation.");
            return;
        }
        if (!targetFormation.Any(s => s.Position == PlayerPosition.Goalkeeper))
        {
            _ = window.ShowMyClubNotice("Selection unavailable", "This selection has no goalkeeper position.");
            return;
        }
        assignments.Clear();
        Array.Clear(substitutes);
        activeFormationSlots.Clear();
        activeFormationSlots.AddRange(targetFormation);
        buildingFormation = false;
        var byId = teamPlayers.Where(p => p.Id is not null).ToDictionary(p => p.Id!.Value);
        if (preset.Substitutes is { } savedSubs)
            for (int i = 0; i < Math.Min(savedSubs.Count, MaxSubstitutes); i++)
                if (savedSubs[i] is { } id && byId.TryGetValue(id, out var substitute)) substitutes[i] = substitute;
        foreach (var slot in preset.Players)
            if (byId.TryGetValue(slot.PlayerId, out var player))
            {
                if (assignments.Count >= MaxPitchPlayers) break;
                var free = FindFreeCoordinates(slot.X, slot.Y, player.Address, slot.Position);
                assignments[player.Address] = new(player, free.Position, free.X, free.Y);
            }
        selectedPresetName = preset.Name;
        var matchingFormation = BasicFormations.Concat(MyClubFormationStore.Read().Select(f =>
            new FormationChoice(f.Name, f.Slots.Select(s => new MyClubPitchSlot(s.Position, s.X, s.Y)).ToArray(), IsSaved: true)))
            .FirstOrDefault(f => SameFormation(f.Slots, targetFormation));
        RefreshFormationPicker(matchingFormation?.Name);
        SaveCurrentComposition();
        selectedPlayer = null;
        showPositionTargets = false;
        RefreshBench();
        ApplyRosterFilter();
        UpdateFormationUi();
        RefreshPitch();
    }

    static bool SameFormation(IReadOnlyList<MyClubPitchSlot> left, IReadOnlyList<MyClubPitchSlot> right)
    {
        if (left.Count != right.Count) return false;
        var a = left.OrderBy(s => s.Position).ThenBy(s => s.X).ThenBy(s => s.Y).ToArray();
        var b = right.OrderBy(s => s.Position).ThenBy(s => s.X).ThenBy(s => s.Y).ToArray();
        return a.Zip(b).All(pair => pair.First.Position == pair.Second.Position
            && Math.Abs(pair.First.X - pair.Second.X) < .001
            && Math.Abs(pair.First.Y - pair.Second.Y) < .001);
    }

    static string ClubTeamKey(ClubEntry club, int teamIndex) => $"{club.Id?.ToString(Inv) ?? MainWindow.Fold(club.DisplayName)}:{teamIndex}";
    static int TeamIndex(ClubEntry club, TeamEntry team)
    {
        for (int i = 0; i < club.Teams.Count; i++) if (club.Teams[i].Address == team.Address) return i;
        return 0;
    }
}

internal sealed record MyClubPreset(string ClubTeamKey, string Name, IReadOnlyList<MyClubPresetPlayer> Players, IReadOnlyList<MyClubPitchPresetSlot>? Formation = null, IReadOnlyList<int?>? Substitutes = null);
internal sealed record MyClubPresetPlayer(int PlayerId, PlayerPosition Position, double X, double Y);
internal sealed record MyClubPitchPresetSlot(PlayerPosition Position, double X, double Y);
internal sealed record MyClubSavedFormation(string Name, IReadOnlyList<MyClubPitchPresetSlot> Slots);

internal static class MyClubFormationStore
{
    static readonly string PathName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "my-club-formations.json");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public static IReadOnlyList<MyClubSavedFormation> Read()
    {
        try { return File.Exists(PathName) ? JsonSerializer.Deserialize<List<MyClubSavedFormation>>(File.ReadAllText(PathName), Options) ?? [] : []; }
        catch (Exception) { return []; }
    }
    public static void Write(IReadOnlyList<MyClubSavedFormation> formations)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllText(PathName, JsonSerializer.Serialize(formations, Options));
    }
}

internal static class MyClubPresetStore
{
    static readonly string PathName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "my-club-presets.json");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public static IReadOnlyList<MyClubPreset> Read()
    {
        try { return File.Exists(PathName) ? JsonSerializer.Deserialize<List<MyClubPreset>>(File.ReadAllText(PathName), Options) ?? [] : []; }
        catch (Exception) { return []; }
    }
    public static void Write(IReadOnlyList<MyClubPreset> presets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllText(PathName, JsonSerializer.Serialize(presets, Options));
    }
}

internal static class MyClubWorkspaceStore
{
    static readonly string PathName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "my-club-workspaces.json");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    static List<MyClubPreset> ReadAll() => File.Exists(PathName)
        ? JsonSerializer.Deserialize<List<MyClubPreset>>(File.ReadAllText(PathName), Options) ?? []
        : [];

    public static MyClubPreset? Read(string key)
    {
        try { return ReadAll().FirstOrDefault(p => p.ClubTeamKey == key); }
        catch (Exception) { return null; }
    }

    public static void Save(MyClubPreset sheet)
    {
        var sheets = ReadAll();
        sheets.RemoveAll(p => p.ClubTeamKey == sheet.ClubTeamKey);
        sheets.Add(sheet);
        Write(sheets);
    }

    public static void Delete(string key)
    {
        var sheets = ReadAll();
        sheets.RemoveAll(p => p.ClubTeamKey == key);
        // Keep an empty workspace so an older named selection is not restored automatically.
        sheets.Add(new MyClubPreset(key, "", [], []));
        Write(sheets);
    }

    static void Write(List<MyClubPreset> sheets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllText(PathName, JsonSerializer.Serialize(sheets, Options));
    }
}
