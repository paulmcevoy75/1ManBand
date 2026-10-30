
using NAudio.Wave;

namespace OneManBand.Core;

public static class PhoneAudio
{
    // Extracts a phone video's sound and saves it so its first sample sits at the start of
    // the song (timeline 0), like an interface recording. The sync tone gives the position.
    // If the tone isn't found, the video's first moment is treated as the start of the song.
    public static SyncResult ExtractAligned(Project p, string videoPath, string outputPath, Action<string>? log = null)
    {
        const int channels = 2;
        var stereo = Ffmpeg.ExtractRaw(videoPath, p.CacheFolder, p.SampleRate, channels, log);
        if (stereo.Length < channels)
            throw new InvalidOperationException("The phone video has no sound.");

        var mono = new float[stereo.Length / channels];
        for (int i = 0; i < mono.Length; i++) mono[i] = 0.5f * (stereo[2 * i] + stereo[2 * i + 1]);
        var tone = SyncDetector.Detect(mono, p.SampleRate, p.Sync);

        // Positive: frames to cut from the start. Negative: frames of silence to add.
        long skipFrames = 0;
        if (tone.Found)
        {
            double videoStart = TimelineStart(p, tone.ToneTimeSec);
            skipFrames = -(long)Math.Round(videoStart * p.SampleRate);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        using var writer = new WaveFileWriter(outputPath, WaveFormat.CreateIeeeFloatWaveFormat(p.SampleRate, channels));
        if (skipFrames < 0)
        {
            var silence = new float[-skipFrames * channels];
            writer.WriteSamples(silence, 0, silence.Length);
        }
        long from = Math.Max(0, skipFrames) * channels;
        if (from < stereo.Length)
            writer.WriteSamples(stereo, (int)from, (int)(stereo.Length - from));
        return tone;
    }

    // Where the phone video's first moment falls on the song timeline, matching how the
    // video itself is placed (without drift correction, which needs a calibrated project).
    public static double TimelineStart(Project p, double toneInVideoSec) =>
        -p.PreRollSec + p.Sync.ToneOffsetInPreRollSec - toneInVideoSec + p.Sync.LatencyCompensationMs / 1000.0;
}
