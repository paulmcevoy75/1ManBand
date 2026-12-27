using System.Runtime.InteropServices;

namespace OneManBand.Mac;

// The small part of the PortAudio C library this app needs. On a Mac it drives Core Audio.
internal static unsafe partial class PortAudio
{
    private const string Lib = "portaudio";
    public const int NoError = 0;
    public const int NoDevice = -1;

    [StructLayout(LayoutKind.Sequential)]
    public struct StreamParameters
    {
        public int Device;
        public int ChannelCount;
        public CULong SampleFormat;
        public double SuggestedLatency;
        public nint HostApiSpecific;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        public int StructVersion;
        public nint Name;
        public int HostApi;
        public int MaxInputChannels, MaxOutputChannels;
        public double LowInputLatency, LowOutputLatency, HighInputLatency, HighOutputLatency;
        public double DefaultSampleRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HostApiInfo
    {
        public int StructVersion;
        public int Type;
        public nint Name;
        public int DeviceCount, DefaultInputDevice, DefaultOutputDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct StreamInfo
    {
        public int StructVersion;
        public double InputLatency, OutputLatency, SampleRate;
    }

    public static readonly CULong Float32 = new(1);

    [LibraryImport(Lib)] public static partial int Pa_Initialize();
    [LibraryImport(Lib)] public static partial int Pa_Terminate();
    [LibraryImport(Lib)] public static partial int Pa_GetDefaultInputDevice();
    [LibraryImport(Lib)] public static partial int Pa_GetDefaultOutputDevice();
    [LibraryImport(Lib)] private static partial int Pa_GetDeviceCount();
    [LibraryImport(Lib)] private static partial DeviceInfo* Pa_GetDeviceInfo(int device);
    [LibraryImport(Lib)] private static partial HostApiInfo* Pa_GetHostApiInfo(int api);
    [LibraryImport(Lib)] private static partial nint Pa_GetErrorText(int error);
    [LibraryImport(Lib)] public static partial int Pa_OpenStream(out nint stream, in StreamParameters input, in StreamParameters output,
        double sampleRate, CULong framesPerBuffer, CULong flags,
        delegate* unmanaged[Cdecl]<float*, float*, CULong, nint, CULong, nint, int> callback, nint userData);
    [LibraryImport(Lib)] public static partial int Pa_StartStream(nint stream);
    [LibraryImport(Lib)] public static partial int Pa_StopStream(nint stream);
    [LibraryImport(Lib)] public static partial int Pa_CloseStream(nint stream);
    [LibraryImport(Lib)] public static partial StreamInfo* Pa_GetStreamInfo(nint stream);

    public static void Check(int error, string action)
    {
        if (error < NoError)
            throw new InvalidOperationException($"{action}: {Marshal.PtrToStringUTF8(Pa_GetErrorText(error))}");
    }

    public static AudioDevice[] Devices()
    {
        var list = new List<AudioDevice>();
        for (int i = 0; i < Pa_GetDeviceCount(); i++)
        {
            var info = Pa_GetDeviceInfo(i);
            if (info == null) continue;
            string name = Marshal.PtrToStringUTF8(info->Name) ?? $"Device {i}";
            // Windows lists each device once per audio system; a Mac only has Core Audio.
            if (!OperatingSystem.IsMacOS())
                name += $" ({Marshal.PtrToStringUTF8(Pa_GetHostApiInfo(info->HostApi)->Name)})";
            list.Add(new AudioDevice(i, name, info->MaxInputChannels, info->MaxOutputChannels, info->LowInputLatency, info->LowOutputLatency));
        }
        return list.ToArray();
    }
}

public sealed record AudioDevice(int Index, string Name, int Inputs, int Outputs, double InputLatency, double OutputLatency)
{
    public override string ToString() => Name;
}
