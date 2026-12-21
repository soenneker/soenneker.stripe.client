using System;
using System.Buffers;
using System.Buffers.Text;
using System.IO;
using System.Text.Json;
using Microsoft.Kiota.Abstractions.Serialization;
using Microsoft.Kiota.Serialization.Json;

namespace Soenneker.Stripe.Client;

// Stripe requires bracket notation for nested objects and indexed collections.
internal sealed class StripeFormSerializationWriter : JsonSerializationWriter, ISerializationWriter
{
    public new Stream GetSerializedContent()
    {
        using Stream json = base.GetSerializedContent();
        if (json is MemoryStream memory && memory.TryGetBuffer(out ArraySegment<byte> data))
            return Encode(data.AsSpan((int)memory.Position));

        using var copy = new MemoryStream();
        json.CopyTo(copy);
        return Encode(copy.GetBuffer().AsSpan(0, (int)copy.Length));
    }

    internal static MemoryStream Encode(ReadOnlySpan<byte> json)
    {
        scoped Utf8JsonReader reader = new Utf8JsonReader(json);
        if (!reader.Read())
            throw new JsonException();

        var key = new StripeFormBuffer(stackalloc byte[192]);
        scoped StripeFormBuffer output = new StripeFormBuffer(stackalloc byte[512], json.Length);
        Flatten(ref reader, ref key, ref output);
        if (reader.Read())
            throw new JsonException();

        return output.ToStream();
    }

    private static void Flatten(ref Utf8JsonReader reader, ref StripeFormBuffer key, ref StripeFormBuffer output)
    {
        // Keep the encoded parent key in place while writing each child.
        int parent = key.Position;
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (parent != 0) key.Write("%5B"u8);
                    WriteValue(ref reader, ref key);
                    if (parent != 0) key.Write("%5D"u8);
                    reader.Read();
                    Flatten(ref reader, ref key, ref output);
                    key.Position = parent;
                }
                break;
            case JsonTokenType.StartArray:
                int index = 0;
                Span<byte> digits = stackalloc byte[10];
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    key.Write("%5B"u8);
                    Utf8Formatter.TryFormat(index++, digits, out int length);
                    key.Write(digits[..length]);
                    key.Write("%5D"u8);
                    Flatten(ref reader, ref key, ref output);
                    key.Position = parent;
                }
                if (index == 0)
                    WriteKey(ref key, ref output);
                break;
            case JsonTokenType.Null:
                break;
            default:
                WriteKey(ref key, ref output);
                WriteValue(ref reader, ref output);
                break;
        }
    }

    private static void WriteKey(ref StripeFormBuffer key, ref StripeFormBuffer output)
    {
        if (output.Position != 0) output.WriteByte((byte)'&');
        output.Write(key.Written);
        output.WriteByte((byte)'=');
    }

    private static void WriteValue(ref Utf8JsonReader reader, ref StripeFormBuffer destination)
    {
        if (!reader.ValueIsEscaped)
        {
            WriteEncoded(reader.ValueSpan, ref destination);
            return;
        }

        int length = reader.ValueSpan.Length;
        byte[]? rented = null;
        Span<byte> unescaped = length <= 512 ? stackalloc byte[length] : (rented = ArrayPool<byte>.Shared.Rent(length));
        try
        {
            WriteEncoded(unescaped[..reader.CopyString(unescaped)], ref destination);
        }
        finally
        {
            if (rented != null)
            {
                unescaped[..length].Clear();
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private static readonly SearchValues<byte> _safe = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_.~"u8);

    private static void WriteEncoded(scoped ReadOnlySpan<byte> value, ref StripeFormBuffer destination)
    {
        int first = value.IndexOfAnyExcept(_safe);
        if (first < 0)
        {
            destination.Write(value);
            return;
        }

        ReadOnlySpan<byte> hex = "0123456789ABCDEF"u8;
        destination.Write(value[..first]);
        ReadOnlySpan<byte> tail = value[first..];
        int escaped = 0;
        foreach (byte b in tail)
            if (b != ' ' && !_safe.Contains(b))
                escaped++;

        Span<byte> encoded = destination.Append(checked(tail.Length + 2 * escaped));
        int offset = 0;
        foreach (byte b in tail)
        {
            if (b == ' ')
                encoded[offset++] = (byte)'+';
            else if (_safe.Contains(b))
                encoded[offset++] = b;
            else
            {
                encoded[offset++] = (byte)'%';
                encoded[offset++] = hex[b >> 4];
                encoded[offset++] = hex[b & 15];
            }
        }
    }
}
