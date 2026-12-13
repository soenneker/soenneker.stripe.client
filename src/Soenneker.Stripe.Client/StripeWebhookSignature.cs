using System;
using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Soenneker.Stripe.Client;

/// <summary>Verifies Stripe webhook signatures against the original request body.</summary>
public static class StripeWebhookSignature
{
    /// <summary>Rejects malformed, expired, or invalid signatures; accepts any matching v1 signature during secret rotation.</summary>
    public static void Verify(string payload, string signatureHeader, string secret, long toleranceSeconds = 300, DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        ReadOnlySpan<char> header = signatureHeader.AsSpan();
        ReadOnlySpan<char> timestamp = default;
        bool foundTimestamp = false;
        foreach (Range range in header.Split(','))
        {
            ReadOnlySpan<char> part = header[range];
            if (!part.StartsWith("t=", StringComparison.Ordinal)) continue;
            if (foundTimestamp) throw new CryptographicException("Multiple Stripe signature timestamps.");
            timestamp = part[2..];
            foundTimestamp = true;
        }

        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds) || toleranceSeconds < 0)
            throw new CryptographicException("Invalid Stripe signature timestamp.");
        long current = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        if (seconds < current - toleranceSeconds || seconds > current + toleranceSeconds)
            throw new CryptographicException("Stripe signature timestamp is outside the allowed tolerance.");

        Span<byte> expected = stackalloc byte[SHA256.HashSizeInBytes];
        ComputeSignature(timestamp, payload, secret, expected);
        Span<byte> supplied = stackalloc byte[SHA256.HashSizeInBytes];
        foreach (Range range in header.Split(','))
        {
            ReadOnlySpan<char> part = header[range];
            if (part.Length != 67 || !part.StartsWith("v1=", StringComparison.Ordinal)) continue;
            if (Convert.FromHexString(part[3..], supplied, out _, out _) == OperationStatus.Done &&
                CryptographicOperations.FixedTimeEquals(expected, supplied))
                return;
        }

        throw new CryptographicException("Stripe webhook signature did not match.");
    }

    private static void ComputeSignature(ReadOnlySpan<char> timestamp, ReadOnlySpan<char> payload, string secret, Span<byte> destination)
    {
        int keyLength = Encoding.UTF8.GetByteCount(secret);
        int length = checked(keyLength + timestamp.Length + 1 + Encoding.UTF8.GetByteCount(payload));
        byte[]? rented = null;
        Span<byte> buffer = length <= 1024 ? stackalloc byte[length] : (rented = ArrayPool<byte>.Shared.Rent(length)).AsSpan(0, length);
        try
        {
            Span<byte> key = buffer[..keyLength];
            Span<byte> message = buffer[keyLength..];
            Encoding.UTF8.GetBytes(secret, key);
            int written = Encoding.UTF8.GetBytes(timestamp, message);
            message[written] = (byte)'.';
            Encoding.UTF8.GetBytes(payload, message[(written + 1)..]);
            HMACSHA256.HashData(key, message, destination);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
            if (rented != null)
                ArrayPool<byte>.Shared.Return(rented);
        }
    }
}
