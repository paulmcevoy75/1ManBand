
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OneManBand.Core;

public sealed class SyncSettings
{
    public double ToneStartHz { get; set; } = 1000;
    public double ToneEndHz { get; set; } = 1600;
    public double ToneDurationSec { get; set; } = 0.090;
    public double ToneLevelDb { get; set; } = -6;
    public int ToneChannel { get; set; } = 2;
    public double LatencyCompensationMs { get; set; } = 0;
    public double ToneOffsetInPreRollSec { get; set; } = 0.25;
}

public sealed class ExportSettings
{
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public int Fps { get; set; } = 30;
    public int Crf { get; set; } = 18;
    public int AudioBitrateKbps { get; set; } = 320;
    public string OutputFileName { get; set; } = "export.mp4";
}

public sealed class Take
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int Index { get; set; }
    public string Label { get; set; } = "";
    public string? RecordedAudioPath { get; set; }
    public string? ProcessedAudioPath { get; set; }
    public string? PhoneAudioPath { get; set; }
    public bool UsePhoneAudio { get; set; }
    public string? VideoPath { get; set; }
    public bool UseProcessedAudio { get; set; }
    public double GainDb { get; set; } = 0;
    public bool Muted { get; set; }
    public double? VideoStartInTimelineSec { get; set; }
    public double? ToneInVideoSec { get; set; }
    public double? ToneConfidence { get; set; }

    [JsonIgnore]
    public string? AudioPath =>
        UsePhoneAudio && !string.IsNullOrWhiteSpace(PhoneAudioPath) && File.Exists(PhoneAudioPath)
            ? PhoneAudioPath
            : UseProcessedAudio && !string.IsNullOrWhiteSpace(ProcessedAudioPath) && File.Exists(ProcessedAudioPath)
                ? ProcessedAudioPath
                : RecordedAudioPath;

    public bool HasAudio => !string.IsNullOrWhiteSpace(AudioPath) && File.Exists(AudioPath);
    public bool HasVideo => !string.IsNullOrWhiteSpace(VideoPath) && File.Exists(VideoPath);

    [JsonIgnore]
    public string StatusText => HasAudio && HasVideo ? (UsePhoneAudio ? "Phone audio and video" : "Interface audio and video") : HasAudio ? "Audio ready · add camera video" : HasVideo ? "Video attached · no audio" : "Not recorded";
}

public sealed class DriftCalibration
{
    public Guid? SourceTakeId { get; set; }
    public double Speed { get; set; } = 1.0;
    public double Confidence { get; set; }
    public bool Valid => SourceTakeId.HasValue && Math.Abs(Speed - 1.0) < 0.01;
}

public sealed class Project
{
    public string Name { get; set; } = "Untitled";
    public string Folder { get; set; } = "";
    public int SampleRate { get; set; } = 48000;
    public int OutputChannels { get; set; } = 4;
    public int RecordChannels { get; set; } = 2;
    public double DurationSec { get; set; } = 180;
    public double PreRollSec { get; set; } = 4;
    public double Bpm { get; set; } = 120;
    public int BeatsPerBar { get; set; } = 4;
    public SyncSettings Sync { get; set; } = new();
    public ExportSettings Export { get; set; } = new();
    public DriftCalibration Drift { get; set; } = new();
    public List<Take> Takes { get; set; } = new();

    [JsonIgnore] public string ProjectFile => Path.Combine(Folder, "project.json");
    [JsonIgnore] public string AudioFolder => Dir("audio");
    [JsonIgnore] public string VideoFolder => Dir("video");
    [JsonIgnore] public string CacheFolder => Dir("cache");

    private string Dir(string sub)
    {
        var d = Path.Combine(Folder, sub);
        Directory.CreateDirectory(d);
        return d;
    }

    // Never returns a file that already exists, so one take cannot overwrite another.
    public string NextAudioPath(int index)
    {
        string path = Path.Combine(AudioFolder, $"take{index:00}.wav");
        for (int n = 2; File.Exists(path); n++)
            path = Path.Combine(AudioFolder, $"take{index:00}-{n}.wav");
        return path;
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(ProjectFile, JsonSerializer.Serialize(this, JsonOpts));
    }

    public static Project Load(string path)
    {
        var p = JsonSerializer.Deserialize<Project>(File.ReadAllText(path), JsonOpts)
                ?? throw new InvalidDataException("Could not parse project");
        if (string.IsNullOrEmpty(p.Folder))
            p.Folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        return p;
    }

    public static Project Create(string folder, string name)
    {
        Directory.CreateDirectory(folder);
        var p = new Project { Name = name, Folder = Path.GetFullPath(folder) };
        p.Save();
        return p;
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}
