using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement.JPake;
using Org.BouncyCastle.Utilities;
using BigInteger = Org.BouncyCastle.Math.BigInteger;

namespace LetsControl.Desktop.Session;

// A Wrong Code, Or Someone Pretending, Never Gets A Second Try
public sealed class WrongCodeException(Exception inner) : Exception("Wrong Code", inner);

public sealed class SecureChannel : IDisposable
{
    private const int TagSize = 16;

    private readonly AesGcm _sender;
    private readonly AesGcm _receiver;
    private ulong _sent;
    private ulong _received;

    private SecureChannel(ReadOnlySpan<byte> sendKey, ReadOnlySpan<byte> receiveKey)
    {
        _sender = new AesGcm(sendKey, TagSize);
        _receiver = new AesGcm(receiveKey, TagSize);
    }

    public static async Task<SecureChannel> AgreeAsync(
        string code,
        bool isSharer,
        Func<byte[], Task> send,
        Func<Task<byte[]>> receive
    )
    {
        // J-PAKE Proves Both Hold The Code Without Sending It, The Relay Learns Nothing
        // And Gets One Live Guess, Never An Offline One (RFC 8236, BouncyCastle)
        var participant = new JPakeParticipant(
            isSharer ? "sharer" : "helper",
            code.ToCharArray(),
            JPakePrimeOrderGroups.NIST_3072
        );
        try
        {
            var first = participant.CreateRound1PayloadToSend();
            await send(
                Encode(
                    first.ParticipantId,
                    [first.Gx1, first.Gx2, .. first.KnowledgeProofForX1, .. first.KnowledgeProofForX2]
                )
            );
            var (firstId, firstValues) = Decode(await receive(), 6);
            participant.ValidateRound1PayloadReceived(
                new JPakeRound1Payload(
                    firstId,
                    firstValues[0],
                    firstValues[1],
                    firstValues[2..4],
                    firstValues[4..6]
                )
            );

            var second = participant.CreateRound2PayloadToSend();
            await send(Encode(second.ParticipantId, [second.A, .. second.KnowledgeProofForX2s]));
            var (secondId, secondValues) = Decode(await receive(), 3);
            participant.ValidateRound2PayloadReceived(
                new JPakeRound2Payload(secondId, secondValues[0], secondValues[1..3])
            );

            // Only This Round Tells A Wrong Code Apart
            var keyingMaterial = participant.CalculateKeyingMaterial();
            var third = participant.CreateRound3PayloadToSend(keyingMaterial);
            await send(Encode(third.ParticipantId, [third.MacTag]));
            var (thirdId, thirdValues) = Decode(await receive(), 1);
            participant.ValidateRound3PayloadReceived(
                new JPakeRound3Payload(thirdId, thirdValues[0]),
                keyingMaterial
            );

            // One Key Each Way, So A Nonce Never Repeats Under One Key
            var keys = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                BigIntegers.AsUnsignedByteArray(384, keyingMaterial),
                64,
                [],
                "LetsControl v1"u8.ToArray()
            );
            return isSharer
                ? new SecureChannel(keys.AsSpan(0, 32), keys.AsSpan(32))
                : new SecureChannel(keys.AsSpan(32), keys.AsSpan(0, 32));
        }
        catch (Exception exception)
            when (exception
                    is CryptoException
                        or InvalidOperationException
                        or FormatException
                        or JsonException
                        or ArgumentException
                        or IndexOutOfRangeException
            )
        {
            throw new WrongCodeException(exception);
        }
    }

    public byte[] Seal(ReadOnlySpan<byte> plain)
    {
        // Counted Nonces, The Callers Send In The Order They Seal
        var sealedBytes = new byte[plain.Length + TagSize];
        _sender.Encrypt(
            NonceOf(_sent++),
            plain,
            sealedBytes.AsSpan(0, plain.Length),
            sealedBytes.AsSpan(plain.Length)
        );
        return sealedBytes;
    }

    public byte[] Open(ReadOnlySpan<byte> sealedBytes)
    {
        // A Replayed, Dropped Or Changed Message Fails Here
        if (sealedBytes.Length < TagSize)
        {
            throw new AuthenticationTagMismatchException();
        }

        var plain = new byte[sealedBytes.Length - TagSize];
        _receiver.Decrypt(
            NonceOf(_received),
            sealedBytes[..plain.Length],
            sealedBytes[plain.Length..],
            plain
        );
        _received++;
        return plain;
    }

    public void Dispose()
    {
        _sender.Dispose();
        _receiver.Dispose();
    }

    private static byte[] NonceOf(ulong counter)
    {
        var nonce = new byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), counter);
        return nonce;
    }

    private static byte[] Encode(string participant, BigInteger[] values)
    {
        // Signed Bytes Both Ways, A Mac Tag Can Be Negative
        return JsonSerializer.SerializeToUtf8Bytes(
            new[] { participant }.Concat(values.Select(value => Convert.ToBase64String(value.ToByteArray())))
        );
    }

    private static (string Participant, BigInteger[] Values) Decode(byte[] message, int count)
    {
        var parts = JsonSerializer.Deserialize<string[]>(message) ?? [];
        if (parts.Length != count + 1)
        {
            throw new FormatException("Unexpected Handshake Message");
        }

        return (parts[0], [.. parts[1..].Select(part => new BigInteger(Convert.FromBase64String(part)))]);
    }

    // Not In A Static Constructor Like The Others: Its Two Sides Run On Other Threads,
    // Which Would Wait For That Constructor While It Waits For Them
    [Conditional("DEBUG")]
    public static void SelfTest()
    {
        Debug.Assert(SelfTestPasses(), "SecureChannel Self Test Failed");
    }

    private static bool SelfTestPasses()
    {
        // Same Code Agrees And Talks, A Wrong One Fails On Both Sides
        var (sharer, helper) = Pair("482913275", "482913275").GetAwaiter().GetResult();
        var hello = "hello"u8.ToArray();
        var talks =
            sharer is not null
            && helper is not null
            && helper.Open(sharer.Seal(hello)).AsSpan().SequenceEqual(hello)
            && sharer.Open(helper.Seal(hello)).AsSpan().SequenceEqual(hello);
        var replayRefused = false;
        if (sharer is not null && helper is not null)
        {
            var message = sharer.Seal(hello);
            helper.Open(message);
            try
            {
                helper.Open(message);
            }
            catch (AuthenticationTagMismatchException)
            {
                replayRefused = true;
            }
        }

        var (wrongSharer, wrongHelper) = Pair("482913275", "482913276").GetAwaiter().GetResult();
        return talks && replayRefused && wrongSharer is null && wrongHelper is null;
    }

    private static async Task<(SecureChannel? Sharer, SecureChannel? Helper)> Pair(
        string sharerCode,
        string helperCode
    )
    {
        var toHelper = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        var toSharer = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        var sharer = Try(
            AgreeAsync(
                sharerCode,
                true,
                message => toHelper.Writer.WriteAsync(message).AsTask(),
                () => toSharer.Reader.ReadAsync().AsTask()
            )
        );
        var helper = Try(
            AgreeAsync(
                helperCode,
                false,
                message => toSharer.Writer.WriteAsync(message).AsTask(),
                () => toHelper.Reader.ReadAsync().AsTask()
            )
        );
        return (await sharer, await helper);

        static async Task<SecureChannel?> Try(Task<SecureChannel> agreeing)
        {
            try
            {
                return await agreeing;
            }
            catch (WrongCodeException)
            {
                return null;
            }
        }
    }
}
