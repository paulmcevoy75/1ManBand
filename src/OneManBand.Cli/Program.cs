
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

    failures += RecordingSelfTest();
    failures += ReminderSelfTest();
    Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} failure(s).");
    return failures == 0 ? 0 : 1;
}

// Records with a pretend interface: takes must not overwrite each other, and a failed start must be retryable.
static int RecordingSelfTest()
{
    string folder = Path.Combine(Path.GetTempPath(), "1manband-" + Guid.NewGuid().ToString("N"));
    int failures = 0;
    void Check(string name, bool ok) { if (!ok) failures++; Console.WriteLine($"  {name,-52} {(ok ? "OK" : "FAIL")}"); }
    Console.WriteLine("\nRecording self-test");
    try
    {
        var p = Project.Create(folder, "test");
        p.DurationSec = 2; p.PreRollSec = 1;
        var first = new Take { Index = 1 }; var second = new Take { Index = 2 };
        p.Takes.Add(first); p.Takes.Add(second);
        var engine = new FakeEngine { Fail = true };
        using var session = new RecordingSession(p, engine);
        try { session.Start("fake", first, true); Check("failed start is reported", false); }
        catch (InvalidOperationException) { Check("failed start is reported", !first.HasAudio && !session.IsRecording); }
        engine.Fail = false;
        session.Start("fake", first, true); engine.Feed(0.25f, 2); session.Stop();
        session.Start("fake", second, true); engine.Feed(0.5f, 2); session.Stop();
        Check("takes keep their numbers", first.Index == 1 && second.Index == 2);
        Check("takes use separate files", first.AudioPath != second.AudioPath);
        var a = WavIO.ReadMono(first.AudioPath!, p.SampleRate);
        var b = WavIO.ReadMono(second.AudioPath!, p.SampleRate);
        Check("pre-roll is left out of the recording", a.Length == p.SampleRate && b.Length == p.SampleRate);
        Check("each take keeps its own sound", a.All(x => x == 0.25f) && b.All(x => x == 0.5f));
        var mix = engine.Mix!;
        int songStart = (int)(-mix.StartSample + 1000) * mix.Channels;
        Check("earlier take is played back during an overdub", Math.Abs(mix.Data[songStart] - 0.25f) < 1e-6);
    }
    finally { try { Directory.Delete(folder, true); } catch { } }
    return failures;
}

// Checks the update check against pretend GitHub answers, and when the tip card may appear.
static int ReminderSelfTest()
{
    string folder = Path.Combine(Path.GetTempPath(), "1manband-" + Guid.NewGuid().ToString("N"));
    int failures = 0;
    void Check(string name, bool ok) { if (!ok) failures++; Console.WriteLine($"  {name,-52} {(ok ? "OK" : "FAIL")}"); }
    var day = new DateTime(2026, 1, 1, 12, 0, 0);
    const string page = "https://github.com/paulmcevoy75/1ManBand/releases";
    Console.WriteLine("\nUpdate check and tip card self-test");
    try
    {
        NewVersion? Ask(FakeGitHub github, AppSettings? s = null, DateTime? when = null) =>
            UpdateCheck.RunAsync(s ?? AppSettings.Load(Path.Combine(folder, Guid.NewGuid().ToString("N"))), when ?? day, "0.9.0", github).Result;
        FakeGitHub Release(string tag, string url = page + "/tag/x") => new() { Body = $$"""{"tag_name":"{{tag}}","html_url":"{{url}}"}""" };

        Check("0.10.0 is newer than 0.9.0", Ask(Release("v0.10.0")) == new NewVersion("0.10.0", page + "/tag/x"));
        Check("same or older version is ignored", Ask(Release("v0.9.0")) == null && Ask(Release("0.8.9")) == null && Ask(Release("0.9")) == null);
        Check("odd version names are ignored", Ask(Release("v1.0-fixes")) == null && Ask(Release("latest")) == null);
        Check("a link to another site is not used", Ask(Release("v1.0.0", "https://example.com/x"))?.Url == page);
        Check("no release, bad answer or offline stays quiet", Ask(new() { Status = System.Net.HttpStatusCode.NotFound }) == null
            && Ask(new() { Body = "<html>" }) == null && Ask(new() { Offline = true }) == null);
        var settings = AppSettings.Load(folder);
        var once = Release("v1.0.0");
        Ask(once, settings); var again = Ask(once, AppSettings.Load(folder), day.AddHours(23));
        Check("asks once a day but remembers the answer", once.Calls == 1 && again != null);
        Ask(once, settings, day.AddHours(25));
        Check("asks again the next day", once.Calls == 2);
        settings.CheckForUpdates = false;
        Check("switched off means no request", Ask(once, settings, day.AddDays(9)) == null && once.Calls == 2);

        var tip = AppSettings.Load(Path.Combine(folder, "tip"));
        for (int i = 0; i < 4; i++) { TipReminder.CountUse(tip, day.AddDays(i)); TipReminder.CountUse(tip, day.AddDays(i).AddHours(1)); }
        bool early = TipReminder.ShouldShow(tip, day.AddDays(4));
        TipReminder.CountUse(tip, day.AddDays(9));
        Check("tip card waits for 5 different days", !early && TipReminder.ShouldShow(tip, day.AddDays(9)));
        TipReminder.MaybeLater(tip, day);
        Check("maybe later waits 2 months", !TipReminder.ShouldShow(tip, day.AddDays(55)) && TipReminder.ShouldShow(tip, day.AddDays(60)));
        TipReminder.NeverAgain(tip);
        Check("don't ask again is remembered", !TipReminder.ShouldShow(AppSettings.Load(Path.Combine(folder, "tip")), day.AddYears(5)));
        File.WriteAllText(Path.Combine(folder, "settings.json"), "{broken");
        Check("a damaged settings file is replaced", AppSettings.Load(folder).CheckForUpdates);
    }
    finally { try { Directory.Delete(folder, true); } catch { } }
    return failures;
}

sealed class FakeGitHub : HttpMessageHandler
{
    public string Body = "";
    public System.Net.HttpStatusCode Status = System.Net.HttpStatusCode.OK;
    public bool Offline;
    public int Calls;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls++;
        if (Offline) throw new HttpRequestException("offline");
        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body) });
    }
    protected override void Dispose(bool disposing) { }
}

sealed class FakeEngine : IAudioEngine
{
    public bool Fail;
    public MonitorMix? Mix;
    private int _channels;
    public Action<float[], int, long>? Captured { get; set; }
    public void Start(string driverName, MonitorMix mix, int recordChannels, int outputChannels)
    {
        if (Fail) throw new InvalidOperationException("no interface");
        Mix = mix; _channels = recordChannels;
    }
    public void Feed(float value, double seconds)
    {
        const int frames = 441;
        var buffer = new float[frames * _channels];
        Array.Fill(buffer, value);
        long pos = Mix!.StartSample, end = pos + (long)(seconds * Mix.SampleRate);
        for (; pos < end; pos += frames) Captured?.Invoke(buffer, (int)Math.Min(frames, end - pos), pos);
    }
    public void Stop() { }
    public void Dispose() { }
}
