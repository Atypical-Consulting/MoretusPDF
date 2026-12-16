using System.Buffers.Binary;

namespace MoretusPDF.Fonts;

/// <summary>
/// Bounds-checked big-endian reads over font bytes. Every out-of-range access becomes an
/// <see cref="InvalidDataException"/>, so a damaged font can never surface as an index or overflow error.
/// </summary>
internal readonly struct FontReader(byte[] data)
{
    public int Length => data.Length;

    public byte[] Data => data;

    public static InvalidDataException Corrupt(string? detail = null) =>
        new("The font data is truncated or corrupt" + (detail is null ? "." : $": {detail}."));

    /// <summary>Throws unless <paramref name="length"/> bytes are readable at <paramref name="offset"/>.</summary>
    public void Check(long offset, long length)
    {
        if (offset < 0 || length < 0 || offset + length > data.Length)
        {
            throw Corrupt();
        }
    }

    public byte U8(long offset)
    {
        Check(offset, 1);
        return data[offset];
    }

    public ushort U16(long offset)
    {
        Check(offset, 2);
        return BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan((int)offset));
    }

    public short S16(long offset)
    {
        Check(offset, 2);
        return BinaryPrimitives.ReadInt16BigEndian(data.AsSpan((int)offset));
    }

    public uint U32(long offset)
    {
        Check(offset, 4);
        return BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan((int)offset));
    }

    public int S32(long offset)
    {
        Check(offset, 4);
        return BinaryPrimitives.ReadInt32BigEndian(data.AsSpan((int)offset));
    }

    /// <summary>A 32-bit offset that must fit in the file.</summary>
    public int Offset32(long offset)
    {
        uint value = U32(offset);
        if (value > int.MaxValue)
        {
            throw Corrupt();
        }

        return (int)value;
    }

    public ReadOnlySpan<byte> Span(long offset, long length)
    {
        Check(offset, length);
        return data.AsSpan((int)offset, (int)length);
    }
}
