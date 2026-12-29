using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class AttributeFilterDialog
{
    const int FmDefaultPositionRating = 12;
    readonly Dictionary<PlayerPosition, Button> fmPositionButtons = [];
    StackPanel? fmConditionList;
    ContentControl? fmEditorHost;
    StackPanel? fmEditorPanel;
    TextBlock? fmEditorTitle;
    TextBlock? fmPositionSummary;
    StackPanel? fmPositionRatingList;
    readonly Dictionary<PlayerPosition, NumericUpDown> fmPitchRatings = [];
    readonly Dictionary<PlayerPosition, NumericUpDown> fmRowRatings = [];
    bool updatingFmRatings;
    bool updatingFmAttributeRatings;
    TabControl? fmTabs;
    SectionNav? fmAttributeSections;
    readonly List<(string Name, Control Page, Func<bool> Active)> fmPages = [];

    DockPanel BuildFmLikePlayerSearch()
    {
        var root = new DockPanel { Margin = new Thickness(12, 4) };
        var presets = new Expander { Header = Loc.S("Presets"), Content = BuildPresetBar(), HorizontalAlignment = HorizontalAlignment.Stretch };
        DockPanel.SetDock(presets, Dock.Bottom);
        root.Children.Add(presets);

        var pitch = new Canvas { Width = 250, Height = 158 };
        pitch.Children.Add(new Polygon
        {
            Points = new Points { new(55, 3), new(195, 3), new(246, 155), new(4, 155) },
            Fill = UiKit.Brush("#0F382F"), Stroke = UiKit.Brush("#4F7E72"), StrokeThickness = 1,
            IsHitTestVisible = false,
        });
        foreach (var spot in PitchLayout.Positions)
        {
            var position = spot.Position;
            var button = new Button
            {
                Content = PositionLabels.Short(position), Width = 36, Height = 21,
                MinWidth = 0, MinHeight = 0, Padding = new Thickness(1), FontSize = 10,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
            };
            ToolTip.SetTip(button, Loc.S(spot.Label));
            button.Click += (_, _) =>
            {
                if (stagedPositions.Remove(position))
                {
                    positionRanges.Remove(position);
                    positionRatings.Remove(position);
                }
                else
                {
                    int min = FmDefaultPositionRating;
                    stagedPositions.Add(position);
                    positionRanges[position] = (min, 20);
                    positionRatings[position] = min;
                }
                SyncPositionButtons();
                UpdateSummary();
            };
            fmPositionButtons[position] = button;
            double halfWidth = 70 + 51 * spot.Y;
            Canvas.SetLeft(button, 125 + (spot.X - .5) * 2 * halfWidth - 18);
            Canvas.SetTop(button, 3 + spot.Y * 152 - 10.5);
            pitch.Children.Add(button);
        }

        static StackPanel Field(string label, Control input) => new()
        {
            Spacing = 3, Children = { SectionLabel(label), input },
        };
        static StackPanel Range(TextBox min, TextBox max) => new()
        {
            Orientation = Orientation.Horizontal, Spacing = 5,
            Children = { min, MutedLabel("to"), max },
        };
        var age = new StackPanel { Spacing = 5 };
        age.Children.Add(Field("Age", Range(minAgeBox, maxAgeBox)));
        var ability = new WrapPanel { Width = 310, ItemSpacing = 8, LineSpacing = 4 };
        ability.Children.Add(Field("CA", Range(minCaBox, maxCaBox)));
        ability.Children.Add(Field("PA", Range(minPaBox, maxPaBox)));
        if (showMca) ability.Children.Add(Field("MCA", Range(minMcaBox, maxMcaBox)));
        string professionalismKey = $"Personality:{PersonalityAttribute.Professionalism}";
        var professionalismRange = initialRanges.GetValueOrDefault(professionalismKey);
        professionalismMinBox.Text = professionalismRange?.Min?.ToString() ?? "";
        professionalismMaxBox.Text = professionalismRange?.Max?.ToString() ?? "";
        Limit(professionalismMinBox, 1, 20);
        Limit(professionalismMaxBox, 1, 20);
        rangeInputs[professionalismKey] = (professionalismMinBox, professionalismMaxBox);
        professionalismMinBox.TextChanged += (_, _) => SyncProfessionalismRange(professionalismMinBox, professionalismMaxBox);
        professionalismMaxBox.TextChanged += (_, _) => SyncProfessionalismRange(professionalismMinBox, professionalismMaxBox);
        ability.Children.Add(Field("Professionalism", Range(professionalismMinBox, professionalismMaxBox)));
        age.Children.Add(ability);
        var contract = new StackPanel { Spacing = 5 };
        contract.Children.Add(Field("Contract status", contractStatusCombo));
        contract.Children.Add(excludeLoaned);
        excludeLoaned.IsCheckedChanged += (_, _) => { if (!updatingControls) UpdateSummary(); };
        if (LegacyScoutingAvailability.Enabled)
        {
            age.Children.Insert(0, Field("Role", roleFilterCombo));
            age.Children.Insert(1, Field("Min %", minRoleScoreBox));
        }
        fmPositionSummary = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 165,
            Foreground = UiKit.TextSecondary,
        };
        var positionField = new StackPanel
        {
            Spacing = 3,
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { SectionLabel("Position"), fmPositionSummary } }, pitch },
        };
        fmPositionRatingList = new StackPanel { Spacing = 3 };
        positionField.Children.Add(fmPositionRatingList);
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 18, Margin = new Thickness(4, 6, 4, 10),
            Children = { positionField, age, contract },
        };

        fmPages.Add(("General", BuildGeneralAndPositionsCard(true), () =>
            ResultNameQuery is not null || ResultGender is not null || ResultClub is not null || ResultDivision is not null || ResultNationality is not null || ResultRoleCode is not null));
        fmPages.Add(("Positions", BuildPositionBoard(true), () => stagedPositions.Count > 0));
        fmPages.Add(("Contract", BuildContractPage(true), () => ResultContractStatus is not null || ResultContractType is not null || ResultPlayingTime is not null || ResultClauses.Count > 0 || ResultNumericRanges.Keys.Any(k => k is "Wages" or "Asking Price")));
        fmPages.Add(("Additional ranges", BuildAdditionalRanges(), () => ResultNumericRanges.Keys.Any(k => k is not ("MCA" or "Wages" or "Asking Price"))));
        fmPages.Add(("Preferred Moves", BuildPreferredMoves(), () => ResultPreferredMoves != 0));
        fmPages.Add(("Relationships", BuildRelationships(), () => ResultRelationships.Count > 0));

        fmConditionList = new StackPanel { Spacing = 2 };
        fmEditorHost = new ContentControl();
        fmEditorTitle = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var done = new Button { Content = Loc.S("Done") };
        done.Click += (_, _) => { fmEditorPanel!.IsVisible = false; fmEditorHost.Content = null; RefreshFmConditions(); };
        fmEditorPanel = new StackPanel
        {
            Spacing = 8, IsVisible = false, Margin = new Thickness(0, 8),
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { fmEditorTitle, done } }, fmEditorHost },
        };
        var add = new Button { Content = Loc.S("Add condition") + " ▾" };
        var menu = new MenuFlyout();
        var generalMenu = new MenuItem { Header = Loc.S("General") };
        foreach (var (name, control) in new (string Name, Control Control)[]
        {
            ("Name", nameQueryBox), ("League", divisionCombo), ("Club", clubCombo),
            ("Nationality", nationCombo), ("Gender", genderCombo),
        })
        {
            var item = new MenuItem { Header = Loc.S(name) };
            item.Click += (_, _) => FocusFmCondition(0, control);
            generalMenu.Items.Add(item);
        }
        menu.Items.Add(generalMenu);
        var positionItem = new MenuItem { Header = Loc.S("Position") };
        positionItem.Click += (_, _) => EditFmCondition(1);
        menu.Items.Add(positionItem);
        foreach (var (page, index) in fmPages.Select((page, index) => (page, index)))
        {
            if (index < 2) continue;
            var item = new MenuItem { Header = Loc.S(page.Name) };
            item.Click += (_, _) => EditFmCondition(index);
            if (index == 2)
            {
                foreach (var (name, control) in new (string Name, Control Control)[]
                {
                    ("Contract status", contractStatusCombo), ("Contract type", contractTypeCombo),
                    ("Agreed Playing Time", playingTimeCombo), ("Team", teamPickButton),
                })
                {
                    var child = new MenuItem { Header = Loc.S(name) };
                    child.Click += (_, _) =>
                    {
                        if (ReferenceEquals(control, contractStatusCombo)) FocusFmControl(control);
                        else FocusFmCondition(index, control);
                    };
                    item.Items.Add(child);
                }
            }
            if (index == 3)
            {
                foreach (var key in new[] { "Height", "Caps", "Goals", "Home Reputation", "Current Reputation", "World Reputation", "CA/PA Difference" })
                {
                    var child = new MenuItem { Header = Loc.S(key) };
                    child.Click += (_, _) => { EditFmCondition(index); if (rangeInputs.TryGetValue(key, out var boxes)) FocusFmControl(boxes.Min); };
                    item.Items.Add(child);
                }
            }
            menu.Items.Add(item);
        }
        add.Flyout = menu;
        var addAttribute = new Button { Content = Loc.S("Add attribute") + " ▾" };
        var attributeMenu = new MenuFlyout();
        foreach (var group in Enum.GetValues<PlayerAttribute>().GroupBy(PlayerAttributeInfo.GroupOf))
        {
            var groupItem = new MenuItem { Header = Loc.S(group.Key.ToString()) };
            foreach (var attr in group)
            {
                var label = PlayerFields.All.FirstOrDefault(f => f.Id == attr.ToString())?.Label ?? attr.ToString();
                var item = new MenuItem { Header = Loc.Attribute(label) };
                item.Click += (_, _) =>
                {
                    if (!staged.ContainsKey(attr)) staged[attr] = (Math.Clamp((int)(defaultMinInput.Value ?? 1), 1, 20), 20);
                    SyncAllRowsFromStaged();
                    UpdateSummary();
                };
                groupItem.Items.Add(item);
            }
            attributeMenu.Items.Add(groupItem);
        }
        var personalityGroup = new MenuItem { Header = Loc.S("Personality") };
        foreach (var attribute in Enum.GetValues<PersonalityAttribute>())
        {
            string key = $"Personality:{attribute}";
            var item = new MenuItem { Header = Loc.S(attribute.ToString()) };
            item.Click += (_, _) =>
            {
                if (rangeInputs.TryGetValue(key, out var boxes))
                {
                    if (string.IsNullOrWhiteSpace(boxes.Min.Text) && string.IsNullOrWhiteSpace(boxes.Max.Text))
                    {
                        boxes.Min.Text = "1";
                        boxes.Max.Text = "20";
                    }
                    RefreshFmConditions();
                    UpdateSummary();
                }
            };
            personalityGroup.Items.Add(item);
        }
        attributeMenu.Items.Add(personalityGroup);
        addAttribute.Flyout = attributeMenu;
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { addAttribute, add } };
        var panel = new StackPanel { Spacing = 6, Children = { header, new Border { Height = 1, Background = UiKit.BorderSubtle }, tools, fmConditionList, fmEditorPanel } };
        var criteria = new Border
        {
            BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
            Padding = new Thickness(12, 8), Child = new ScrollViewer { Content = panel },
        };
        fmAttributeSections = new SectionNav(
        [
            ("Technical/Gk", AttributePair("Technical", "Goalkeeping")),
            ("Mental Attributes", AttributePair("Mental", "Personality")),
            ("Physical/Hidden", AttributePair("Physical", "Hidden")),
        ]);
        fmTabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = Loc.S("Search criteria"), Content = criteria },
                new TabItem { Header = Loc.S("Attributes"), Content = fmAttributeSections },
            },
        };
        root.Children.Add(fmTabs);
        RefreshFmConditions();
        return root;
    }

    void SyncProfessionalismRange(TextBox sourceMin, TextBox sourceMax)
    {
        if (syncingProfessionalismInputs) return;
        syncingProfessionalismInputs = true;
        if (!ReferenceEquals(sourceMin, professionalismMinBox)) professionalismMinBox.Text = sourceMin.Text;
        if (!ReferenceEquals(sourceMax, professionalismMaxBox)) professionalismMaxBox.Text = sourceMax.Text;
        if (rangeInputs.TryGetValue($"Personality:{PersonalityAttribute.Professionalism}", out var current))
        {
            if (!ReferenceEquals(current.Min, sourceMin)) current.Min.Text = sourceMin.Text;
            if (!ReferenceEquals(current.Max, sourceMax)) current.Max.Text = sourceMax.Text;
        }
        syncingProfessionalismInputs = false;
        UpdateSummary();
    }

    void EditFmCondition(int index)
    {
        if (fmEditorHost is null || fmEditorPanel is null || fmEditorTitle is null) return;
        fmEditorHost.Content = null;
        fmEditorTitle.Text = Loc.S(fmPages[index].Name);
        fmEditorHost.Content = fmPages[index].Page;
        fmEditorPanel.IsVisible = true;
    }

    static void FocusFmControl(Control control) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        control.Focus();
        if (control is ComboBox combo) combo.IsDropDownOpen = true;
    });

    void FocusFmCondition(int index, Control control)
    {
        EditFmCondition(index);
        FocusFmControl(control);
    }

    readonly HashSet<string> fmOrConditions = [];
    readonly HashSet<PlayerPosition> fmPositionOrConditions = [];

    public IReadOnlyList<string> ResultOrConditions => isFmLike ? fmOrConditions.ToArray() : [];
    public IReadOnlyList<PlayerPosition> ResultPositionOrConditions => isFmLike ? fmPositionOrConditions.ToArray() : [];

    PlayerFilter FmConditionFilter() => new()
    {
        NameQuery = ResultNameQuery, Division = ResultDivision, Club = ResultClub, Nationality = ResultNationality,
        Positions = ResultPositions, PositionRanges = ResultPositionRanges, PositionThresholds = ResultPositionThresholds,
        PositionMinRating = ResultPositionMinRating, MatchAnyPosition = ResultMatchAnyPosition,
        PositionOrConditions = ResultPositionOrConditions,
        MinAge = ResultMinAge, MaxAge = ResultMaxAge, MinCa = ResultMinCa, MaxCa = ResultMaxCa,
        MinPa = ResultMinPa, MaxPa = ResultMaxPa, ContractStatus = ResultContractStatus,
        NumericRanges = ResultNumericRanges, AttributeThresholds = ResultThresholds,
        RequiredPreferredMoves = ResultPreferredMoves, RoleCode = ResultRoleCode, MinRoleScore = ResultMinRoleScore
    };

    static string FormatFmRange(long? min, long? max) => (min, max) switch
    {
        ({ } lo, { } hi) => $"{lo} - {hi}",
        ({ } lo, null) => $">= {lo}",
        (null, { } hi) => $"<= {hi}",
        _ => ""
    };

    void RefreshFmConditions()
    {
        if (fmConditionList is null || fmPages.Count < 5) return;
        fmConditionList.Children.Clear();
        fmRowRatings.Clear();
        var (_, conditions) = PlayerSearchConditions.Split(FmConditionFilter());
        var keys = conditions.Select(c => c.Key).ToHashSet();
        fmOrConditions.RemoveWhere(k => !keys.Contains(k));
        foreach (var (condition, index) in conditions.Select((c, i) => (c, i)))
        {
            string key = condition.Key;
            var f = condition.Filter;
            string label = key;
            string value = "";
            Action edit = () => { };
            Action? remove = null;
            switch (key)
            {
                case "Name": value = f.NameQuery!; edit = () => FocusFmCondition(0, nameQueryBox); remove = () => nameQueryBox.Text = ""; break;
                case "League": value = f.Division!; edit = () => FocusFmCondition(0, divisionCombo); remove = () => divisionCombo.SelectedIndex = 0; break;
                case "Club": value = f.Club!; edit = () => FocusFmCondition(0, clubCombo); remove = () => clubCombo.SelectedIndex = 0; break;
                case "Nationality": value = f.Nationality!; edit = () => FocusFmCondition(0, nationCombo); remove = () => nationCombo.SelectedIndex = 0; break;
                case "Positions":
                    label = Loc.S("Positions");
                    remove = () =>
                    {
                        stagedPositions.Clear();
                        positionRanges.Clear();
                        positionRatings.Clear();
                        SyncPositionButtons();
                    };
                    break;
                case "Age": value = $"{FormatFmRange(ResultMinAge, ResultMaxAge)}"; edit = () => FocusFmControl(minAgeBox); remove = () => { minAgeBox.Text = ""; maxAgeBox.Text = ""; }; break;
                case "CA": value = $"{FormatFmRange(ResultMinCa, ResultMaxCa)}"; edit = () => FocusFmControl(minCaBox); remove = () => { minCaBox.Text = ""; maxCaBox.Text = ""; }; break;
                case "PA": value = $"{FormatFmRange(ResultMinPa, ResultMaxPa)}"; edit = () => FocusFmControl(minPaBox); remove = () => { minPaBox.Text = ""; maxPaBox.Text = ""; }; break;
                case "Contract status":
                    value = Loc.S(ContractStatusOptions.First(o => o.Value == ResultContractStatus).Name);
                    edit = () => FocusFmControl(contractStatusCombo); remove = () => contractStatusCombo.SelectedIndex = 0; break;
                case "Preferred Moves":
                    value = Loc.S("Edit"); edit = () => EditFmCondition(4);
                    remove = () => { foreach (var box in preferredMoveChecks) box.IsChecked = false; }; break;
                case "Role":
                    value = f.RoleCode ?? Loc.S("Best Role (Any)"); edit = () => FocusFmControl(roleFilterCombo);
                    remove = () => { roleFilterCombo.SelectedIndex = 0; minRoleScoreBox.Text = ""; }; break;
                default:
                    if (key.StartsWith("Attribute:", StringComparison.Ordinal))
                    {
                        var attr = f.AttributeThresholds[0];
                        label = PlayerFields.All.FirstOrDefault(x => x.Id == attr.Attribute.ToString())?.Label ?? attr.Attribute.ToString();
                        value = $"{FormatFmRange(attr.MinValue, attr.MaxValue ?? 20)}";
                        remove = () => { staged.Remove(attr.Attribute); SyncAllRowsFromStaged(); };
                    }
                    else if (key.StartsWith("Range:", StringComparison.Ordinal))
                    {
                        string rangeKey = key[6..];
                        bool personalityRange = rangeKey.StartsWith("Personality:", StringComparison.Ordinal);
                        label = personalityRange ? rangeKey[12..] : rangeKey;
                        var range = f.NumericRanges[rangeKey];
                        value = $"{FormatFmRange(range.Min, range.Max)}";
                        edit = () => { if (personalityRange)
                            {
                                fmTabs!.SelectedIndex = 1;
                                fmAttributeSections?.Select("Mental Attributes");
                                if (rangeInputs.TryGetValue(rangeKey, out var personalityBoxes)) FocusFmControl(personalityBoxes.Min);
                            }
                            else if (rangeKey == "MCA") FocusFmControl(minMcaBox);
                            else { EditFmCondition(3); if (rangeInputs.TryGetValue(rangeKey, out var boxes)) FocusFmControl(boxes.Min); } };
                        remove = () => { if (rangeInputs.TryGetValue(rangeKey, out var boxes)) { boxes.Min.Text = ""; boxes.Max.Text = ""; } };
                    }
                    break;
            }
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("80,150,*,Auto"), ColumnSpacing = 8, MinHeight = 34, Background = UiKit.SurfaceAlt };
            Control connector;
            if (index == 0) connector = MutedLabel("If");
            else
            {
                var mode = new ComboBox { ItemsSource = new[] { Loc.S("AND"), Loc.S("OR") }, SelectedIndex = fmOrConditions.Contains(key) ? 1 : 0, MinWidth = 72 };
                mode.SelectionChanged += (_, _) => { if (mode.SelectedIndex == 1) fmOrConditions.Add(key); else fmOrConditions.Remove(key); };
                connector = mode;
            }
            row.Children.Add(connector);
            var name = new TextBlock { Text = Loc.S(label), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(name, 1); row.Children.Add(name);
            Control valueControl;
            if (key == "Positions")
            {
                var positionRows = new StackPanel { Spacing = 1 };
                foreach (var (position, positionIndex) in stagedPositions.OrderBy(p => p).Select((p, i) => (p, i)))
                {
                    var positionRow = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("72,120,58,*"),
                        ColumnSpacing = 8,
                        MinHeight = 32
                    };
                    if (positionIndex == 0)
                        positionRow.Children.Add(MutedLabel("If"));
                    else
                    {
                        var positionConnector = new ComboBox
                        {
                            ItemsSource = new[] { Loc.S("AND"), Loc.S("OR") },
                            SelectedIndex = fmPositionOrConditions.Contains(position) ? 1 : 0,
                            MinWidth = 64
                        };
                        positionConnector.SelectionChanged += (_, _) =>
                        {
                            if (positionConnector.SelectedIndex == 1) fmPositionOrConditions.Add(position);
                            else fmPositionOrConditions.Remove(position);
                        };
                        positionRow.Children.Add(positionConnector);
                    }
                    var positionLabel = new TextBlock
                    {
                        Text = $"{Loc.S("Position")} {PositionLabels.Short(position)}",
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(positionLabel, 1);
                    positionRow.Children.Add(positionLabel);
                    var rating = CreateFmRatingInput(position);
                    fmRowRatings[position] = rating;
                    Grid.SetColumn(rating, 2);
                    positionRow.Children.Add(rating);
                    positionRows.Children.Add(positionRow);
                }
                valueControl = new Border
                {
                    Background = UiKit.SurfaceAlt,
                    BorderBrush = UiKit.BorderSubtle,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(6, 2),
                    Child = positionRows
                };
            }
            else if (key.StartsWith("Attribute:", StringComparison.Ordinal))
            {
                var threshold = f.AttributeThresholds[0];
                var minInput = new NumericUpDown
                {
                    Minimum = 1, Maximum = 20, Increment = 1, Width = 48,
                    ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Right,
                    Value = threshold.MinValue, FormatString = "0"
                };
                var maxInput = new NumericUpDown
                {
                    Minimum = 1, Maximum = 20, Increment = 1, Width = 48,
                    ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Right,
                    Value = threshold.MaxValue ?? 20, FormatString = "0"
                };
                void CommitRange(bool minimumChanged, decimal rawValue)
                {
                    if (updatingFmAttributeRatings) return;
                    int min = Math.Clamp((int)(staged[threshold.Attribute].Min), 1, 20);
                    int max = Math.Clamp(staged[threshold.Attribute].Max, 1, 20);
                    if (minimumChanged)
                    {
                        min = Math.Clamp((int)rawValue, 1, 20);
                        if (min > max) max = min;
                    }
                    else
                    {
                        max = Math.Clamp((int)rawValue, 1, 20);
                        if (max < min) min = max;
                    }
                    staged[threshold.Attribute] = (min, max);
                    updatingFmAttributeRatings = true;
                    minInput.Value = min;
                    maxInput.Value = max;
                    if (rows.TryGetValue(threshold.Attribute, out var attributeRow)) SyncRow(attributeRow);
                    updatingFmAttributeRatings = false;
                }
                minInput.ValueChanged += (_, e) => { if (e.NewValue is { } v) CommitRange(true, v); };
                maxInput.ValueChanged += (_, e) => { if (e.NewValue is { } v) CommitRange(false, v); };
                valueControl = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        minInput,
                        MutedLabel("to"),
                        maxInput
                    }
                };
            }
            else
            {
                if (key.StartsWith("Range:Personality:", StringComparison.Ordinal))
                {
                    string rangeKey = key[6..];
                    var range = f.NumericRanges[rangeKey];
                    if (!rangeInputs.TryGetValue(rangeKey, out var boxes)) continue;
                    bool syncing = false;
                    var minimum = new NumericUpDown
                    {
                        Minimum = 1, Maximum = 20, Increment = 1, Width = 62, ShowButtonSpinner = false,
                        HorizontalContentAlignment = HorizontalAlignment.Right, Value = range.Min ?? 1, FormatString = "0",
                    };
                    var maximum = new NumericUpDown
                    {
                        Minimum = 1, Maximum = 20, Increment = 1, Width = 62, ShowButtonSpinner = false,
                        HorizontalContentAlignment = HorizontalAlignment.Right, Value = range.Max ?? 20, FormatString = "0",
                    };
                    void StorePersonalityRange()
                    {
                        if (syncing) return;
                        int min = Math.Clamp((int)(minimum.Value ?? 1), 1, 20);
                        int max = Math.Clamp((int)(maximum.Value ?? 20), 1, 20);
                        if (min > max) max = min;
                        syncing = true;
                        minimum.Value = min;
                        maximum.Value = max;
                        boxes.Min.Text = min.ToString(CultureInfo.InvariantCulture);
                        boxes.Max.Text = max.ToString(CultureInfo.InvariantCulture);
                        syncing = false;
                        UpdateSummary();
                    }
                    minimum.ValueChanged += (_, _) => StorePersonalityRange();
                    maximum.ValueChanged += (_, _) => StorePersonalityRange();
                    valueControl = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center,
                        Children = { minimum, MutedLabel("to"), maximum },
                    };
                }
                else
                {
                    var button = new Button { Content = value };
                    button.Click += (_, _) => edit();
                    valueControl = button;
                }
            }
            Grid.SetColumn(valueControl, 2); row.Children.Add(valueControl);
            if (remove is not null)
            {
                var clear = new Button { Content = Loc.S("Remove") };
                clear.Click += (_, _) => { remove(); UpdateSummary(); };
                Grid.SetColumn(clear, 3); row.Children.Add(clear);
            }
            fmConditionList.Children.Add(row);
        }
        // Live contract and relationship checks remain required for every matching player.
        if (ResultContractType is not null || ResultPlayingTime is not null || ResultClauses.Count > 0)
            AddRequiredFmPage("Contract", 2);
        if (ResultRelationships.Count > 0) AddRequiredFmPage("Relationships", 5);
    }

    void AddRequiredFmPage(string name, int page)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(MutedLabel("AND"));
        row.Children.Add(new TextBlock { Text = Loc.S(name), VerticalAlignment = VerticalAlignment.Center });
        var edit = new Button { Content = Loc.S("Edit") };
        edit.Click += (_, _) => EditFmCondition(page);
        row.Children.Add(edit);
        fmConditionList?.Children.Add(row);
    }

    NumericUpDown CreateFmRatingInput(PlayerPosition pos)
    {
        var rating = new NumericUpDown
        {
            Minimum = 1, Maximum = 20, Increment = 1, Width = 48, ShowButtonSpinner = false,
            HorizontalContentAlignment = HorizontalAlignment.Right,
            Value = positionRatings.GetValueOrDefault(pos, FmDefaultPositionRating), FormatString = "0"
        };
        rating.ValueChanged += (_, e) =>
        {
            if (updatingFmRatings || e.NewValue is not { } value || !stagedPositions.Contains(pos)) return;
            int min = Math.Clamp((int)value, 1, 20);
            int max = positionRanges.TryGetValue(pos, out var range) ? Math.Max(min, range.Max) : 20;
            positionRanges[pos] = (min, max);
            positionRatings[pos] = min;
            updatingFmRatings = true;
            try
            {
                if (fmPitchRatings.TryGetValue(pos, out var pitchRating)) pitchRating.Value = min;
                if (fmRowRatings.TryGetValue(pos, out var rowRating)) rowRating.Value = min;
            }
            finally { updatingFmRatings = false; }
        };
        return rating;
    }

    void SyncFmPositionButtons()
    {
        if (fmPositionSummary is not null)
            fmPositionSummary.Text = string.Join(", ", stagedPositions.OrderBy(p => p).Select(PositionLabels.Short));
        if (fmPositionRatingList is not null)
        {
            fmPositionRatingList.Children.Clear();
            fmPitchRatings.Clear();
            foreach (var pos in stagedPositions.OrderBy(p => p))
            {
                var rating = CreateFmRatingInput(pos);
                fmPitchRatings[pos] = rating;
                fmPositionRatingList.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children = { new TextBlock { Text = PositionLabels.Short(pos), VerticalAlignment = VerticalAlignment.Center }, rating }
                });
            }
        }
        foreach (var (position, button) in fmPositionButtons)
        {
            bool selected = stagedPositions.Contains(position);
            button.Background = UiKit.Brush(selected ? "#A57920" : "#31564E");
            button.Foreground = UiKit.Brush(selected ? "#FFFFFF" : "#D3E5DF");
            button.BorderBrush = UiKit.Brush(selected ? "#D5A849" : "#52786D");
        }
    }
}
