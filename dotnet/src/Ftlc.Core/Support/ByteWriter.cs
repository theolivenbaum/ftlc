using System.Buffers.Binary;
using System.Text;

namespace Ftlc.Support;

/// <summary>A growing file image, little-endian.</summary>
public sealed class ByteWriter(int capacity = 256)
{
    public byte[] Buffer { get; private set; } = new byte[capacity];
    public int Count { get; private set; }
    public Span<byte> Written => Buffer.AsSpan(0, Count);

    /// <summary>The next <paramref name="n"/> bytes, zero until written. The next call may move them.</summary>
    public Span<byte> Take(int n)
    {
        if (Count + n > Buffer.Length)
        {
            byte[] b = new byte[Math.Max(Count + n, (int)Math.Min(2L * Buffer.Length, Array.MaxLength))];
            Written.CopyTo(b);
            Buffer = b;
        }
        Count += n;
        return Buffer.AsSpan(Count - n, n);
    }

    public void Bytes(ReadOnlySpan<byte> b) => b.CopyTo(Take(b.Length));
    public void U8(byte v) => Take(1)[0] = v;
    public void U16(ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Take(2), v);
    public void U32(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), v);
    public void U64(ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(Take(8), v);
    public void U32s(ReadOnlySpan<uint> l) { foreach (uint v in l) U32(v); }
    public void U32sBig(ReadOnlySpan<uint> l) { foreach (uint v in l) BinaryPrimitives.WriteUInt32BigEndian(Take(4), v); }
    public void Align(int n) => Take((n - Count % n) % n);

    /// <summary>UTF-8 with a zero after it.</summary>
    public void Text(string s)
    {
        Encoding.UTF8.GetBytes(s, Take(Encoding.UTF8.GetByteCount(s)));
        U8(0);
    }

    public void Uleb(ulong v)
    {
        for (; v >= 128; v >>= 7) U8((byte)(v | 128));
        U8((byte)v);
    }
}
