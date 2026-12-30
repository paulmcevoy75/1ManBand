using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OneManBand.Core;

public sealed record NewVersion(string Version, string Url);

// Asks GitHub, at most once a day, whether there is a newer release. Nothing is downloaded or
// installed, and nothing about the user is sent.
public static class UpdateCheck
{
    private const string Address = "https://api.github.com/repos/paulmcevoy75/1ManBand/releases/latest";
    private const string Page = "https://github.com/paulmcevoy75/1ManBand/releases";

    public static string CurrentVersion { get; } =
        typeof(UpdateCheck).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    // Returns the newer version, or null if there is none, the check is off, or GitHub can't be reached.
    public static async Task<NewVersion?> RunAsync(AppSettings s, DateTime now, string? current = null, HttpMessageHandler? handler = null)
    {
        if (!s.CheckForUpdates) return null;
        current ??= CurrentVersion;
        bool checkedToday = s.LastUpdateCheck is { } last && now >= last && now - last < TimeSpan.FromDays(1);
        if (!checkedToday)
        {
            s.LastUpdateCheck = now;
            try
            {
                using var http = handler == null ? new HttpClient() : new HttpClient(handler);
                http.Timeout = TimeSpan.FromSeconds(10);
                http.DefaultRequestHeaders.UserAgent.ParseAdd("1ManBand"); // GitHub refuses requests without a name
                using var release = JsonDocument.Parse(await http.GetStringAsync(Address).ConfigureAwait(false));
                string tag = release.RootElement.GetProperty("tag_name").GetString() ?? "";
                string url = release.RootElement.GetProperty("html_url").GetString() ?? "";
                if (Parse(tag) != null)
                {
                    s.NewestVersion = tag.TrimStart('v', 'V');
                    s.NewestVersionUrl = url.StartsWith(Page + "/", StringComparison.Ordinal) ? url : Page;
                }
            }
            catch { } // offline, no release yet, or GitHub trouble: try again tomorrow
            s.Save();
        }
        return Parse(s.NewestVersion) is { } newest && Parse(current) is { } mine && newest > mine
            ? new NewVersion(s.NewestVersion!, s.NewestVersionUrl ?? Page) : null;
    }

    // Only plain versions such as 0.3.0 or v1.2 count; anything like v0.1-fixes is ignored.
    private static Version? Parse(string? text)
    {
        var match = Regex.Match(text ?? "", @"^[vV]?(\d{1,6})\.(\d{1,6})(?:\.(\d{1,6}))?$");
        return match.Success ? new Version(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0) : null;
    }

    public static void OpenInBrowser(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
}
