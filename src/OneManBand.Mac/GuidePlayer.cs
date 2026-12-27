using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OneManBand.Core;

namespace OneManBand.Mac;

// Shows the guide video by reading small frames from FFmpeg. Each frame waits for the
// song's own clock, so the picture stays in step with what the performer hears.
public sealed class GuidePlayer
{
    public const int Width = 640, Height = 360, Fps = 25;
    private CancellationTokenSource? _cancel;

    public static Task<Bitmap?> FirstFrameAsync(string path, double startSec) => Task.Run(() =>
    {
        using var ffmpeg = Open(path, startSec, "-frames:v 1");
        var frame = new byte[Width * Height * 4];
        bool ok = ReadFrame(ffmpeg.StandardOutput.BaseStream, frame);
        ffmpeg.WaitForExit();
        return ok ? ToBitmap(frame) : null;
    });

    // videoStart: where the video's first moment falls on the song timeline (usually negative).
    public void Play(string path, double videoStart, Func<double> songSeconds, Action<Bitmap> show)
    {
        Stop();
        var cancel = _cancel = new CancellationTokenSource();
        var token = cancel.Token;
        Task.Run(() =>
        {
            using var ffmpeg = Open(path, Math.Max(0, -videoStart), "");
            try
            {
                var frame = new byte[Width * Height * 4];
                double first = Math.Max(0, videoStart);
                for (long n = 0; !token.IsCancellationRequested && ReadFrame(ffmpeg.StandardOutput.BaseStream, frame); n++)
                {
                    double due = first + (double)n / Fps;
                    if (songSeconds() > due + 2.0 / Fps) continue; // running late: skip ahead
                    while (songSeconds() < due && !token.IsCancellationRequested) Thread.Sleep(4);
                    if (!token.IsCancellationRequested) show(ToBitmap(frame));
                }
            }
            finally { try { if (!ffmpeg.HasExited) ffmpeg.Kill(); } catch { } }
        }, token);
    }

    public void Stop()
    {
        _cancel?.Cancel();
        _cancel = null;
    }

    private static Process Open(string path, double startSec, string extra)
    {
        string args = $"-hide_banner -loglevel error -nostdin -ss {Ffmpeg.F(startSec)} -i \"{path}\" {extra} -an " +
            $"-vf fps={Fps},scale={Width}:{Height}:force_original_aspect_ratio=decrease,pad={Width}:{Height}:(ow-iw)/2:(oh-ih)/2:color=black " +
            "-f rawvideo -pix_fmt bgra pipe:1";
        return Process.Start(new ProcessStartInfo(Ffmpeg.FfmpegPath, args) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })
            ?? throw new InvalidOperationException("ffmpeg failed to start");
    }

    private static bool ReadFrame(Stream stream, byte[] frame) => stream.ReadAtLeast(frame, frame.Length, throwOnEndOfStream: false) == frame.Length;

    private static Bitmap ToBitmap(byte[] frame)
    {
        var bitmap = new WriteableBitmap(new PixelSize(Width, Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var target = bitmap.Lock();
        for (int y = 0; y < Height; y++)
            Marshal.Copy(frame, y * Width * 4, target.Address + y * target.RowBytes, Width * 4);
        return bitmap;
    }
}
