namespace Fm27Editor.Core.Settings;

/// <summary>Controls optional colour hints in player lists. All field hints start enabled; the feature itself starts off.</summary>
public static class PlayerColorSetting
{
    static readonly string[] Fields = ["Age", "Professionalism", "Height", "Pace", "Stamina", "Acceleration", "JumpingReach", "MCA", "CA", "PA", "AskingPrice", "Country"];
    static string SettingPath => SettingPathOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fm27Editor", "player-colours.txt");
    public static string? SettingPathOverride { get; set; }
    static readonly HashSet<string> disabled = new(StringComparer.Ordinal);
    public static bool Enabled { get; private set; }
    public static IReadOnlyList<string> FieldNames => Fields;
    public static event Action? Changed;

    public static void Load()
    {
        Enabled = false;
        disabled.Clear();
        try
        {
            if (!File.Exists(SettingPath)) return;
            var lines = File.ReadAllLines(SettingPath);
            Enabled = lines.FirstOrDefault() == "1";
            foreach (var line in lines.Skip(1))
                if (Fields.Contains(line, StringComparer.Ordinal)) disabled.Add(line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static bool IsFieldEnabled(string field) => !disabled.Contains(field);
    public static void SetEnabled(bool enabled) { Enabled = enabled; Save(); Changed?.Invoke(); }
    public static void SetFieldEnabled(string field, bool enabled)
    {
        if (!Fields.Contains(field, StringComparer.Ordinal)) return;
        if (enabled) disabled.Remove(field); else disabled.Add(field);
        Save(); Changed?.Invoke();
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingPath)!);
            File.WriteAllLines(SettingPath, new[] { Enabled ? "1" : "0" }.Concat(Fields.Where(disabled.Contains)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
