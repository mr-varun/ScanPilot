using System.Buffers.Binary;
using System.Text;

namespace ScanPilot.Imaging;

/// <summary>
/// Writes the DPI into JPEG (JFIF) and PNG (pHYs) headers, so printing and online forms see the
/// real size (e.g. a 3.5 × 4.5 cm passport photo prints at 3.5 × 4.5 cm, not at 72 dpi).
/// </summary>
public static class ImageDpi
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static byte[] SetJpeg(byte[] jpeg, int dpi)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            return jpeg;
        }

        var density = (ushort)Math.Clamp(dpi, 1, ushort.MaxValue);

        // Existing JFIF APP0: patch units + densities in place.
        if (jpeg.Length > 18 && jpeg[2] == 0xFF && jpeg[3] == 0xE0 && Encoding.ASCII.GetString(jpeg, 6, 5) == "JFIF\0")
        {
            var copy = (byte[])jpeg.Clone();
            copy[13] = 1; // dots per inch
            BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(14), density);
            BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(16), density);
            return copy;
        }

        // No JFIF header: insert one right after SOI.
        byte[] app0 =
        [
            0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0x01, 0x01, 0x01,
            (byte)(density >> 8), (byte)density, (byte)(density >> 8), (byte)density, 0x00, 0x00,
        ];
        var result = new byte[jpeg.Length + app0.Length];
        jpeg.AsSpan(0, 2).CopyTo(result);
        app0.CopyTo(result.AsSpan(2));
        jpeg.AsSpan(2).CopyTo(result.AsSpan(2 + app0.Length));
        return result;
    }

    public static int? ReadJpeg(byte[] jpeg)
    {
        if (jpeg.Length > 18 && jpeg[2] == 0xFF && jpeg[3] == 0xE0 && jpeg[13] == 1 && Encoding.ASCII.GetString(jpeg, 6, 5) == "JFIF\0")
        {
            return BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(14));
        }

        return null;
    }

    public static byte[] SetPng(byte[] png, int dpi)
    {
        // Signature (8) + IHDR chunk (4 len + 4 type + 13 data + 4 crc = 25).
        const int afterIhdr = 33;
        if (png.Length < afterIhdr || !png.AsSpan(0, 8).SequenceEqual(PngSignature) || HasChunk(png, "pHYs"))
        {
            return png;
        }

        var pixelsPerMeter = (uint)Math.Round(Math.Max(1, dpi) / 0.0254);
        var chunk = new byte[4 + 4 + 9 + 4];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, 9);
        Encoding.ASCII.GetBytes("pHYs").CopyTo(chunk, 4);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8), pixelsPerMeter);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(12), pixelsPerMeter);
        chunk[16] = 1; // unit: metre
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(17), Crc32(chunk.AsSpan(4, 13)));

        var result = new byte[png.Length + chunk.Length];
        png.AsSpan(0, afterIhdr).CopyTo(result);
        chunk.CopyTo(result.AsSpan(afterIhdr));
        png.AsSpan(afterIhdr).CopyTo(result.AsSpan(afterIhdr + chunk.Length));
        return result;
    }

    public static int? ReadPng(byte[] png)
    {
        var offset = 8;
        while (offset + 12 <= png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset));
            var type = Encoding.ASCII.GetString(png, offset + 4, 4);
            if (type == "pHYs" && png[offset + 16] == 1)
            {
                return (int)Math.Round(BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + 8)) * 0.0254);
            }

            if (type == "IDAT")
            {
                break;
            }

            offset += 12 + length;
        }

        return null;
    }

    private static bool HasChunk(byte[] png, string wanted)
    {
        var offset = 8;
        while (offset + 12 <= png.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset));
            var type = Encoding.ASCII.GetString(png, offset + 4, 4);
            if (type == wanted)
            {
                return true;
            }

            if (type == "IDAT")
            {
                return false;
            }

            offset += 12 + length;
        }

        return false;
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc ^ 0xFFFFFFFFu;
    }
}
