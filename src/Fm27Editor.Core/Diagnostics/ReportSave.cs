using System.Xml;
using System.IO.Compression;

namespace Fm27Editor.Core.Diagnostics;

/// <summary>Created only on opt-in. Never infer the active career from directory order or last use alone.</summary>
public sealed class ReportSave
{
    internal record Locations(string[] Folders, string Preference);
    public sealed record Preview(string Path, long Bytes, DateTime WrittenUtc);
    readonly Locations locations;
    readonly DateTime start;
    public string CopyName { get; } = "FM-report-" + Guid.NewGuid().ToString("N")[..10];
    public ReportSave() : this(DefaultLocations(), DateTime.UtcNow) { }
    internal ReportSave(Locations locations, DateTime start) => (this.locations, this.start) = (locations, start);

    static Locations DefaultLocations() => Resolve(OperatingSystem.IsMacOS(),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("OneDrive"), Environment.GetEnvironmentVariable("OneDriveConsumer"),
        Environment.GetEnvironmentVariable("OneDriveCommercial"));

    internal static Locations Resolve(bool mac, string home, string documents, string local, params string?[] cloud)
    {
        static string Game(string root) => Path.Combine(root, "Sports Interactive", "Football Manager 27");
        string support = mac ? Path.Combine(home, "Library", "Application Support") : local;
        var roots = new List<string>();
        if (mac) roots.Add(support);
        else
        {
            roots.Add(documents);
            roots.Add(Path.Combine(home, "Documents"));
            foreach (var root in cloud)
                if (!string.IsNullOrWhiteSpace(root) && Path.IsPathFullyQualified(root))
                    roots.Add(Path.Combine(root, "Documents"));
        }
        var folders = roots.Where(Path.IsPathFullyQualified)
            .Select(r => Path.Combine(Game(Path.GetFullPath(r)), "games"))
            .Distinct(mac ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase).ToArray();
        return new(folders, Path.Combine(Game(support), "Preferences", "version 6", "last_saved_game.xml"));
    }

    // A normal Save is eligible only when FM refreshed both its exact path and that file after consent.
    string? FreshPreference()
    {
        try
        {
            var file = new FileInfo(locations.Preference);
            if (!file.Exists || file.LastWriteTimeUtc < start || file.Length > 4096 || !Local(file)) return null;
            using var stream = file.OpenRead();
            using var xml = XmlReader.Create(stream, new XmlReaderSettings { MaxCharactersInDocument = 4096, DtdProcessing = DtdProcessing.Prohibit });
            if (!xml.ReadToFollowing("string") || xml.GetAttribute("id") != "value" ||
                xml.GetAttribute("value") is not { } value || !Path.IsPathFullyQualified(value) ||
                !value.EndsWith(".fm", StringComparison.OrdinalIgnoreCase)) return null;
            return Path.GetFullPath(value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException or ArgumentException or NotSupportedException)
        { return null; }
    }

    // Windows Files On-Demand. Opening a recall placeholder may download a large cloud save.
    const FileAttributes RecallOnOpen = (FileAttributes)0x40000, RecallOnDataAccess = (FileAttributes)0x400000;
    static bool Local(FileInfo f) =>
        (f.Attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) == 0 && f.LinkTarget == null;

    public Preview? Find()
    {
        string? hint = FreshPreference();
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        Preview? copy = null, normal = null;
        foreach (var folder in locations.Folders)
        {
            var candidate = Inspect(Path.Combine(folder, CopyName + ".fm"));
            if (candidate != null)
            {
                if (copy != null) throw new IOException("Multiple report copies");
                copy = candidate;
            }
            if (hint != null && string.Equals(Path.GetDirectoryName(hint), folder, comparison)
                && !Path.GetFileName(hint).Contains(':'))
                normal = Inspect(hint);
        }
        if (copy != null && normal != null && !string.Equals(copy.Path, normal.Path, comparison) &&
            normal.WrittenUtc >= copy.WrittenUtc) throw new IOException("Conflicting saves");
        return copy ?? normal;
    }

    Preview? Inspect(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length < 32 || file.LastWriteTimeUtc < start ||
                file.LastWriteTimeUtc > DateTime.UtcNow.AddSeconds(-2) || !Local(file)) return null;
            return new(path, file.Length, file.LastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    internal void Include(ZipArchive zip, Preview approved)
    {
        if (Find() != approved) throw new IOException("Save changed");
        using var input = new FileStream(approved.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        Span<byte> header = stackalloc byte[6];
        input.ReadExactly(header);
        if (!header[2..].SequenceEqual("fmf."u8) || input.Length != approved.Bytes)
            throw new InvalidDataException("Unexpected save format");
        input.Position = 0;
        using var output = zip.CreateEntry("save/current.fm", CompressionLevel.NoCompression).Open();
        input.CopyTo(output, 65536);
        if (input.Position != approved.Bytes || Find() != approved) throw new IOException("Save changed");
    }
}
