
using OneManBand.Core;

if (args.Length == 0) { Usage(); return 0; }

try
{
    return args[0].ToLowerInvariant() switch
    {
        "new" => CmdNew(args),
        "info" => CmdInfo(args),
        "detect" => CmdDetect(args),
        "sync" => CmdSync(args),
        "export" => CmdExport(args),
        "self-test" when args.Length == 1 => CmdSelfTest(),
        "drivers" when args.Length == 1 => CmdDrivers(),
        "self-test" or "drivers" => InvalidArguments(),
        _ => UsageAndFail()
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}

static int UsageAndFail() { Usage(); return 1; }
static int InvalidArguments() { Console.Error.WriteLine("This command does not accept extra arguments."); Usage(); return 1; }
static void Usage()
{
    Console.WriteLine("""
        1ManBand CLI

          new <folder> <name>           Create a project
          info <project.json>           Show project + takes
          detect <video> [--sr 48000]   Find the sync tone in a video
          sync <project.json>           Detect sync + camera drift for all takes
          export <project.json> [out]   Render the split-screen video
          self-test                     Validate the sync detector with synthetic data
          drivers                       List ASIO drivers
        """);
}

static int CmdNew(string[] a)
{
    if (a.Length != 3) { Usage(); return 1; }
    var p = Project.Create(a[1], a[2]);
    Console.WriteLine($"Created {p.ProjectFile}");
    return 0;
}

static int CmdInfo(string[] a)
{
    if (a.Length != 2) { Usage(); return 1; }
    var p = Project.Load(a[1]);
    Console.WriteLine($"{p.Name}  ({p.SampleRate} Hz, {p.DurationSec}s)");
    foreach (var t in p.Takes)
        Console.WriteLine(
            $"  #{t.Index} {t.Label,-16} audio={Path.GetFileName(t.AudioPath ?? "-"),-14} " +
            $"video={Path.GetFileName(t.VideoPath ?? "-"),-14} " +
            $"tone={(t.ToneInVideoSec?.ToString("0.000") ?? "-")}s " +
            $"start={(t.VideoStartInTimelineSec?.ToString("0.000") ?? "-")}s");
    return 0;
}

static int CmdDetect(string[] a)
{
    if (a.Length < 2) { Usage(); return 1; }
    int sr = 48000;
    int i = Array.IndexOf(a, "--sr");
    if (i >= 0)
    {
        if (i != 2 || a.Length != 4 || !int.TryParse(a[3], out sr) || sr <= 0)
        {
            Console.Error.WriteLine("Usage: detect <video> [--sr positive-sample-rate]");
            return 1;
        }
    }
    else if (a.Length != 2) { Usage(); return 1; }
    var settings = new SyncSettings();
    var mono = Ffmpeg.ExtractMono(a[1], Path.GetTempPath(), sr, Console.WriteLine);
    var r = SyncDetector.Detect(mono, sr, settings);
    Console.WriteLine(r.Found
        ? $"tone at {r.ToneTimeSec:0.0000}s (confidence {r.Confidence:0.000})"
        : "tone not found");
    return r.Found ? 0 : 2;
}

static int CmdSync(string[] a)
{
    if (a.Length != 2) { Usage(); return 1; }
    var p = Project.Load(a[1]);
    var camAudios = new Dictionary<Guid, float[]>();

    foreach (var t in p.Takes.Where(x => x.HasVideo))
    {
        var mono = Ffmpeg.ExtractMono(t.VideoPath!, p.CacheFolder, p.SampleRate, Console.WriteLine);
        camAudios[t.Id] = mono;
        var r = SyncDetector.Detect(mono, p.SampleRate, p.Sync);
        if (!r.Found) { Console.WriteLine($"  #{t.Index}: tone NOT found"); continue; }
        t.ToneInVideoSec = r.ToneTimeSec;
        t.ToneConfidence = r.Confidence;
        Console.WriteLine($"  #{t.Index}: tone {r.ToneTimeSec:0.000}s  conf {r.Confidence:0.00}");
    }

    p.Drift = new DriftCalibration();
    var calibTake = p.Takes
        .Where(t => t.HasVideo && t.HasAudio && !t.UsePhoneAudio && t.ToneInVideoSec.HasValue && camAudios.ContainsKey(t.Id))
        .OrderByDescending(GetAudioDuration)
        .FirstOrDefault();

    if (calibTake != null)
    {
        Console.WriteLine($"Calibrating drift from take #{calibTake.Index}...");
        var comp = WavIO.ReadMono(calibTake.AudioPath!, p.SampleRate);
        var drift = DriftEstimator.Calibrate(p, camAudios[calibTake.Id], comp, Console.WriteLine);
        if (drift.Valid)
        {
            p.Drift.Speed = drift.Speed;
            p.Drift.Confidence = drift.Confidence;
            p.Drift.SourceTakeId = calibTake.Id;
            Console.WriteLine($"  speed={drift.Speed:F8} ({(drift.Speed - 1) * 1e6:F1} ppm), conf={drift.Confidence:F2}");
        }
        else
        {
            Console.WriteLine($"  drift calibration failed: {drift.Reason}  (using speed=1.0)");
        }
    }

    double s = p.Drift.Speed;
    double T_tone = -p.PreRollSec + p.Sync.ToneOffsetInPreRollSec;
    double lat = p.Sync.LatencyCompensationMs / 1000.0;

    foreach (var t in p.Takes.Where(x => x.ToneInVideoSec.HasValue))
    {
        t.VideoStartInTimelineSec = T_tone - s * t.ToneInVideoSec!.Value + lat;
        Console.WriteLine($"  #{t.Index}: videoStart {t.VideoStartInTimelineSec:0.000}s");
    }

    p.Save();
    return 0;
}

static double GetAudioDuration(Take t)
{
    if (!t.HasAudio) return 0;
    try
    {
        using var reader = new NAudio.Wave.WaveFileReader(t.AudioPath!);
        return reader.TotalTime.TotalSeconds;
    }
    catch { return 0; }
}

static int CmdExport(string[] a)
{
    if (a.Length < 2 || a.Length > 3) { Usage(); return 1; }
    var p = Project.Load(a[1]);
    string? outPath = a.Length > 2 ? a[2] : null;
    return Exporter.Export(p, outPath, Console.WriteLine);
}

static int CmdDrivers()
{
    foreach (var d in DuplexAudioEngine.GetDrivers()) Console.WriteLine(d);
    return 0;
}

static int CmdSelfTest()
{
    const int sr = 48000;
    var settings = new SyncSettings();
    var rng = new Random(1234);
    int failures = 0;

    Console.WriteLine("Sync detector self-test");
    Console.WriteLine("  offset(s)   snr(dB)   detected(s)   error(ms)   conf");
    Console.WriteLine("  -------------------------------------------------------");

    foreach (double offset in new[] { 0.5, 3.14159, 12.0, 47.25 })
    foreach (double snrDb in new[] { 30.0, 10.0, 0.0 })
    {
        int len = 60 * sr;
        int at = (int)(offset * sr);
        var tone = SyncTone.Render(sr, settings);
        var signal = new float[len];
        double noiseAmp = Math.Pow(10, -snrDb / 20.0) * 0.5;
        for (int i = 0; i < len; i++) signal[i] = (float)((rng.NextDouble() * 2 - 1) * noiseAmp);
        for (int i = 0; i < len; i++)
        {
            double t = (double)i / sr;
            signal[i] += (float)(0.15 * Math.Sin(2 * Math.PI * 220 * t)
                               + 0.10 * Math.Sin(2 * Math.PI * 330 * t)
                               + 0.08 * Math.Sin(2 * Math.PI * 440 * t));
        }
        for (int i = 0; i < tone.Length && at + i < len; i++) signal[at + i] += tone[i] * 0.5f;

        var r = SyncDetector.Detect(signal, sr, settings);
        double errMs = r.Found ? (r.ToneTimeSec - offset) * 1000.0 : double.NaN;
        bool ok = r.Found && Math.Abs(errMs) < 2.0;
        if (!ok) failures++;
        Console.WriteLine($"  {offset,8:0.000}   {snrDb,7:0.0}   {r.ToneTimeSec,10:0.0000}   {errMs,9:0.00}   {r.Confidence:0.00}  {(ok ? "OK" : "FAIL")}");
    }

    Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} failure(s).");
    return failures == 0 ? 0 : 1;
}

