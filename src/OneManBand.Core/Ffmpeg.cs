
using System.Diagnostics;
using System.Globalization;

namespace OneManBand.Core;

public static class Ffmpeg
{
    public static string FfmpegPath { get; set; } = Resolve("ffmpeg");
    public static string FfprobePath { get; set; } = Resolve("ffprobe");

    private static string Resolve(string exe)
    {
        string file = OperatingSystem.IsWindows() ? exe + ".exe" : exe;
        string local = Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg", file);
        if (File.Exists(local)) return local;
        // Mac apps opened from Finder don't get the Terminal's PATH, so look where Homebrew and MacPorts install.
        if (OperatingSystem.IsMacOS())
            foreach (var dir in new[] { "/opt/homebrew/bin", "/usr/local/bin", "/opt/local/bin" })
                if (File.Exists(Path.Combine(dir, file))) return Path.Combine(dir, file);
        return exe;
    }

    public static bool IsAvailable()
    {
        try { return Run("-version", null, default) == 0; }
        catch { return false; }
    }

    public static int Run(string args, Action<string>? log, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(FfmpegPath, args)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg failed to start");
        proc.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) log?.Invoke(e.Data!); };
        proc.BeginErrorReadLine();
        proc.BeginOutputReadLine();
        while (!proc.WaitForExit(200)) ct.ThrowIfCancellationRequested();
        return proc.ExitCode;
    }

    public static float[] ExtractMono(string videoPath, string cacheFolder, int sampleRate, Action<string>? log = null)
        => ExtractRaw(videoPath, cacheFolder, sampleRate, 1, log);

    // Returns the video's sound as interleaved float samples at the given rate and channel count.
    public static float[] ExtractRaw(string videoPath, string cacheFolder, int sampleRate, int channels, Action<string>? log = null)
    {
        Directory.CreateDirectory(cacheFolder);
        string raw = Path.Combine(cacheFolder, Path.GetFileNameWithoutExtension(videoPath) + $".{channels}ch.f32.raw");
        string args = $"-y -hide_banner -loglevel error -i \"{videoPath}\" -vn -ac {channels} -ar {sampleRate} -f f32le \"{raw}\"";
        int rc = Run(args, log, CancellationToken.None);
        if (rc != 0) throw new InvalidOperationException($"ffmpeg audio extraction failed (exit {rc})");
        var bytes = File.ReadAllBytes(raw);
        var samples = new float[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 4);
        try { File.Delete(raw); } catch { }
        return samples;
    }

    public static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
}
