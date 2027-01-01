using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

public sealed partial class MainWindow : Window
{
    readonly CheckBox metaToggle = new()
    {
        Content = "META",
        IsChecked = MetaSetting.EnableAtStartup,
        FontSize = 12.5,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = UiKit.TextMuted,
        Margin = new Thickness(8, 0, 8, 0),
    };

    const string AllClubsLabel = "All Clubs";
    const string AllNationalitiesLabel = "All Nationalities";
    const string AllLeaguesLabel = "All Leagues";
    const string NoPresetLabel = "Preset: None";

    sealed record NoPresetChoice
    {
        public override string ToString() => Loc.S(NoPresetLabel);
    }

    sealed record SortOption(PlayerSortKey Key, string LabelKey, PlayerAttribute? Attribute = null, bool DefaultDescending = true)
    {
        public override string ToString() => Key == PlayerSortKey.Attribute
            ? Loc.F("Attr: {0}", Loc.Attribute(LabelKey))
            : Loc.S(LabelKey);
    }

    sealed record AttributeOption(PlayerAttribute Attribute, string LabelKey)
    {
        public override string ToString() => Loc.Attribute(LabelKey);
    }

    readonly EditorBackend backend = new();
    readonly GraphicsCatalog graphics = new();
    readonly ComboBox modules = new() { Width = 120 };
    readonly Border gameDateBadge = new()
    {
        Margin = new Thickness(10, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false
    };
    readonly TextBlock gameDateText = new()
    {
        FontSize = 13.5,
        FontWeight = FontWeight.SemiBold,
        Foreground = Brush("#E2E8F0"),
        VerticalAlignment = VerticalAlignment.Center
    };

    readonly TextBox search = new() { Watermark = Loc.S("Search player name or ID...") };
    readonly ComboBox sortCombo = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly Button sortDirButton = new() { Content = "↓", Width = 28, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center };
    readonly Button resetFiltersButton = new() { Content = Loc.S("Reset") };
    readonly Button exportCsvButton = new() { Content = "CSV", IsEnabled = false };
    readonly Button exportJsonButton = new() { Content = "JSON", IsEnabled = false };

    readonly ComboBox divisionFilter = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox clubFilter = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox nationFilter = new() { HorizontalAlignment = HorizontalAlignment.Stretch };


    readonly ComboBox genderFilter = new() { ItemsSource = new[] { Loc.S("Men"), Loc.S("Women"), Loc.S("All") }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 260 };
    readonly ComboBox quickPresetCombo = new() { HorizontalAlignment = HorizontalAlignment.Stretch };

    Fm27Editor.Core.Offsets.Gender? SelectedPlayerGender() => genderFilter.SelectedIndex switch
    {
        0 => Fm27Editor.Core.Offsets.Gender.Men,
        1 => Fm27Editor.Core.Offsets.Gender.Women,
        _ => null,
    };
    readonly Button favouritesFilter = new()
    {
        Width = 34, MinWidth = 34, Height = 28, MinHeight = 28, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center,
        Background = UiKit.Brush("#181C29"), BorderBrush = UiKit.Brush("#272D42"), BorderThickness = new Thickness(1),
    };
    readonly Button clearAttrButton = new() { Content = Loc.S("Clear"), IsVisible = false };
    readonly WrapPanel attrChipsPanel = new() { Orientation = Orientation.Horizontal, IsVisible = false, Margin = new Thickness(0, 4, 0, 0) };
    readonly List<AttributeThreshold> activeAttrThresholds = [];
    readonly List<RelationshipCriterion> activeRelationships = [];
    readonly List<PlayerPosition> activePositions = [];
    readonly Dictionary<PlayerPosition, int> activePositionThresholds = [];
    readonly Dictionary<PlayerPosition, NumericRange> activePositionRanges = [];
    IReadOnlyList<PlayerPosition> activePositionOrConditions = [];
    readonly Dictionary<string, NumericRange> activeNumericRanges = [];
    ulong activePreferredMoves;
    int activePosMinRating = 15;
    bool activeMatchAnyPosition;
    bool? activeExcludeLoanedPlayers;
    IReadOnlyList<string> activeOrConditions = [];
    bool activeForeignQuotaOnly;
    readonly ForeignQuotaSearchCache foreignQuotaCache = new();
    IReadOnlyList<ClubEntry>? loanClubSource;
    IReadOnlyDictionary<ulong, ulong> loanTeamClubs = new Dictionary<ulong, ulong>();
    int? activeMinAge, activeMaxAge, activeMinCa, activeMaxCa, activeMinPa, activeMaxPa;
    string? activeDivision, activeClub, activeNationality;
    string? activeRoleCode;
    double? activeMinRoleScore;
    ulong? activeTeamClubAddress;
    string? activeTeamClubName;
    ContractStatusFilter? activeContractStatus;
    ContractType? activeContractType;
    PlayingTime? activePlayingTime;
    IReadOnlyList<ContractClauseCriterion> activeClauses = [];
    IReadOnlyList<FilterPreset> savedPresets = [];
    string? activePresetName;
    bool sortDescending = true;
    readonly List<(TextBlock Arrow, PlayerSortKey Key, PlayerAttribute? Attribute)> sortHeaderIndicators = [];
    bool suppressFilterEvents;

    readonly Ellipse connectionDot = new() { Width = 8, Height = 8, Fill = Brush("#64748B"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
    readonly TextBlock connection = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("#94A3B8"), FontSize = 13 };
    readonly DataGrid grid = new()
    {
        IsReadOnly = true,
        AutoGenerateColumns = false,
        CanUserResizeColumns = true,
        CanUserSortColumns = true,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        SelectionMode = DataGridSelectionMode.Extended,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        HorizontalGridLinesBrush = Brush("#1D2130"),
        RowHeight = 29,
        Background = Brush("#11131C"),
        BorderThickness = new Thickness(0),
    };
    /// <summary>The toolbar's retirement and future-transfer lists, each opened as its own tab (as FMRTE does).</summary>
    void ShowRetirementsTab()
    {
        ShowListTab(1);
    }

    void ShowFutureTransfersTab()
    {
        ShowListTab(2);
    }

    StackPanel editor = new() { Spacing = 12, Margin = new Thickness(18, 14) };
    readonly TextBlock status = new() { Margin = new Thickness(14, 5), Foreground = Brush("#94A3B8"), FontSize = 13.5 };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    IReadOnlyList<object> rows = [];
    readonly PlayerSearchIndex playerSearchIndex = new();
    readonly LatestSearch latestPlayerSearch = new();
    IEditorModule? module;
    PlayerRecord? selected;
    bool updating, busy;
    string? lastFreezeError;
    int generation, searchVersion;
    string? pendingSection;
    PlayerPosition? selectedPosition;
    readonly Dictionary<ulong, PlayerDraft> drafts = [];
    readonly Dictionary<ulong, HashSet<string>> playerDirtySections = [];
    Button? saveButton;
    Func<bool>? informationDirty;
    Action<PlayerPage>? saveInformation;

    public MainWindow()
    {
        PlayerColorSetting.Changed += ReloadCurrentScreen;
        Title = "Football Manager 27 Editor";
        Icon = new Avalonia.Controls.WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Fm27Editor/Assets/icon.png")));
        Width = 1100;
        Height = 820;
        MinWidth = 900;
        MinHeight = 600;
        Background = UiKit.WindowBg;
        FontSize = 13;
        Foreground = UiKit.TextPrimary;

        StartSaveWatcher();
        // A child tab's own pending edits star that tab (SectionHost) and the entity tab above it.
        SectionHost.SectionEdited += OnSectionEdited;
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.M && Shortcuts.Holds(e.KeyModifiers))
            {
                OpenMassEdit();
                e.Handled = true;
            }
            else if (e.Key == Avalonia.Input.Key.W && Shortcuts.Only(e.KeyModifiers))
            {
                CloseActiveTab();
                e.Handled = true;
            }
        };
        status.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty && e.NewValue is string t && t.Length > 0) FlightRecorder.Current?.Log("status", t); };
        Opened += (_, _) => _ = NotifyIfUpdateAsync();
        Opened += (_, _) => _ = OfferPluginSetupAsync(refused: false);
        _ = graphics.LoadAsync();

        gameDateBadge.Child = gameDateText;
        InitializeFilterControls();

        var root = new DockPanel();

        var topBar = BuildTopBar();
        DockPanel.SetDock(topBar, Dock.Top); root.Children.Add(topBar);

        var statusRight = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
            Children = { gameDateBadge, connectionDot, connection, BuildBugButton() },
        };
        var statusDock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(statusRight, Dock.Right);
        statusDock.Children.Add(statusRight);
        statusDock.Children.Add(status);

        var statusBar = new Border
        {
            Background = UiKit.SurfaceAlt,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 1, 0, 0),
            MinHeight = 26,
            Child = statusDock
        };
        DockPanel.SetDock(statusBar, Dock.Bottom); root.Children.Add(statusBar);
        if (PreviousRunNotice() is { } notice)
        {
            DockPanel.SetDock(notice, Dock.Bottom);
            root.Children.Add(notice);
        }

        metaToggle.Checked += (_, _) => RefreshMetaPresentation();
        metaToggle.Unchecked += (_, _) => RefreshMetaPresentation();
        var moduleRowContent = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(metaToggle, Dock.Right);
        moduleRowContent.Children.Add(metaToggle);
        moduleRowContent.Children.Add(moduleBar);
        var moduleRow = new Border
        {
            Background = Brush("#11141E"),
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 3),
            Child = moduleRowContent,
        };
        DockPanel.SetDock(moduleRow, Dock.Top); root.Children.Add(moduleRow);

        var entityRow = BuildEntityRow();
        DockPanel.SetDock(entityRow, Dock.Top); root.Children.Add(entityRow);

        var filterArea = BuildFilterPanel();
        var allPlayersDock = new DockPanel { Background = UiKit.WindowBg };
        DockPanel.SetDock(filterArea, Dock.Top);
        allPlayersDock.Children.Add(filterArea);
        allPlayersDock.Children.Add(grid);
        var playersHost = allPlayersDock;

        var bodyArea = new Grid();
        bodyArea.Children.Add(bodyHost);
        bodyArea.Children.Add(BuildStaleOverlay());
        bodyArea.Children.Add(BuildLoadingOverlay());
        root.Children.Add(bodyArea);
        var shell = new Grid();
        shell.Children.Add(root);
        shell.Children.Add(BuildSearchOverlay());
        Content = shell;
        myClubView = new MyClubCompositionView(this);
        AddModuleTab("My Club", myClubView.Root, null);
        AddModuleTab("Players", playersHost, null);

        modules.ItemsSource = Modules.Registered;
        modules.DisplayMemberBinding = new Binding("Title");
        modules.SelectionChanged += async (_, _) =>
        {
            if (modules.SelectedItem is not IEditorModule chosen) return;
            module = chosen;
            ConfigureColumns();
            if (!busy) status.Text = "";
            if (!busy && backend.State.Status == ConnectionStatus.Connected && rows.Count == 0 && backend.Data is null) await LoadAsync();
        };
        grid.SelectionChanged += (_, _) =>
        {
            if (!updating) selected = grid.SelectedItem as PlayerRecord;
        };
        grid.DoubleTapped += (_, e) =>
        {
            if (UiKit.OnRow(e) && grid.SelectedItem is PlayerRecord picked) ShowDetailTab(picked);
        };
        grid.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && grid.SelectedItem is PlayerRecord picked)
            {
                ShowDetailTab(picked);
                e.Handled = true;
            }
        };
        AttachPlayerContextMenu(grid, item => item as PlayerRecord);
        ToolGrid.EnableRangeSelect(grid);
        Opened += (_, _) => { modules.SelectedIndex = 0; timer.Start(); };
        LanguageSetting.Changed += OnLanguageChanged;
        Closed += (_, _) =>
        {
            LanguageSetting.Changed -= OnLanguageChanged;
            SectionHost.SectionEdited -= OnSectionEdited;
            SectionHost.Release(this);
            timer.Stop();
            saveWatcher.Stop();
            ClearEntityTabDrag();
            CloseUnified();
            lastUnifiedResults.Clear();
            HideLoading();
            latestPlayerSearch.Cancel();
            playerSearchIndex.Clear();
            backend.Dispose();
            FlightRecorder.Current?.Close();
        };
        timer.Tick += async (_, _) => await CheckSelectedAsync();
        timer.Tick += (_, _) =>
        {
            if (busy || backend.State.Status != ConnectionStatus.Connected) return;
            if (backend.Freezer is not null) backend.TickFreezer();
            if (backend.FreezeError is { } error && error != lastFreezeError)
            {
                lastFreezeError = error;
                status.Text = Loc.F("Freezer stopped: {0}", error);
            }
        };
        RegisterClubs();
        staffScreen = AddScreen(host => new StaffScreen(host, this) { ClearUndo = () => staffMoveUndo.Clear() });
        nationScreen = AddScreen(host => new NationScreen(host));
        stadiumScreen = AddScreen(host => new StadiumScreen(host));
        cityScreen = AddScreen(host => new CityScreen(host));
        competitionScreen = AddScreen(host => new CompetitionScreen(host));
        awardScreen = AddScreen(host => new AwardScreen(host));
        refereeScreen = AddScreen(host => new RefereeScreen(host));
        AddScreen(host => new InjuryTypeScreen(host));
        ShowModule("My Club");
    }

    static bool ColourEnabled(string field) => PlayerColorSetting.Enabled && PlayerColorSetting.IsFieldEnabled(field);

    static IBrush AgeColor(int age) => Brush(age is >= 15 and <= 18 ? "#38BDF8" : age is >= 19 and <= 22 ? "#4ADE80" : age is >= 23 and <= 30 ? "#FACC15" : age is >= 31 and <= 45 ? "#F87171" : "#F1F5F9");

    static IBrush HeightColor(int height) => Brush(height <= 165 ? "#F87171" : height <= 175 ? "#FACC15" : height <= 185 ? "#4ADE80" : "#38BDF8");

    readonly record struct ValueBands(double FirstQuartile, double Median, double ThirdQuartile, bool HasValues);

    readonly record struct LeagueCaBands(int Minimum, double GreenThreshold, double BlueThreshold, bool HasValues);

    readonly record struct TeamMcaBands(double Average, int TopTenThreshold, int Maximum, bool HasValues);

    static ValueBands Bands(IEnumerable<int> source)
    {
        var values = source.Order().ToArray();
        if (values.Length == 0) return default;
        static double Quantile(int[] sorted, double fraction)
        {
            double index = (sorted.Length - 1) * fraction;
            int low = (int)Math.Floor(index), high = (int)Math.Ceiling(index);
            return sorted[low] + (sorted[high] - sorted[low]) * (index - low);
        }
        return new(Quantile(values, .25), Quantile(values, .5), Quantile(values, .75), true);
    }

    static IBrush BandColor(int value, ValueBands bands)
    {
        if (!bands.HasValues) return UiKit.TextPrimary;
        return Brush(value <= bands.FirstQuartile ? "#F87171" : value <= bands.Median ? "#FACC15" : value <= bands.ThirdQuartile ? "#4ADE80" : "#38BDF8");
    }

    static LeagueCaBands LeagueBands(IEnumerable<int> source)
    {
        var sorted = source.Order().ToArray();
        if (sorted.Length == 0) return default;
        static double Quantile(int[] values, double fraction)
        {
            double index = (values.Length - 1) * fraction;
            int low = (int)Math.Floor(index), high = (int)Math.Ceiling(index);
            return values[low] + (values[high] - values[low]) * (index - low);
        }
        return new(sorted[0], Quantile(sorted, .40), Quantile(sorted, .75), true);
    }

    static IBrush LeagueCaColor(int value, LeagueCaBands bands)
    {
        if (!bands.HasValues) return UiKit.TextPrimary;
        return value < bands.Minimum ? Brush("#F87171")
            : value >= bands.BlueThreshold ? Brush("#38BDF8")
            : value >= bands.GreenThreshold ? Brush("#4ADE80")
            : Brush("#FACC15");
    }

    static TeamMcaBands TeamBands(IEnumerable<int> source)
    {
        var values = source.OrderDescending().ToArray();
        return values.Length == 0
            ? default
            : new(values.Average(), values[Math.Min(9, values.Length - 1)], values[0], true);
    }

    static IBrush TeamMcaColor(int value, TeamMcaBands bands)
    {
        if (!bands.HasValues) return UiKit.TextPrimary;
        return value > bands.Maximum ? Brush("#38BDF8")
            : value >= bands.TopTenThreshold ? Brush("#4ADE80")
            : value >= bands.Average ? Brush("#FACC15")
            : Brush("#F87171");
    }

    TeamMcaBands CurrentTeamMcaBands()
    {
        if (backend.Data is not { } data || !ReferenceEquals(data.Session, backend.Session)) return default;
        var humanClubAddresses = ReadCurrentHumanManagers(data.Session)
            .Where(manager => manager.Club is not null)
            .Select(manager => manager.Club!.Address)
            .Distinct()
            .ToArray();
        if (humanClubAddresses.Length == 0) return default;

        ulong? selectedClubAddress = myClubView?.SelectedClubAddress;
        ulong clubAddress = selectedClubAddress is { } selected && humanClubAddresses.Contains(selected)
            ? selected
            : humanClubAddresses[0];
        var firstTeam = data.Clubs.FirstOrDefault(club => club.Address == clubAddress)?.FirstTeam;
        if (firstTeam is null) return default;

        var teamPlayers = data.Session.ReadSquad(firstTeam.Address, data.Players);
        return TeamBands(teamPlayers
            .Where(player => !McaCalculator.IsGoalkeeper(player))
            .Select(ScoutingMetrics.McaRounded));
    }

    LeagueCaBands CurrentLeagueCaBands()
    {
        if (backend.Data is not { } data || !ReferenceEquals(data.Session, backend.Session)) return default;
        var players = data.Players;
        var firstTeams = data.Clubs
            .Select(club => (Club: club, Team: club.FirstTeam))
            .Where(item => item.Team is not null)
            .ToArray();
        foreach (var manager in ReadCurrentHumanManagers(data.Session))
        {
            if (manager.Club is not { } controlledClub) continue;
            var controlledTeam = firstTeams.FirstOrDefault(item => item.Club.Address == controlledClub.Address).Team;
            if (controlledTeam is null) continue;
            var division = players
                .Where(player => player.PlayingTeamAddress == controlledTeam.Address && player.Division is not null)
                .Select(player => player.Division)
                .FirstOrDefault();
            if (division is null) continue;

            var firstTeamAddresses = firstTeams.Select(item => item.Team!.Address).ToHashSet();
            var leaguePlayers = players
                .Where(player => player.PlayingTeamAddress is { } teamAddress && firstTeamAddresses.Contains(teamAddress) &&
                    player.Division?.Address == division.Address)
                .Select(player => (int)player.CurrentAbility)
                .OrderByDescending(ca => ca)
                .ToArray();
            if (leaguePlayers.Length == 0) continue;
            return LeagueBands(leaguePlayers.Take((leaguePlayers.Length + 1) / 2));
        }
        return default;
    }

    static IBrush PriceColor(long price, long budget)
    {
        if (price <= 0) return Brush("#38BDF8");
        if (budget <= 0) return Brush("#F87171");
        double percent = price * 100d / budget;
        return Brush(percent <= 30 ? "#38BDF8" : percent <= 60 ? "#4ADE80" : percent <= 100 ? "#F59E0B" : "#F87171");
    }

    static readonly HashSet<string> EuropeanCountries = new(new[]
    {
        "Albania", "Andorra", "Armenia", "Austria", "Azerbaijan", "Belarus", "Belgium", "Bosnia and Herzegovina", "Bulgaria",
        "Croatia", "Cyprus", "Czech Republic", "Czechia", "Denmark", "England", "Estonia", "Faroe Islands", "Finland", "France",
        "Georgia", "Germany", "Gibraltar", "Greece", "Hungary", "Iceland", "Ireland", "Isle of Man", "Italy", "Kazakhstan", "Kosovo",
        "Latvia", "Liechtenstein", "Lithuania", "Luxembourg", "Malta", "Moldova", "Monaco", "Montenegro", "Netherlands", "The Netherlands", "North Macedonia",
        "Northern Ireland", "Norway", "Poland", "Portugal", "Romania", "Russia", "San Marino", "Scotland", "Serbia", "Slovakia", "Slovenia",
        "Spain", "Sweden", "Switzerland", "Turkey", "Türkiye", "Ukraine", "Vatican City", "Wales",
        "Allemagne", "Autriche", "Belgique", "Biélorussie", "Bosnie-Herzégovine", "Danemark", "Écosse", "Espagne", "Estonie", "Finlande",
        "Géorgie", "Grèce", "Hongrie", "Irlande", "Islande", "Italie", "Lettonie", "Lituanie", "Luxembourg", "Macédoine du Nord",
        "Malte", "Moldavie", "Monténégro", "Norvège", "Pays-Bas", "Pologne", "Portugal", "Roumanie", "Russie", "Saint-Marin",
        "Serbie", "Slovaquie", "Slovénie", "Suède", "Suisse", "Tchéquie", "Turquie", "Ukraine", "Angleterre", "Pays de Galles", "Irlande du Nord",
    }.Select(NormalizeCountry), StringComparer.OrdinalIgnoreCase);

    static string NormalizeCountry(string name) => new string(name.Trim().Normalize(System.Text.NormalizationForm.FormD)
        .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray()).Normalize(System.Text.NormalizationForm.FormC);

    static bool IsEuropeanCountry(string name) => EuropeanCountries.Contains(NormalizeCountry(name));

    void OnSectionEdited(string entity, bool dirty)
    {
        if (dirty && SectionHost.OwnedBy(entity, this)) SetActiveTabDirty(true);
    }

    void InitializeFilterControls()
    {
        Loc.BindWatermark(search, "Search player name or ID...");
        Loc.BindContent(resetFiltersButton, "Reset");
        Loc.BindContent(clearAttrButton, "Clear");

        var attrOptions = Enum.GetValues<PlayerAttribute>()
            .Select(a => new AttributeOption(a, PlayerFields.All.First(f => f.Id == a.ToString()).Label))
            .OrderBy(a => a.LabelKey, StringComparer.InvariantCultureIgnoreCase)
            .ToArray();

        var sortOptions = new List<SortOption>
        {
            new(PlayerSortKey.CurrentAbility, "Sort: CA", null, true),
            new(PlayerSortKey.PotentialAbility, "Sort: PA", null, true),
            new(PlayerSortKey.Height, "Height", null, true),
            new(PlayerSortKey.Professionalism, "Professionalism", null, true),
            new(PlayerSortKey.AskingPrice, "Sort: Asking Price", null, true),
            // Suspended pending FM27 oracle calibration: RCA / role sort options.
            new(PlayerSortKey.Personality, "Sort: Personality", null, false),
            new(PlayerSortKey.Age, "Sort: Age", null, false),
            new(PlayerSortKey.Name, "Sort: Name", null, false),
            new(PlayerSortKey.Club, "Sort: Club", null, false),
            new(PlayerSortKey.Nationality, "Sort: Nationality", null, false),
            new(PlayerSortKey.Division, "Sort: League", null, false),
        };
        foreach (var a in attrOptions)
            sortOptions.Add(new(PlayerSortKey.Attribute, a.LabelKey, a.Attribute, true));

        sortCombo.ItemsSource = sortOptions;
        sortCombo.SelectedIndex = 0;

        savedPresets = FilterPresetStore.LoadOrDefaults();
        RefreshQuickPresetCombo();

        divisionFilter.ItemsSource = new[] { Loc.S(AllLeaguesLabel) };
        divisionFilter.SelectedIndex = 0;
        clubFilter.ItemsSource = new[] { Loc.S(AllClubsLabel) };
        clubFilter.SelectedIndex = 0;
        nationFilter.ItemsSource = new[] { Loc.S(AllNationalitiesLabel) };
        nationFilter.SelectedIndex = 0;

        search.TextChanged += (_, _) => { if (!suppressFilterEvents) Filter(); };
        sortCombo.SelectionChanged += (_, _) =>
        {
            if (suppressFilterEvents) return;
            grid.CollectionView?.SortDescriptions.Clear();
            if (sortCombo.SelectedItem is SortOption opt)
            {
                sortDescending = opt.DefaultDescending;
                sortDirButton.Content = sortDescending ? "↓" : "↑";
            }
            RefreshSortHeaderIndicators();
            Filter();
        };
        sortDirButton.Click += (_, _) =>
        {
            grid.CollectionView?.SortDescriptions.Clear();
            sortDescending = !sortDescending;
            sortDirButton.Content = sortDescending ? "↓" : "↑";
            RefreshSortHeaderIndicators();
            Filter();
        };
        divisionFilter.SelectionChanged += (_, _) =>
        {
            if (suppressFilterEvents) return;
            RefreshClubDropdown();
            Filter();
        };
        clubFilter.SelectionChanged += (_, _) => { if (!suppressFilterEvents) Filter(); };
        nationFilter.SelectionChanged += (_, _) => { if (!suppressFilterEvents) Filter(); };
        genderFilter.SelectionChanged += (_, _) => { if (!suppressFilterEvents) { PopulateFilterDropdowns(); Filter(); } };

        favouritesFilter.Content = new Avalonia.Controls.PathIcon { Width = 14, Height = 14, Data = Avalonia.Media.Geometry.Parse("M12,17.27L18.18,21L16.54,13.97L22,9.24L14.81,8.63L12,2L9.19,8.63L2,9.24L7.46,13.97L5.82,21L12,17.27Z") };
        Loc.BindToolTip(favouritesFilter, "Favourites");
        favouritesFilter.Click += (_, _) => ShowFavourites();

        quickPresetCombo.SelectionChanged += (_, _) =>
        {
            if (suppressFilterEvents) return;
            if (quickPresetCombo.SelectedItem is FilterPreset preset)
            {
                activePresetName = preset.Name;
                activeDivision = preset.Division;
                activeClub = preset.Club;
                activeNationality = preset.Nationality;
                activeMinAge = preset.MinAge;
                activeMaxAge = preset.MaxAge;
                activeMinCa = preset.MinCa;
                activeMaxCa = preset.MaxCa;
                activeRoleCode = LegacyScoutingAvailability.Enabled ? preset.RoleCode : null;
                activeMinRoleScore = LegacyScoutingAvailability.Enabled ? preset.MinRoleScore : null;
                activeMinPa = preset.MinPa;
                activeMaxPa = preset.MaxPa;
                activePositions.Clear();
                if (preset.Positions is not null) activePositions.AddRange(preset.Positions);
                activePositionThresholds.Clear();
                activePositionRanges.Clear();
                activePositionOrConditions = preset.PositionOrConditions ?? [];
                if (preset.PositionRanges is { } pRanges)
                    foreach (var (position, range) in pRanges) activePositionRanges[position] = range;
                if (preset.PositionThresholds is { } thresholds)
                    foreach (var (position, rating) in thresholds) activePositionThresholds[position] = rating;
                activeNumericRanges.Clear();
                if (preset.NumericRanges is { } ranges)
                    foreach (var (key, range) in ranges)
                        if ((key != "MCA" || metaToggle.IsChecked == true) &&
                            (LegacyScoutingAvailability.Enabled || !LegacyScoutingAvailability.IsLegacyFilter(key))) activeNumericRanges[key] = range;
                activePreferredMoves = preset.RequiredPreferredMoves;
                activePosMinRating = Math.Clamp(preset.PositionMinRating, 1, 20);
                activeMatchAnyPosition = preset.MatchAnyPosition;
                activeExcludeLoanedPlayers = preset.ExcludeLoanedPlayers;
                activeOrConditions = preset.OrConditions ?? [];
                activeForeignQuotaOnly = false;
                activeAttrThresholds.Clear();
                activeAttrThresholds.AddRange(preset.AttributeThresholds);
                SelectSortByFirstAttributeIfNeeded();
            }
            else
            {
                ClearDialogFilters();
            }
            RenderAttrChips();
            Filter();
        };

        clearAttrButton.Click += (_, _) =>
        {
            ClearDialogFilters();
            RefreshQuickPresetCombo();
            RenderAttrChips();
            Filter();
        };

        resetFiltersButton.Click += (_, _) =>
        {
            suppressFilterEvents = true;
            search.Text = "";
            genderFilter.SelectedIndex = 0;
            ClearDialogFilters();
            PopulateFilterDropdowns();
            RefreshQuickPresetCombo();
            RenderAttrChips();
            sortCombo.SelectedIndex = 0;
            sortDescending = true;
            sortDirButton.Content = "↓";
            suppressFilterEvents = false;
            Filter();
        };
    }

    void ClearDialogFilters()
    {
        activePresetName = null;
        activeDivision = null;
        activeClub = null;
        activeNationality = null;
        activeMinAge = activeMaxAge = activeMinCa = activeMaxCa = activeMinPa = activeMaxPa = null;
        activeRoleCode = null;
        activeMinRoleScore = null;
        activePositions.Clear();
        activePositionThresholds.Clear();
        activePositionRanges.Clear();
        activePositionOrConditions = [];
        activeNumericRanges.Clear();
        activePreferredMoves = 0;
        activePosMinRating = 15;
        activeMatchAnyPosition = false;
        activeExcludeLoanedPlayers = null;
        activeOrConditions = [];
        activeForeignQuotaOnly = false;
        activeAttrThresholds.Clear();
        activeRelationships.Clear();
        activeTeamClubAddress = null;
        activeTeamClubName = null;
        activeContractStatus = null;
        activeContractType = null;
        activePlayingTime = null;
        activeClauses = [];
    }

    /// <summary>Opens at most one at a time: a second click while it is loading or open does nothing.</summary>
    async Task OpenAttributeFilterDialogAsync(bool fmLike = false)
    {
        if (!openers.Add("OpenAttributeFilterDialogAsync")) return;
        try { await OpenAttributeFilterDialogAsyncOnce(fmLike); }
        finally { openers.Remove("OpenAttributeFilterDialogAsync"); }
    }

    readonly object catalogueLock = new();

    /// <summary>Fills the nation and club catalogues for this save if they are empty; safe from any thread.</summary>
    void WarmCatalogues(IReadOnlyList<PlayerRecord> players)
    {
        lock (catalogueLock)
        {
            nationCatalogue ??= (backend.Data?.Nations ?? backend.Session.Nations.LoadAll()).Where(n => n.DisplayName.Length > 0).OrderBy(n => n.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
            clubCache ??= backend.Data?.Clubs ?? backend.Session.LoadClubs(players);
        }
    }

    async Task OpenAttributeFilterDialogAsyncOnce(bool fmLike)
    {
        var current = BuildCurrentFilter();
        var players = rows.OfType<PlayerRecord>().ToArray();
        var connected = backend.State.Status == ConnectionStatus.Connected;
        var statusReader = connected ? new PlayerStatusReader(backend.Session.Memory, backend.Session.Profile, backend.Session.ModuleBase) : null;
        IReadOnlyList<Fm27Editor.Core.Nations.NationRecord>? nations = null;
        IReadOnlyList<Fm27Editor.Core.Clubs.ClubEntry>? clubs = null;
        if (connected)
        {
            // Read once per save and kept (also warmed in the background after Load Game), so the window opens at once.
            if (nationCatalogue is null || clubCache is null)
                await Task.Run(() => WarmCatalogues(players));
            nations = nationCatalogue;
            clubs = clubCache;
        }
        var dialog = new AttributeFilterDialog(current, savedPresets, activePresetName, players,
            nations,
            clubs,
            staffSource: connected ? () => backend.Data?.Staff ?? backend.Session.Staff.LoadAll() : null,
            clubSource: connected ? () => clubCache ?? backend.Session.LoadClubs(players) : null,
            staffRelations: statusReader is null ? null : staff => statusReader.Read(backend.Session.Owner(staff)).Entries,
            clubAccess: connected ? new Fm27Editor.Core.Clubs.ClubFieldAccess(backend.Session.Memory, backend.Session.Profile, backend.Session.ModuleBase) : null,
            today: connected ? backend.Session.ReadGameDate() : null,
            nationSource: connected ? () => nationCatalogue ?? backend.Session.Nations.LoadAll() : null,
            nationAccess: connected ? new Fm27Editor.Core.Nations.NationFieldAccess(backend.Session.Memory, backend.Session.Profile, backend.Session.ModuleBase) : null,
            nationLinks: connected ? backend.Session.NationLinks : null,
            nationAgreements: connected ? backend.Session.NationAgreements : null,
            showMca: metaToggle.IsChecked == true, fmLike: fmLike);
        await dialog.ShowDialog(this);
        savedPresets = dialog.UpdatedPresets;
        if (dialog.Saved && dialog.SelectedScope != "Player")
        {
            await new SearchResultsWindow(dialog.SelectedScope, dialog.MatchedStaff, dialog.MatchedClubs, backend.Session.ReadGameDate(), dialog.ScopeTotalCount, dialog.ScopeFilterNote, dialog.MatchedNations).ShowDialog(this);
            RefreshQuickPresetCombo();
            return;
        }
        if (dialog.Saved)
        {
            search.Text = dialog.ResultNameQuery ?? "";
            activeDivision = dialog.ResultDivision;
            activeClub = dialog.ResultClub;
            activeNationality = dialog.ResultNationality;
            suppressFilterEvents = true;
            genderFilter.SelectedIndex = dialog.ResultGender switch
            {
                Fm27Editor.Core.Offsets.Gender.Men => 0,
                Fm27Editor.Core.Offsets.Gender.Women => 1,
                _ => 2,
            };
            suppressFilterEvents = false;
            PopulateFilterDropdowns();
            activeMinAge = dialog.ResultMinAge;
            activeMaxAge = dialog.ResultMaxAge;
            activeMinCa = dialog.ResultMinCa;
            activeMaxCa = dialog.ResultMaxCa;
            activeMinPa = dialog.ResultMinPa;
            activeMaxPa = dialog.ResultMaxPa;
            activeRoleCode = dialog.ResultRoleCode;
            activeMinRoleScore = dialog.ResultMinRoleScore;
            activePositions.Clear();
            activePositions.AddRange(dialog.ResultPositions);
            activePositionThresholds.Clear();
            foreach (var (position, rating) in dialog.ResultPositionThresholds) activePositionThresholds[position] = rating;
            activePositionRanges.Clear();
            foreach (var (position, range) in dialog.ResultPositionRanges) activePositionRanges[position] = range;
            activePositionOrConditions = dialog.ResultPositionOrConditions;
            activeNumericRanges.Clear();
            foreach (var (key, range) in dialog.ResultNumericRanges) activeNumericRanges[key] = range;
            activePreferredMoves = dialog.ResultPreferredMoves;
            activePosMinRating = dialog.ResultPositionMinRating;
            activeMatchAnyPosition = dialog.ResultMatchAnyPosition;
            activeExcludeLoanedPlayers = dialog.ResultExcludeLoanedPlayers;
            activeOrConditions = dialog.ResultOrConditions;
            activeForeignQuotaOnly = false;
            activeAttrThresholds.Clear();
            activeAttrThresholds.AddRange(dialog.ResultThresholds);
            activeRelationships.Clear();
            activeRelationships.AddRange(dialog.ResultRelationships);
            activeTeamClubAddress = dialog.ResultTeamClubAddress;
            activeTeamClubName = dialog.ResultTeamClubName;
            activeContractStatus = dialog.ResultContractStatus;
            activeContractType = dialog.ResultContractType;
            activePlayingTime = dialog.ResultPlayingTime;
            activeClauses = dialog.ResultClauses;
            activePresetName = dialog.SelectedPresetName;
            SelectSortByFirstAttributeIfNeeded();
            RefreshQuickPresetCombo();
            RenderAttrChips();
            Filter();
        }
        else
        {
            RefreshQuickPresetCombo();
        }
    }

    void SelectSortByFirstAttributeIfNeeded()
    {
        if (activeAttrThresholds.Count == 1 && sortCombo.ItemsSource is IEnumerable<SortOption> opts)
        {
            var firstAttr = activeAttrThresholds[0].Attribute;
            var match = opts.FirstOrDefault(o => o.Key == PlayerSortKey.Attribute && o.Attribute == firstAttr);
            if (match is not null)
            {
                suppressFilterEvents = true;
                sortCombo.SelectedItem = match;
                sortDescending = true;
                sortDirButton.Content = "↓";
                suppressFilterEvents = false;
            }
        }
    }

    void RefreshQuickPresetCombo()
    {
        bool wasSuppressed = suppressFilterEvents;
        suppressFilterEvents = true;
        var items = new List<object> { new NoPresetChoice() };
        items.AddRange(savedPresets);
        quickPresetCombo.ItemsSource = items;

        int idx = 0;
        if (!string.IsNullOrEmpty(activePresetName))
        {
            int found = savedPresets.ToList().FindIndex(p => string.Equals(p.Name, activePresetName, StringComparison.InvariantCultureIgnoreCase));
            if (found >= 0) idx = found + 1;
        }
        quickPresetCombo.SelectedIndex = idx;
        suppressFilterEvents = wasSuppressed;
    }

    Control BuildFilterPanel()
    {
        var stack = new StackPanel { Spacing = 8 };

        // Row 1: Search + Preset
        Loc.BindToolTip(genderFilter, "Gender filter");
        var row1 = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,104,180"),
            ColumnSpacing = 8,
        };
        Grid.SetColumn(search, 0); row1.Children.Add(search);
        Grid.SetColumn(genderFilter, 1); row1.Children.Add(genderFilter);
        Grid.SetColumn(quickPresetCombo, 2); row1.Children.Add(quickPresetCombo);
        stack.Children.Add(row1);

        stack.Children.Add(attrChipsPanel);

        return new Border
        {
            Background = UiKit.Surface,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 7),
            Child = stack
        };
    }

    static string ContractStatusChip(ContractStatusFilter status) => status switch
    {
        ContractStatusFilter.FreePlayer => Loc.S("Free Player"),
        ContractStatusFilter.Expired => Loc.S("Expired"),
        ContractStatusFilter.Expiring6Months => Loc.S("Expiring in 6 Months"),
        _ => Loc.S("Expiring in 1 Year"),
    };

    static string ClauseChip(ContractClauseCriterion clause)
    {
        if (!clause.HasClause)
            return $"{ContractLabels.Term(clause.Type)} {Loc.S("No")}";
        string range = (clause.MinimumValue, clause.MaximumValue) switch
        {
            ({ } min, { } max) => $"{min:N0}–{max:N0}",
            ({ } min, null) => $">= {min:N0}",
            (null, { } max) => $"<= {max:N0}",
            _ => "",
        };
        return $"{ContractLabels.Term(clause.Type)} {Loc.S("Yes")}{(range.Length > 0 ? " " + range : "")}";
    }

    void RenderAttrChips()
    {
        attrChipsPanel.Children.Clear();

        void AddChip(string text, Action onRemove, long? editableValue = null, Action<long?>? onEditValue = null,
            long? editableMaxValue = null, Action<long?>? onEditMaxValue = null)
        {
            Control chipLabel;
            if (onEditValue is not null)
            {
                var parts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
                void AddNumber(string shown, long? current, Action<long?> apply)
                {
                    var valueLabel = new TextBlock { Text = shown, VerticalAlignment = VerticalAlignment.Center };
                    var hitArea = new Button
                    {
                        Content = valueLabel,
                        Padding = new Thickness(current is null ? 7 : 3, 1),
                        Background = Avalonia.Media.Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        MinWidth = current is null ? 28 : 0,
                        MinHeight = 24,
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        Cursor = new Cursor(StandardCursorType.Ibeam),
                    };
                    ToolTip.SetTip(hitArea, Loc.S("Click to edit value"));
                    hitArea.Click += (_, _) =>
                    {
                        string initial = current?.ToString(CultureInfo.InvariantCulture) ?? "";
                        var edit = new TextBox
                        {
                            Text = initial,
                            Watermark = initial.Length == 0 ? "…" : null,
                            Width = Math.Max(34, Math.Max(1, initial.Length) * 10 + 12),
                            MinWidth = 34,
                            Padding = new Thickness(2, 0),
                            VerticalAlignment = VerticalAlignment.Center,
                        };
                        int insertAt = parts.Children.IndexOf(hitArea);
                        parts.Children[insertAt] = edit;
                        bool completed = false;
                        void Finish(bool applyValue)
                        {
                            if (completed) return;
                            completed = true;
                            bool isEmpty = string.IsNullOrWhiteSpace(edit.Text);
                            if (applyValue && (isEmpty || long.TryParse(edit.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
                            {
                                long? parsed = isEmpty ? null : long.Parse(edit.Text, NumberStyles.Integer, CultureInfo.InvariantCulture);
                                apply(parsed);
                                activePresetName = null;
                                RefreshQuickPresetCombo();
                                Filter();
                            }
                            RenderAttrChips();
                        }
                        edit.KeyDown += (_, keyEvent) =>
                        {
                            if (keyEvent.Key == Key.Enter) { keyEvent.Handled = true; Finish(true); }
                            else if (keyEvent.Key == Key.Escape) { keyEvent.Handled = true; Finish(false); }
                        };
                        edit.LostFocus += (_, _) => Finish(true);
                        Dispatcher.UIThread.Post(() => { edit.Focus(); edit.SelectAll(); });
                    };
                    parts.Children.Add(hitArea);
                }

                int firstAt = editableValue is { } firstValue
                    ? text.IndexOf(firstValue.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    : text.IndexOf('…');
                if (firstAt < 0) firstAt = text.Length;
                if (firstAt > 0) parts.Children.Add(new TextBlock { Text = text[..firstAt], VerticalAlignment = VerticalAlignment.Center });
                AddNumber(editableValue?.ToString(CultureInfo.InvariantCulture) ?? "…", editableValue, onEditValue);
                int consumed = firstAt + (editableValue?.ToString(CultureInfo.InvariantCulture).Length ?? 1);
                if (onEditMaxValue is not null)
                {
                    int separator = text.IndexOf('–', consumed);
                    if (separator >= consumed) parts.Children.Add(new TextBlock { Text = text[consumed..(separator + 1)], VerticalAlignment = VerticalAlignment.Center });
                    string maxShown = editableMaxValue?.ToString(CultureInfo.InvariantCulture) ?? "…";
                    AddNumber(maxShown, editableMaxValue, onEditMaxValue);
                    int maxAt = editableMaxValue is { } maxValue
                        ? text.IndexOf(maxValue.ToString(CultureInfo.InvariantCulture), Math.Max(consumed, separator + 1), StringComparison.Ordinal)
                        : text.LastIndexOf('…');
                    int suffixAt = maxAt < 0 ? text.Length : maxAt + maxShown.Length;
                    if (suffixAt < text.Length) parts.Children.Add(new TextBlock { Text = text[suffixAt..], VerticalAlignment = VerticalAlignment.Center });
                }
                else if (consumed < text.Length)
                    parts.Children.Add(new TextBlock { Text = text[consumed..], VerticalAlignment = VerticalAlignment.Center });
                chipLabel = parts;
            }
            else
                chipLabel = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            var remove = new Button
            {
                Content = "×",
                Padding = new Thickness(4, 0),
                Margin = new Thickness(6, 0, 0, 0),
                Background = Avalonia.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = UiKit.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(remove, Loc.S("Remove filter"));
            remove.Click += (_, _) =>
            {
                onRemove();
                activePresetName = null;
                RefreshQuickPresetCombo();
                RenderAttrChips();
                Filter();
            };
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 0,
                Children = { chipLabel, remove },
            };
            var chip = new Border
            {
                Background = UiKit.AccentSoft,
                BorderBrush = UiKit.Accent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(8, 0),
                Margin = new Thickness(0, 0, 6, 4),
                Child = content,
            };
            attrChipsPanel.Children.Add(chip);
        }

        if (!string.IsNullOrEmpty(activeDivision))
            AddChip(Loc.F("League: {0}", activeDivision), () => { activeDivision = null; });
        if (!string.IsNullOrEmpty(activeClub))
            AddChip(Loc.F("Club: {0}", activeClub), () => { activeClub = null; });
        if (activeTeamClubAddress is not null && !string.IsNullOrEmpty(activeTeamClubName))
            AddChip(Loc.F("Team: {0}", activeTeamClubName), () => { activeTeamClubAddress = null; activeTeamClubName = null; });
        if (activeContractStatus is { } status)
            AddChip(ContractStatusChip(status), () => { activeContractStatus = null; });
        if (activeContractType is { } contractType)
            AddChip(ContractLabels.Of(contractType), () => { activeContractType = null; });
        if (activePlayingTime is { } playingTime)
            AddChip(ContractLabels.Of(playingTime), () => { activePlayingTime = null; });
        foreach (var clause in activeClauses.ToArray())
            AddChip(ClauseChip(clause), () => { activeClauses = activeClauses.Where(c => c.Type != clause.Type).ToArray(); });
        if (!string.IsNullOrEmpty(activeNationality))
            AddChip(Loc.F("Nation: {0}", activeNationality), () => { activeNationality = null; });

        if (activeMinAge is not null || activeMaxAge is not null)
        {
            AddChip($"{Loc.S("Age")} {activeMinAge?.ToString() ?? "…"}–{activeMaxAge?.ToString() ?? "…"}",
                () => { activeMinAge = null; activeMaxAge = null; },
                activeMinAge, value => activeMinAge = value is { } parsed ? (int)Math.Clamp(parsed, 0L, 100L) : null,
                activeMaxAge, value => activeMaxAge = value is { } parsed ? (int)Math.Clamp(parsed, 0L, 100L) : null);
        }

        if (activeMinCa is not null || activeMaxCa is not null)
        {
            AddChip($"{Loc.S("CA")} {activeMinCa?.ToString() ?? "…"}–{activeMaxCa?.ToString() ?? "…"}",
                () => { activeMinCa = null; activeMaxCa = null; },
                activeMinCa, value => activeMinCa = value is { } parsed ? (int)Math.Clamp(parsed, 1L, 200L) : null,
                activeMaxCa, value => activeMaxCa = value is { } parsed ? (int)Math.Clamp(parsed, 1L, 200L) : null);
        }

        if (activeMinPa is not null || activeMaxPa is not null)
        {
            AddChip($"{Loc.S("PA")} {activeMinPa?.ToString() ?? "…"}–{activeMaxPa?.ToString() ?? "…"}",
                () => { activeMinPa = null; activeMaxPa = null; },
                activeMinPa, value => activeMinPa = value is { } parsed ? (int)Math.Clamp(parsed, 1L, 200L) : null,
                activeMaxPa, value => activeMaxPa = value is { } parsed ? (int)Math.Clamp(parsed, 1L, 200L) : null);
        }

        foreach (var (key, range) in activeNumericRanges.ToArray())
        {
            string keyLabel = key.StartsWith("Personality:", StringComparison.Ordinal) ? Loc.S(key[12..]) : Loc.S(key);
            void SetRange(NumericRange value) { if (value.Min is null && value.Max is null) activeNumericRanges.Remove(key); else activeNumericRanges[key] = value; }
            AddChip($"{keyLabel} {range.Min?.ToString() ?? "…"}–{range.Max?.ToString() ?? "…"}", () => activeNumericRanges.Remove(key),
                range.Min,
                value => SetRange(range with { Min = value }),
                range.Max,
                value => SetRange(range with { Max = value }));
        }
        if (activeRoleCode is not null || activeMinRoleScore is not null)
        {
            string roleLabel = (activeRoleCode, activeMinRoleScore) switch
            {
                ({ } code, { } min) => Loc.F("Role: {0} >= {1:0.#}%", code, min),
                ({ } code, null) => Loc.F("Role: {0}", code),
                (null, { } min) => Loc.F("Best Role >= {0:0.#}%", min),
                _ => "Role"
            };
            AddChip(roleLabel, () => { activeRoleCode = null; activeMinRoleScore = null; });
        }
        if (activePreferredMoves != 0) AddChip(Loc.S("Preferred Moves"), () => activePreferredMoves = 0);

        if (activeForeignQuotaOnly) AddChip(Loc.S("Counts toward foreign-player quota"), () => activeForeignQuotaOnly = false);
        if (activeExcludeLoanedPlayers == true) AddChip(Loc.S("Exclude loaned players"), () => activeExcludeLoanedPlayers = null);
        foreach (var pos in activePositions.ToArray())
        {
            var shortPos = PositionLabels.Short(pos);
            if (activePositionRanges.TryGetValue(pos, out var pr) && (pr.Min is not null || pr.Max is not null))
            {
                string text = pr.Max is not null && pr.Max < 20
                    ? Loc.F("Pos: {0} {1}–{2}", shortPos, pr.Min ?? 1, pr.Max)
                    : Loc.F("Pos: {0} >= {1}", shortPos, pr.Min ?? activePosMinRating);
                AddChip(text, () => { activePositions.Remove(pos); activePositionThresholds.Remove(pos); activePositionRanges.Remove(pos); },
                    pr.Min,
                    value =>
                    {
                        var updated = pr with { Min = value };
                        if (updated.Min is null && updated.Max is null) { activePositions.Remove(pos); activePositionThresholds.Remove(pos); activePositionRanges.Remove(pos); }
                        else activePositionRanges[pos] = updated;
                    },
                    pr.Max,
                    value =>
                    {
                        var updated = pr with { Max = value };
                        if (updated.Min is null && updated.Max is null) { activePositions.Remove(pos); activePositionThresholds.Remove(pos); activePositionRanges.Remove(pos); }
                        else activePositionRanges[pos] = updated;
                    });
            }
            else
            {
                AddChip(Loc.F("Pos: {0} >= {1}", shortPos, activePositionThresholds.GetValueOrDefault(pos, activePosMinRating)),
                    () => { activePositions.Remove(pos); activePositionThresholds.Remove(pos); activePositionRanges.Remove(pos); },
                    activePositionThresholds.GetValueOrDefault(pos, activePosMinRating), value =>
                    {
                        if (value is { } threshold) activePositionThresholds[pos] = (int)Math.Clamp(threshold, 1L, 20L);
                        else { activePositions.Remove(pos); activePositionThresholds.Remove(pos); }
                    });
            }
        }

        foreach (var threshold in activeAttrThresholds.ToArray())
        {
            var label = Loc.Attribute(PlayerFields.All.First(f => f.Id == threshold.Attribute.ToString()).Label);
            AddChip($"{label} >= {threshold.MinValue}", () => activeAttrThresholds.RemoveAll(t => t.Attribute == threshold.Attribute),
                threshold.MinValue, value =>
                {
                    int index = activeAttrThresholds.FindIndex(t => t.Attribute == threshold.Attribute);
                    if (index < 0) return;
                    if (value is { } minValue) activeAttrThresholds[index] = activeAttrThresholds[index] with { MinValue = (int)Math.Clamp(minValue, 1L, 20L) };
                    else activeAttrThresholds.RemoveAt(index);
                });
        }

        int count = attrChipsPanel.Children.Count;
        bool hasAny = count > 0;
        attrChipsPanel.IsVisible = hasAny;
        clearAttrButton.IsVisible = hasAny;
    }

    void PopulateFilterDropdowns()
    {
        var g = SelectedPlayerGender();
        var players = rows.OfType<PlayerRecord>()
            .Where(p => (g is null || p.Gender == g) && (g != Fm27Editor.Core.Offsets.Gender.Men || p.Club?.Gender != Fm27Editor.Core.Offsets.Gender.Women))
            .ToArray();
        var leagues = players
            .Select(p => p.DivisionName)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.InvariantCultureIgnoreCase)
            .OrderBy(s => s, StringComparer.InvariantCultureIgnoreCase)
            .Prepend(Loc.S(AllLeaguesLabel))
            .ToArray();
        var nations = players
            .Select(p => p.NationalityName)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.InvariantCultureIgnoreCase)
            .OrderBy(s => s, StringComparer.InvariantCultureIgnoreCase)
            .Prepend(Loc.S(AllNationalitiesLabel))
            .ToArray();

        suppressFilterEvents = true;
        divisionFilter.ItemsSource = leagues;
        divisionFilter.SelectedIndex = 0;
        nationFilter.ItemsSource = nations;
        nationFilter.SelectedIndex = 0;
        RefreshClubDropdown();
        suppressFilterEvents = false;
    }

    void RefreshClubDropdown()
    {
        var g = SelectedPlayerGender();
        var players = rows.OfType<PlayerRecord>()
            .Where(p => (g is null || p.Gender == g) && (g != Fm27Editor.Core.Offsets.Gender.Men || p.Club?.Gender != Fm27Editor.Core.Offsets.Gender.Women));
        var selectedLeague = divisionFilter.SelectedItem as string;
        if (!string.IsNullOrEmpty(selectedLeague) && selectedLeague != Loc.S(AllLeaguesLabel))
            players = players.Where(p => string.Equals(p.DivisionName, selectedLeague, StringComparison.InvariantCultureIgnoreCase));

        var clubs = players
            .Select(p => p.ClubName)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.InvariantCultureIgnoreCase)
            .OrderBy(s => s, StringComparer.InvariantCultureIgnoreCase)
            .Prepend(Loc.S(AllClubsLabel))
            .ToArray();

        bool wasSuppressed = suppressFilterEvents;
        suppressFilterEvents = true;
        var prevClub = clubFilter.SelectedItem as string;
        clubFilter.ItemsSource = clubs;
        int idx = prevClub is not null ? Array.FindIndex(clubs, c => string.Equals(c, prevClub, StringComparison.InvariantCultureIgnoreCase)) : 0;
        clubFilter.SelectedIndex = idx >= 0 ? idx : 0;
        suppressFilterEvents = wasSuppressed;
    }

    void UpdateConnectionBadge()
    {
        connectionDot.Fill = backend.State.Status switch
        {
            ConnectionStatus.Connected => Brush("#22C55E"),
            ConnectionStatus.UnsupportedBuild => Brush("#F59E0B"),
            _ => Brush("#64748B")
        };
        UpdateProfileCapabilities();
    }

    void UpdateProfileCapabilities()
    {
        bool connected = backend.State.Status == ConnectionStatus.Connected;
        SetModuleVisible("Referees", !connected || Fm27Editor.Core.Officials.RefereeDirectory.Supported(backend.Session.Profile.Officials));
        if (clubSectionList.ItemsSource is not null) RefreshClubSectionRail();
    }

    /// <summary>What the user is editing right now; a write nobody grouped by name goes to this in the history.</summary>
    (string Kind, string Entity)? EditContext() => true switch
    {
        _ when ScreenEditContext() is { } screenContext => screenContext,
        _ when selected is { } player => ("Player", player.DisplayName),
        _ => null,
    };

    async Task ConnectAsync()
    {
        if (busy) return;
        busy = true;
        var elapsed = Stopwatch.StartNew();
        var report = new GameLoadReport(SetLoadingDetail);
        bool loaded = false;
        FlightRecorder.Current?.Log("load", "started");
        ShowLoading(Loc.S("Connecting to the game…"));
        connection.Text = Loc.S("Connecting…"); connectionDot.Fill = Brush("#94A3B8");
        try
        {
            ResetLoadedGame();
            var attach = Stopwatch.StartNew();
            await backend.ConnectAsync(CancellationToken.None);
            FlightRecorder.Current?.Log("load", $"attach: {attach.ElapsedMilliseconds} ms; {backend.State.Status}");
            Fm27Editor.Core.Settings.GameCurrency.TryApply();
            FlightRecorder.Current?.Log("game", $"connect result {backend.State.Status}: {backend.State.Message}");
            squadPresetUndo.Clear();
            releaseUndo.Clear();
            captainUndo.Clear();
            lastFreezeError = null;
            UpdateConnectionBadge();
            UpdateProfileCapabilities();
            connection.Text = Loc.S(backend.State.Message);
            if (backend.State.Status == ConnectionStatus.Connected)
            {
                backend.Edits.ContextProvider = EditContext;
                if (!SaveIsLoaded()) ShowNoSaveNotice();
                else
                {
                    noSaveAtConnect = false;
                    var data = await backend.LoadDataAsync(report, CancellationToken.None);
                    await LoadAsync(data);
                    await PrepareLoadedGameAsync(data, report);
                    await FinishReloadAsync(report);
                    RebindEntityTabs(report);
                    if (staleOverlay is not null) staleOverlay.IsVisible = false;
                    loaded = true;
                }
            }
            else
            {
                gameDateBadge.IsVisible = false; status.Text = Loc.S(backend.State.Message);
                if (backend.State.Message.Contains("task_for_pid", StringComparison.Ordinal)) _ = OfferPluginSetupAsync(refused: true);
            }
            if (report.Errors.Count > 0) status.Text = string.Join("; ", report.Errors);
            else if (backend.FreezeError is { } error) status.Text = Loc.F("Freezer unavailable: {0}", error);
        }
        catch (Exception ex)
        {
            report.Fail("load", ex);
            status.Text = UserMessage.For(ex);
        }
        finally
        {
            if (!loaded && activeEntityButton is not null)
                ShowUnavailableEntityTab(Loc.S("Load Game to refresh this tab."));
            myClubView?.RefreshFromCurrentGame();
            HideLoading();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            FlightRecorder.Current?.Log("load", $"{(loaded && report.Succeeded ? "ready" : "incomplete")}: {elapsed.ElapsedMilliseconds} ms; errors {report.Errors.Count}");
            busy = false;
            if (loaded)
                _ = Task.Run(() =>
                {
                    System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true); // Aggressive refuses a non-blocking collection
                });
        }
    }

    async Task LoadAsync(LoadedGameData? data = null)
    {
        module ??= Modules.Registered.OfType<PlayersModule>().Single();
        int current = ++generation;
        var elapsed = Stopwatch.StartNew();
        try
        {
            var loaded = data is null
                ? await module.LoadAsync(backend, CancellationToken.None)
                : data.Players.OrderByDescending(p => p.CurrentAbility).Cast<object>().ToArray();
            if (data is not null) RegenIds.Current = RegenIds.FirstCreatedId(data.Players.Where(p => p.Id is not null).Select(p => p.Id!.Value));
            if (current != generation) return;
            rows = loaded;
            if (module is PlayersModule) ConfigureColumns();
            InvalidateRetiringPlayers();
            if (data is null && retiringGrid?.IsVisible == true) RefreshRetiringPlayers();
            InvalidateFutureTransfers();
            if (data is null && futureGrid?.IsVisible == true) RefreshFutureTransfers();
            selected = null;
            drafts.Clear();
            contractDrafts.Clear();
            playerSource = loaded.OfType<PlayerRecord>().ToArray();
            editor.Children.Clear();

            if (backend.GameDate is { } gd)
            {
                gameDateText.Text = gd.ToString("dd MMM yyyy", Inv);
                gameDateBadge.IsVisible = true;
            }
            else
            {
                gameDateBadge.IsVisible = false;
            }

            PopulateFilterDropdowns();
            await FilterInternal(reportStatus: true, immediate: true);
            if (data is null)
            {
                RebindPlayerTabs();
                if (playerTabs.FirstOrDefault(tab => tab.Button == activeEntityButton) is { } active)
                    ActivatePlayerTab(active);
            }
            UpdateConnectionBadge();
            myClubView?.RefreshFromCurrentGame();
            if (rows.Count == 0) status.Text = Loc.S("0 players");
            FlightRecorder.Current?.Log("game", $"loaded {rows.Count} {module.Title} rows in {elapsed.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) { if (data is not null) throw; status.Text = UserMessage.For(ex); }
    }

    void ConfigureColumns()
    {
        grid.Columns.Clear();
        sortHeaderIndicators.Clear();
        if (module is null) return;
        long? transferBudget = null;
        var abilityBands = new Dictionary<string, ValueBands>();
        LeagueCaBands leagueCaBands = default;
        TeamMcaBands teamMcaBands = default;
        if (module is PlayersModule && PlayerColorSetting.Enabled)
        {
            var playerPopulation = backend.Data?.Players ?? rows.OfType<PlayerRecord>().ToArray();
            leagueCaBands = CurrentLeagueCaBands();
            teamMcaBands = CurrentTeamMcaBands();
            abilityBands["PA"] = Bands(playerPopulation.Select(p => (int)p.PotentialAbility));
        }
        if (module is PlayersModule && PlayerColorSetting.Enabled && PlayerColorSetting.IsFieldEnabled("AskingPrice")
            && backend.State.Status == ConnectionStatus.Connected)
        {
            var managerClubs = backend.Data is { } data && ReferenceEquals(data.Session, backend.Session)
                ? ReadCurrentHumanManagers(data.Session).Where(m => m.Club is not null).Select(m => (ulong?)m.Club!.Address)
                : Enumerable.Empty<ulong?>();
            var candidates = managerClubs
                .Concat(new[] { myClubView?.SelectedClubAddress })
                .Where(address => address.HasValue && address.Value != 0).Select(address => address!.Value).Distinct();
            var access = new ClubFieldAccess(backend.Session.Memory, backend.Session.Profile, backend.Session.ModuleBase);
            var finance = new ClubFinanceReader(backend.Session.Memory, backend.Session.Profile, backend.Session.ModuleBase);
            foreach (ulong clubAddress in candidates)
            {
                transferBudget = access.Read(clubAddress, ClubField.TransferBudgetRemaining)
                    ?? finance.Read(clubAddress)?.TransferBudget;
                if (transferBudget is not null) break;
            }
        }
        foreach (var c in module.Columns)
        {
            if (module is PlayersModule && c.Title == "Name")
            {
                grid.Columns.Add(new DataGridTemplateColumn
                {
                    Header = Loc.S(c.Title),
                    SortMemberPath = c.Binding,
                    Width = new DataGridLength(190),
                    MinWidth = 160,
                    CellTemplate = new FuncDataTemplate<PlayerRecord>((p, _) =>
                    {
                        if (p is null) return null;
                        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
                        row.Children.Add(new TextBlock
                        {
                            Text = p.DisplayName,
                            VerticalAlignment = VerticalAlignment.Center,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            Margin = new Thickness(8, 0),
                        });
                        var copy = CreateCopyNameButton(() => p.DisplayName, 22);
                        Grid.SetColumn(copy, 1);
                        row.Children.Add(copy);
                        return row;
                    }),
                });
                continue;
            }
            if (module is PlayersModule && c.Title == "Professionalism")
            {
                var header = CreatePlayerSortHeader("Prof.", PlayerSortKey.Professionalism);
                ToolTip.SetTip(header, Loc.S(c.Title));
                var colourColumn = new DataGridTemplateColumn
                {
                    Header = header,
                    Width = new DataGridLength(64),
                    MinWidth = 54,
                    CellStyleClasses = { "numeric" },
                    CellTemplate = new FuncDataTemplate<PlayerRecord>((p, _) => new TextBlock
                    {
                        Text = p is null ? "" : p.PersonalityValue(PersonalityAttribute.Professionalism).ToString(Inv),
                        Foreground = p is not null && ColourEnabled("Professionalism") ? RatingColor(p.PersonalityValue(PersonalityAttribute.Professionalism)) : UiKit.TextPrimary,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(8, 0),
                    }),
                    CanUserSort = false,
                };
                if (c.Title != "Nationality") colourColumn.CellStyleClasses.Add("numeric");
                grid.Columns.Add(colourColumn);
                continue;
            }
            if (module is PlayersModule && c.Title is "Height" or "Pace" or "Stamina" or "Acceleration" or "Jumping Reach")
            {
                PlayerAttribute? metricAttribute = c.Title switch
                {
                    "Pace" => PlayerAttribute.Pace,
                    "Stamina" => PlayerAttribute.Stamina,
                    "Acceleration" => PlayerAttribute.Acceleration,
                    "Jumping Reach" => PlayerAttribute.JumpingReach,
                    _ => null,
                };
                string compactTitle = c.Title switch
                {
                    "Acceleration" => "Acc.",
                    "Jumping Reach" => "Jump.",
                    _ => c.Title,
                };
                double metricWidth = c.Title switch
                {
                    "Height" => 84,
                    "Pace" => 72,
                    "Stamina" => 78,
                    "Acceleration" => 72,
                    _ => 82,
                };
                double metricMinWidth = c.Title switch
                {
                    "Height" => 64,
                    "Pace" => 54,
                    "Stamina" => 58,
                    "Acceleration" => 58,
                    _ => 64,
                };
                var header = CreatePlayerSortHeader(compactTitle,
                    metricAttribute is not null ? PlayerSortKey.Attribute : PlayerSortKey.Height, metricAttribute);
                if (!string.Equals(compactTitle, c.Title, StringComparison.Ordinal))
                    ToolTip.SetTip(header, Loc.S(c.Title));
                grid.Columns.Add(new DataGridTemplateColumn
                {
                    Header = header,
                    Width = new DataGridLength(metricWidth),
                    MinWidth = metricMinWidth,
                    CellStyleClasses = { "numeric" },
                    CellTemplate = new FuncDataTemplate<PlayerRecord>((p, _) =>
                    {
                        if (p is null) return null;
                        int value = c.Title switch
                        {
                            "Height" => p.Height,
                            "Pace" => p.Attribute(PlayerAttribute.Pace),
                            "Stamina" => p.Attribute(PlayerAttribute.Stamina),
                            "Acceleration" => p.Attribute(PlayerAttribute.Acceleration),
                            "Jumping Reach" => p.Attribute(PlayerAttribute.JumpingReach),
                            _ => 0,
                        };
                        return new TextBlock
                        {
                            Text = value.ToString(Inv),
                            Foreground = p is not null && ColourEnabled(c.Title == "Jumping Reach" ? "JumpingReach" : c.Title)
                                ? c.Title == "Height" ? HeightColor(value) : RatingColor(value) : UiKit.TextPrimary,
                            HorizontalAlignment = HorizontalAlignment.Right,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(8, 0),
                        };
                    }),
                    CanUserSort = false,
                });
                continue;
            }
            if (module is PlayersModule && c.Title == "CA" && metaToggle.IsChecked == true)
            {
                grid.Columns.Add(new DataGridTemplateColumn
                {
                    Header = new TextBlock { Text = "MCA", Tag = "MCA" },
                    Width = new DataGridLength(60),
                    MinWidth = 58,
                    CellStyleClasses = { "numeric" },
                    CellTemplate = new FuncDataTemplate<PlayerRecord>((p, _) =>
                    {
                        int value = p is null || McaCalculator.IsGoalkeeper(p) ? 0 : ScoutingMetrics.McaRounded(p);
                        return new TextBlock
                        {
                            Text = p is null ? "" : McaCalculator.IsGoalkeeper(p) ? "-" : value.ToString(Inv),
                            Foreground = p is not null && value > 0 && ColourEnabled("MCA") ? TeamMcaColor(value, teamMcaBands) : UiKit.TextPrimary,
                            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0),
                        };
                    }),
                });
            }

            DataGridLength width = c.Title switch
            {
                "Name" => new DataGridLength(190),
                "Age" => new DataGridLength(48),
                "CA" => new DataGridLength(60),
                "PA" => new DataGridLength(60),
                "Professionalism" => new DataGridLength(64),
                "Position" => new DataGridLength(106),
                "Club" => new DataGridLength(180),
                "Nationality" => new DataGridLength(130),
                "Asking Price" => new DataGridLength(118),
                _ => new DataGridLength(72),
            };
            double minWidth = c.Title switch
            {
                "Name" => 160,
                "Club" => 155,
                "Position" => 86,
                "Nationality" => 110,
                "Asking Price" => 90,
                "Age" => 42,
                "CA" or "PA" => 52,
                "Professionalism" => 54,
                _ => 50,
            };
            object columnHeader = c.Title == "Position"
                ? new TextBlock { Text = "Pos.", VerticalAlignment = VerticalAlignment.Center }
                : Loc.S(c.Title);
            if (c.Title == "Position" && columnHeader is Control positionHeader)
                ToolTip.SetTip(positionHeader, Loc.S("Position"));
            var col = new DataGridTextColumn
            {
                Header = columnHeader,
                SortMemberPath = c.Binding,
                Binding = c.Title == "Asking Price" ? new Binding(c.Binding) { StringFormat = "N0" } : new Binding(c.Binding),
                Width = width,
                MinWidth = minWidth,
            };
            if (module is PlayersModule && c.Title == "Asking Price")
            {
                col.Header = CreatePlayerSortHeader(c.Title, PlayerSortKey.AskingPrice);
                col.CanUserSort = false;
            }
            if (module is PlayersModule && (c.Title is "Age" or "CA" or "PA" or "Asking Price" or "Nationality"))
            {
                string colourField = c.Title == "Nationality" ? "Country" : c.Title;
                var colourColumn = new DataGridTemplateColumn
                {
                    Header = col.Header, SortMemberPath = c.Binding, Width = width, MinWidth = minWidth,
                    CanUserSort = col.CanUserSort,
                    CellTemplate = new FuncDataTemplate<PlayerRecord>((p, _) =>
                    {
                        if (p is null) return new TextBlock();
                        string value = c.Title switch
                        {
                            "Age" => p.Age?.ToString(Inv) ?? "",
                            "CA" => p.CurrentAbility.ToString(Inv),
                            "PA" => p.PotentialAbility.ToString(Inv),
                            "Asking Price" => p.DisplayAskingPrice?.ToString("N0", Inv) ?? "",
                            "Nationality" => p.NationalityName,
                            _ => "",
                        };
                        IBrush foreground = UiKit.TextPrimary;
                        if (ColourEnabled(colourField))
                        {
                            foreground = c.Title switch
                            {
                                "Age" when p.Age is { } age => AgeColor(age),
                                "CA" => LeagueCaColor(p.CurrentAbility, leagueCaBands),
                                "PA" => BandColor(p.PotentialAbility, abilityBands.GetValueOrDefault("PA")),
                                "Asking Price" when transferBudget is { } budget && p.DisplayAskingPrice is { } price => PriceColor(price, budget),
                                "Nationality" when value.Length > 0 => IsEuropeanCountry(value) ? Brush("#38BDF8") : Brush("#F87171"),
                                _ => UiKit.TextPrimary,
                            };
                        }
                        return new TextBlock { Text = value, Foreground = foreground, HorizontalAlignment = c.Title is "Age" or "CA" or "PA" or "Asking Price" ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                    }),
                };
                if (c.Title != "Nationality") colourColumn.CellStyleClasses.Add("numeric");
                grid.Columns.Add(colourColumn);
                continue;
            }
            if (c.Title is "Age" or "CA" or "PA" or "Asking Price") col.CellStyleClasses.Add("numeric");
            grid.Columns.Add(col);
        }
        if (module is PlayersModule)
        {
            if (LegacyScoutingAvailability.Enabled)
            {
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "RCA",
                Width = new DataGridLength(56),
                MinWidth = 46,
                CellTemplate = new FuncDataTemplate<PlayerRecord>((p, _) => new TextBlock
                {
                    Text = p is null ? "" : ScoutingMetrics.Rca(p).ToString(Inv),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0),
                    Foreground = Brush("#38BDF8"),
                })
            });
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = Loc.S("Best Role"),
                Width = new DataGridLength(112),
                MinWidth = 92,
                CellTemplate = new FuncDataTemplate<PlayerRecord>((p, _) =>
                {
                    var text = "";
                    if (p is not null)
                    {
                        var best = ScoutingMetrics.BestRole(p);
                        text = $"{best.Role.Code} {best.Score:0.0}%";
                    }
                    return new TextBlock
                    {
                        Text = text,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(8, 0),
                    };
                })
            });
            }
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = Loc.S("Personality"),
                Width = new DataGridLength(160),
                MinWidth = 135,
                CellTemplate = new FuncDataTemplate<PlayerRecord>((p, _) =>
                {
                    var classified = p is null ? null : ScoutingMetrics.Personality(p);
                    return new TextBlock
                    {
                        Text = classified is null ? "" : Loc.S(classified.Name),
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(8, 0),
                        Foreground = classified?.IsNegative == true ? Brush("#F87171") : UiKit.TextPrimary,
                    };
                })
            });
        }

        foreach (var column in grid.Columns) column.CanUserResize = true;
        if (module is PlayersModule && metaToggle.IsChecked == true)
            ToolGrid.EnableSort<PlayerRecord>(grid, new Dictionary<string, Func<PlayerRecord, IComparable?>>
            {
                ["MCA"] = p => McaCalculator.IsGoalkeeper(p) ? null : ScoutingMetrics.McaRounded(p),
            });
        RefreshSortHeaderIndicators();
    }

    Button CreatePlayerSortHeader(string title, PlayerSortKey key, PlayerAttribute? attribute = null)
    {
        var arrow = new TextBlock
        {
            Width = 12,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = UiKit.TextSecondary,
            FontSize = 11,
        };
        var titleText = new TextBlock
        {
            Text = Loc.S(title),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = UiKit.TextSecondary,
            FontWeight = FontWeight.Normal,
            FontSize = 13,
        };
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12") };
        content.Children.Add(titleText);
        Grid.SetColumn(arrow, 1);
        content.Children.Add(arrow);
        var header = new Button
        {
            Content = content,
            Padding = new Thickness(4, 0),
            Background = Avalonia.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
            Foreground = UiKit.TextSecondary,
            FontWeight = FontWeight.Normal,
            FontSize = 13,
        };
        ToolTip.SetTip(header, Loc.S(title));
        header.Click += (_, _) => SelectPlayerSort(key, attribute);
        sortHeaderIndicators.Add((arrow, key, attribute));
        return header;
    }

    void RefreshSortHeaderIndicators()
    {
        var selected = sortCombo.SelectedItem as SortOption;
        foreach (var (arrow, key, attribute) in sortHeaderIndicators)
            arrow.Text = selected?.Key == key && selected.Attribute == attribute
                ? sortDescending ? "↓" : "↑"
                : "";
    }

    Button CreateCopyNameButton(Func<string> getName, double size = 26)
    {
        var button = new Button
        {
            Width = size,
            Height = size,
            Padding = new Thickness(4),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new PathIcon
            {
                Width = size <= 22 ? 13 : 16,
                Height = size <= 22 ? 13 : 16,
                Data = Geometry.Parse("M16,1H4C2.9,1 2,1.9 2,3V17H4V3H16V1M19,5H8C6.9,5 6,5.9 6,7V21C6,22.1 6.9,23 8,23H19C20.1,23 21,22.1 21,21V7C21,5.9 20.1,5 19,5M19,21H8V7H19V21Z"),
            },
        };
        ToolTip.SetTip(button, Loc.S("Copy full name"));
        button.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(button)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(getName());
        };
        return button;
    }

    void RefreshMetaPresentation()
    {
        bool removedMcaFilter = metaToggle.IsChecked != true && activeNumericRanges.Remove("MCA");
        ConfigureColumns();
        if (removedMcaFilter)
        {
            RenderAttrChips();
            Filter();
        }
        if (playerTabs.Any(tab => ReferenceEquals(tab.Button, activeEntityButton))) RenderEditor();
        myClubView?.RefreshMetaPresentation();
    }

    IReadOnlyDictionary<ulong, ulong> LoanTeamClubs()
    {
        if (!ReferenceEquals(loanClubSource, clubCache))
        {
            var map = new Dictionary<ulong, ulong>();
            if (clubCache is not null)
                foreach (var club in clubCache)
                    foreach (var team in club.Teams)
                        if (club.Address != 0 && team.Address != 0) map.TryAdd(team.Address, club.Address);
            loanTeamClubs = map;
            loanClubSource = clubCache;
        }
        return loanTeamClubs;
    }

    PlayerFilter BuildCurrentFilter() => new()
    {
        OrConditions = activeOrConditions,
        NameQuery = search.Text,
        Club = activeClub,
        Nationality = activeNationality,
        Division = activeDivision,
        TeamClubAddress = activeTeamClubAddress,
        TeamClubName = activeTeamClubName,
        ContractStatus = activeContractStatus,
        ContractType = activeContractType,
        AgreedPlayingTime = activePlayingTime,
        Clauses = activeClauses,
        MinAge = activeMinAge,
            MaxAge = activeMaxAge,
            MinCa = activeMinCa,
            MaxCa = activeMaxCa,
            MinPa = activeMinPa,
            MaxPa = activeMaxPa,
            Positions = activePositions.ToArray(),
            PositionThresholds = new Dictionary<PlayerPosition, int>(activePositionThresholds),
            PositionRanges = new Dictionary<PlayerPosition, NumericRange>(activePositionRanges),
            PositionOrConditions = activePositionOrConditions,
            NumericRanges = activeNumericRanges
                .Where(entry => entry.Key != "MCA" || metaToggle.IsChecked == true)
                .ToDictionary(entry => entry.Key, entry => entry.Value),
            RequiredPreferredMoves = activePreferredMoves,
            PositionMinRating = activePosMinRating,
            MatchAnyPosition = activeMatchAnyPosition,
            ExcludeLoanedPlayers = activeExcludeLoanedPlayers,
            ForeignQuotaOnly = activeForeignQuotaOnly,
            TeamClubs = activeExcludeLoanedPlayers == true ? LoanTeamClubs() : null,
            AttributeThresholds = activeAttrThresholds.ToArray(),
            RoleCode = activeRoleCode,
            MinRoleScore = activeMinRoleScore,
            Gender = SelectedPlayerGender(),
            ExcludeWomenClubs = SelectedPlayerGender() == Fm27Editor.Core.Offsets.Gender.Men,
    };

    /// <summary>Contract Type, Agreed Playing Time and clause filters need live contract reads; the rest is snapshot.</summary>
    static bool NeedsContractDetailSearch(PlayerFilter filter) =>
        filter.ContractType is not null || filter.AgreedPlayingTime is not null || filter.Clauses.Count > 0;

    IReadOnlyList<PlayerRecord> FilterByRelationships(IReadOnlyList<PlayerRecord> rows) =>
        RelationFilter.Find(rows, activeRelationships, new PlayerStatusReader(backend.Session.Memory, backend.Session.Profile, backend.Session.ModuleBase));

    void SelectPlayerSort(PlayerSortKey key, PlayerAttribute? attribute = null)
    {
        var option = sortCombo.ItemsSource?.OfType<SortOption>().FirstOrDefault(o => o.Key == key && o.Attribute == attribute);
        if (option is null) return;
        if (Equals(sortCombo.SelectedItem, option))
        {
            grid.CollectionView?.SortDescriptions.Clear();
            sortDescending = !sortDescending;
            sortDirButton.Content = sortDescending ? "↓" : "↑";
            RefreshSortHeaderIndicators();
            Filter();
        }
        else sortCombo.SelectedItem = option;
    }

    void Filter() => _ = FilterInternal(reportStatus: true);

    bool HasExtraPlayerFilters() =>
        !string.IsNullOrWhiteSpace(search.Text) || activeDivision is not null || activeClub is not null || activeNationality is not null ||
        activeTeamClubAddress is not null || activeContractStatus is not null || activeContractType is not null || activePlayingTime is not null ||
        activeClauses.Count > 0 ||
        activeMinAge is not null || activeMaxAge is not null || activeMinCa is not null || activeMaxCa is not null ||
        activeMinPa is not null || activeMaxPa is not null || activePositions.Count > 0 || activePositionRanges.Count > 0 ||
        activeRoleCode is not null || activeMinRoleScore is not null ||
        activeForeignQuotaOnly || activeExcludeLoanedPlayers == true || activeNumericRanges.Count > 0 || activePreferredMoves != 0 || activeAttrThresholds.Count > 0 || activeRelationships.Count > 0;

    async Task FilterInternal(bool reportStatus, bool immediate = false)
    {
        int version = ++searchVersion;
        exportCsvButton.IsEnabled = exportJsonButton.IsEnabled = false;
        if (module is null) { if (immediate) throw new InvalidOperationException("The player module is unavailable"); return; }
        var currentRows = rows;
        var currentModule = module;
        IReadOnlyList<object>? result;
        if (module is PlayersModule pm)
        {
            var filter = BuildCurrentFilter();
            var sortOpt = sortCombo.SelectedItem as SortOption;
            var sort = new PlayerSortSpec(
                sortOpt?.Key ?? PlayerSortKey.CurrentAbility,
                sortDescending,
                sortOpt?.Attribute);
            try
            {
                result = await latestPlayerSearch.RunAsync(
                    ct => playerSearchIndex.Filter(currentRows, pm, filter with { ForeignQuotaOnly = false }, sort, ct), immediate ? TimeSpan.Zero : TimeSpan.FromMilliseconds(100));
            }
            catch (Exception ex) { if (immediate) throw; status.Text = UserMessage.For(ex); return; }
            if (result is null || version != searchVersion || !ReferenceEquals(rows, currentRows) || !ReferenceEquals(module, currentModule))
            { if (immediate) throw new InvalidOperationException("The player filter changed while loading"); return; }
            if (filter.ForeignQuotaOnly && result is not null)
            {
                try
                {
                    var candidates = result.OfType<PlayerRecord>().ToArray();
                    var reader = new PlayerStatusReader(backend.Session.Memory, backend.Session.Profile, backend.Session.ModuleBase);
                    result = (await Task.Run(() => foreignQuotaCache.Find(currentRows, candidates, reader, () => version != Volatile.Read(ref searchVersion)))).Cast<object>().ToArray();
                    if (version != searchVersion || !ReferenceEquals(rows, currentRows) || !ReferenceEquals(module, currentModule))
                    { if (immediate) throw new InvalidOperationException("The player filter changed while loading"); return; }
                }
                catch (OperationCanceledException) when (version != searchVersion) { return; }
                catch (Exception ex) { if (immediate) throw; status.Text = UserMessage.For(ex); return; }
            }
            if (result is not null && NeedsContractDetailSearch(filter))
            {
                try
                {
                    var criteria = new ContractSearchCriteria(filter.ContractType, filter.AgreedPlayingTime) { Clauses = filter.Clauses };
                    var snapshot = result.OfType<PlayerRecord>().ToArray();
                    var found = await Task.Run(() => new ContractSearch(backend.Session.Contracts).Find(snapshot, criteria));
                    if (version != searchVersion || !ReferenceEquals(rows, currentRows) || !ReferenceEquals(module, currentModule))
                    { if (immediate) throw new InvalidOperationException("The player filter changed while loading"); return; }
                    result = found.Matches.Cast<object>().ToArray();
                }
                catch (Exception ex) { if (immediate) throw; status.Text = UserMessage.For(ex); return; }
            }
        }
        else
        {
            var g = SelectedPlayerGender();
            string query = search.Text?.Trim() ?? "";
            result = rows.Where(r =>
                (r is not PlayerRecord p || ((g is null || p.Gender == g) && (g != Fm27Editor.Core.Offsets.Gender.Men || p.Club?.Gender != Fm27Editor.Core.Offsets.Gender.Women))) &&
                (query.Length == 0 || module.Matches(r, query))).ToArray();
        }

        if (module is PlayersModule && activeRelationships.Count > 0 && result is not null)
        {
            var candidates = result.OfType<PlayerRecord>().ToArray();
            result = (await Task.Run(() => FilterByRelationships(candidates))).Cast<object>().ToArray();
        }

        if (result is null || version != searchVersion || !ReferenceEquals(rows, currentRows) || !ReferenceEquals(module, currentModule))
        { if (immediate) throw new InvalidOperationException("The player filter changed while loading"); return; }
        var prevSelectedAddress = selected?.Address;
        updating = true;
        ToolGrid.SetItems(grid, result);
        exportCsvButton.IsEnabled = exportJsonButton.IsEnabled = module is PlayersModule;
        PlayerRecord? nextSelection = null;
        if (prevSelectedAddress is { } addr)
            nextSelection = result.OfType<PlayerRecord>().FirstOrDefault(p => p.Address == addr);
        grid.SelectedItem = nextSelection;
        updating = false;

        if (backend.State.Status == ConnectionStatus.Connected)
        {
            connection.Text = result.Count == rows.Count
                ? $"{Loc.S(backend.State.Message)} · {rows.Count:N0}"
                : $"{Loc.S(backend.State.Message)} · {result.Count:N0} / {rows.Count:N0}";
        }
        if (reportStatus && rows.Count > 0)
        {
            string noun = Loc.S(currentModule.Title).ToLowerInvariant();
            if (result.Count == rows.Count)
                status.Text = Loc.F("{0:N0} {1}", rows.Count, noun);
            else
            {
                string reason = SelectedPlayerGender() is { } g && !HasExtraPlayerFilters()
                    ? Loc.F("{0} filter", Loc.S(g.ToString()))
                    : Loc.S("filter");
                status.Text = Loc.F("{0:N0} of {1:N0} {2} shown ({3:N0} hidden by {4})", result.Count, rows.Count, noun, rows.Count - result.Count, reason);
            }
        }

        bool viewingPlayerTab = playerTabs.Any(t => ReferenceEquals(t.Root, bodyHost.Content));
        if (!viewingPlayerTab && !ReferenceEquals(selected, nextSelection))
        {
            selected = nextSelection;
            RenderEditor();
        }
    }

    async Task CheckSelectedAsync()
    {
        if (selected is null || busy || backend.State.Status != ConnectionStatus.Connected) return;
        try
        {
            var address = selected.Address;
            var player = await Task.Run(() => backend.Players.Reload(address));
            if (player is null && selected?.Address == address) { status.Text = Loc.S("Player no longer available; reloading"); await LoadAsync(); }
        }
        catch (Exception ex) { status.Text = UserMessage.For(ex); }
    }

    static Border MetaBadge(string text, bool highlight = false) => new()
    {
        Height = 24,
        VerticalAlignment = VerticalAlignment.Center,
        Background = Brush(highlight ? "#261B47" : "#1D2233"),
        BorderBrush = Brush(highlight ? "#6D28D9" : "#2C334A"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(8, 0),
        Margin = new Thickness(0, 0, 6, 0),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = highlight ? FontWeight.SemiBold : FontWeight.Medium,
            Foreground = Brush(highlight ? "#E9D5FF" : "#CBD5E1")
        }
    };

    static Button MetaLink(string text, bool highlight = false) => new()
    {
        Content = text, Padding = new Thickness(8, 2), Margin = new Thickness(0, 0, 6, 0),
        FontSize = 13, MinHeight = 0, Background = Brush(highlight ? "#261B47" : "#1D2233"),
        BorderBrush = Brush(highlight ? "#6D28D9" : "#2C334A"), BorderThickness = new Thickness(1),
        Foreground = Brush(highlight ? "#E9D5FF" : "#CBD5E1"),
    };

    TextBlock? playerRcaValue;

    void RenderEditor()
    {
        editor.Children.Clear();
        playerRcaValue = null;
        informationDirty = null;
        saveInformation = null;
        if (selected is not { } player) return;
        var playerTab = playerTabs.FirstOrDefault(t => ReferenceEquals(t.Panel, editor));
        if (playerTab is not null)
        {
            playerTab.InformationDirty = null;
            playerTab.SaveInformation = null;
        }
        if (!drafts.TryGetValue(player.Address, out var draft)) drafts[player.Address] = draft = new PlayerDraft(player);

        var commands = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        playerRcaValue = new TextBlock
        {
            Text = draft.RecommendedAbility().ToString(Inv),
            FontSize = 16,
            FontWeight = FontWeight.Black,
            Foreground = Brush("#4ADE80"),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 34,
        };
        var rcaBox = UiKit.StatBox("RCA", playerRcaValue);
        ToolTip.SetTip(rcaBox, Loc.S("Recommended Current Ability"));
        commands.Children.Add(rcaBox);

        foreach (var field in PlayerFields.All.Where(f => f.Group == "Ability"))
        {
            var ability = new NumericUpDown
            {
                Minimum = field.Min, Maximum = field.Max, Value = draft.Value(field),
                Width = 46, MinHeight = 24, Height = 24, ShowButtonSpinner = false,
                FontSize = 16, FontWeight = FontWeight.Black,
                Classes = { "borderless" },
                HorizontalContentAlignment = HorizontalAlignment.Right,
                VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = Brush(field.Id == "CurrentAbility" ? "#38BDF8" : "#C084FC"),
            };
            ability.ValueChanged += (_, e) =>
            {
                if (updating || e.NewValue is null || e.NewValue == e.OldValue) return;
                draft.Stage(field, (int)e.NewValue.Value);
                UpdateScalarDraftState(player);
            };
            commands.Children.Add(UiKit.StatBox(Loc.S(field.Label), ability));
        }
        if (LegacyScoutingAvailability.Enabled)
        {
        var bestRole = ScoutingMetrics.BestRole(player);
        var roleValue = new TextBlock
        {
            Text = $"{bestRole.Role.Code} {bestRole.Score:0.0}%",
            FontSize = 13,
            FontWeight = FontWeight.Bold,
            Foreground = Brush("#E2E8F0"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        commands.Children.Add(UiKit.StatBox("Best Role", roleValue));

        }

        saveButton = new Button { IsVisible = false, Content = Loc.S("Save changes"), IsEnabled = draft.Count > 0, Classes = { "accent" }, Margin = new Thickness(4, 0, 0, 0) };
        saveButton.Click += (_, _) => SavePlayerChanges(player);

        var badges = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (player.Id is { } pid)
            badges.Children.Add(UiKit.MetaText($"ID {pid}"));

        if (player.Club is { } club && !string.IsNullOrEmpty(player.ClubName))
        {
            if (badges.Children.Count > 0) badges.Children.Add(UiKit.MetaDot());
            var link = UiKit.MetaLinkButton(club.Name ?? player.ClubName, highlight: true);
            link.Click += async (_, _) => await OpenPlayerClubAsync(club.Address);
            badges.Children.Add(link);
        }

        if (player.Division is { } division && !string.IsNullOrEmpty(player.DivisionName))
        {
            if (badges.Children.Count > 0) badges.Children.Add(UiKit.MetaDot());
            var link = UiKit.MetaLinkButton(division.Name ?? player.DivisionName);
            link.Click += (_, _) => OpenPlayerCompetition(division.Address);
            badges.Children.Add(link);
        }

        if (player.Nationality is { } nation && !string.IsNullOrEmpty(player.NationalityName))
        {
            if (badges.Children.Count > 0) badges.Children.Add(UiKit.MetaDot());
            int? natId = nation.Id;
            if (natId is null or <= 0)
            {
                nationCatalogue ??= (backend.Data?.Nations ?? backend.Session.Nations.LoadAll()).Where(n => n.DisplayName.Length > 0).OrderBy(n => n.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
                natId = nationCatalogue.FirstOrDefault(n => n.Address == nation.Address)?.Id
                    ?? nationCatalogue.FirstOrDefault(n => string.Equals(n.Name, player.NationalityName, StringComparison.OrdinalIgnoreCase))?.Id;
            }
            var flag = graphics.NationFlag(natId, 14);
            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { flag, new TextBlock { Text = nation.Name ?? player.NationalityName, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center } },
            };
            var link = UiKit.MetaLinkButton(content);
            link.Click += async (_, _) => await OpenPlayerNationAsync(nation.Address);
            badges.Children.Add(link);
        }

        if (player.Age is { } age)
        {
            if (badges.Children.Count > 0) badges.Children.Add(UiKit.MetaDot());
            badges.Children.Add(UiKit.MetaText(Loc.F("{0} yrs", age)));
        }

        if (player.Gender == Fm27Editor.Core.Offsets.Gender.Women)
        {
            if (badges.Children.Count > 0) badges.Children.Add(UiKit.MetaDot());
            badges.Children.Add(UiKit.MetaText(Loc.S("Women"), highlight: true));
        }

        commands.Children.Insert(0, new FavoriteStar(player.Id));
        if (metaToggle.IsChecked == true)
        {
            commands.Children.Insert(1, UiKit.StatBox("MCA", new TextBlock
            {
                Text = McaCalculator.IsGoalkeeper(player) ? "-" : ScoutingMetrics.McaRounded(player).ToString(Inv),
                FontSize = 16,
                FontWeight = FontWeight.Black,
                Foreground = Brush("#C084FC"),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                MinWidth = 34,
            }));
        }
        var portrait = graphics.Image("person", player.Id, 72);
        var identityHeader = UiKit.EntityBannerWithTitleAction(player.DisplayName, badges,
            commands.Children.Count > 0 ? commands : null, CreateCopyNameButton(() => player.DisplayName, 26), portrait);
        if (playerTab is not null)
        {
            playerTab.Player = player;
            playerTab.Header.Content = identityHeader;
            playerTab.Save = saveButton;
            playerTab.RcaValue = playerRcaValue;
        }
        else editor.Children.Add(identityHeader);

        if (draft.Count > 0) status.Text = Loc.F("{0} unsaved change(s)", draft.Count);
        int changeCount = draft.Count + (playerScalarDrafts.TryGetValue(player.Address, out var scalarsForCount) ? scalarsForCount.Count : 0);
        bool contractPending = contractDrafts.Any(c => c.Value.Player.Address == player.Address && c.Value.Changes.Count > 0);
        SetActiveTabDirty(changeCount > 0 || contractPending);
        // Stars of the page's own edits: kept while their drafts exist, dropped once saved or discarded.
        if (playerPageSections.TryGetValue(player.Address, out var pageSections))
        {
            if (changeCount == 0) pageSections.RemoveWhere(k => k != "Contract");
            if (!contractPending) pageSections.Remove("Contract");
        }
        PublishSections(player);

        var sections = new List<SectionHost.Section>
        {
            new("Information", "Information", () => InformationSection(player)),
            new("Positions", "Positions", () => CreatePitch(player, draft)),
            new("Career Plans", "Career Plans", () => CareerPlansPanel(player)),
            new("Move to club", "Move to club", () => MovePanel(player)),
            new("Swap Player", "Swap Player", () => SwapPlayerPanel(player)),
            new("Work Permit", "Work Permit", () => WorkPermitPanel(player)),
            new("Promises", "Promises", () => PromisesPanel(player)),
            new("Unavailability", "Unavailability", () => UnavailabilityPanel(player)),
        };
        sections.Insert(1, new("Role Scores", "Role Scores", () => RoleScoresPanel(draft)));
        // Like FMRTE, Future Transfer appears only for players with an agreed future move.
        if (HasFutureTransfer(player))
            sections.Add(new("Future Transfer", "Future Transfer", () => FutureTransferPanel(player)!));
        if (HasTransferProposals(player))
            sections.Add(new("Transfer Proposals", "Transfer Proposals", () => ProposalsPanel(player)));
        sections.AddRange(
        [
            new("Injury", "Injury", () => InjuryPanel(player)),
            new("Contract", "Contract", () => ContractTabs(player)),
            new("Preferred Moves", "Preferred Moves", () => PreferredMovesPanel(player)),
            new("Relationships", "Relationships", () => RelationshipsPanel(player)),
            new("Languages", "Languages", () => LanguagesPanel(player)),
            new("Comparison", "Comparison", () => ComparisonPanel(player)),
            new("Clone Center", "Clone Center", () => ClonePanel(player)),
            new("Swap National Call Up", "Swap National Call Up", () => CallUpPanel(player)),
        ]);
        var actions = CreatePlayerActionsPanel(
            player: player,
            isSquadMode: false,
            getSquadPlayers: null,
            onStatus: msg => status.Text = msg);
        var sectionHost = SectionHost.Build("player", sections, pendingSection,
            key => actions.IsVisible = key == "Information", playerTab?.Rail, this);
        pendingSection = null;
        PublishSections(player);
        var bodyGrid = ToolGrid.WithTools(sectionHost, actions);
        editor.Children.Add(bodyGrid);
        HookPlayerActions(player);
    }


    Control GroupControl(string group, PlayerRecord player, Control? customHeader = null) =>
        AttributeCard(group, PlayerFields.All.Where(f => f.Group == group).Select(f => FieldControl(f, player)), customHeader);

    /// <summary>The player attribute card: zebra rows of label + value, as on the player's Information page.</summary>
    internal static Control AttributeCard(string title, IEnumerable<Control> rows, Control? customHeader = null, Control? rightHeader = null)
    {
        var rowsPanel = new StackPanel { Spacing = 0 };
        int rowIndex = 0;
        foreach (var row in rows)
            rowsPanel.Children.Add(new Border
            {
                Background = rowIndex++ % 2 == 1 ? UiKit.SurfaceZebra : Brushes.Transparent,
                Padding = new Thickness(3, 2, 3, 2),
                Child = row
            });
        return UiKit.Card(title, rowsPanel, customTitle: customHeader, rightHeader: rightHeader);
    }

    /// <summary>One attribute row: the label on the left, the value control docked right.</summary>
    internal static Control AttributeRow(string label, Control value)
    {
        var line = new DockPanel { MinHeight = 23, LastChildFill = true };
        var text = new TextBlock
        {
            Text = label, FontSize = 12, Foreground = Brush("#CBD5E1"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 4, 0),
        };
        if (!string.IsNullOrEmpty(label)) ToolTip.SetTip(text, label);
        DockPanel.SetDock(value, Dock.Right);
        line.Children.Add(value);
        line.Children.Add(text);
        return line;
    }

    /// <summary>
    /// The rating box can stage valid input as it is typed. Leaving the box restores the last valid value when needed.
    /// </summary>
    internal static TextBox RatingBox(int value, int min, int max, Action<int> commit, Func<int>? current = null, bool updateAsTyped = false)
    {
        int last = value;
        var rating = CreateRatingInput();
        rating.Text = value.ToString(Inv);
        void Colour(int ratingValue)
        {
            rating.Foreground = RatingColor(ratingValue);
            rating.Background = RatingBg(ratingValue);
            rating.BorderBrush = RatingBorder(ratingValue);
        }
        void Apply(int ratingValue)
        {
            Colour(ratingValue);
            if (ratingValue == last) return;
            last = ratingValue;
            commit(ratingValue);
        }
        bool TryRead(out int next) => int.TryParse(rating.Text, out next) && next >= min && next <= max;
        Colour(value);
        if (current is not null) rating.GotFocus += (_, _) => last = current();
        if (updateAsTyped)
            rating.TextChanged += (_, _) => { if (TryRead(out int next)) Apply(next); };
        rating.LostFocus += (_, _) =>
        {
            int v = TryRead(out int next) ? next : last;
            rating.Text = v.ToString(Inv);
            Apply(v);
        };
        rating.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
            {
                TopLevel.GetTopLevel(rating)?.FocusManager?.ClearFocus();
                e.Handled = true;
            }
        };
        return rating;
    }

    static TextBox CreateRatingInput() => new()
    {
        Width = 26, MinWidth = 0, MaxWidth = 26, Height = 20, MinHeight = 20,
        CornerRadius = new CornerRadius(3),
        HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(1, 0),
        FontSize = 12, FontWeight = FontWeight.Bold,
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
    };

    static readonly PlayerPosition[] DefensivePositions = PitchLayout.DefensivePositions;
    static readonly PlayerPosition[] AttackingPositions = PitchLayout.AttackingPositions;

    Control CreatePitch(PlayerRecord player, PlayerDraft draft)
    {
        const double width = 314, height = 428, dotSize = 26;
        var leftStack = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Left };
        var pitch = PitchSurface.Create(width, height);

        var dots = new Dictionary<PlayerPosition, Button>();
        var rowUpdaters = new Dictionary<PlayerPosition, Action<int>>();
        var rowBorders = new Dictionary<PlayerPosition, Border>();
        var selection = new ContentControl { Width = width + 2, HorizontalAlignment = HorizontalAlignment.Left };
        bool syncingPos = false;

        void Select(PitchPosition position)
        {
            selectedPosition = position.Position;
            foreach (var (key, dot) in dots)
            {
                bool active = key == position.Position;
                dot.BorderBrush = active ? Brushes.White : Brush("#1A4339");
                dot.BorderThickness = new Thickness(active ? 2 : 1);
            }
            foreach (var (key, rb) in rowBorders)
            {
                rb.BorderBrush = key == position.Position ? UiKit.Accent : Brushes.Transparent;
            }
            var field = PlayerFields.All.Single(f => f.Group == "Positions" && f.Id == position.Position.ToString());
            var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
            var ratingControl = FieldControl(field, player, onChanged: value =>
            {
                if (syncingPos) return;
                syncingPos = true;
                PitchSurface.SetRating(dots[position.Position], value);
                if (rowUpdaters.TryGetValue(position.Position, out var upd)) upd(value);
                syncingPos = false;
            }, labelOverride: "Rating");
            ratingControl.Width = 72;
            var title = new TextBlock
            {
                Text = $"{Loc.S(position.Label)} ({PositionLabels.Short(position.Position)})",
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                Foreground = UiKit.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 0);
            Grid.SetColumn(ratingControl, 1);
            panel.Children.Add(title);
            panel.Children.Add(ratingControl);
            selection.Content = new Border
            {
                Background = UiKit.Surface,
                BorderBrush = UiKit.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 6),
                Child = panel
            };
        }

        foreach (var position in PitchLayout.Positions)
        {
            var field = PlayerFields.All.Single(f => f.Group == "Positions" && f.Id == position.Position.ToString());
            int val = draft.Value(field);
            var dot = PitchSurface.CreateDot(position, val);
            Canvas.SetLeft(dot, position.X * width - dotSize / 2);
            Canvas.SetTop(dot, position.Y * height - dotSize / 2);
            dot.Click += (_, _) => Select(position);
            dots[position.Position] = dot;
            pitch.Children.Add(dot);
        }

        leftStack.Children.Add(new Border
        {
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            ClipToBounds = true,
            Child = pitch
        });
        leftStack.Children.Add(selection);

        Border BuildPosCard(string title, IReadOnlyList<PlayerPosition> list)
        {
            var stack = new StackPanel { Spacing = 0 };
            int idx = 0;
            foreach (var pos in list)
            {
                var pitchPos = PitchLayout.Positions.Single(p => p.Position == pos);
                var field = PlayerFields.All.Single(f => f.Group == "Positions" && f.Id == pos.ToString());
                int initialVal = draft.Value(field);

                var colorDot = new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = PitchSurface.PositionColor(initialVal),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 5, 0),
                };
                var codeTag = new TextBlock
                {
                    Text = PositionLabels.Short(pos),
                    Width = 30,
                    FontSize = 12,
                    FontWeight = FontWeight.Bold,
                    Foreground = UiKit.TextMuted,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var nameLbl = new TextBlock
                {
                    Text = Loc.S(pitchPos.Label),
                    FontSize = 13,
                    Foreground = UiKit.TextSecondary,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                };

                int beforeEdit = initialVal;
                var box = new TextBox
                {
                    Text = initialVal.ToString(Inv),
                    Width = 28,
                    MinWidth = 0,
                    MaxWidth = 28,
                    Height = 20,
                    MinHeight = 20,
                    Padding = new Thickness(2, 0),
                    FontSize = 13,
                    FontWeight = FontWeight.Bold,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Background = PitchSurface.PositionBg(initialVal),
                    BorderBrush = PitchSurface.PositionBorder(initialVal),
                    Foreground = PitchSurface.PositionFg(initialVal),
                };
                void ApplyVisual(int v)
                {
                    box.Text = v.ToString(Inv);
                    box.Foreground = PitchSurface.PositionFg(v);
                    box.Background = PitchSurface.PositionBg(v);
                    box.BorderBrush = PitchSurface.PositionBorder(v);
                    colorDot.Fill = PitchSurface.PositionColor(v);
                }
                rowUpdaters[pos] = ApplyVisual;

                box.GotFocus += (_, _) => beforeEdit = draft.Value(field);
                box.LostFocus += (_, _) =>
                {
                    if (!int.TryParse(box.Text, out int value) || value < field.Min || value > field.Max)
                        value = beforeEdit;
                    ApplyVisual(value);
                    if (value != draft.Value(field))
                    {
                        draft.Stage(field, value);
                        PitchSurface.SetRating(dots[pos], value);
                        if (selectedPosition == pos && !syncingPos)
                        {
                            syncingPos = true;
                            Select(pitchPos);
                            syncingPos = false;
                        }
                        if (selected?.Address == player.Address) UpdateScalarDraftState(player);
                    }
                };
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
                    {
                        TopLevel.GetTopLevel(box)?.FocusManager?.ClearFocus();
                        e.Handled = true;
                    }
                };

                var rowDock = new DockPanel { LastChildFill = true, MinHeight = 26 };
                DockPanel.SetDock(box, Dock.Right);
                rowDock.Children.Add(box);
                DockPanel.SetDock(colorDot, Dock.Left);
                rowDock.Children.Add(colorDot);
                DockPanel.SetDock(codeTag, Dock.Left);
                rowDock.Children.Add(codeTag);
                rowDock.Children.Add(nameLbl);

                var rowBorder = new Border
                {
                    Background = idx++ % 2 == 1 ? UiKit.SurfaceZebra : Brushes.Transparent,
                    BorderThickness = new Thickness(2, 0, 0, 0),
                    BorderBrush = Brushes.Transparent,
                    Padding = new Thickness(6, 2, 6, 2),
                    Child = rowDock,
                };
                rowBorder.PointerPressed += (_, e) =>
                {
                    if (e.Source is TextBox) return;
                    Select(pitchPos);
                };
                rowBorders[pos] = rowBorder;
                stack.Children.Add(rowBorder);
            }
            return UiKit.Card(title, stack);
        }

        var rightGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            ColumnSpacing = 8,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var defCard = BuildPosCard("Defensive", DefensivePositions);
        var attCard = BuildPosCard("Midfield & Attack", AttackingPositions);
        Grid.SetColumn(defCard, 0);
        Grid.SetColumn(attCard, 1);
        rightGrid.Children.Add(defCard);
        rightGrid.Children.Add(attCard);

        var initial = PitchLayout.Positions.FirstOrDefault(p => p.Position == selectedPosition)
            ?? PitchLayout.Positions.MaxBy(p => draft.Value(PlayerFields.All.Single(f => f.Group == "Positions" && f.Id == p.Position.ToString())))!;
        Select(initial);

        var outer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(0, 2, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        Grid.SetColumn(leftStack, 0);
        Grid.SetColumn(rightGrid, 1);
        outer.Children.Add(leftStack);
        outer.Children.Add(rightGrid);
        return outer;
    }

    Control FieldControl(FieldDescriptor<PlayerRecord> field, PlayerRecord player, bool compact = false, Action<int>? onChanged = null, string? labelOverride = null)
    {
        var line = new DockPanel { MinHeight = 23, LastChildFill = true };
        string resolvedLabel = labelOverride is not null
            ? Loc.S(labelOverride)
            : compact
                ? field.Label.Replace("Defensive Midfielder", "DM").Replace("Attacking Mid", "AM").Replace("Midfielder", "M").Replace("Defender", "D").Replace("Wing Back", "WB").Replace("Goalkeeper", "GK").Replace("Striker", "ST")
                : Loc.Attribute(field.Label);
        var label = new TextBlock
        {
            Text = resolvedLabel,
            FontSize = 12,
            Foreground = Brush("#CBD5E1"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 5, 0),
            IsVisible = resolvedLabel.Length > 0,
        };
        if (resolvedLabel.Length > 0) ToolTip.SetTip(label, resolvedLabel);
        var session = backend.Session;
        if (field.Write is null || !(session.CanWrite ||
            field.Id == nameof(PlayerAttribute.Passing) && session.CanEdit(VerifiedWrite.Passing)))
        {
            var value = new TextBlock
            {
                Text = field.Read(player).ToString("N0"),
                Margin = new Thickness(6, 0, 2, 0),
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brush("#F1F5F9"),
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Right
            };
            DockPanel.SetDock(value, Dock.Right); line.Children.Add(value); line.Children.Add(label); return line;
        }
        // A section body is built lazily, possibly after the draft was dropped by a save or reload.
        if (!drafts.TryGetValue(player.Address, out var draft)) drafts[player.Address] = draft = new PlayerDraft(player);
        int currentVal = draft.Value(field);
        void Staged(int value)
        {
            draft.Stage(field, value);
            onChanged?.Invoke(value);
            if (selected?.Address == player.Address)
            {
                UpdateScalarDraftState(player);
            }
        }
        if (field.Kind == FieldKind.Date)
        {
            static string FormatBorn(int v) => v == 0 ? "" : DateSetting.Format(DateField.FromInt(v));
            int stagedDateVal = currentVal;
            var dateBox = new DateBox
            {
                // the format follows the date setting
                Text = FormatBorn(stagedDateVal),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(6, 0),
            };
            dateBox.Committed += picked =>
            {
                if (updating) return;
                if (picked.Year is < 1900 or > 2100 || backend.GameDate is { } today && picked > today)
                {
                    dateBox.Text = FormatBorn(stagedDateVal);
                    status.Text = Loc.S("Choose a birth date from 1900 through the current game date.");
                    return;
                }
                int next = DateField.ToInt(picked);
                stagedDateVal = next;
                if (next != draft.Value(field))
                {
                    Staged(next);
                    if (backend.GameDate is { } date)
                        status.Text = Loc.F("Birth date {0} · Age {1} on {2} · Not saved", DateSetting.Format(picked),
                            Fm27Editor.Core.Staff.StaffDetailsMassEdit.AgeOn(picked, date), DateSetting.Format(date));
                }
            };
            dateBox.LostFocus += (_, _) =>
            {
                // Text that is not a date goes back to the last good value.
                if (!DateBox.TryParse(dateBox.Text, out var day) || day.Year is < 1900 or > 2100)
                {
                    dateBox.Text = FormatBorn(stagedDateVal);
                    status.Text = Loc.F("Invalid birth date. Use {0}. The previous date was kept.", DateSetting.Hint);
                }
            };
            Control dateHost = dateBox;
            if (resolvedLabel.Length == 0) return dateHost;
            dateHost.Width = 148;
            DockPanel.SetDock(dateHost, Dock.Right); line.Children.Add(dateHost); line.Children.Add(label);
            return line;
        }
        if (field.Kind == FieldKind.Rating20)
        {
            var rating = RatingBox(currentVal, field.Min, field.Max, value => { if (value != draft.Value(field)) Staged(value); },
                () => draft.Value(field), updateAsTyped: field.Group != "Personality");
            DockPanel.SetDock(rating, Dock.Right); line.Children.Add(rating); line.Children.Add(label);
            return line;
        }
        var input = new NumericUpDown
        {
            Minimum = field.Min,
            Maximum = field.Max,
            Increment = 1,
            Value = currentVal,
            ShowButtonSpinner = false,
            Width = resolvedLabel.Length == 0 ? double.NaN : 64,
            HorizontalAlignment = resolvedLabel.Length == 0 ? HorizontalAlignment.Stretch : HorizontalAlignment.Right,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            HorizontalContentAlignment = HorizontalAlignment.Right,
            Foreground = field.Kind == FieldKind.Rating20
                ? (field.Group == "Positions" ? PitchSurface.PositionFg(currentVal) : RatingColor(currentVal))
                : UiKit.TextPrimary,
            Background = field.Group == "Positions" ? PitchSurface.PositionBg(currentVal) : UiKit.SurfaceInput,
            BorderBrush = field.Group == "Positions" ? PitchSurface.PositionBorder(currentVal) : UiKit.BorderControl,
        };
        input.ValueChanged += (_, e) =>
        {
            if (updating || e.NewValue is null || e.OldValue == e.NewValue) return;
            int value = (int)e.NewValue.Value;
            Staged(value);
            if (field.Kind == FieldKind.Rating20)
            {
                input.Foreground = field.Group == "Positions" ? PitchSurface.PositionFg(value) : RatingColor(value);
                if (field.Group == "Positions")
                {
                    input.Background = PitchSurface.PositionBg(value);
                    input.BorderBrush = PitchSurface.PositionBorder(value);
                }
            }
        };
        if (resolvedLabel.Length == 0) return input;
        DockPanel.SetDock(input, Dock.Right); line.Children.Add(input); line.Children.Add(label);
        return line;
    }

    void SavePlayerChanges(PlayerRecord player)
    {
        var draft = drafts.GetValueOrDefault(player.Address) ?? new PlayerDraft(player);
        var scalars = playerScalarDrafts.GetValueOrDefault(player.Address);
        var info = informationDirty?.Invoke() == true ? saveInformation : null;
        var legendName = draft.Legend?.Name;
        try
        {
            if (selected is null || selected.Address != player.Address || selected.Id != player.Id ||
                player.Id != draft.Original.Id || player.VtableRva != draft.Original.VtableRva)
                throw new StaleObjectException("Player tab changed");
            selected = draft.Save(backend.Edits, page =>
            {
                if (scalars is not null)
                    foreach (var (field, (expected, value)) in scalars) page.Set(field, expected, value);
                info?.Invoke(page);
            });
        }
        catch (Exception ex)
        {
            // Retain the original snapshot. A second click must not silently accept a game-side edit.
            status.Text = UserMessage.For(ex);
            return;
        }
        selected.GameDate = backend.GameDate;
        drafts.Remove(player.Address);
        playerScalarDrafts.Remove(player.Address);
        ReplaceRow(selected);
        RenderEditor();
        status.Text = legendName is null ? Loc.S("Changes saved. Continue in FM to see updates.")
            : Loc.F("Applied {0}. Continue in FM to see updates.", legendName);
    }

    void OnLanguageChanged() => Dispatcher.UIThread.Post(RefreshLocalization);

    void RefreshLocalization()
    {
        suppressFilterEvents = true;
        int genderIdx = Math.Max(0, genderFilter.SelectedIndex);
        genderFilter.ItemsSource = new[] { Loc.S("Men"), Loc.S("Women"), Loc.S("All") };
        genderFilter.SelectedIndex = Math.Min(genderIdx, 2);

        int sortIdx = Math.Max(0, sortCombo.SelectedIndex);
        var sortItems = sortCombo.ItemsSource;
        sortCombo.ItemsSource = null;
        sortCombo.ItemsSource = sortItems;
        sortCombo.SelectedIndex = sortIdx;
        suppressFilterEvents = false;

        RefreshQuickPresetCombo();
        PopulateFilterDropdowns();
        ConfigureColumns();
        RenderAttrChips();
        if (backend.State.Status != ConnectionStatus.Connected && !string.IsNullOrEmpty(backend.State.Message))
            connection.Text = Loc.S(backend.State.Message);
        _ = FilterInternal(reportStatus: rows.Count > 0);
        RefreshRetiringLocalization();
        if (futureSearch is not null) futureSearch.Watermark = Loc.S("Search future transfers…");
        ApplyFutureFilter();
        foreach (var screen in screens)
            screen.RefreshLanguage();
        if (selected is not null)
            RenderEditor();
        if (searchOverlay.IsVisible)
            RenderCurrentUnifiedResults();
    }

    void ReplaceRow(PlayerRecord p)
    {
        p.GameDate ??= backend.GameDate;
        var arr = rows.ToArray(); int index = Array.FindIndex(arr, x => x is PlayerRecord old && old.Address == p.Address);
        if (index >= 0) { arr[index] = p; rows = arr; }
        _ = FilterInternal(reportStatus: false); updating = true; grid.SelectedItem = p; updating = false;
        InvalidateRetiringPlayers();
        if (retiringGrid?.IsVisible == true) RefreshRetiringPlayers();
        InvalidateFutureTransfers();
        if (futureGrid?.IsVisible == true) RefreshFutureTransfers();
    }

    internal static IBrush RatingColor(int value) => Brush(value <= 5 ? "#64748B" : value <= 10 ? "#FACC15" : value <= 15 ? "#4ADE80" : "#38BDF8");
    internal static IBrush RatingBg(int value) => Brush(value <= 5 ? "#0E1119" : value <= 10 ? "#181611" : value <= 15 ? "#0E1B18" : "#0D1A26");
    internal static IBrush RatingBorder(int value) => Brush(value <= 5 ? "#23293B" : value <= 10 ? "#3B341B" : value <= 15 ? "#1D3B2F" : "#1C3B57");
    static IBrush PositionColor(int value) => Brush(value <= 5 ? "#334155" : value <= 10 ? "#F59E0B" : value <= 15 ? "#EAB308" : "#84CC16");
    static IBrush Brush(string color) => AppTheme.Brush(color);
}
