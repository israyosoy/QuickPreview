using System.Buffers.Binary;
using System.IO;

namespace QuickPreview.Services;

// DNG and most camera RAW files are TIFF containers that carry a ready-made JPEG.
// Extracting it needs no Windows codec.
public static class RawPreview
{
    public sealed record Embedded(byte[] Jpeg, int Orientation);

    public static Embedded? Read(Stream s, List<string>? report = null, List<LinearDng.Tiles>? linear = null)
    {
        var head = new byte[8];
        if (s.ReadAtLeast(head, 8, false) < 8) return null;
        bool little = head[0] == 'I' && head[1] == 'I';
        if (!little && !(head[0] == 'M' && head[1] == 'M')) return null;

        ushort U16(ReadOnlySpan<byte> b) => little ? BinaryPrimitives.ReadUInt16LittleEndian(b) : BinaryPrimitives.ReadUInt16BigEndian(b);
        uint U32(ReadOnlySpan<byte> b) => little ? BinaryPrimitives.ReadUInt32LittleEndian(b) : BinaryPrimitives.ReadUInt32BigEndian(b);

        byte[]? At(long offset, long count)
        {
            if (offset <= 0 || count <= 0 || count > 128L * 1024 * 1024 || offset + count > s.Length) return null;
            var buffer = new byte[count];
            s.Position = offset;
            s.ReadExactly(buffer);
            return buffer;
        }

        var pending = new Queue<long>();
        var seen = new HashSet<long>();
        pending.Enqueue(U32(head.AsSpan(4)));
        (long Offset, long Length) best = default;
        int orientation = 1;
        bool first = true;

        while (pending.Count > 0 && seen.Count < 64)
        {
            long ifd = pending.Dequeue();
            if (!seen.Add(ifd) || At(ifd, 2) is not { } countBytes) continue;
            int entries = U16(countBytes);
            if (At(ifd + 2, entries * 12L + 4) is not { } table) continue;

            long jpegOffset = 0, jpegLength = 0, stripOffset = 0, stripLength = 0;
            int compression = 0;
            var facts = new SortedDictionary<int, string>();
            int width = 0, height = 0, tileWidth = 0, tileHeight = 0, photometric = 0, samples = 0;
            long[] tileOffsets = [], tileLengths = [];

            long[] Longs(ReadOnlySpan<byte> entry, uint n)
            {
                if (n == 1) return [U32(entry[8..])];
                if (n > 65536 || At(U32(entry[8..]), n * 4L) is not { } list) return [];
                var result = new long[n];
                for (int k = 0; k < n; k++) result[k] = U32(list.AsSpan(k * 4));
                return result;
            }

            for (int i = 0; i < entries; i++)
            {
                var e = table.AsSpan(i * 12, 12);
                int tag = U16(e), type = U16(e[2..]);
                uint count = U32(e[4..]);
                long value = type == 3 && count == 1 ? U16(e[8..]) : U32(e[8..]);

                // width, height, bits, compression, photometric, samples, strips, tiles, DNG version
                if (report != null && tag is 256 or 257 or 258 or 259 or 262 or 277 or 279 or 322 or 323 or 325 or 50706)
                {
                    long size = type switch { 3 => 2, 4 => 4, _ => 1 };
                    var data = count * size <= 4 ? e[8..].ToArray() : At(value, Math.Min(count, 4096) * size);
                    if (data != null)
                    {
                        var numbers = Enumerable.Range(0, (int)Math.Min(count, data.Length / size))
                            .Select(k => size == 2 ? U16(data.AsSpan(k * 2)) : size == 4 ? (long)U32(data.AsSpan(k * 4)) : data[k]).ToList();
                        facts[tag] = tag is 279 or 325 ? $"{count} parts, {numbers.Sum()} bytes" : string.Join(",", numbers.Take(4));
                    }
                }

                switch (tag)
                {
                    case 256: width = (int)value; break;
                    case 257: height = (int)value; break;
                    case 262: photometric = (int)value; break;
                    case 277: samples = (int)value; break;
                    case 322: tileWidth = (int)value; break;
                    case 323: tileHeight = (int)value; break;
                    case 324 when type == 4: tileOffsets = Longs(e, count); break;
                    case 325 when type == 4: tileLengths = Longs(e, count); break;
                    case 259: compression = (int)value; break;
                    case 273 when count == 1: stripOffset = value; break;
                    case 279 when count == 1: stripLength = value; break;
                    case 274 when first: orientation = (int)value; break;
                    case 513: jpegOffset = value; break;
                    case 514: jpegLength = value; break;
                    case 330 or 34665:                              // SubIFDs, EXIF
                        if (count == 1) pending.Enqueue(value);
                        else if (count <= 16 && At(value, count * 4) is { } list)
                            for (int k = 0; k < count; k++) pending.Enqueue(U32(list.AsSpan(k * 4)));
                        break;
                }
            }

            report?.Add($"IFD {ifd}: " + string.Join("  ", facts.Select(f => $"{f.Key}={f.Value}")));
            pending.Enqueue(U32(table.AsSpan(entries * 12)));       // next IFD
            first = false;

            // Demosaiced raw data as JPEG XL tiles (DNG 1.7)
            if (compression == 52546 && photometric == 34892 && samples == 3
                && width is > 0 and <= 30000 && height is > 0 and <= 30000
                && tileWidth is > 0 and <= 4096 && tileHeight is > 0 and <= 4096
                && tileOffsets.Length == tileLengths.Length
                && tileOffsets.Length == (long)((width + tileWidth - 1) / tileWidth) * ((height + tileHeight - 1) / tileHeight))
                linear?.Add(new LinearDng.Tiles(width, height, tileWidth, tileHeight, tileOffsets, tileLengths));

            if (compression is 6 or 7 && stripLength > jpegLength) (jpegOffset, jpegLength) = (stripOffset, stripLength);
            if (jpegLength > best.Length && IsViewable(At(jpegOffset, Math.Min(jpegLength, 256 * 1024))))
                best = (jpegOffset, jpegLength);
        }

        return At(best.Offset, best.Length) is { } jpeg ? new Embedded(jpeg, orientation) : null;
    }

    // Raw sensor data also uses "JPEG" (lossless, SOF3): accept only normal JPEGs.
    private static bool IsViewable(byte[]? d)
    {
        if (d == null || d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8) return false;
        for (int i = 2; i + 4 <= d.Length;)
        {
            if (d[i] != 0xFF) return false;
            byte marker = d[i + 1];
            if (marker == 0xFF) { i++; continue; }
            if (marker is 0xC0 or 0xC1 or 0xC2) return true;
            if (marker is 0xC3 or 0xDA) return false;
            i += 2 + ((d[i + 2] << 8) | d[i + 3]);
        }
        return false;
    }
}
