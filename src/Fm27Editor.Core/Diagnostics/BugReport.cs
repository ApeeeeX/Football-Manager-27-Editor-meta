using System.IO.Compression;
using System.Text;

namespace Fm27Editor.Core.Diagnostics;

/// <summary>
/// Packs what is needed to find out what damaged a save into one zip the player can send: their description, the state of the editor
/// and game right now (when the editor is still open), and the kept run logs (which also cover runs that already ended, so a report
/// can be made after the editor or the game was closed). Nothing is uploaded and saves require explicit approval.
/// </summary>
public static class BugReport
{
    /// <param name="state">Lines describing the editor and game as they are now; empty when the editor was just started.</param>
    /// <param name="recentEdits">The edit history of the open session ("time kind entity title: changes"), newest last.</param>
    public static string Create(FlightRecorder recorder, string folder, string description, string appVersion,
        IReadOnlyList<string> state, IReadOnlyList<string> recentEdits, DateTimeOffset? now = null,
        (ReportSave Request, ReportSave.Preview Approved, Action CheckSession)? save = null)
    {
        var time = now ?? DateTimeOffset.Now;
        Directory.CreateDirectory(folder);
        string prefix = save == null ? "Fm27Editor-bug-report" : "Fm27Editor-PRIVATE-with-save";
        if (save is { } initial) initial.CheckSession();
        string path = Path.Combine(folder, $"{prefix}-{time:yyyyMMdd-HHmmss}.zip");
        if (File.Exists(path)) path = Path.Combine(folder, $"{prefix}-{time:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip");
        recorder.Log("report", "bug report created");
        var sessions = recorder.Sessions();

        var text = new StringBuilder();
        text.AppendLine($"Football Manager 27 Editor {appVersion}");
        text.AppendLine($"Created {time:yyyy-MM-dd HH:mm:ss zzz}");
        text.AppendLine($"{Environment.OSVersion}; .NET {Environment.Version}");
        text.AppendLine();
        text.AppendLine("What happened (written by the player):");
        text.AppendLine(string.IsNullOrWhiteSpace(description) ? "(nothing written)" : FlightRecorder.Redact(description.Trim()));
        text.AppendLine();
        text.AppendLine("Editor and game now:");
        if (state.Count == 0) text.AppendLine("(not available: the editor was just started, so see the earlier runs below)");
        foreach (var line in state) text.AppendLine(FlightRecorder.Redact(line));
        text.AppendLine();
        text.AppendLine("Edits made in this run (newest last):");
        if (recentEdits.Count == 0) text.AppendLine("(none)");
        foreach (var line in recentEdits) text.AppendLine(FlightRecorder.Redact(line));
        text.AppendLine();
        text.AppendLine("Run logs in this report (oldest first):");
        foreach (var s in sessions)
            text.AppendLine($"{Path.GetFileName(s.Path)}: {s.End switch { SessionEnd.Running => "this run", SessionEnd.Clean => "ended normally", _ => "ended without a normal exit (crash, kill or power loss)" }}");

        string temp = Path.Combine(folder, $"{Guid.NewGuid():N}.partial");
        try
        {
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                Add(zip, "report.txt", text.ToString());
                var timeline = new StringBuilder();
                foreach (var s in sessions)
                {
                    var errors = new Dictionary<string, int>();
                    var recent = new Queue<string>();
                    int writes = 0, identical = 0;
                    var tail = FlightRecorder.TailPath(s.Path);
                    foreach (var file in new[] { s.Path, tail + ".previous", tail })
                    {
                        if (!File.Exists(file)) continue;
                        try
                        {
                            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            using var reader = new StreamReader(stream);
                            string content = reader.ReadToEnd();
                            Add(zip, "logs/" + Path.GetFileName(file), content);
                            using var lines = new StringReader(content);
                            while (lines.ReadLine() is { } line)
                            {
                                if (line.Length < 33) continue;
                                var kind = line.Substring(24, 8).Trim();
                                if (kind == "write")
                                {
                                    writes++;
                                    var tokens = line[33..].Split(' ');
                                    if (tokens.Length >= 8 && tokens[5] == tokens[7] && !tokens[5].Contains('…')) identical++;
                                    continue;
                                }
                                if (kind == "error")
                                {
                                    var message = line[33..].Split(" | ", 2)[0];
                                    errors[message] = errors.GetValueOrDefault(message) + 1;
                                    line = line[..33] + message;
                                }
                                if (kind == "start") timeline.AppendLine(line);
                                else
                                {
                                    recent.Enqueue(line);
                                    if (recent.Count > 200) recent.Dequeue();
                                }
                            }
                        }
                        catch (IOException) { timeline.AppendLine($"Unavailable: {Path.GetFileName(file)}"); }
                    }
                    timeline.AppendLine($"{Path.GetFileName(s.Path)} | {s.End} | logged writes={writes}, identical={identical}, error events={errors.Values.Sum()}");
                    foreach (var pair in errors.OrderByDescending(x => x.Value).Take(20)) timeline.AppendLine($"{pair.Value}x {pair.Key}");
                    foreach (var line in recent) timeline.AppendLine(line);
                    timeline.AppendLine();
                }
                Add(zip, "timeline.txt", timeline.ToString());
                if (save is { } attachment) attachment.Request.Include(zip, attachment.Approved);
            }
            if (save is { } final) final.CheckSession();
            File.Move(temp, path);
        }
        finally { File.Delete(temp); }
        return path;
    }

    static void Add(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
