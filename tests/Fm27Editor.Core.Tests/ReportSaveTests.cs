using System.IO.Compression;
using Fm27Editor.Core.Diagnostics;

namespace Fm27Editor.Core.Tests;

public sealed class ReportSaveTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    readonly DateTime start = DateTime.UtcNow.AddMinutes(-2);
    ReportSave.Locations Windows => ReportSave.Resolve(false, root, Path.Combine(root, "Redirected", "Dokumente"),
        root, Path.Combine(root, "OneDrive"), Path.Combine(root, "OneDrive"), null);

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    string Write(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, name + ".fm");
        File.WriteAllBytes(path, [2, 1, .. "fmf."u8, .. new byte[100]]);
        File.SetLastWriteTimeUtc(path, start.AddSeconds(30));
        return path;
    }

    void Hint(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Windows.Preference)!);
        File.WriteAllText(Windows.Preference, $"<record><string id=\"value\" value=\"{System.Security.SecurityElement.Escape(path)}\"/></record>");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Exact_copy_beats_newer_unrelated_files_in_redirected_local_cloud_and_mac_folders(int index)
    {
        var locations = index == 3 ? ReportSave.Resolve(true, root, "", "", null, null) : Windows;
        Assert.Equal(index == 3 ? 1 : 3, locations.Folders.Length);
        if (index == 3) Assert.Equal(Path.Combine(root, "Library", "Application Support", "Sports Interactive",
            "Football Manager 27", "games"), locations.Folders[0]);
        var request = new ReportSave(locations, start);
        var folder = locations.Folders[index % 3];
        var unrelated = Write(folder, "latest");
        File.SetLastWriteTimeUtc(unrelated, start.AddMinutes(1));
        Assert.Null(request.Find());
        var path = Write(folder, request.CopyName);
        Assert.Equal(path, request.Find()!.Path);
    }

    [Fact]
    public void Both_the_preference_and_save_must_be_fresh_and_inside_a_known_games_folder()
    {
        var ticket = new ReportSave(Windows, start);
        var path = Write(Windows.Folders[1], "career & test");
        Hint(Write(root, "other"));
        Assert.Null(ticket.Find());
        Hint(path);
        File.SetLastWriteTimeUtc(Windows.Preference, start.AddDays(-1));
        Assert.Null(ticket.Find());
        Hint(path);
        Assert.Equal(path, ticket.Find()!.Path);
        File.SetLastWriteTimeUtc(path, start.AddDays(-1));
        Assert.Null(ticket.Find());
        File.WriteAllText(Windows.Preference, "<malformed");
        Assert.Null(ticket.Find());
    }

    [Fact]
    public void Duplicate_names_are_not_resolved_by_guessing()
    {
        var ticket = new ReportSave(Windows, start);
        foreach (var folder in Windows.Folders) Write(folder, ticket.CopyName);
        Assert.Throws<IOException>(() => ticket.Find());
    }

    [Fact]
    public void Only_the_consented_report_contains_a_save_and_uses_a_generic_entry_name()
    {
        using var log = new FlightRecorder(root, "test");
        var ticket = new ReportSave(Windows, start);
        var path = Write(Windows.Folders[2], ticket.CopyName);
        using var normal = ZipFile.OpenRead(BugReport.Create(log, root, "", "dev", [], []));
        Assert.DoesNotContain(normal.Entries, e => e.FullName.EndsWith(".fm"));
        var file = BugReport.Create(log, root, "", "dev", [], [], save: (ticket, ticket.Find()!, () => { }));
        Assert.Contains("PRIVATE", file);
        using var zip = ZipFile.OpenRead(file);
        using var bytes = new MemoryStream();
        zip.GetEntry("save/current.fm")!.Open().CopyTo(bytes);
        Assert.Equal(File.ReadAllBytes(path), bytes.ToArray());
        Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains(ticket.CopyName));
    }

    [Theory]
    [InlineData("replaced")]
    [InlineData("reload")]
    [InlineData("format")]
    public void A_failed_check_never_publishes_a_partial_report(string change)
    {
        using var log = new FlightRecorder(root, "test");
        var ticket = new ReportSave(Windows, start);
        var path = Write(Windows.Folders[0], ticket.CopyName);
        if (change == "format") { File.WriteAllBytes(path, new byte[64]); File.SetLastWriteTimeUtc(path, start.AddSeconds(30)); }
        var preview = ticket.Find()!;
        if (change == "replaced") File.AppendAllText(path, "changed");
        int checks = 0;
        void Guard() { if (++checks == 2 && change == "reload") throw new InvalidOperationException(); }
        var error = Record.Exception(() => BugReport.Create(log, root, "", "dev", [], [], save: (ticket, preview, Guard)));
        Assert.NotNull(error);
        if (change == "reload") Assert.Equal(2, checks);
        Assert.Empty(Directory.GetFiles(root, "*.zip"));
        Assert.Empty(Directory.GetFiles(root, "*.partial"));
        Assert.True(File.Exists(path));
    }
}
