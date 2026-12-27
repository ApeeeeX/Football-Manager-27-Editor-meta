using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    readonly Stack<StaffMovePlan> staffMoveUndo = new();

    sealed record RoleOption(byte Code, string Name) { public override string ToString() => Name; }
    sealed record SquadOption(StaffMoveService.Squad Squad)
    {
        public override string ToString() => Squad.First ? Loc.T("First team", "Đội một") : Squad.Type switch
        {
            10 => "U21", 11 => "U19", 12 => "U18", 18 => "U20",
            _ => Loc.T("Reserve / youth team ", "Đội dự bị / trẻ ") + Squad.Index
        };
    }

    Control StaffMovePanel(StaffRecord staff)
    {
        var session = backend.Session;
        var service = new StaffMoveService(session.Memory, session.Profile, session.ModuleBase);
        IReadOnlyList<ClubEntry> all = clubCache ?? [];
        StaffMovePlan? plan = null;
        ClubOption? chosenClub = null;
        var pickClub = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Content = Loc.S("Choose destination club…") };
        var details = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextPrimary, FontSize = 13.5, IsVisible = false };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush("#F59E0B"), FontSize = 13, IsVisible = false };
        // Role and weekly wage the member gets at the new club (the current ones to start with); the move itself takes effect today.
        var codes = StaffMoveService.DepartmentJobs.ToList();
        if (session.Profile.Staff?.Allowances != null) codes.Insert(0, 16);
        if (session.Profile.Staff?.ClubFootballDirector != null) codes.Insert(0, 10);
        var roles = codes.Select(j => new RoleOption(j, Loc.S(StaffLabels.Job(j)))).ToList();
        var currentRole = roles.FirstOrDefault(r => r.Code == staff.JobCode);
        if (currentRole is null && staff.JobCode is { } unlisted) roles.Insert(0, currentRole = new RoleOption((byte)unlisted, Loc.S(StaffLabels.Job(unlisted))));
        var roleBox = new ComboBox { ItemsSource = roles, SelectedItem = currentRole, Width = 220 };
        bool movingManager = staff.Club != null && staff.JobCode == 16 && !staff.Kind.Manager;
        var squadBox = new ComboBox { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Stretch };
        var vacancies = new CheckBox
        {
            Content = Loc.T("Vacant first-team posts only", "Chỉ ghế HLV đội một còn trống"),
            IsVisible = movingManager, IsChecked = false
        };
        int? currentWage = null;
        try { currentWage = session.StaffContracts.Read(staff)?.Wage; } catch (Exception) { }
        var wageBox = new NumericUpDown { Minimum = 0, Maximum = 1_000_000_000, Increment = 100, FormatString = "0", Width = 140, Value = currentWage ?? 0, IsEnabled = currentWage is not null };
        var gameToday = session.ReadGameDate() ?? DateOnly.FromDateTime(DateTime.Today);
        // 30 June two years on: what the game gave two of the three free agents it signed in the traces.
        var expiryBox = new DateBox { Text = DateSetting.Format(new DateOnly(gameToday.Year + 2, 6, 30)), Width = 140 };
        var swapOption = new ComboBoxItem { Content = Loc.T("Swap managers", "Đổi chỗ hai HLV") };
        var occupied = new ComboBox
        {
            IsVisible = false, HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = Loc.T("Choose action…", "Chọn cách xử lý…"),
            Items = { swapOption, new ComboBoxItem { Content = Loc.T("Dismiss incumbent", "Sa thải người đương nhiệm") } },
            SelectedIndex = -1
        };
        var newContract = new CheckBox { IsVisible = false, Content = Loc.T("Create a new contract", "Tạo hợp đồng mới") };
        var untilRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = staff.Club is null,
            Children = { new TextBlock { Text = Loc.S("Until"), Width = 50, VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextSecondary }, expiryBox } };
        var freeService = new FreeStaffSigning(session.Memory, session.Profile, session.ModuleBase);
        FreeStaffSigningPlan? freePlan = null;
        var apply = new Button { Content = Loc.S("Confirm transfer"), IsEnabled = false, Classes = { "accent" } };
        var undo = new Button { Content = Loc.S("Undo last staff move"), IsEnabled = staffMoveUndo.Count > 0, IsVisible = staffMoveUndo.Count > 0 };

        void Invalidate()
        {
            plan = null;
            freePlan = null;
            apply.IsEnabled = false;
            apply.Content = Loc.S("Confirm transfer");
            details.Text = ""; details.IsVisible = false;
            error.Text = ""; error.IsVisible = false;
        }
        void Filter()
        {
            Invalidate();
        }

        bool directorVerified = false;
        void Replan()
        {
            Invalidate();
            if (chosenClub is not { } option || squadBox.SelectedItem is not SquadOption choice || roleBox.SelectedItem is not RoleOption requested) return;
            var squad = choice.Squad;
            var roleCode = requested.Code;
            bool post = roleCode is 10 or 16;
            occupied.IsVisible = newContract.IsVisible = false;
            untilRow.IsVisible = staff.Club == null;
            if (roleCode == 10 && session.Profile.Staff?.DirectStaffVector == true && !directorVerified)
            {
                directorVerified = service.HasDirectorEvidence(backend.Data?.Staff is { } loaded
                    ? loaded : staffRows.Select(row => row.Staff));
                if (!directorVerified)
                {
                    error.Text = Loc.T("No current director could be verified in this save. Choose another role or send a bug report.",
                        "Không xác minh được giám đốc bóng đá đương nhiệm trong save này. Chọn chức vụ khác hoặc gửi báo lỗi.");
                    error.IsVisible = true;
                    return;
                }
            }
            Core.Diagnostics.FlightRecorder.Current?.Log("staff", $"preview id={staff.Id} from={staff.Club?.DisplayName} to={option.Club.Id} job={staff.JobCode} requested={(roleBox.SelectedItem as RoleOption)?.Code}");
            if (staff.Club is null)
            {
                try
                {
                    if (roleBox.SelectedItem is not RoleOption role) { error.Text = Loc.S("Choose the role."); error.IsVisible = true; return; }
                    if (wageBox.Value is not { } wage) { error.Text = Loc.S("Enter the weekly wage."); error.IsVisible = true; return; }
                    if (!DateBox.TryParse(expiryBox.Text, out var expiry)) { error.Text = Loc.F("Enter the contract end as {0}", DateSetting.Hint); error.IsVisible = true; return; }
                    freePlan = freeService.PlanPosition(staff, option.Club, squad, role.Code, (int)wage, session.ReadGameDate() ?? throw new InvalidOperationException(Loc.S("The in-game date could not be read")), expiry);
                    details.Text = Loc.F("Free agent  →  {0}\n{1}, {2}", option.Club.DisplayName, role.Name, choice.ToString());
                    details.IsVisible = true;
                    apply.IsEnabled = true;
                }
                catch (Exception ex) { error.Text = UserMessage.For(ex); error.IsVisible = true; }
                return;
            }
            try
            {
                var from = all.FirstOrDefault(c => c.Address == staff.Club?.Address)
                    ?? service.ResolveEmployer(staff);
                int? newWage = currentWage is { } w && wageBox.Value is { } v && (int)v != w ? (int)v : null;
                if (roleCode == 10 && !squad.First) throw new InvalidOperationException("Club-wide role");
                var incumbent = post ? service.Holder(option.Club, squad, roleCode) : null;
                if (incumbent?.StaffAddress == staff.StaffAddress) incumbent = null;
                bool firstManager = movingManager && roleCode == 16 && squad.First &&
                    from.Address != option.Club.Address && from.FirstTeam?.Address == staff.TeamAddress;
                if (incumbent?.Kind.Manager == true) throw new InvalidOperationException("Player controls post");
                swapOption.IsVisible = swapOption.IsEnabled = firstManager;
                var today = session.ReadGameDate() ?? throw new InvalidOperationException(Loc.S("The in-game date could not be read"));
                occupied.IsVisible = incumbent != null;
                bool fire = incumbent != null && occupied.SelectedIndex == 1;
                newContract.IsVisible = firstManager && (incumbent == null || fire) && service.CanCreateManagerContract;
                untilRow.IsVisible = newContract.IsVisible && newContract.IsChecked == true;
                if (incumbent != null && occupied.SelectedIndex < 0)
                {
                    details.Text = incumbent.DisplayName + (firstManager
                        ? Loc.T(" holds this post. Choose a swap or dismissal.", " đang giữ ghế này. Chọn đổi chỗ hoặc sa thải.")
                        : Loc.T(" holds this post. Choose dismissal or select a vacant post.", " đang giữ vị trí này. Chọn sa thải hoặc chọn vị trí còn trống."));
                    details.IsVisible = true;
                    return;
                }
                DateOnly? expiryDate = null;
                if (untilRow.IsVisible)
                {
                    if (!DateBox.TryParse(expiryBox.Text, out var end) || end <= today)
                    {
                        error.Text = Loc.T("Choose a contract end date after today.", "Chọn ngày hết hạn sau ngày hiện tại trong FM.");
                        error.IsVisible = true;
                        return;
                    }
                    expiryDate = end;
                }
                if (incumbent != null && !fire && !firstManager) throw new InvalidOperationException("Position occupied");
                plan = !firstManager ? service.PlanPosition(staff, from, option.Club, squad, roleCode, today, newWage, fire ? incumbent : null)
                    : fire || expiryDate != null ? service.PlanAppointment(staff, from, option.Club, incumbent, today, newWage, expiryDate)
                    : incumbent is null ? service.Plan(staff, from, option.Club, today, null, newWage)
                    : service.PlanSwap(staff, from, incumbent, option.Club, today, newWage);
                details.Text = $"{plan.From.DisplayName}  →  {plan.To.DisplayName}\n{requested.Name} · {choice}";
                if (fire && incumbent != null)
                {
                    details.Text = $"{staff.DisplayName} → {plan.To.DisplayName} · {choice}\n{requested.Name}\n{incumbent.DisplayName}" +
                        Loc.T(" will lose their job and become a free agent.", " sẽ bị sa thải và trở thành nhân viên tự do.");
                    apply.Content = Loc.T("Confirm dismissal and hire", "Xác nhận sa thải và bổ nhiệm");
                }
                else if (incumbent != null)
                {
                    details.Text = $"{staff.DisplayName} → {plan.To.DisplayName}\n{incumbent.DisplayName} → {from.DisplayName}\n" +
                        Loc.T("Both managers keep their contracts. Neither will be dismissed.",
                            "Hai HLV giữ hợp đồng hiện tại. Không ai bị sa thải.");
                    apply.Content = Loc.T("Confirm manager swap", "Xác nhận đổi hai HLV");
                }
                else if (firstManager)
                    details.Text += Loc.T("\nThe previous club will have no first-team manager.",
                        "\nCLB cũ sẽ trống ghế HLV trưởng đội một.");
                if (expiryDate is { } until) details.Text += Loc.T("\nNew contract until ", "\nHợp đồng mới đến ") + DateSetting.Format(until);
                details.IsVisible = true;
                apply.IsEnabled = true;
            }
            catch (Exception ex)
            {
                error.Text = UserMessage.For(ex);
                error.IsVisible = true;
            }
        }
        void ResetPost()
        {
            occupied.SelectedIndex = -1;
            newContract.IsChecked = false;
            Replan();
        }
        roleBox.SelectionChanged += (_, _) =>
        {
            vacancies.IsVisible = roleBox.SelectedItem is RoleOption { Code: 16 };
            if (roleBox.SelectedItem is RoleOption { Code: 10 }) squadBox.SelectedIndex = 0;
            ResetPost();
        };
        squadBox.SelectionChanged += (_, _) => ResetPost();
        occupied.SelectionChanged += (_, _) => Replan();
        newContract.IsCheckedChanged += (_, _) => Replan();
        wageBox.ValueChanged += (_, _) => Replan();
        expiryBox.LostFocus += (_, _) => Replan();
        apply.Click += (_, _) =>
        {
            if (freePlan is { } signing)
            {
                try
                {
                    backend.Edits.Execute("Staff", staff.DisplayName, "Move", () =>
                    {
                        if (session.ReadGameDate() != signing.Today) throw new StaleObjectException(Loc.S("The game date changed; nothing was written"));
                        freeService.Apply(signing, session.AllocateGameBlock);
                    });
                    clubCache = null;
                    staffScreen.RefreshMove(staff, null);
                    status.Text = Loc.F("{0} joined {1}. Continue in FM to see updates.", staff.DisplayName, signing.To.DisplayName);
                    apply.IsEnabled = false;
                }
                catch (Exception ex) { Invalidate(); status.Text = UserMessage.For(ex); }
                return;
            }
            if (plan is not { } selectedPlan) return;
            try
            {
                StaffMovePlan applied = selectedPlan;
                var label = selectedPlan.OtherManager is { } second
                    ? staff.DisplayName + (selectedPlan.DismissIncumbent ? Loc.T(" replaces ", " thay ") : " ↔ ") + second.DisplayName
                    : staff.DisplayName;
                backend.Edits.Execute("Staff", label, "Move", () =>
                {
                    if (session.ReadGameDate() != selectedPlan.ReviewedDate)
                        throw new StaleObjectException(Loc.S("The game date changed; nothing was written"));
                    applied = service.Apply(selectedPlan, session.AllocateGameBlock);
                });
                staffMoveUndo.Push(applied);
                clubCache = null;
                staffScreen.RefreshMove(staff, applied.OtherManager);
                status.Text = selectedPlan.DismissIncumbent ? label + " · " + selectedPlan.To.DisplayName
                    : selectedPlan.OtherManager != null
                    ? label + Loc.T(" swapped clubs. Continue in FM to refresh.", " đã đổi CLB. Nhấn Tiếp tục trong FM để cập nhật.")
                    : Loc.F("Moved {0} to {1}. Continue in FM to see updates.", selectedPlan.Staff.DisplayName, selectedPlan.To.DisplayName);
            }
            catch (Exception ex) { Invalidate(); error.Text = status.Text = UserMessage.For(ex); error.IsVisible = true; }
        };
        undo.Click += (_, _) =>
        {
            if (!staffMoveUndo.TryPeek(out var last)) return;
            try
            {
                backend.Edits.Execute("Staff", last.Staff.DisplayName, "Move: Undo", () => service.Undo(last));
                staffMoveUndo.Pop();
                clubCache = null;
                staffScreen.RefreshMove(last.Staff, last.OtherManager);
                status.Text = Loc.F("Undid move for {0}. Continue in FM to see updates.", last.Staff.DisplayName);
            }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };
        // A free agent has no contract: the wage must be entered, and the contract gets an end date.
        if (staff.Club is null) { wageBox.IsEnabled = true; wageBox.Value = null; }
        if (clubCache is null)
        {
            _ = LoadMoveClubs(pickClub, error, clubs => { all = clubs; Filter(); });
        }
        else Filter();

        pickClub.Click += async (_, _) =>
        {
            var choices = all.Where(c => c.Id is > 0 && c.Gender != Fm27Editor.Core.Offsets.Gender.Women)
                .OrderBy(c => c.DisplayName).Select(c => new ClubOption(c)).ToList();
            if (vacancies.IsVisible && vacancies.IsChecked == true)
            {
                pickClub.IsEnabled = false;
                try
                {
                    choices = await Task.Run(() => choices.Where(c => service.HasManagerVacancy(c.Club)).ToList());
                    if (choices.Count == 0)
                    {
                        Invalidate();
                        error.Text = Loc.T("No verified vacancies. Clear the filter to check a specific club.",
                            "Chưa tìm thấy ghế trống. Bỏ bộ lọc để kiểm tra từng CLB.");
                        error.IsVisible = true;
                        return;
                    }
                }
                catch (Exception ex) { Invalidate(); error.Text = UserMessage.For(ex); error.IsVisible = true; return; }
                finally { pickClub.IsEnabled = true; }
            }
            var chosen = await PickerDialog.Show<ClubOption>(this, Loc.S("Choose destination club"), q => choices.Where(o => PickerSearch.Hit(q, o.Club.DisplayName, o.Club.ShortName, o.Club.Id)).Select(o => (o.Club.DisplayName, o)).ToList());
            if (chosen is null) return;
            chosenClub = null;
            Invalidate();
            occupied.IsVisible = newContract.IsVisible = squadBox.IsVisible = false;
            occupied.SelectedIndex = -1;
            newContract.IsChecked = false;
            pickClub.Content = chosen.Club.DisplayName;
            try
            {
                var squads = service.Squads(chosen.Club).Select(s => new SquadOption(s)).ToArray();
                if (squads.Length == 0) throw new InvalidOperationException("No staff squad");
                squadBox.ItemsSource = squads;
                squadBox.IsVisible = squads.Length > 1;
                squadBox.SelectedItem = roleBox.SelectedItem is RoleOption { Code: 10 } ? squads[0]
                    : squads.FirstOrDefault(q => q.Squad.Address == staff.TeamAddress) ?? squads[0];
            }
            catch (Exception ex) { error.Text = UserMessage.For(ex); error.IsVisible = true; return; }
            chosenClub = chosen;
            Replan();
        };
        var curRow = new DockPanel { LastChildFill = true };
        var curVal = new TextBlock { Text = staff.Club?.DisplayName ?? Loc.S("None"), FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary };
        DockPanel.SetDock(curVal, Dock.Right);
        curRow.Children.Add(curVal);
        curRow.Children.Add(new TextBlock { Text = Loc.S("Current Club"), Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center });

        var leftCard = UiKit.Card("Destination Club", new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(12, 10),
            Children = { curRow, vacancies, pickClub, squadBox, occupied, newContract, new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextSecondary,
                Text = Loc.T("Select the current club to change jobs internally. Choose a squad for coaching roles. FM news and career history may still show the old job.",
                    "Chọn CLB hiện tại để đổi chức vụ nội bộ. Với vai trò huấn luyện, hãy chọn đội phụ trách. Tin tức và lịch sử trong FM có thể vẫn ghi công việc cũ.")
            } },
        });
        var report = BuildBugButton(this, () => $"Staff #{staff.Id} job={staff.JobCode} | {error.Text}");
        report.IsVisible = error.IsVisible;
        error.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) report.IsVisible = error.IsVisible; };
        var rightCard = UiKit.Card("Transfer Summary", new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(12, 10),
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = Loc.S("Role"), Width = 50, VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextSecondary }, roleBox } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = Loc.S("Wages"), Width = 50, VerticalAlignment = VerticalAlignment.Center, Foreground = UiKit.TextSecondary }, wageBox } },
                untilRow,
                details,
                error, report,
                new WrapPanel { Orientation = Orientation.Horizontal, Children = { apply, undo } },
            },
        });

        var split = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("356,*"),
            ColumnSpacing = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        Grid.SetColumn(leftCard, 0);
        Grid.SetColumn(rightCard, 1);
        split.Children.Add(leftCard);
        split.Children.Add(rightCard);
        return split;
    }
}
