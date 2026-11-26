using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;

namespace LetsControl.Desktop.Session;

public static class SessionCode
{
    // The Relay Picks The Room, These Digits Are The Secret It Never Sees
    private const int SecretDigits = 6;

    static SessionCode()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static string Create(string room)
    {
        return room
            + RandomNumberGenerator
                .GetInt32(0, 1_000_000)
                .ToString("D" + SecretDigits, CultureInfo.InvariantCulture);
    }

    public static string Format(string code)
    {
        // Read Aloud In Threes, 482 913 275
        return string.Join(' ', code.Chunk(3).Select(part => new string(part)));
    }

    public static string? RoomOf(string? typed)
    {
        // Only The Digits Count, However They Were Typed
        var digits = Digits(typed);
        return digits.Length > SecretDigits + 2 ? digits[..^SecretDigits] : null;
    }

    public static string Digits(string? typed)
    {
        return new string((typed ?? "").Where(char.IsAsciiDigit).ToArray());
    }

    private static bool SelfTestPasses()
    {
        var code = Create("482");
        return code.Length == 9
            && code.StartsWith("482", StringComparison.Ordinal)
            && Format("482913275") == "482 913 275"
            && RoomOf("482 913 275") == "482"
            && RoomOf("482-913-275") == "482"
            && RoomOf("48291327") is null
            && RoomOf("4829 132 755") == "4829"
            && RoomOf(null) is null;
    }
}
