using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using LetsControl.Data.ViewModels;
using NLog;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace LetsControl.Services.Picture;

public sealed unsafe partial class ScreenCapture : IDisposable
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    // Interfaces Windows Hands Out By Number
    private static readonly Guid s_dxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    private static readonly Guid s_texture = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid s_captureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid s_surfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
    private static readonly Guid s_itemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");

    private readonly Lock _lock = new();
    private readonly Func<int, int, nint> _take;
    private readonly Action _given;
    private readonly Action _failed;
    private readonly nint _device;
    private readonly nint _context;
    private nint _staging;
    private GpuConverter? _converter;
    private SizeInt32 _stagingSize;
    private readonly IDirect3DDevice _direct3D;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;

    // Held, A Collected Item Stops The Capture Silently
    private GraphicsCaptureItem? _item;
    private SizeInt32 _poolSize;
    private long _interval;
    private long _due;
    private int _failures;
    private bool _disposed;

    // Said Once Per Capture, Lost GPUs Fail Every Frame
    private bool _lost;
    private readonly bool _gpuConverts;

    // A Lost GPU That Simply Stops Sending Is Noticed Too
    private readonly Timer _watch;

    public ScreenCapture(Func<int, int, nint> take, Action given, Action failed)
    {
        _take = take;
        _given = given;
        _failed = failed;

        // The GPU, Else Windows' Software Renderer, Used Under The Lock
        var created = D3D11CreateDevice(
            0,
            1,
            0,
            0x20,
            null,
            0,
            7,
            out _device,
            out _,
            out _context
        );
        if (created < 0)
        {
            s_logger.Warn("Captured Without A GPU");
            created = D3D11CreateDevice(
                0,
                5,
                0,
                0x20,
                null,
                0,
                7,
                out _device,
                out _,
                out _context
            );
        }

        Check(created, "D3D11CreateDevice");
        Check(Marshal.QueryInterface(_device, in s_dxgiDevice, out var dxgi), "IDXGIDevice");
        try
        {
            Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable), "Direct3D");
            _direct3D = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
            Marshal.Release(inspectable);
        }
        finally
        {
            Marshal.Release(dxgi);
        }

        // The GPU Converts When It Can, Else The CPU
        try
        {
            _converter = new GpuConverter(_device, _context);
            _gpuConverts = true;
        }
        catch (COMException exception)
        {
            s_logger.Warn($"Converted On The CPU, {exception.Message}");
        }

        _watch = new Timer(_ => CheckDevice(), null, 2000, 2000);
    }

    public void Start(ScreenBounds screen, int framesPerSecond)
    {
        // One Device For The Window's Life, A Session Per Share
        StopCapture();
        var item = ItemFor(screen);
        var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            _direct3D,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            2,
            item.Size
        );
        GraphicsCaptureSession session;
        try
        {
            session = pool.CreateCaptureSession(item);
        }
        catch
        {
            pool.Dispose();
            throw;
        }

        // The Whole Monitor, No Pointer Drawn In, No Yellow Border
        session.IsCursorCaptureEnabled = false;
        try
        {
            session.IsBorderRequired = false;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or COMException)
        {
            // Older Builds Draw The Border, Sharing Still Works
            s_logger.Warn($"Kept The Capture Border, {exception.GetType().Name}");
        }

        // Every Refresh, Windows Rounds Longer Intervals Up To Whole Ones
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
        {
            session.MinUpdateInterval = TimeSpan.FromMilliseconds(1);
        }

        lock (_lock)
        {
            (_item, _pool, _session, _poolSize) = (item, pool, session, item.Size);
            (_interval, _due, _failures, _lost) = (
                Stopwatch.Frequency / framesPerSecond,
                0,
                0,
                false
            );

            // A Passing GPU Error Gave The CPU This Capture Only
            if (_gpuConverts && _converter is null)
            {
                try
                {
                    _converter = new GpuConverter(_device, _context);
                }
                catch (COMException exception)
                {
                    s_logger.Warn($"Converted On The CPU Again, {exception.Message}");
                }
            }

            _converter?.Forget();
        }

        // A Monitor Unplugged Ends This Capture
        item.Closed += OnItemClosed;
        pool.FrameArrived += OnFrameArrived;
        session.StartCapture();
        s_logger.Info($"Started Capturing {screen.Device} At {framesPerSecond} fps");
    }

    public void StopCapture()
    {
        GraphicsCaptureSession? session;
        Direct3D11CaptureFramePool? pool;
        GraphicsCaptureItem? item;
        lock (_lock)
        {
            (session, pool, item) = (_session, _pool, _item);
            (_session, _pool, _item) = (null, null, null);
        }

        // Outside The Lock, Closing Waits For A Frame In Flight
        pool?.FrameArrived -= OnFrameArrived;
        item?.Closed -= OnItemClosed;

        session?.Dispose();
        pool?.Dispose();
    }

    private static GraphicsCaptureItem ItemFor(ScreenBounds screen)
    {
        var monitor = MonitorFromPoint(
            new Point(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2),
            2
        );
        // The Factory's Interop Side Makes An Item For A Monitor
        var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        Check(
            Marshal.QueryInterface(factory.ThisPtr, in s_itemInterop, out var interop),
            "Item Interop"
        );
        nint created;
        try
        {
            var table = (void**)*(void**)interop;
            var itemId = s_captureItem;
            Check(
                ((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)table[4])(
                    interop,
                    monitor,
                    &itemId,
                    &created
                ),
                "Capture Item"
            );
        }
        finally
        {
            Marshal.Release(interop);
        }

        try
        {
            return GraphicsCaptureItem.FromAbi(created);
        }
        finally
        {
            Marshal.Release(created);
        }
    }

    private void OnItemClosed(GraphicsCaptureItem item, object _)
    {
        lock (_lock)
        {
            // Only The Monitor Being Captured Now
            if (item == _item)
            {
                Fail();
            }
        }
    }

    private void CheckDevice()
    {
        lock (_lock)
        {
            if (_disposed || _session is null || _lost)
            {
                return;
            }

            // Removed, Hung Or Reset, Even Without A Frame Failing
            var device = (void**)*(void**)_device;
            var reason = ((delegate* unmanaged[Stdcall]<nint, int>)device[39])(_device);
            if (reason < 0)
            {
                s_logger.Warn($"Lost The GPU, {reason:X8}");
                Fail();
            }
        }
    }

    private void Fail()
    {
        // Once Per Capture, A Restart Clears It
        if (!_lost)
        {
            _lost = true;
            _failed();
        }
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool pool, object _)
    {
        lock (_lock)
        {
            using var frame = pool.TryGetNextFrame();
            if (_disposed || _lost || frame is null || pool != _pool)
            {
                return;
            }

            try
            {
                Deliver(pool, frame);
                _failures = 0;
            }
            catch (Exception exception)
            {
                // A Lost Frame Never Stops The Next One, Thirty Do
                if (++_failures == 1)
                {
                    s_logger.Error(exception, "Failed To Read A Frame");
                }

                if (_failures == 30)
                {
                    Fail();
                }
            }
        }
    }

    private void Deliver(Direct3D11CaptureFramePool pool, Direct3D11CaptureFrame frame)
    {
        // A New Screen Size Gets A New Pool, Frame Dropped
        if (
            frame.ContentSize.Width != _poolSize.Width
            || frame.ContentSize.Height != _poolSize.Height
        )
        {
            _poolSize = frame.ContentSize;
            pool.Recreate(_direct3D, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
            _converter?.Forget();
            return;
        }

        // An Even Pace, A Quarter Frame Early Still Counts
        var now = Stopwatch.GetTimestamp();
        if (now < _due - _interval / 4)
        {
            return;
        }

        var width = _poolSize.Width & ~1;
        var height = _poolSize.Height & ~1;
        var target = _take(width, height);
        if (target == 0)
        {
            return;
        }

        // A Whole Frame Behind, The Pace Starts Again Now
        _due = (now - _due > _interval ? now : _due) + _interval;
        var texture = TextureOf(frame.Surface);
        try
        {
            if (_converter is not null)
            {
                try
                {
                    _converter.Convert(texture, width, height, (byte*)target);
                    _given();
                    return;
                }
                catch (COMException exception) when (IsDeviceLost(exception.HResult))
                {
                    // A Driver Reset Needs A New Device, Never The CPU
                    s_logger.Warn($"Lost The GPU, {exception.HResult:X8}");
                    Fail();
                    return;
                }
                catch (COMException exception)
                {
                    // This GPU Cannot Now, The CPU Takes Over This Capture
                    s_logger.Warn($"Converted On The CPU From Now, {exception.Message}");
                    _converter.Dispose();
                    _converter = null;
                }
            }

            EnsureStaging(_poolSize);
            var context = (void**)*(void**)_context;
            ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)context[47])(
                _context,
                _staging,
                texture
            );
            Mapped mapped;
            Check(
                (
                    (delegate* unmanaged[Stdcall]<nint, nint, uint, int, uint, Mapped*, int>)
                        context[14]
                )(_context, _staging, 0, 1, 0, &mapped),
                "Map"
            );
            try
            {
                Nv12.FromBgra(
                    (byte*)mapped.Data,
                    (int)mapped.RowPitch,
                    (byte*)target,
                    width,
                    height
                );
            }
            finally
            {
                ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)context[15])(
                    _context,
                    _staging,
                    0
                );
            }
        }
        finally
        {
            Marshal.Release(texture);
        }

        _given();
    }

    private static nint TextureOf(IDirect3DSurface surface)
    {
        // The Surface's Own Direct3D Texture Behind The WinRT Wrapper
        var unknown = ((IWinRTObject)surface).NativeObject.ThisPtr;
        Check(
            Marshal.QueryInterface(unknown, in s_surfaceAccess, out var access),
            "Surface Access"
        );
        try
        {
            var table = (void**)*(void**)access;
            nint texture;
            var guid = s_texture;
            Check(
                ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)table[3])(
                    access,
                    &guid,
                    &texture
                ),
                "Texture"
            );
            return texture;
        }
        finally
        {
            Marshal.Release(access);
        }
    }

    private void EnsureStaging(SizeInt32 size)
    {
        if (_staging != 0 && size.Width == _stagingSize.Width && size.Height == _stagingSize.Height)
        {
            return;
        }

        if (_staging != 0)
        {
            Marshal.Release(_staging);
            _staging = 0;
        }

        // A CPU Readable Copy, Same Size And Format
        var description = new TextureDescription
        {
            Width = (uint)size.Width,
            Height = (uint)size.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = 87,
            SampleCount = 1,
            Usage = 3,
            CpuAccessFlags = 0x20000,
        };
        var device = (void**)*(void**)_device;
        nint staging;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, TextureDescription*, nint, nint*, int>)device[5])(
                _device,
                &description,
                0,
                &staging
            ),
            "CreateTexture2D"
        );
        _staging = staging;
        _stagingSize = size;
    }

    private static bool IsDeviceLost(int result)
    {
        // Removed, Hung Or Reset, As DXGI Names Them
        return (uint)result is 0x887A0005 or 0x887A0006 or 0x887A0007;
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
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _watch.Dispose();
        StopCapture();
        lock (_lock)
        {
            if (_staging != 0)
            {
                Marshal.Release(_staging);
            }

            _converter?.Dispose();
            Marshal.Release(_context);
            Marshal.Release(_device);
            (_direct3D as IDisposable)?.Dispose();
        }

        s_logger.Info("Stopped Capturing");
        GC.SuppressFinalize(this);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureDescription
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public uint SampleCount;
        public uint SampleQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CpuAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped
    {
        public nint Data;
        public uint RowPitch;
        public uint DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Point(int X, int Y);

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(
        nint adapter,
        int driverType,
        nint software,
        uint flags,
        int* featureLevels,
        uint levels,
        uint version,
        out nint device,
        out int level,
        out nint context
    );

    [LibraryImport("d3d11.dll")]
    private static partial int CreateDirect3D11DeviceFromDXGIDevice(
        nint dxgiDevice,
        out nint graphicsDevice
    );

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(Point point, uint flags);
}
