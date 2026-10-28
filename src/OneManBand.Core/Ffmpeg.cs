
using System.Diagnostics;
using System.Globalization;

namespace OneManBand.Core;

public static class Ffmpeg
{
    public static string FfmpegPath { get; set; } = Resolve("ffmpeg");
    public static string FfprobePath { get; set; } = Resolve("ffprobe");

    private static string Resolve(string exe)
    {
        string local = Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg", exe + ".exe");
        return File.Exists(local) ? local : exe;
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
    {
        Directory.CreateDirectory(cacheFolder);
        string raw = Path.Combine(cacheFolder, Path.GetFileNameWithoutExtension(videoPath) + ".f32.raw");
        string args = $"-y -hide_banner -loglevel error -i \"{videoPath}\" -vn -ac 1 -ar {sampleRate} -f f32le \"{raw}\"";
        int rc = Run(args, log, CancellationToken.None);
        if (rc != 0) throw new InvalidOperationException($"ffmpeg audio extraction failed (exit {rc})");
        var bytes = File.ReadAllBytes(raw);
        var samples = new float[bytes.Length / 4];
        Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * 4);
        try { File.Delete(raw); } catch { }
        return samples;
    }

    public static string ExtractAudioWav(string videoPath, string outputPath, int sampleRate, Action<string>? log = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        string args = $"-y -hide_banner -loglevel error -i \"{videoPath}\" -vn -ac 2 -ar {sampleRate} -c:a pcm_f32le \"{outputPath}\"";
        int rc = Run(args, log, CancellationToken.None);
        if (rc != 0 || !File.Exists(outputPath))
            throw new InvalidOperationException($"Could not extract audio from the phone video (FFmpeg exit {rc}).");
        return outputPath;
    }
    public static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
}
