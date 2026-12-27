
using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Wave.Asio;

namespace OneManBand.Core;

public sealed class DuplexAudioEngine : IAudioEngine
{
    private AsioOut? _asio;
    private MonitorMix? _mix;
    private long _position;
    private float[] _inBuf = Array.Empty<float>();
    private float[] _outBuf = Array.Empty<float>();
    private float[] _chanTmp = Array.Empty<float>();
    private int _recordChannels = 2;
    private int _outputChannels = 2;

    public Action<float[], int, long>? Captured { get; set; }
    public long Position => Interlocked.Read(ref _position);
    public int SampleRate { get; private set; }
    public bool IsRunning => _asio != null;

    public static string[] GetDrivers() => AsioOut.GetDriverNames();

    public static (int Inputs, int Outputs) GetDriverChannelCounts(string driverName)
    {
        using var probe = new AsioOut(driverName);
        return (probe.DriverInputChannelCount, probe.DriverOutputChannelCount);
    }

    public void Start(string driverName, MonitorMix mix, int recordChannels, int outputChannels)
    {
        if (_asio != null) throw new InvalidOperationException("Already running");

        _mix = mix;
        _recordChannels = Math.Max(1, recordChannels);
        _outputChannels = Math.Max(2, outputChannels);
        _position = mix.StartSample;

        _asio = new AsioOut(driverName);
        try
        {
            if (_recordChannels > _asio.DriverInputChannelCount)
                throw new InvalidOperationException($"The selected interface has {_asio.DriverInputChannelCount} input channel(s), but {_recordChannels} were requested.");
            if (_outputChannels > _asio.DriverOutputChannelCount)
                throw new InvalidOperationException($"The selected interface has {_asio.DriverOutputChannelCount} output channel(s), but {_outputChannels} were requested.");
            SampleRate = mix.SampleRate;
            // NAudio only creates output buffers when it has a playback source, so pass
            // a silent one with the right channel count and sample rate. The real mix is
            // written straight into those buffers in OnAudioAvailable.
            var outputFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, _outputChannels);
            _asio.InitRecordAndPlayback(new SilenceProvider(outputFormat), _recordChannels, SampleRate);
            _asio.AudioAvailable += OnAudioAvailable;
            _asio.Play();
        }
        catch
        {
            _asio.Dispose();
            _asio = null;
            throw;
        }
    }

    public void Stop()
    {
        if (_asio == null) return;
        _asio.AudioAvailable -= OnAudioAvailable;
        _asio.Stop();
        _asio.Dispose();
        _asio = null;
    }

    private void OnAudioAvailable(object? sender, AsioAudioAvailableEventArgs e)
    {
        int frames = e.SamplesPerBuffer;
        int inCount = frames * _recordChannels;
        int outputBufferChannels = e.OutputBuffers.Length;
        int outCount = frames * outputBufferChannels;
        if (_inBuf.Length < inCount) _inBuf = new float[inCount];
        if (_outBuf.Length < outCount) _outBuf = new float[outCount];
        if (_chanTmp.Length < frames) _chanTmp = new float[frames];

        e.GetAsInterleavedSamples(_inBuf);

        long pos = Interlocked.Read(ref _position);
        Captured?.Invoke(_inBuf, frames, pos);

        var mix = _mix!;
        int channelsInMix = mix.Channels;
        Array.Clear(_outBuf, 0, outCount);
        for (int i = 0; i < frames; i++)
        {
            long mi = pos + i - mix.StartSample;
            if (mi < 0 || mi >= mix.Length) continue;
            long src = mi * channelsInMix;
            int dst = i * outputBufferChannels;
            int copyChannels = Math.Min(channelsInMix, Math.Min(_outputChannels, outputBufferChannels));
            for (int c = 0; c < copyChannels; c++) _outBuf[dst + c] = mix.Data[src + c];
        }
        Interlocked.Add(ref _position, frames);

        // Write every physical output buffer; channels beyond the configured mix stay silent.
        for (int c = 0; c < outputBufferChannels; c++)
        {
            for (int i = 0; i < frames; i++) _chanTmp[i] = _outBuf[i * outputBufferChannels + c];
            Marshal.Copy(_chanTmp, 0, e.OutputBuffers[c], frames);
        }
        e.WrittenToOutputBuffers = true;
    }

    public void Dispose() => Stop();
}

