using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Diagnostics;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    const string BugIcon = "M20,8H17.19C16.74,7.22 16.12,6.55 15.37,6.04L17,4.41L15.59,3L13.42,5.17C12.96,5.06 12.5,5 12,5C11.5,5 11.04,5.06 10.59,5.17L8.41,3L7,4.41L8.63,6.04C7.88,6.55 7.26,7.22 6.81,8H4V10H6.09C6.04,10.33 6,10.66 6,11V12H4V14H6V15C6,15.34 6.04,15.67 6.09,16H4V18H6.81C7.85,19.79 9.78,21 12,21C14.22,21 16.15,19.79 17.19,18H20V16H17.91C17.96,15.67 18,15.34 18,15V14H20V12H18V11C18,10.66 17.96,10.33 17.91,10H20V8M14,16H10V14H14V16M14,12H10V10H14V12Z";

    const string ReportEmail = "vuquyduong2004@gmail.com";
    Window? bugWindow;

    /// <summary>Bottom-right of the status bar, after the game version, so it never covers the version text.</summary>
    internal Button BuildBugButton(Window? owner = null, Func<string?>? context = null)
    {
        var button = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children =
                {
                    new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(BugIcon), Fill = UiKit.TextPrimary, Stretch = Stretch.Uniform, Width = 14, Height = 14 },
                    Loc.BindText(new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary }, "Report a bug"),
                }
            },
            Padding = new Thickness(9, 2), MinHeight = 23,
            Background = UiKit.SurfaceAlt, BorderBrush = UiKit.Accent, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
        };
        Loc.BindToolTip(button, "Report a problem");
        Loc.Bind(button, () => Avalonia.Automation.AutomationProperties.SetName(button, Loc.S("Report a problem")));
        button.Click += (_, _) => ShowBugReport(owner ?? this, context?.Invoke());
        return button;
    }

    Control? PreviousRunNotice()
    {
        if (FlightRecorder.Current is not { } log) return null;
        try
        {
            if (log.Sessions().LastOrDefault(s => s.End != SessionEnd.Running)?.End != SessionEnd.Abrupt) return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        var notice = new DockPanel { Margin = new Thickness(12, 6) };
        var dismiss = new Button { Content = Loc.T("Dismiss", "Bỏ qua"), Margin = new Thickness(8, 0, 0, 0) };
        dismiss.Click += (_, _) => notice.IsVisible = false;
        var report = BuildBugButton(this, () => "Previous session ended unexpectedly");
        foreach (var button in new[] { dismiss, report })
        {
            DockPanel.SetDock(button, Dock.Right);
            notice.Children.Add(button);
        }
        notice.Children.Add(new TextBlock
        {
            Text = Loc.T("The editor closed unexpectedly last time. Include the previous log in a bug report?",
                         "Phiên trước kết thúc bất thường. Bạn có thể gửi báo lỗi kèm log phiên đó."),
            Foreground = UiKit.TextPrimary, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        });
        return notice;
    }

    /// <summary>What the editor and game look like right now, for a report made while the editor is still open.</summary>
    List<string> BugReportState()
    {
        var lines = new List<string>
        {
            $"Connection: {backend.State.Status} - {backend.State.Message}",
            $"Save changed in game since the editor read it: {backend.SaveChanged}",
            $"Status bar: {status.Text}",
        };
        try { lines.Add($"Game date: {(backend.State.Status == ConnectionStatus.Connected ? backend.GameDate?.ToString("yyyy-MM-dd") : "not connected")}"); }
        catch (Exception ex) { lines.Add("Game date: unreadable (" + ex.GetType().Name + ")"); }
        return lines;
    }

    List<string> BugReportEdits()
    {
        var edits = new List<string>();
        try
        {
            var groups = backend.Edits?.Journal?.Groups ?? [];
            foreach (var g in groups.TakeLast(100))
            {
                edits.Add($"{g.Time:HH:mm:ss} {g.Kind} / {g.Entity}: {g.Title} ({g.Entries.Count} writes{(g.FullyUndone ? ", undone" : "")})");
                var entries = g.Entries;
                foreach (var field in entries.GroupBy(e => e.Name).OrderByDescending(f => f.Count()).Take(8))
                {
                    var sample = field.First();
                    edits.Add($"  {field.Key} ×{field.Count()} | sample {sample.BeforeText} -> {sample.AfterText} | undone={field.Count(e => e.Undone)}");
                }
            }
        }
        catch (Exception ex) { edits.Add($"History incomplete ({ex.GetType().Name})"); }
        return edits;
    }

    void ShowBugReport(Window owner, string? context)
    {
        if (bugWindow is { } open) { open.Activate(); return; }
        var source = owner.GetType().Name;
        var snapshot = context ?? status.Text;
        var intro = new TextBlock
        {
            Width = 460, TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextPrimary,
            Text = Loc.T("Describe the problem and create a ZIP. Attach it to a public GitHub issue or email it privately to the developer.",
                "Mô tả lỗi và tạo file ZIP. Bạn có thể đính kèm ZIP vào một issue công khai trên GitHub hoặc gửi riêng đến email cá nhân của tác giả.")
        };
        var privacy = new TextBlock
        {
            Width = 460, TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextSecondary, FontSize = 12,
            Text = Loc.T("Includes recent logs, names, IDs, edits and errors. Saves are optional and may contain personal data. Nothing is uploaded automatically.",
                "Gồm log, tên, ID, thay đổi và lỗi. Save có thể chứa dữ liệu cá nhân và chỉ đính kèm khi bạn đồng ý. Không tự gửi.")
        };
        var description = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 120, Width = 460, VerticalContentAlignment = VerticalAlignment.Top,
            Watermark = Loc.T("What did you click? What did you expect? What happened instead?", "Bạn đã bấm gì? Kết quả mong muốn và thực tế khác nhau thế nào?"),
        };
        var result = new TextBlock { Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap, Width = 460 };
        var create = new Button { Content = Loc.T("Create ZIP", "Tạo ZIP"), Classes = { "accent" } };
        var openFolder = new Button { Content = Loc.S("Open folder"), IsVisible = false };
        var github = new Button { Content = Loc.T("Open GitHub issue", "Mở issue GitHub") };
        var email = new Button { Content = Loc.T("Compose email", "Soạn email") };
        var channels = new WrapPanel { IsVisible = false, ItemSpacing = 8, LineSpacing = 6, Width = 460, Children = { github, email } };
        var mail = new SelectableTextBlock
        {
            Text = Loc.T("Developer’s email", "Email cá nhân của tác giả") + "  " + ReportEmail,
            Foreground = UiKit.TextSecondary, FontSize = 12
        };
        string? folder = null;
        var include = new CheckBox { Content = Loc.T("Find a fresh local save for a private report", "Tìm bản lưu mới để gửi báo lỗi riêng") };
        var hint = new TextBlock { Width = 460, TextWrapping = TextWrapping.Wrap, Foreground = UiKit.TextSecondary, FontSize = 12 };
        var copy = new Button { Content = Loc.T("Copy name", "Sao chép tên") };
        var check = new Button { Content = Loc.T("Check again", "Kiểm tra lại") };
        var findButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { copy, check }, IsVisible = false };
        var confirm = new CheckBox { IsVisible = false, Content = Loc.T("This is my current save. Include it in the ZIP.", "Đúng save đang chơi. Đính kèm vào ZIP.") };
        var attachmentPanel = new StackPanel { Spacing = 4, Children = { include, hint, findButtons, confirm } };
        ReportSave? request = null;
        ReportSave.Preview? preview = null;
        Action? validate = null;
        bool busy = false, checking = false;
        bool supported = backend.State.Status == ConnectionStatus.Connected && !backend.SaveChanged &&
            backend.Session.Profile.GameUiRva != null && Path.GetFileName(backend.Session.Game.ExePath) != "Football Manager Touch";
        include.IsEnabled = supported;
        if (!supported) hint.Text = Loc.T("Local save verification requires a connected desktop career. You can still send logs.",
            "Cần kết nối với save FM bản đầy đủ để xác minh file. Bạn vẫn có thể gửi log.");
        void ResetApproval()
        {
            preview = null;
            confirm.IsChecked = false;
            confirm.IsVisible = false;
            create.IsEnabled = include.IsChecked != true;
        }
        void Instructions(ReportSave ticket)
        {
            hint.Text = Loc.T("In FM, use Save As → Local in the default games folder. Keep the original and name the copy ",
                "Trong FM, chọn Save As → Local ở thư mục games mặc định. Giữ bản gốc và đặt tên bản sao là ") + ticket.CopyName +
                Loc.T(". Return here after saving. A regular local Save also works if FM refreshes its file path.",
                    ". Quay lại đây khi lưu xong. Có thể dùng Save thông thường nếu FM cập nhật đường dẫn.");
        }
        async Task FindSave()
        {
            if (busy || checking || request is not { } ticket || validate is not { } guard) return;
            checking = true;
            ResetApproval();
            check.IsEnabled = false;
            try
            {
                guard();
                var match = await Task.Run(ticket.Find);
                if (match == null && request == ticket)
                {
                    // Give FM time to close a just-written file. No persistent watcher or polling.
                    await Task.Delay(2100);
                    if (ticket != request) return;
                    match = await Task.Run(ticket.Find);
                }
                if (ticket != request) return;
                guard();
                if (match == null)
                {
                    Instructions(ticket);
                    hint.Text += Loc.T(" No fresh local copy yet. Wait a few seconds and check again.",
                        " Chưa thấy bản mới. Chờ vài giây rồi kiểm tra lại.");
                    return;
                }
                preview = match;
                hint.Text = $"{Path.GetFileName(match.Path)} · {match.Bytes / 1048576d:N1} MiB · {match.WrittenUtc.ToLocalTime():g}" +
                    Loc.T("\nOnly the saved state is included. Share privately, never on a public issue.",
                        "\nChỉ gồm dữ liệu đã lưu. Hãy gửi riêng, tránh đăng lên issue công khai.");
                confirm.IsVisible = true;
            }
            catch (Exception)
            {
                if (ticket == request) hint.Text = Loc.T("Cannot verify one current save. Uncheck to send logs or reconnect and try again.",
                    "Không xác minh được một save duy nhất. Bỏ chọn để gửi log hoặc kết nối lại.");
            }
            finally { check.IsEnabled = true; checking = false; }
        }
        include.IsCheckedChanged += (_, _) =>
        {
            request = null;
            validate = null;
            ResetApproval();
            hint.Text = "";
            findButtons.IsVisible = false;
            if (include.IsChecked != true) return;
            try
            {
                var session = backend.Session;
                var date = backend.GameDate ?? throw new SaveChangedException();
                validate = () =>
                {
                    if (backend.SaveChanged || backend.Session != session || backend.GameDate != date) throw new SaveChangedException();
                    session.LoadState.EnsureWritable();
                };
                validate();
                request = new ReportSave();
                Instructions(request);
                findButtons.IsVisible = true;
            }
            catch (Exception) { hint.Text = Loc.T("Reconnect to FM or uncheck to send logs.", "Kết nối lại FM hoặc bỏ chọn để gửi log."); }
        };
        confirm.IsCheckedChanged += (_, _) => create.IsEnabled = confirm.IsChecked == true && preview != null;
        copy.Click += async (_, _) =>
        {
            try
            {
                if (request != null && TopLevel.GetTopLevel(copy)?.Clipboard is { } clipboard)
                    await clipboard.SetTextAsync(request.CopyName);
            }
            catch (Exception) { if (request != null) Instructions(request); }
        };
        check.Click += async (_, _) => await FindSave();
        void Open(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { result.Text = UserMessage.For(ex) + "\n" + path; }
        }
        email.Click += (_, _) => Open($"mailto:{ReportEmail}?subject=FM27%20Editor%20bug%20report");
        github.Click += (_, _) => Open("https://github.com/Jackhamerp24/Football-Manager-27-Editor/issues/new?template=bug_report.md");
        create.Click += async (_, _) =>
        {
            if (FlightRecorder.Current is not { } recorder) { result.Text = Loc.S("No log is available for this run."); return; }
            var approved = include.IsChecked == true && confirm.IsChecked == true ? preview : null;
            if (include.IsChecked == true && approved == null) return;
            busy = true;
            attachmentPanel.IsEnabled = create.IsEnabled = false;
            channels.IsVisible = openFolder.IsVisible = false;
            result.Text = Loc.T("Creating ZIP…", "Đang tạo ZIP…");
            try
            {
                string text = description.Text ?? "";
                var state = BugReportState();
                state.Add($"Opened from: {source} | {snapshot}");
                state.Add($"Architecture: {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} | scaling: {RenderScaling:P0}");
                if (backend.Data is { } data) state.Add($"Loaded: players={data.Players.Count} staff={data.Staff.Count} clubs={data.Clubs.Count} nations={data.Nations.Count}");
                var edits = BugReportEdits();
                string target = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.IsNullOrWhiteSpace(target)) target = recorder.Directory;
                string version = typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "dev";
                (ReportSave Request, ReportSave.Preview Approved, Action CheckSession)? save = null;
                if (approved != null)
                {
                    var guard = validate!;
                    save = (request!, approved, () => Dispatcher.UIThread.Invoke(guard));
                    target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "PrivateReports");
                    state.Add($"Local save included, last written UTC {approved.WrittenUtc:O}");
                }
                string zip = await Task.Run(() => BugReport.Create(recorder, target, text, version, state, edits, save: save));
                folder = target;
                channels.IsVisible = true;
                github.IsVisible = approved == null;
                result.Text = (approved == null ? Loc.T("Logs ZIP ready. Attach it manually.", "Đã tạo ZIP chỉ gồm báo cáo. Hãy tự đính kèm.")
                    : Loc.T("Private ZIP includes your save. Email it or share a restricted link if too large.", "ZIP riêng có kèm save. Gửi qua email hoặc dùng liên kết giới hạn quyền nếu file quá lớn.")) + "\n" + zip;
                openFolder.IsVisible = true;
            }
            catch (Exception ex) { result.Text = approved == null ? UserMessage.For(ex) :
                Loc.T("Private ZIP failed. Check the save, available space and connection, or send logs only.",
                    "Không tạo được ZIP riêng. Kiểm tra save, dung lượng trống và kết nối hoặc chỉ gửi log."); }
            finally
            {
                busy = false;
                attachmentPanel.IsEnabled = true;
                if (approved != null) include.IsChecked = false;
                create.IsEnabled = true;
            }
        };
        openFolder.Click += (_, _) =>
        {
            if (folder is not null) Open(folder);
        };
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6, Width = 460, Children = { create, openFolder } };
        var window = new Window
        {
            Title = Loc.S("Report a problem"), SizeToContent = SizeToContent.WidthAndHeight, MaxHeight = 680, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = UiKit.WindowBg,
            Content = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(20), Spacing = 10, Children = { intro, description, privacy, attachmentPanel, buttons, result, channels, mail } } },
        };
        bugWindow = window;
        window.Activated += async (_, _) => { if (preview == null) await FindSave(); };
        window.Closed += (_, _) => { request = null; bugWindow = null; };
        _ = window.ShowDialog(owner);
    }
}
