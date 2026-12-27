using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Memory;

namespace Fm27Editor.App;

/// <summary>
/// Edit History: every change the editor wrote, grouped by the thing it changed (a club, a player, a nation, a competition,
/// an award...) and, inside that, by save or preset. Each entry and each save can be undone while the game still holds the
/// value the editor wrote.
/// </summary>
public sealed class EditHistoryWindow : Window
{
    internal const int PageSize = 60;
    int page;
    volatile bool working;
    readonly Button stop = new() { Content = Loc.T("Stop after group", "Dừng sau nhóm này"), IsVisible = false };
    CancellationTokenSource? stopping;
    readonly Button previous = new() { Content = Loc.T("Previous", "Trang trước") };
    readonly Button next = new() { Content = Loc.T("Next", "Trang sau") };
    readonly TextBlock position = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

    readonly ChangeJournal journal;
    readonly IEditService edits;
    readonly IProcessMemory memory;
    readonly Action<string> onStatus;
    readonly Action onUndone;
    readonly TextBox search = new() { Watermark = Loc.S("Search changes"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly StackPanel list = new() { Spacing = 8 };
    readonly TextBlock message = new() { Foreground = UiKit.Brush("#94A3B8"), VerticalAlignment = VerticalAlignment.Center };
    readonly HashSet<string> collapsed = [];

    public EditHistoryWindow(ChangeJournal journal, IProcessMemory memory, Action<string> onStatus, Action onUndone, IEditService edits)
    {
        this.journal = journal;
        this.edits = edits;
        this.memory = memory;
        this.onStatus = onStatus;
        this.onUndone = onUndone;
        Title = Loc.S("Edit History");
        Width = 760;
        Height = 620;
        MinWidth = 520;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var clear = new Button { Content = Loc.S("Clear history") };
        clear.Click += async (_, _) =>
        {
            if (await ConfirmAsync(Loc.T("Clear history? This removes Undo for these edits. The game keeps the changes.",
                "Xóa lịch sử? Bạn sẽ mất khả năng hoàn tác các chỉnh sửa này. Game vẫn giữ các thay đổi."))) journal.Clear();
        };
        var undoEverything = new Button { Content = Loc.S("Undo all"), Margin = new Thickness(0, 0, 8, 0) };
        undoEverything.Click += async (_, _) =>
        {
            var (revision, pending) = journal.ReviewUndo();
            if (pending == 0) { Report(Loc.S("Nothing to undo")); return; }
            if (!await ConfirmAsync(Loc.F("Undo all {0:N0} change(s) in the history?", pending))) return;
            using var cancel = new CancellationTokenSource();
            var progress = new Progress<int>(done =>
            {
                if (stopping == cancel) message.Text = Loc.T($"Restoring {done:N0} / {pending:N0}", $"Đang hoàn tác {done:N0} / {pending:N0}");
            });
            (int Restored, int Refused, string? Error) result = default;
            try
            {
                stopping = cancel;
                stop.IsVisible = stop.IsEnabled = true;
                await BackgroundUndo(() =>
                {
                    edits.ExecuteUnrecorded(() => result = journal.UndoAll(revision, memory, cancel.Token, progress));
                    return result;
                });
            }
            catch (Exception error) { Report(UserMessage.For(error)); return; }
            finally { stopping = null; stop.IsVisible = false; }
            int left = pending - result.Restored - result.Refused;
            string summary = Loc.T($"Restored {result.Restored:N0} · Failed {result.Refused:N0} · Unprocessed {left:N0}",
                $"Đã hoàn tác {result.Restored:N0} · Lỗi {result.Refused:N0} · Chưa xử lý {left:N0}");
            Report(result.Error == null ? summary : summary + " · " + result.Error);
            if (result.Restored > 0) onUndone();
        };
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(undoEverything, Dock.Right);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8), LastChildFill = true, Children = { clear, undoEverything, search } };
        search.Margin = new Thickness(0, 0, 8, 0);

        var close = new Button { Content = Loc.S("Close"), Classes = { "accent" } };
        close.Click += (_, _) => Close();
        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = true };
        stop.Click += (_, _) => { stopping?.Cancel(); stop.IsEnabled = false; };
        DockPanel.SetDock(stop, Dock.Right);
        footer.Children.Add(stop);
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        var pager = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6,
            Margin = new Thickness(4, 0, 8, 0), Children = { previous, position, next } };
        DockPanel.SetDock(pager, Dock.Right);
        footer.Children.Add(pager);
        message.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(message);
        previous.Click += (_, _) => { if (page > 0) { page--; Rebuild(); } };
        next.Click += (_, _) => { page++; Rebuild(); };

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(footer);
        scroll.Content = list;
        root.Children.Add(scroll);
        Content = root;
        void SetWorking(bool busy)
        {
            top.IsEnabled = scroll.IsEnabled = pager.IsEnabled = close.IsEnabled = !busy;
        }
        setWorking = SetWorking;

        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        delay.Tick += (_, _) => { delay.Stop(); page = 0; Rebuild(); };
        search.TextChanged += (_, _) => { delay.Stop(); delay.Start(); };
        void OnChanged()
        {
            if (!working) Dispatcher.UIThread.Post(Rebuild);
        }
        journal.Changed += OnChanged;
        Closing += (_, e) => { if (working) e.Cancel = true; };
        Closed += (_, _) => { delay.Stop(); journal.Changed -= OnChanged; };
        Rebuild();
    }

    readonly Action<bool> setWorking;
    static string Time(DateTimeOffset t) => t.ToLocalTime().ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);

    async Task<T> BackgroundUndo<T>(Func<T> action)
    {
        working = true;
        setWorking(true);
        message.Text = Loc.T("Restoring changes…", "Đang hoàn tác…");
        try { return await Task.Run(action); }
        finally { working = false; setWorking(false); Rebuild(); }
    }

    // Keep only the current page's entries in the visual tree. A large edit remains one Undo group.
    internal static (int Total, int Saves, List<(ChangeGroup Group, ChangeEntry Entry)> Rows) ReadPage(
        IReadOnlyList<ChangeGroup> groups, string q, int page)
    {
        bool Contains(string text) => text.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            (Loc.IsVi && Loc.S(text).Contains(q, StringComparison.OrdinalIgnoreCase));
        int skip = page * PageSize, total = 0, saves = 0;
        var rows = new List<(ChangeGroup, ChangeEntry)>(PageSize);
        for (int i = groups.Count - 1; i >= 0; i--)
        {
            var group = groups[i];
            int before = total;
            if (q.Length == 0 || Contains(group.Kind) || Contains(group.Title) || Contains(group.Entity))
            {
                total += group.Entries.Count;
                for (int index = Math.Max(0, skip - before); index < group.Entries.Count && rows.Count < PageSize; index++)
                    rows.Add((group, group.Entries[index]));
            }
            else
                foreach (var entry in group.Entries)
                    if (Contains(entry.Name))
                    {
                        if (total >= skip && rows.Count < PageSize) rows.Add((group, entry));
                        total++;
                    }
            if (total > before) saves++;
        }
        return (total, saves, rows);
    }

    void Rebuild()
    {
        if (working) return;
        list.Children.Clear();
        var groups = journal.Groups;
        string q = search.Text?.Trim() ?? "";
        var data = ReadPage(groups, q, page);
        if (page > 0 && data.Rows.Count == 0) { page = 0; data = ReadPage(groups, q, page); }
        int pages = Math.Max(1, (data.Total + PageSize - 1) / PageSize);
        position.Text = $"{page + 1} / {pages}";
        previous.IsEnabled = page > 0;
        next.IsEnabled = page + 1 < pages;
        previous.IsVisible = next.IsVisible = position.IsVisible = pages > 1;
        message.Text = data.Total == 0 ? "" : Loc.F("{0:N0} change(s) in {1} save(s)", data.Total, data.Saves);
        foreach (var entity in data.Rows.GroupBy(r => (r.Group.Kind, r.Group.Entity)))
            list.Children.Add(EntityBlock(entity.Key.Kind, entity.Key.Entity, entity.ToList()));
        scroll.Offset = default;
    }

    Control EntityBlock(string kind, string entity, List<(ChangeGroup Group, ChangeEntry Entry)> rows)
    {
        string key = kind + "\u0001" + entity;
        var body = new StackPanel { Spacing = 6, Margin = new Thickness(0, 6, 0, 0), IsVisible = !collapsed.Contains(key) };
        if (body.IsVisible)
            foreach (var group in rows.GroupBy(r => r.Group)) body.Children.Add(GroupBlock(group.Key, group.Select(r => r.Entry)));

        var toggle = new Button
        {
            Content = $"{(body.IsVisible ? "⌄" : "›")}  {Loc.S(entity)}",
            FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(2, 2),
        };
        toggle.Click += (_, _) => { if (!collapsed.Remove(key)) collapsed.Add(key); Rebuild(); };
        var badge = new TextBlock
        {
            Text = Loc.F("{0} · {1:N0} change(s)", Loc.S(kind), rows.Count),
            Foreground = UiKit.Brush("#94A3B8"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Children = { toggle, badge } };
        return new Border
        {
            Background = UiKit.SurfaceAlt,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = new StackPanel { Children = { header, body } },
        };
    }

    Control GroupBlock(ChangeGroup group, IEnumerable<ChangeEntry> shown)
    {
        long revision = journal.Revision;
        var undoAll = new Button { Content = group.FullyUndone ? Loc.S("Undone") : Loc.T($"Undo group ({group.Entries.Count:N0})", $"Hoàn tác nhóm ({group.Entries.Count:N0})"), IsEnabled = !group.FullyUndone };
        undoAll.Click += async (_, _) =>
        {
            int pending = group.Entries.Count(e => !e.Undone);
            if (pending > 1 && ((search.Text?.Trim().Length ?? 0) > 0 || pending > PageSize) &&
                !await ConfirmAsync(Loc.T($"Undo the entire group of {pending:N0} changes, including hidden rows?",
                    $"Hoàn tác cả nhóm {pending:N0} thay đổi, kể cả các dòng đang ẩn?"))) return;
            var (restored, errors) = await BackgroundUndo(() => UndoGroup(group, revision));
            string groupTitle = Loc.S(group.Title);
            string groupEntity = Loc.S(group.Entity);
            Report(errors.Count > 0
                ? Loc.F("Undo {0} ({1}): {2} restored, {3} refused ({4})", groupTitle, groupEntity, restored, pending, errors[0])
                : Loc.F("Undo {0} ({1}): {2} restored", groupTitle, groupEntity, restored));
            if (restored > 0) onUndone();
        };
        var title = new TextBlock
        {
            Text = $"{Time(group.Time)}  ·  {Loc.S(group.Entity)}  ·  {Loc.S(group.Title)}  ·  {group.Entries.Count:N0}",
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4), LastChildFill = true };
        DockPanel.SetDock(undoAll, Dock.Right);
        head.Children.Add(undoAll);
        head.Children.Add(title);

        var rows = new StackPanel { Spacing = 3 };
        foreach (var entry in shown) rows.Children.Add(EntryRow(entry, group.Entries.Count == 1));

        return new Border
        {
            Background = UiKit.WindowBg,
            BorderBrush = UiKit.BorderSubtle,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8),
            Child = new StackPanel { Children = { head, rows } },
        };
    }

    (int Restored, List<string> Errors) UndoGroup(ChangeGroup group, long revision)
    {
        try
        {
            (int Restored, List<string> Errors) result = (0, []);
            edits.ExecuteUnrecorded(() => result = journal.Undo(group, memory, revision));
            return result;
        }
        catch (Exception ex) { return (0, [UserMessage.For(ex)]); }
    }

    bool UndoEntry(ChangeEntry entry, out string? error)
    {
        string? reason = null;
        bool restored = false;
        try { edits.ExecuteUnrecorded(() => restored = journal.Undo(entry, memory, out reason)); }
        catch (Exception ex) { reason = UserMessage.For(ex); }
        error = reason;
        return restored;
    }

    Control EntryRow(ChangeEntry entry, bool single)
    {
        var undo = new Button { Content = entry.Undone ? Loc.S("Undone") : Loc.S("Undo"), IsEnabled = !entry.Undone, MinWidth = 64 };
        undo.Click += async (_, _) =>
        {
            var (ok, error) = await BackgroundUndo(() => (UndoEntry(entry, out var reason), reason));
            if (ok) { Report(Loc.F("Restored {0} to {1}", Loc.S(entry.Name), entry.BeforeText)); onUndone(); }
            else Report(Loc.F("Cannot undo {0}: {1}", Loc.S(entry.Name), error ?? ""));
        };
        var name = new TextBlock { Text = Loc.S(entry.Name), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var values = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = entry.BeforeText, Foreground = UiKit.Brush("#7E8BA3"), TextDecorations = TextDecorations.Strikethrough },
                new TextBlock { Text = "→", Foreground = UiKit.Brush("#7E8BA3") },
                new TextBlock { Text = entry.AfterText },
            },
        };
        var row = new DockPanel { LastChildFill = true };
        if (single) { DockPanel.SetDock(undo, Dock.Right); row.Children.Add(undo); }
        row.Children.Add(new StackPanel { Children = { name, values } });
        return row;
    }

    async Task<bool> ConfirmAsync(string question)
    {
        var dialog = new Window
        {
            Title = Loc.S("Confirm"), Width = 360, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        var yes = new Button { Content = Loc.S("Yes"), MinWidth = 72, Classes = { "accent" } };
        var no = new Button { Content = Loc.S("No"), MinWidth = 72 };
        yes.Click += (_, _) => dialog.Close(true);
        no.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 14,
            Children =
            {
                new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { yes, no } },
            },
        };
        return await dialog.ShowDialog<bool>(this);
    }

    void Report(string text)
    {
        Core.Diagnostics.FlightRecorder.Current?.Log("history", text);
        message.Text = text;
        onStatus(text);
    }
}
