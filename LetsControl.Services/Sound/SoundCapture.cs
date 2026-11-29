using System.Runtime.InteropServices;
using NLog;

namespace LetsControl.Services.Sound;

public sealed unsafe partial class SoundCapture : IDisposable
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    // Interfaces Windows Hands Out By Number
    private static readonly Guid s_enumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid s_enumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid s_audioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid s_captureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");

    // What Plays On The Speakers, Read Every 10 Milliseconds
    private const uint Loopback = 0x20000;
    private const uint Silent = 0x2;
    private const long BufferLength = 1_000_000;
    private const int Every = 10;

    private readonly Action<float[], int> _heard;
    private readonly Thread _thread;
    private volatile bool _running = true;

    public SoundCapture(Action<float[], int> heard)
    {
        _heard = heard;
        _thread = new Thread(Listen) { IsBackground = true, Name = "Sound Capture" };
        _thread.Start();
    }

    private void Listen()
    {
        nint enumerator = 0;
        nint device = 0;
        nint client = 0;
        nint capture = 0;
        nint format = 0;
        try
        {
            _ = CoInitializeEx(0, 0);
            var enumeratorClass = s_enumeratorClass;
            var enumeratorId = s_enumerator;
            Check(
                CoCreateInstance(&enumeratorClass, 0, 1, &enumeratorId, &enumerator),
                "Enumerator"
            );

            // The Default Speakers, Whatever Plays There
            Check(
                ((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)Method(enumerator, 4))(
                    enumerator,
                    0,
                    0,
                    &device
                ),
                "Speakers"
            );
            var clientId = s_audioClient;
            Check(
                (
                    (delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)Method(
                        device,
                        3
                    )
                )(device, &clientId, 1, 0, &client),
                "Audio Client"
            );
            Check(
                ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(client, 8))(
                    client,
                    &format
                ),
                "Mix Format"
            );
            var wave = (WaveFormat*)format;
            if (wave->BitsPerSample != 32)
            {
                // Windows Mixes In Floats, Anything Else Is Left Alone
                s_logger.Warn($"Shared No Sound, {wave->BitsPerSample} Bit Mix");
                return;
            }

            Check(
                (
                    (delegate* unmanaged[Stdcall]<
                        nint,
                        int,
                        uint,
                        long,
                        long,
                        nint,
                        nint,
                        int>)Method(client, 3)
                )(client, 0, Loopback, BufferLength, 0, format, 0),
                "Initialize"
            );
            var captureId = s_captureClient;
            Check(
                ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Method(client, 14))(
                    client,
                    &captureId,
                    &capture
                ),
                "Capture Client"
            );
            Check(((delegate* unmanaged[Stdcall]<nint, int>)Method(client, 10))(client), "Start");
            s_logger.Info(
                $"Started Sharing Sound At {wave->SamplesPerSecond} Hz, {wave->Channels} Channels"
            );
            Read(capture, wave->Channels, (int)wave->SamplesPerSecond);
            _ = ((delegate* unmanaged[Stdcall]<nint, int>)Method(client, 11))(client);
        }
        catch (COMException exception)
        {
            // Without Speakers Or Sound There Is Simply Nothing To Share
            s_logger.Warn($"Shared No Sound, {exception.Message}");
        }
        finally
        {
            Marshal.FreeCoTaskMem(format);
            Release(capture);
            Release(client);
            Release(device);
            Release(enumerator);
            s_logger.Info("Stopped Sharing Sound");
        }
    }

    private void Read(nint capture, int channels, int rate)
    {
        // Stereo Out, Its First Two Channels, Silence As Zeros
        while (_running)
        {
            Thread.Sleep(Every);
            uint frames;
            while (
                _running
                && ((delegate* unmanaged[Stdcall]<nint, uint*, int>)Method(capture, 5))(
                    capture,
                    &frames
                ) >= 0
                && frames > 0
            )
            {
                byte* data;
                uint flags;
                if (
                    (
                        (delegate* unmanaged[Stdcall]<
                            nint,
                            byte**,
                            uint*,
                            uint*,
                            ulong*,
                            ulong*,
                            int>)Method(capture, 3)
                    )(capture, &data, &frames, &flags, null, null) < 0
                )
                {
                    break;
                }

                var samples = new float[frames * 2];
                if ((flags & Silent) == 0)
                {
                    var source = (float*)data;
                    for (var frame = 0; frame < frames; frame++)
                    {
                        samples[frame * 2] = source[frame * channels];
                        samples[frame * 2 + 1] = source[frame * channels + (channels > 1 ? 1 : 0)];
                    }
                }

                _ = ((delegate* unmanaged[Stdcall]<nint, uint, int>)Method(capture, 4))(
                    capture,
                    frames
                );
                _heard(samples, rate);
            }
        }
    }

    private static nint Method(nint instance, int slot)
    {
        return (*(nint**)instance)[slot];
    }

    private static void Release(nint instance)
    {
        if (instance != 0)
        {
            _ = Marshal.Release(instance);
        }
    }

    private static void Check(int result, string step)
    {
        if (result < 0)
        {
            throw new COMException($"Failed At {step}", result);
        }
    }

    public void Dispose()
    {
        _running = false;
        _thread.Join();
        GC.SuppressFinalize(this);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag;
        public ushort Channels;
        public uint SamplesPerSecond;
        public uint BytesPerSecond;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint model);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        Guid* classId,
        nint outer,
        uint context,
        Guid* interfaceId,
        nint* created
    );
}
