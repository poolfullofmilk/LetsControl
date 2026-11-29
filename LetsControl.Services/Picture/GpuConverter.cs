using System.Runtime.InteropServices;

namespace LetsControl.Services.Picture;

public sealed unsafe class GpuConverter : IDisposable
{
    // The Video Device And Context Behind The Direct3D Ones
    private static readonly Guid s_videoDevice = new("10EC4D5B-975A-4689-B9E4-D0AAC30FE333");
    private static readonly Guid s_videoContext = new("61F21C45-3C0E-4A74-9CEA-67100D9AD5E4");

    private readonly nint _device;
    private readonly nint _context;
    private readonly nint _video;
    private readonly nint _videoContext;
    private readonly Dictionary<nint, nint> _inputs = [];
    private nint _enumerator;
    private nint _processor;
    private nint _output;
    private nint _outputView;
    private nint _staging;
    private int _width;
    private int _height;

    public GpuConverter(nint device, nint context)
    {
        (_device, _context) = (device, context);
        Check(Marshal.QueryInterface(device, in s_videoDevice, out _video), "Video Device");
        Check(
            Marshal.QueryInterface(context, in s_videoContext, out _videoContext),
            "Video Context"
        );
    }

    public void Convert(nint texture, int width, int height, byte* target)
    {
        if (width != _width || height != _height)
        {
            Build(width, height);
        }

        // One View Per Pool Texture, Made Once
        if (!_inputs.TryGetValue(texture, out var input))
        {
            var description = stackalloc uint[] { 0, 1, 0, 0 };
            var video = Table(_video);
            Check(
                ((delegate* unmanaged[Stdcall]<nint, nint, nint, uint*, nint*, int>)video[8])(
                    _video,
                    texture,
                    _enumerator,
                    description,
                    &input
                ),
                "Input View"
            );
            Marshal.AddRef(texture);
            _inputs[texture] = input;
        }

        // BGRA To NV12 On The GPU, Then One Copy Back
        var stream = new Stream { Enable = 1, Input = input };
        var context = Table(_videoContext);
        Check(
            ((delegate* unmanaged[Stdcall]<nint, nint, nint, uint, uint, Stream*, int>)context[53])(
                _videoContext,
                _processor,
                _outputView,
                0,
                1,
                &stream
            ),
            "Blt"
        );
        var immediate = Table(_context);
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)immediate[47])(
            _context,
            _staging,
            _output
        );
        Mapped mapped;
        Check(
            (
                (delegate* unmanaged[Stdcall]<nint, nint, uint, int, uint, Mapped*, int>)
                    immediate[14]
            )(_context, _staging, 0, 1, 0, &mapped),
            "Map"
        );
        try
        {
            var source = (byte*)mapped.Data;
            var pitch = (long)mapped.RowPitch;
            for (var row = 0; row < height * 3 / 2; row++)
            {
                Buffer.MemoryCopy(source + pitch * row, target + (long)width * row, width, width);
            }
        }
        finally
        {
            ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)immediate[15])(
                _context,
                _staging,
                0
            );
        }
    }

    private void Build(int width, int height)
    {
        Release();
        (_width, _height) = (width, height);
        var video = Table(_video);

        // Progressive, 100 In And Out, Speed Over Enhancements
        var content = stackalloc uint[]
        {
            0,
            100,
            1,
            (uint)width,
            (uint)height,
            100,
            1,
            (uint)width,
            (uint)height,
            1,
        };
        nint enumerator;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, uint*, nint*, int>)video[10])(
                _video,
                content,
                &enumerator
            ),
            "Enumerator"
        );
        _enumerator = enumerator;
        nint processor;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, nint, uint, nint*, int>)video[4])(
                _video,
                _enumerator,
                0,
                &processor
            ),
            "Processor"
        );
        _processor = processor;
        _output = Texture(width, height, 0, 0x20, 0);
        _staging = Texture(width, height, 3, 0, 0x20000);
        var outputDescription = stackalloc uint[] { 1, 0, 0, 0 };
        nint outputView;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, nint, nint, uint*, nint*, int>)video[9])(
                _video,
                _output,
                _enumerator,
                outputDescription,
                &outputView
            ),
            "Output View"
        );
        _outputView = outputView;

        // Full Range RGB In, BT.709 Limited Out, No Touch Ups
        var context = Table(_videoContext);
        var limited709 = 20u;
        var fullRgb = 0u;
        ((delegate* unmanaged[Stdcall]<nint, nint, uint*, void>)context[15])(
            _videoContext,
            _processor,
            &limited709
        );
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint*, void>)context[28])(
            _videoContext,
            _processor,
            0,
            &fullRgb
        );
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, int, void>)context[37])(
            _videoContext,
            _processor,
            0,
            0
        );
        var rectangle = stackalloc int[] { 0, 0, width, height };
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, int, int*, void>)context[30])(
            _videoContext,
            _processor,
            0,
            1,
            rectangle
        );
    }

    private nint Texture(int width, int height, uint usage, uint bind, uint access)
    {
        // NV12, One Level, Default Or Readable By The CPU
        var description = stackalloc uint[]
        {
            (uint)width,
            (uint)height,
            1,
            1,
            103,
            1,
            0,
            usage,
            bind,
            access,
            0,
        };
        nint texture;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, uint*, nint, nint*, int>)Table(_device)[5])(
                _device,
                description,
                0,
                &texture
            ),
            "NV12 Texture"
        );
        return texture;
    }

    private void Release()
    {
        Forget();
        foreach (var item in new[] { _outputView, _staging, _output, _processor, _enumerator })
        {
            if (item != 0)
            {
                Marshal.Release(item);
            }
        }

        (_outputView, _staging, _output, _processor, _enumerator) = (0, 0, 0, 0, 0);
    }

    public void Forget()
    {
        // A Recreated Pool Brings New Textures, Old Views Go
        foreach (var (texture, view) in _inputs)
        {
            Marshal.Release(view);
            Marshal.Release(texture);
        }

        _inputs.Clear();
    }

    private static void** Table(nint item)
    {
        return (void**)*(void**)item;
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
        Release();
        Marshal.Release(_videoContext);
        Marshal.Release(_video);
        GC.SuppressFinalize(this);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Stream
    {
        public int Enable;
        public uint OutputIndex;
        public uint InputFrameOrField;
        public uint PastFrames;
        public uint FutureFrames;
        public nint PastSurfaces;
        public nint Input;
        public nint FutureSurfaces;
        public nint PastSurfacesRight;
        public nint InputRight;
        public nint FutureSurfacesRight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped
    {
        public nint Data;
        public uint RowPitch;
        public uint DepthPitch;
    }
}
