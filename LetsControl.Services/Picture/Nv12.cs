using System.Diagnostics;

namespace LetsControl.Services.Picture;

public static unsafe class Nv12
{
    static Nv12()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static void FromBgra(byte* source, int pitch, byte* target, int width, int height)
    {
        // Row Pairs In Bands, One Band Per Core
        var pairs = height / 2;
        var chroma = target + (long)width * height;

        // Small Pictures On This Thread, Its Self Test Among Them
        if (pairs < 64)
        {
            for (var pair = 0; pair < pairs; pair++)
            {
                ConvertPair(source, pitch, target, chroma, width, pair);
            }

            return;
        }

        var bands = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
        Parallel.For(
            0,
            bands,
            band =>
            {
                var first = pairs * band / bands;
                var last = pairs * (band + 1) / bands;
                for (var pair = first; pair < last; pair++)
                {
                    ConvertPair(source, pitch, target, chroma, width, pair);
                }
            }
        );
    }

    private static void ConvertPair(
        byte* source,
        int pitch,
        byte* luma,
        byte* chroma,
        int width,
        int pair
    )
    {
        var top = source + (long)pitch * pair * 2;
        var bottom = top + pitch;
        var lumaTop = luma + (long)width * pair * 2;
        var lumaBottom = lumaTop + width;
        var chromaRow = chroma + (long)width * pair;
        for (var x = 0; x < width; x += 2)
        {
            // BT.709 Limited Range, Chroma From The Four Pixels' Average
            var above = top + x * 4;
            var below = bottom + x * 4;
            lumaTop[x] = Luma(above);
            lumaTop[x + 1] = Luma(above + 4);
            lumaBottom[x] = Luma(below);
            lumaBottom[x + 1] = Luma(below + 4);
            var blue = above[0] + above[4] + below[0] + below[4];
            var green = above[1] + above[5] + below[1] + below[5];
            var red = above[2] + above[6] + below[2] + below[6];
            chromaRow[x] = (byte)(((-26 * red - 87 * green + 112 * blue + 512) >> 10) + 128);
            chromaRow[x + 1] = (byte)(((112 * red - 102 * green - 10 * blue + 512) >> 10) + 128);
        }
    }

    private static byte Luma(byte* pixel)
    {
        return (byte)(((47 * pixel[2] + 157 * pixel[1] + 16 * pixel[0] + 128) >> 8) + 16);
    }

    private static bool SelfTestPasses()
    {
        // White, Black, Red And Blue Land On Their Known Codes
        byte[] source = [255, 255, 255, 255, 0, 0, 0, 255, 0, 0, 255, 255, 255, 0, 0, 255];
        var pixels = new byte[16 * 2];
        for (var row = 0; row < 2; row++)
        {
            Array.Copy(source, 0, pixels, row * 16, 16);
        }

        var target = new byte[8 + 4];
        fixed (byte* input = pixels)
        fixed (byte* output = target)
        {
            FromBgra(input, 16, output, 4, 2);
        }

        return target[0] == 235
            && target[1] == 16
            && Math.Abs(target[2] - 63) <= 1
            && Math.Abs(target[3] - 32) <= 1
            && Math.Abs(target[8] - 128) <= 1
            && Math.Abs(target[9] - 128) <= 1
            && target[10] > 128
            && target[11] > 128;
    }
}
