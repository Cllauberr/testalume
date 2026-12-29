using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace Testalume.Modules.Identity;

/// <summary>TOTP (RFC 6238). O Identity valida o código, mas não informa a qual intervalo ele pertence.</summary>
public static class Totp
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int StepSeconds = 30;
    // Mesma tolerância de relógio do Identity.
    private const int AllowedDrift = 2;

    /// <summary>Intervalo mais novo em que o código é válido, ou nulo.</summary>
    public static long? MatchStep(string base32Key, string code, DateTimeOffset now)
    {
        var key = DecodeBase32(base32Key);
        var current = now.ToUnixTimeSeconds() / StepSeconds;
        for (var step = current + AllowedDrift; step >= current - AllowedDrift; step--)
        {
            if (code == Compute(key, step))
            {
                return step;
            }
        }

        return null;
    }

    private static string Compute(byte[] key, long step)
    {
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(key, counter);
        var value = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0x0F)) & int.MaxValue;
        return (value % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    private static byte[] DecodeBase32(string text)
    {
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var character in text)
        {
            buffer = (buffer << 5 | Base32Alphabet.IndexOf(character)) & 0xFFF;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
            }
        }

        return bytes.ToArray();
    }
}
