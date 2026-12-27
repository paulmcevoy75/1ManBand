
using NAudio.Wave;

namespace OneManBand.Core;

public sealed class RecordingSession : IDisposable
{
    private readonly Project _project;
    private readonly IAudioEngine _engine;
    private WaveFileWriter? _writer;
    private Take? _current;

    public string? LastAudioPath { get; private set; }
    public bool IsRecording { get; private set; }
    public event Action<string>? Log;

    public RecordingSession(Project project, IAudioEngine? engine = null)
    {
        _project = project;
        _engine = engine ?? new DuplexAudioEngine();
    }

    public void Start(string driverName, Take newTake, bool metronome)
    {
        if (IsRecording) throw new InvalidOperationException("Already recording");
        // The take is usually already in the project's list, so number it by its place there.
        int place = _project.Takes.FindIndex(t => t.Id == newTake.Id);
        newTake.Index = place >= 0 ? place + 1 : _project.Takes.Count + 1;
        if (string.IsNullOrWhiteSpace(newTake.Label)) newTake.Label = $"Take {newTake.Index}";

        var mix = MonitorMix.Build(_project, exclude: null, metronome, includeTone: true);
        string path = _project.NextAudioPath(newTake.Index);
        _writer = new WaveFileWriter(path,
            WaveFormat.CreateIeeeFloatWaveFormat(_project.SampleRate, _project.RecordChannels));
        try
        {
            _engine.Captured = OnCaptured;
            _engine.Start(driverName, mix, _project.RecordChannels, _project.OutputChannels);
        }
        catch
        {
            // Let go of the unused file so the same take can be tried again.
            _engine.Captured = null;
            _writer.Dispose();
            _writer = null;
            File.Delete(path);
            throw;
        }
        _current = newTake;
        newTake.RecordedAudioPath = path;
        LastAudioPath = path;
        IsRecording = true;
        Log?.Invoke($"Recording '{newTake.Label}' to {Path.GetFileName(path)}");
    }

    private void OnCaptured(float[] interleaved, int frames, long timelineSample)
    {
        if (_writer == null) return;
        int ch = _project.RecordChannels;

        int startFrame = 0;
        if (timelineSample < 0) startFrame = (int)Math.Min(frames, -timelineSample);
        if (startFrame >= frames) return;

        int count = (frames - startFrame) * ch;
        var bytes = new byte[count * 4];
        Buffer.BlockCopy(interleaved, startFrame * ch * 4, bytes, 0, bytes.Length);
        _writer.Write(bytes, 0, bytes.Length);
    }

    public Take? Stop()
    {
        if (!IsRecording) return null;
        _engine.Stop();
        _engine.Captured = null;
        _writer?.Flush();
        _writer?.Dispose();
        _writer = null;
        IsRecording = false;

        if (_current != null)
        {
            if (!_project.Takes.Any(t => t.Id == _current.Id))
                _project.Takes.Add(_current);
            _project.Save();
            Log?.Invoke($"Take {_current.Index} complete.");
        }
        var r = _current;
        _current = null;
        return r;
    }

    public void Dispose() { Stop(); _engine.Dispose(); }
}
