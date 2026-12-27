using NAudio.Wave;

namespace OneManBand.Core;

// Finds the sync tone in every take's video and works out where each video sits on the song timeline.
public static class ProjectSync
{
    public static void Run(Project project, Action<string>? log)
    {
        var cameraAudio = new Dictionary<Guid, float[]>();
        foreach (var take in project.Takes.Where(t => t.HasVideo))
        {
            log?.Invoke($"Reading video for take {take.Index}…");
            var mono = Ffmpeg.ExtractMono(take.VideoPath!, project.CacheFolder, project.SampleRate, log);
            cameraAudio[take.Id] = mono;
            var result = SyncDetector.Detect(mono, project.SampleRate, project.Sync);
            if (!result.Found) { log?.Invoke($"Take {take.Index}: sync tone not found."); continue; }
            take.ToneInVideoSec = result.ToneTimeSec;
            take.ToneConfidence = result.Confidence;
            log?.Invoke($"Take {take.Index}: tone at {result.ToneTimeSec:0.000}s.");
        }

        project.Drift = new DriftCalibration();
        var calibration = project.Takes.Where(t => t.HasVideo && t.HasAudio && !t.UsePhoneAudio && t.ToneInVideoSec.HasValue && cameraAudio.ContainsKey(t.Id))
            .OrderByDescending(AudioDuration).FirstOrDefault();
        if (calibration != null)
        {
            var companion = WavIO.ReadMono(calibration.AudioPath!, project.SampleRate);
            var result = DriftEstimator.Calibrate(project, cameraAudio[calibration.Id], companion, log);
            if (result.Valid)
            {
                project.Drift.Speed = result.Speed;
                project.Drift.Confidence = result.Confidence;
                project.Drift.SourceTakeId = calibration.Id;
                log?.Invoke($"Camera drift calibrated: {result.Speed:F8} speed.");
            }
            else log?.Invoke($"Drift calibration unavailable: {result.Reason}. Using normal speed.");
        }

        double speed = project.Drift.Speed;
        double toneTimeline = -project.PreRollSec + project.Sync.ToneOffsetInPreRollSec;
        double latency = project.Sync.LatencyCompensationMs / 1000.0;
        foreach (var take in project.Takes.Where(t => t.ToneInVideoSec.HasValue))
            take.VideoStartInTimelineSec = toneTimeline - speed * take.ToneInVideoSec!.Value + latency;
        project.Save();
    }

    private static double AudioDuration(Take take)
    {
        if (!take.HasAudio) return 0;
        try { using var reader = new WaveFileReader(take.AudioPath!); return reader.TotalTime.TotalSeconds; }
        catch { return 0; }
    }
}
