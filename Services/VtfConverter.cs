
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GModToSboxConverter.Services;

public static class VtfConverter
{
    private const uint EnvMapFlag = 0x00004000;

    private sealed record Header(
        int Major, int Minor, int HeaderSize, int Width, int Height,
        int Frames, int MipCount, int HighFormat, int LowFormat,
        int LowWidth, int LowHeight, int Depth, uint Flags,
        long HighResOffset, int Faces);

    public static bool ConvertToPng(string inputPath, string outputPath, out string message)
    {
        try
        {
            using var stream = File.OpenRead(inputPath);
            using var reader = new BinaryReader(stream);
            var h = ReadHeader(reader);

            if (h.Width <= 0 || h.Height <= 0 || h.Width > 16384 || h.Height > 16384)
                throw new InvalidDataException("Nieprawidłowe wymiary tekstury.");

            if (h.Faces > 1)
                message = "Cubemap: wyeksportowano pierwszą ścianę.";
            else if (h.Frames > 1 || h.Depth > 1)
                message = "Tekstura animowana/3D: wyeksportowano pierwszą klatkę i warstwę.";
            else
                message = "OK";

            var offset = GetTopMipOffset(h);
            if (offset < 0 || offset >= stream.Length)
                throw new InvalidDataException("Offset obrazu wykracza poza plik.");

            stream.Position = offset;
            var bytes = ReadExactly(reader, GetImageSize(h.HighFormat, h.Width, h.Height));
            var bgra = DecodePixels(bytes, h.HighFormat, h.Width, h.Height);

            var bitmap = BitmapSource.Create(
                h.Width, h.Height, 96, 96, PixelFormats.Bgra32, null,
                bgra, h.Width * 4);
            bitmap.Freeze();

            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            using var output = File.Create(outputPath);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(output);
            return true;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    private static Header ReadHeader(BinaryReader r)
    {
        var s = r.BaseStream;
        if (s.Length < 64)
            throw new InvalidDataException("Plik jest za krótki, aby zawierać nagłówek VTF.");

        s.Position = 0;
        var signature = Encoding.ASCII.GetString(r.ReadBytes(4));

        if (signature != "VTF\0")
            throw new InvalidDataException("Nieprawidłowa sygnatura VTF.");

        var major = r.ReadInt32();
        var minor = r.ReadInt32();

        if (major != 7)
            throw new NotSupportedException($"Wersja VTF {major}.{minor} nie jest obsługiwana.");

        var headerSize = r.ReadInt32();
        var width = r.ReadUInt16();
        var height = r.ReadUInt16();
        var flags = r.ReadUInt32();
        var frames = r.ReadUInt16();

        r.ReadUInt16();
        r.ReadBytes(4);
        r.ReadBytes(12);
        r.ReadBytes(4);
        r.ReadSingle();

        var highFormat = r.ReadInt32();
        var mipCount = r.ReadByte();
        var lowFormat = r.ReadInt32();
        var lowWidth = r.ReadByte();
        var lowHeight = r.ReadByte();

        var depth = 1;

        if (major == 7 && minor >= 2 && headerSize >= 65)
        {
            s.Position = 63;
            depth = Math.Max(1, (int)r.ReadUInt16());
        }

        if (headerSize < 64 || headerSize > s.Length)
            throw new InvalidDataException("Nieprawidłowy rozmiar nagłówka VTF.");

        var lowResSize = lowFormat == -1 || lowWidth == 0 || lowHeight == 0
            ? 0
            : GetImageSize(lowFormat, lowWidth, lowHeight);

        var highOffset = (long)headerSize + lowResSize;
        var faces = (flags & EnvMapFlag) != 0 ? 6 : 1;

        if (major == 7 && minor >= 3 && headerSize >= 80)
        {
            s.Position = 68;
            var resourceCount = r.ReadInt32();

            if (resourceCount < 0 || resourceCount > 4096)
                throw new InvalidDataException("Nieprawidłowa liczba zasobów VTF.");

            s.Position = 80;

            for (var i = 0; i < resourceCount; i++)
            {
                var tag = r.ReadBytes(3);

                if (tag.Length != 3)
                    throw new EndOfStreamException();

                var resourceFlags = r.ReadByte();
                var data = r.ReadUInt32();

                if (tag[0] == 0x30 && tag[1] == 0 && tag[2] == 0)
                    highOffset = data;
            }
        }

        return new Header(
            major,
            minor,
            headerSize,
            width,
            height,
            Math.Max(1, (int)frames),
            Math.Max(1, (int)mipCount),
            highFormat,
            lowFormat,
            lowWidth,
            lowHeight,
            depth,
            flags,
            highOffset,
            faces);
    }

    private static long GetTopMipOffset(Header h)
    {
        long offset = h.HighResOffset;

        for (var mip = h.MipCount - 1; mip >= 1; mip--)
        {
            var w = Math.Max(1, h.Width >> mip);
            var height = Math.Max(1, h.Height >> mip);
            var depth = Math.Max(1, h.Depth >> mip);

            offset += (long)GetImageSize(h.HighFormat, w, height)
                * h.Frames * h.Faces * depth;
        }

        return offset;
    }

    private static int GetImageSize(int format, int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);

        return format switch
        {
            0 or 1 or 11 or 12 or 16 => checked(width * height * 4),
            2 or 3 or 9 or 10 => checked(width * height * 3),
            4 or 17 or 18 or 19 or 21 or 22 => checked(width * height * 2),
            5 or 8 => checked(width * height),
            6 => checked(width * height * 2),
            13 or 20 => checked(((width + 3) / 4) * ((height + 3) / 4) * 8),
            14 or 15 => checked(((width + 3) / 4) * ((height + 3) / 4) * 16),
            _ => throw new NotSupportedException(
                $"Format VTF {format} nie jest jeszcze obsługiwany.")
        };
    }

    private static byte[] ReadExactly(BinaryReader r, int count)
    {
        var data = r.ReadBytes(count);

        if (data.Length != count)
            throw new EndOfStreamException("Dane tekstury są ucięte.");

        return data;
    }

    private static byte[] DecodePixels(byte[] src, int format, int width, int height)
    {
        if (format is 13 or 20 or 14 or 15)
            return DecodeDxt(src, format, width, height);

        var dst = new byte[checked(width * height * 4)];
        var p = 0;

        for (var i = 0; i < width * height; i++)
        {
            byte r, g, b, a = 255;

            switch (format)
            {
                case 0:
                    r = src[p++];
                    g = src[p++];
                    b = src[p++];
                    a = src[p++];
                    break;

                case 1:
                    a = src[p++];
                    b = src[p++];
                    g = src[p++];
                    r = src[p++];
                    break;

                case 2:
                    r = src[p++];
                    g = src[p++];
                    b = src[p++];
                    break;

                case 3:
                    b = src[p++];
                    g = src[p++];
                    r = src[p++];
                    break;

                case 11:
                    a = src[p++];
                    r = src[p++];
                    g = src[p++];
                    b = src[p++];
                    break;

                case 12:
                    b = src[p++];
                    g = src[p++];
                    r = src[p++];
                    a = src[p++];
                    break;

                case 16:
                    b = src[p++];
                    g = src[p++];
                    r = src[p++];
                    p++;
                    break;

                default:
                    throw new NotSupportedException(
                        $"Dekoder formatu {format} nie jest zaimplementowany.");
            }

            var d = i * 4;
            dst[d] = b;
            dst[d + 1] = g;
            dst[d + 2] = r;
            dst[d + 3] = a;
        }

        return dst;
    }

    private static byte[] DecodeDxt(byte[] src, int format, int width, int height)
    {
        var dst = new byte[checked(width * height * 4)];
        var blockBytes = format is 13 or 20 ? 8 : 16;
        var blocksX = (width + 3) / 4;
        var blocksY = (height + 3) / 4;
        var pos = 0;

        for (var by = 0; by < blocksY; by++)
        for (var bx = 0; bx < blocksX; bx++)
        {
            if (pos + blockBytes > src.Length)
                throw new EndOfStreamException("Brak danych bloku DXT.");

            byte[] alpha = Enumerable.Repeat((byte)255, 16).ToArray();

            if (format == 14)
            {
                for (var i = 0; i < 16; i++)
                {
                    var packed = src[pos + (i >> 1)];
                    var nibble = (i & 1) == 0
                        ? packed & 0x0F
                        : packed >> 4;

                    alpha[i] = (byte)(nibble * 17);
                }

                pos += 8;
            }
            else if (format == 15)
            {
                DecodeDxt5Alpha(src, pos, alpha);
                pos += 8;
            }

            var c0 = (ushort)(src[pos] | (src[pos + 1] << 8));
            var c1 = (ushort)(src[pos + 2] | (src[pos + 3] << 8));

            var colors = BuildColorTable(c0, c1, format == 20);

            var indices = (uint)(
                src[pos + 4]
                | (src[pos + 5] << 8)
                | (src[pos + 6] << 16)
                | (src[pos + 7] << 24));

            pos += 8;

            for (var py = 0; py < 4; py++)
            for (var px = 0; px < 4; px++)
            {
                var x = bx * 4 + px;
                var y = by * 4 + py;

                if (x >= width || y >= height)
                    continue;

                var local = py * 4 + px;
                var ci = (int)((indices >> (local * 2)) & 3);
                var color = colors[ci];
                var a = alpha[local];

                if (format == 20 && c0 <= c1 && ci == 3)
                    a = 0;

                var d = (y * width + x) * 4;

                dst[d] = color.B;
                dst[d + 1] = color.G;
                dst[d + 2] = color.R;
                dst[d + 3] = a;
            }
        }

        return dst;
    }

    private readonly record struct Rgb(byte R, byte G, byte B);

    private static Rgb[] BuildColorTable(ushort c0, ushort c1, bool allowTransparent)
    {
        var a = From565(c0);
        var b = From565(c1);
        var colors = new Rgb[4];

        colors[0] = a;
        colors[1] = b;

        if (c0 > c1 || !allowTransparent)
        {
            colors[2] = Mix(a, b, 2, 1, 3);
            colors[3] = Mix(a, b, 1, 2, 3);
        }
        else
        {
            colors[2] = Mix(a, b, 1, 1, 2);
            colors[3] = new Rgb(0, 0, 0);
        }

        return colors;
    }

    private static Rgb From565(ushort v) => new(
        (byte)((((v >> 11) & 31) * 255 + 15) / 31),
        (byte)((((v >> 5) & 63) * 255 + 31) / 63),
        (byte)(((v & 31) * 255 + 15) / 31));

    private static Rgb Mix(Rgb a, Rgb b, int wa, int wb, int div) => new(
        (byte)((a.R * wa + b.R * wb) / div),
        (byte)((a.G * wa + b.G * wb) / div),
        (byte)((a.B * wa + b.B * wb) / div));

    private static void DecodeDxt5Alpha(byte[] src, int offset, byte[] alpha)
    {
        var a0 = src[offset];
        var a1 = src[offset + 1];
        var table = new byte[8];

        table[0] = a0;
        table[1] = a1;

        if (a0 > a1)
        {
            for (var i = 1; i <= 6; i++)
                table[i + 1] = (byte)(((7 - i) * a0 + i * a1) / 7);
        }
        else
        {
            for (var i = 1; i <= 4; i++)
                table[i + 1] = (byte)(((5 - i) * a0 + i * a1) / 5);

            table[6] = 0;
            table[7] = 255;
        }

        ulong bits = 0;

        for (var i = 0; i < 6; i++)
            bits |= (ulong)src[offset + 2 + i] << (8 * i);

        for (var i = 0; i < 16; i++)
            alpha[i] = table[(int)((bits >> (3 * i)) & 7)];
    }
}
