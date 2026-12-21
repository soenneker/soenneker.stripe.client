using System;
using System.IO;

namespace Soenneker.Stripe.Client;

internal ref struct StripeFormBuffer
{
    private Span<byte> _bytes;
    private byte[]? _storage;
    internal int Position { get; set; }

    private readonly int _initialCapacity;

    internal StripeFormBuffer(Span<byte> initial, int initialCapacity = 0)
    {
        _bytes = initial;
        _initialCapacity = initialCapacity;
    }

    internal readonly ReadOnlySpan<byte> Written => _bytes[..Position];

    internal void Write(scoped ReadOnlySpan<byte> value) => value.CopyTo(Append(value.Length));

    private void EnsureAvailable(int length)
    {
        if (length > _bytes.Length - Position)
            Grow(length);
    }

    internal Span<byte> Append(int length)
    {
        EnsureAvailable(length);
        Span<byte> result = _bytes.Slice(Position, length);
        Position += length;
        return result;
    }

    internal void WriteByte(byte value)
    {
        if (Position == _bytes.Length)
            Grow(1);

        _bytes[Position++] = value;
    }

    private void Grow(int additional)
    {
        int required = checked(Position + additional);
        int doubled = _storage is null ? _initialCapacity : (int)Math.Min((uint)_bytes.Length * 2, (uint)Array.MaxLength);
        // Leave room for delimiters after a large key or escaped value.
        int capacity = required <= Array.MaxLength - 32 ? required + 32 : required;
        var storage = new byte[Math.Max(capacity, doubled)];
        Written.CopyTo(storage);
        _storage = storage;
        _bytes = storage;
    }

    internal readonly MemoryStream ToStream() =>
        new(_storage ?? Written.ToArray(), 0, Position, writable: true, publiclyVisible: false);
}
