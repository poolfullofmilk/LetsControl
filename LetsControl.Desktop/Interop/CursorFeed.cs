using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LetsControl.Data.ViewModels;
using Microsoft.Web.WebView2.Core;
using NLog;

namespace LetsControl.Desktop.Interop;

public sealed unsafe partial class CursorFeed(Func<CoreWebView2?> browser, Dispatcher dispatcher)
    : IDisposable
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    // Read Every 4 Milliseconds, Sent Only When It Changed
    private const int Every = 4;
    private const uint Showing = 0x1;
    private const uint DrawNormal = 0x3;

    private readonly Lock _lock = new();
    private readonly HashSet<nint> _sent = [];

    // A Shape That Failed Is Tried Again After A Second
    private readonly Dictionary<nint, long> _failedAt = [];
    private Thread? _thread;
    private volatile bool _running;
    private ScreenBounds _screen;

    public void Run(ScreenBounds screen)
    {
        lock (_lock)
        {
            _screen = screen;
        }

        if (_thread is not null)
        {
            return;
        }

        // Its Own Thread, WPF Imaging Wants One Apartment
        _running = true;
        _thread = new Thread(Watch) { IsBackground = true, Name = "Cursor Feed" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        _thread?.Join();
        _thread = null;
        _sent.Clear();
        _failedAt.Clear();
    }

    private void Watch()
    {
        var last = "";
        while (_running)
        {
            Thread.Sleep(Every);
            try
            {
                var info = new CursorInfo { Size = sizeof(CursorInfo) };
                if (!GetCursorInfo(&info))
                {
                    continue;
                }

                ScreenBounds screen;
                lock (_lock)
                {
                    screen = _screen;
                }

                // Where On Their Screen, As A Share Of It
                var x = (info.X - screen.Left) / (double)Math.Max(1, screen.Width - 1);
                var y = (info.Y - screen.Top) / (double)Math.Max(1, screen.Height - 1);
                var shown =
                    (info.Flags & Showing) != 0
                    && info.Handle != 0
                    && x is >= 0 and <= 1
                    && y is >= 0 and <= 1;
                if (shown && !_sent.Contains(info.Handle) && IsDue(info.Handle))
                {
                    if (Shape(info.Handle) is { } shape)
                    {
                        _sent.Add(info.Handle);
                        _failedAt.Remove(info.Handle);
                        Post($"shape:{shape}");
                    }
                    else
                    {
                        _failedAt[info.Handle] = Environment.TickCount64;
                    }
                }

                // Off Their Screen, Where It Is Stays Here
                var now = shown
                    ? string.Create(
                        CultureInfo.InvariantCulture,
                        $$"""{"x":{{x:0.#####}},"y":{{y:0.#####}},"shape":"{{info.Handle}}","shown":true}"""
                    )
                    : """{"shown":false}""";
                if (now != last)
                {
                    last = now;
                    Post($"cursor:{now}");
                }
            }
            catch (Exception exception)
            {
                // A Cursor Never Read Is Never Worth Ending Sharing
                s_logger.Warn($"Failed To Read The Cursor, {exception.GetType().Name}");
                Thread.Sleep(1000);
            }
        }
    }

    private bool IsDue(nint cursor)
    {
        return !_failedAt.TryGetValue(cursor, out var failed)
            || Environment.TickCount64 - failed > 1000;
    }

    private void Post(string message)
    {
        dispatcher.BeginInvoke(() => browser()?.PostWebMessageAsString(message));
    }

    private static string? Shape(nint cursor)
    {
        // Drawn On Black And White, Alpha From The Difference
        if (!GetIconInfo(cursor, out var icon))
        {
            return null;
        }

        try
        {
            var bitmap = new BitmapHeader();
            var measured = icon.Color != 0 ? icon.Color : icon.Mask;
            if (GetObjectW(measured, sizeof(BitmapHeader), &bitmap) == 0)
            {
                return null;
            }

            var width = bitmap.Width;
            var height = icon.Color != 0 ? bitmap.Height : bitmap.Height / 2;
            if (width is <= 0 or > 256 || height is <= 0 or > 256)
            {
                return null;
            }

            if (
                Draw(cursor, width, height, 0x00) is not { } onBlack
                || Draw(cursor, width, height, 0xFF) is not { } onWhite
            )
            {
                return null;
            }

            var pixels = new byte[width * height * 4];
            for (var at = 0; at < pixels.Length; at += 4)
            {
                var difference = onWhite[at + 1] - onBlack[at + 1];
                if (difference < 0)
                {
                    // Inverting Pixels Show Black, Like Most Text Cursors
                    pixels[at + 3] = 255;
                    continue;
                }

                var alpha = 255 - difference;
                pixels[at + 3] = (byte)alpha;
                for (var channel = 0; channel < 3; channel++)
                {
                    pixels[at + channel] =
                        alpha == 0
                            ? (byte)0
                            : (byte)Math.Min(255, onBlack[at + channel] * 255 / alpha);
                }
            }

            var image = BitmapSource.Create(
                width,
                height,
                96,
                96,
                PixelFormats.Bgra32,
                null,
                pixels,
                width * 4
            );
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            var picture = Convert.ToBase64String(stream.ToArray());
            return string.Create(
                CultureInfo.InvariantCulture,
                $$"""{"id":"{{cursor}}","url":"data:image/png;base64,{{picture}}","x":{{icon.HotspotX}},"y":{{icon.HotspotY}},"width":{{width}},"height":{{height}}}"""
            );
        }
        finally
        {
            DeleteObject(icon.Mask);
            DeleteObject(icon.Color);
        }
    }

    private static byte[]? Draw(nint cursor, int width, int height, byte background)
    {
        var header = new BitmapInfo
        {
            Size = 40,
            Width = width,
            Height = -height,
            Planes = 1,
            BitCount = 32,
        };
        var context = CreateCompatibleDC(0);
        var section = CreateDIBSection(context, &header, 0, out var bits, 0, 0);
        try
        {
            // No Memory For The Drawing, No Shape This Time
            if (section == 0 || bits == 0)
            {
                return null;
            }

            var old = SelectObject(context, section);
            var span = new Span<byte>((void*)bits, width * height * 4);
            span.Fill(background);
            _ = DrawIconEx(context, 0, 0, cursor, width, height, 0, 0, DrawNormal);
            _ = GdiFlush();
            var copy = span.ToArray();
            SelectObject(context, old);
            return copy;
        }
        finally
        {
            DeleteObject(section);
            DeleteDC(context);
        }
    }

    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size;
        public uint Flags;
        public nint Handle;
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int HotspotX;
        public int HotspotY;
        public nint Mask;
        public nint Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ColorsUsed;
        public uint ColorsImportant;
        public uint Colors;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorInfo(CursorInfo* info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(nint icon, out IconInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DrawIconEx(
        nint context,
        int left,
        int top,
        nint icon,
        int width,
        int height,
        uint step,
        nint brush,
        uint flags
    );

    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static partial int GetObjectW(nint handle, int size, void* target);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint context);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(
        nint context,
        BitmapInfo* info,
        uint usage,
        out nint bits,
        nint section,
        uint offset
    );

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint context, nint item);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint item);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint context);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GdiFlush();
}
