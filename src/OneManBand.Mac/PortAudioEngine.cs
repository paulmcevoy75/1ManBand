using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OneManBand.Core;

namespace OneManBand.Mac;

// Records and plays at the same time. Input and output may be different devices,
// for example a USB microphone with the Mac's headphone socket.
public sealed unsafe class PortAudioEngine : IAudioEngine
{
    private nint _stream;
    private GCHandle _self;
    private MonitorMix? _mix;
    private float[] _input = [];
    private int _recordChannels, _outputChannels;
    private long _position;
    private volatile int _roundTripFrames;
    private volatile Exception? _error;

    public Action<float[], int, long>? Captured { get; set; }
    public AudioDevice? InputDevice { get; set; }
    public AudioDevice? OutputDevice { get; set; }
    public double RoundTripMs { get; private set; }

    // Set if recording broke down part-way, for example when the disk filled up.
    public Exception? Error => _error;

    // Where the song is right now, in seconds. Negative during the pre-roll.
    public double TimelineSeconds => _mix == null ? 0 : (double)Interlocked.Read(ref _position) / _mix.SampleRate;

    public PortAudioEngine() => PortAudio.Check(PortAudio.Pa_Initialize(), "Could not start the audio system");

    public (AudioDevice[] Devices, int DefaultInput, int DefaultOutput) ListDevices() =>
        (PortAudio.Devices(), PortAudio.Pa_GetDefaultInputDevice(), PortAudio.Pa_GetDefaultOutputDevice());

    public void Start(string driverName, MonitorMix mix, int recordChannels, int outputChannels)
    {
        if (_stream != 0) throw new InvalidOperationException("Already running");
        if (InputDevice == null || OutputDevice == null) throw new InvalidOperationException("Choose a microphone or interface, and where to listen.");
        if (recordChannels > InputDevice.Inputs)
            throw new InvalidOperationException($"{InputDevice.Name} has {InputDevice.Inputs} input channel(s), but {recordChannels} were requested.");
        if (outputChannels > OutputDevice.Outputs)
            throw new InvalidOperationException($"{OutputDevice.Name} has {OutputDevice.Outputs} output channel(s), but {outputChannels} were requested.");

        _mix = mix;
        _recordChannels = recordChannels;
        _outputChannels = outputChannels;
        _position = mix.StartSample;
        _error = null;
        _input = new float[8192 * recordChannels];
        _self = GCHandle.Alloc(this);
        try
        {
            var input = new PortAudio.StreamParameters { Device = InputDevice.Index, ChannelCount = recordChannels, SampleFormat = PortAudio.Float32, SuggestedLatency = InputDevice.InputLatency };
            var output = new PortAudio.StreamParameters { Device = OutputDevice.Index, ChannelCount = outputChannels, SampleFormat = PortAudio.Float32, SuggestedLatency = OutputDevice.OutputLatency };
            PortAudio.Check(PortAudio.Pa_OpenStream(out _stream, input, output, mix.SampleRate, new CULong(0), new CULong(0), &OnAudio, GCHandle.ToIntPtr(_self)),
                "Could not open the audio devices");
            var info = PortAudio.Pa_GetStreamInfo(_stream);
            double roundTrip = info == null ? 0 : info->InputLatency + info->OutputLatency;
            RoundTripMs = roundTrip * 1000;
            _roundTripFrames = (int)Math.Round(roundTrip * mix.SampleRate);
            PortAudio.Check(PortAudio.Pa_StartStream(_stream), "Could not start recording");
        }
        catch { Stop(); throw; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OnAudio(float* input, float* output, CULong frameCount, nint time, CULong flags, nint userData)
    {
        var engine = (PortAudioEngine)GCHandle.FromIntPtr(userData).Target!;
        int frames = (int)frameCount.Value;
        try { engine.Process(input, output, frames); }
        catch (Exception ex)
        {
            // An exception must never leave this method: it would take the whole app down.
            engine._error ??= ex;
            new Span<float>(output, frames * engine._outputChannels).Clear();
        }
        return 0;
    }

    private void Process(float* input, float* output, int frames)
    {
        long pos = _position;
        var mix = _mix!;
        var outBuffer = new Span<float>(output, frames * _outputChannels);
        outBuffer.Clear();
        int copy = Math.Min(mix.Channels, _outputChannels);
        for (int i = 0; i < frames; i++)
        {
            long m = pos + i - mix.StartSample;
            if (m < 0 || m >= mix.Length) continue;
            for (int c = 0; c < copy; c++) outBuffer[i * _outputChannels + c] = mix.Data[m * mix.Channels + c];
        }
        Interlocked.Add(ref _position, frames);

        int count = frames * _recordChannels;
        if (_input.Length < count) _input = new float[count];
        if (input == null) Array.Clear(_input, 0, count);
        else new Span<float>(input, count).CopyTo(_input);
        // The performer heard this moment of the song one round trip ago, so file the sound there.
        if (_error == null) Captured?.Invoke(_input, frames, pos - _roundTripFrames);
    }

    public void Stop()
    {
        if (_stream != 0)
        {
            PortAudio.Pa_StopStream(_stream);
            PortAudio.Pa_CloseStream(_stream);
            _stream = 0;
        }
        if (_self.IsAllocated) _self.Free();
    }

    private bool _disposed;
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        PortAudio.Pa_Terminate();
    }
}
