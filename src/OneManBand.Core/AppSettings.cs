using System.Text.Json;

namespace OneManBand.Core;

// Per-user settings, kept on this computer only.
public sealed class AppSettings
{
    public bool CheckForUpdates { get; set; } = true;
    public DateTime? LastUpdateCheck { get; set; }
    public string? NewestVersion { get; set; }
    public string? NewestVersionUrl { get; set; }

    public int DaysUsed { get; set; }
    public DateTime? LastDayUsed { get; set; }
    public DateTime? TipNotBefore { get; set; }
    public bool TipNeverAgain { get; set; }

    private string _file = "";

    public static AppSettings Load(string? folder = null)
    {
        folder ??= Environment.GetEnvironmentVariable("ONEMANBAND_SETTINGS")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "1ManBand");
        string file = Path.Combine(folder, "settings.json");
        AppSettings? settings = null;
        try { if (File.Exists(file)) settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)); }
        catch { } // a damaged settings file just means starting afresh
        settings ??= new AppSettings();
        settings._file = file;
        return settings;
    }

    // Settings are a convenience, so failing to save them never gets in the way.
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
