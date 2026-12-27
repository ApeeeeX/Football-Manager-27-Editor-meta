using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

public sealed partial class AttributeFilterDialog
{
    readonly Dictionary<PlayerPosition, Button> fmPositionButtons = [];
    StackPanel? fmConditionList;
    ContentControl? fmEditorHost;
    StackPanel? fmEditorPanel;
    TextBlock? fmEditorTitle;
    TextBlock? fmPositionSummary;
    TabControl? fmTabs;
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
                    int min = Math.Clamp((int)(posMinRatingInput.Value ?? 15), 1, 20);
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
        age.Children.Add(ability);
        var contract = new StackPanel { Spacing = 5 };
        contract.Children.Add(Field("Contract status", contractStatusCombo));
        contract.Children.Add(excludeLoaned);
        contract.Children.Add(foreignQuota);
        foreignQuota.IsCheckedChanged += (_, _) => { if (!updatingControls) UpdateSummary(); };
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
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 18, Margin = new Thickness(4, 6, 4, 10),
            Children = { positionField, age, contract },
        };

        fmPages.Add(("General", BuildGeneralAndPositionsCard(true), () =>
            ResultNameQuery is not null || ResultGender is not null || ResultClub is not null || ResultDivision is not null || ResultNationality is not null || ResultRoleCode is not null));
        fmPages.Add(("Positions", BuildPositionBoard(false), () => stagedPositions.Count > 0));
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
        addAttribute.Flyout = attributeMenu;
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { addAttribute, add } };
        var panel = new StackPanel { Spacing = 6, Children = { header, new Border { Height = 1, Background = UiKit.BorderSubtle }, tools, fmConditionList, fmEditorPanel } };
        var criteria = new Border
        {
            BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
            Padding = new Thickness(12, 8), Child = new ScrollViewer { Content = panel },
        };
        fmTabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = Loc.S("Search criteria"), Content = criteria },
                new TabItem { Header = Loc.S("Attributes"), Content = SideSections(
                    ("Technical/Gk", AttributePair("Technical", "Goalkeeping")),
                    ("Mental Attributes", AttributePair("Mental", "Personality")),
                    ("Physical/Hidden", AttributePair("Physical", "Hidden"))) },
            },
        };
        root.Children.Add(fmTabs);
        RefreshFmConditions();
        return root;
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

    void RefreshFmConditions()
    {
        if (fmConditionList is null) return;
        fmConditionList.Children.Clear();
        void AddRow(string name, string value, Action edit, Action? remove = null, Control? option = null, Control? trailing = null)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("36,36,140,Auto,*,Auto"), ColumnSpacing = 8, MinHeight = 34, Background = UiKit.SurfaceAlt };
            row.Children.Add(new CheckBox { IsChecked = true, IsEnabled = false, VerticalAlignment = VerticalAlignment.Center });
            var ifLabel = MutedLabel("If"); Grid.SetColumn(ifLabel, 1); row.Children.Add(ifLabel);
            var label = new TextBlock { Text = Loc.S(name), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(label, 2); row.Children.Add(label);
            if (option is not null) { Grid.SetColumn(option, 3); row.Children.Add(option); }
            var valueButton = new Button { Content = value, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            valueButton.Click += (_, _) => edit();
            var valuePanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { valueButton } };
            if (trailing is not null) valuePanel.Children.Add(trailing);
            Grid.SetColumn(valuePanel, 4); row.Children.Add(valuePanel);
            if (remove is not null)
            {
                var removeButton = new Button { Content = Loc.S("Remove"), VerticalAlignment = VerticalAlignment.Center };
                removeButton.Click += (_, _) => { remove(); RefreshFmConditions(); };
                Grid.SetColumn(removeButton, 5); row.Children.Add(removeButton);
            }
            fmConditionList.Children.Add(row);
        }
        void General(string name, string? value, Control control, Action remove)
        {
            if (value is not null) AddRow(name, value, () => { EditFmCondition(0); control.Focus(); }, remove);
        }
        General("Name", ResultNameQuery, nameQueryBox, () => nameQueryBox.Text = "");
        General("League", ResultDivision, divisionCombo, () => divisionCombo.SelectedIndex = 0);
        General("Club", ResultClub, clubCombo, () => clubCombo.SelectedIndex = 0);
        General("Nationality", ResultNationality, nationCombo, () => nationCombo.SelectedIndex = 0);
        if (stagedPositions.Count > 0)
        {
            var mode = new ComboBox { ItemsSource = new[] { Loc.S("Any position (OR)"), Loc.S("All positions (AND)") }, SelectedIndex = positionMatchMode.SelectedIndex, MinWidth = 150 };
            mode.SelectionChanged += (_, _) => positionMatchMode.SelectedIndex = mode.SelectedIndex;
            var rating = new NumericUpDown
            {
                Minimum = 1, Maximum = 20, Value = ResultPositionMinRating, Width = 60,
                ShowButtonSpinner = false, HorizontalContentAlignment = HorizontalAlignment.Right,
            };
            ToolTip.SetTip(rating, Loc.S("Minimum position rating"));
            rating.ValueChanged += (_, e) =>
            {
                if (e.NewValue is not { } value) return;
                int min = Math.Clamp((int)value, 1, 20);
                posMinRatingInput.Value = min;
                foreach (var pos in stagedPositions)
                {
                    int max = positionRanges.TryGetValue(pos, out var range) ? Math.Max(min, range.Max) : 20;
                    positionRanges[pos] = (min, max);
                    positionRatings[pos] = min;
                }
            };
            string positions = string.Join(", ", stagedPositions.OrderBy(p => p).Select(PositionLabels.Short));
            AddRow("Position", positions, () => EditFmCondition(1), () =>
            {
                stagedPositions.Clear(); positionRanges.Clear(); positionRatings.Clear(); SyncPositionButtons(); UpdateSummary();
            }, mode, rating);
        }
        foreach (var (attribute, range) in staged.OrderBy(entry => entry.Key))
        {
            var attr = attribute;
            var label = PlayerFields.All.FirstOrDefault(f => f.Id == attr.ToString())?.Label ?? attr.ToString();
            AddRow(Loc.Attribute(label), $"{range.Min}–{range.Max}", () => { if (fmTabs is not null) fmTabs.SelectedIndex = 1; }, () =>
            {
                staged.Remove(attr); SyncAllRowsFromStaged(); UpdateSummary();
            });
        }
        for (int i = 2; i < fmPages.Count; i++)
        {
            if (!fmPages[i].Active()) continue;
            int index = i;
            AddRow(fmPages[i].Name, Loc.S("Edit"), () => EditFmCondition(index));
        }
    }

    void SyncFmPositionButtons()
    {
        if (fmPositionSummary is not null)
            fmPositionSummary.Text = string.Join(", ", stagedPositions.OrderBy(p => p).Select(PositionLabels.Short));
        foreach (var (position, button) in fmPositionButtons)
        {
            bool selected = stagedPositions.Contains(position);
            button.Background = UiKit.Brush(selected ? "#A57920" : "#31564E");
            button.Foreground = UiKit.Brush(selected ? "#FFFFFF" : "#D3E5DF");
            button.BorderBrush = UiKit.Brush(selected ? "#D5A849" : "#52786D");
        }
    }
}
