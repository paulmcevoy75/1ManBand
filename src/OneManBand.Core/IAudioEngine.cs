namespace OneManBand.Core;

// Plays a monitor mix while capturing input. Windows uses ASIO; other platforms supply their own.
public interface IAudioEngine : IDisposable
{
    // Interleaved input samples, frame count, and the timeline position of the first frame.
    Action<float[], int, long>? Captured { get; set; }
    void Start(string driverName, MonitorMix mix, int recordChannels, int outputChannels);
    void Stop();
}
