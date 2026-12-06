using BitMiracle.LibTiff.Classic;

namespace JGraph.Imaging.Codecs;

/// <summary>TIFF pages with native grayscale/indexed samples and palettes.</summary>
public static class TiffCodec
{
    public static bool IsTiff(string path) => Path.GetExtension(path).ToLowerInvariant() is ".tif" or ".tiff";

    public static (ImageBuffer Image, double[,]? Map, ImageBuffer? Alpha) Read(string path, int page = 0)
    {
        using Tiff tiff = Tiff.Open(path, "r") ?? throw new InvalidDataException("Cannot open TIFF.");
        if (page < 0 || page > short.MaxValue || !tiff.SetDirectory((short)page))
            throw new ArgumentOutOfRangeException(nameof(page));
        int width = tiff.GetField(TiffTag.IMAGEWIDTH)[0].ToInt(), height = tiff.GetField(TiffTag.IMAGELENGTH)[0].ToInt();
        int bits = tiff.GetFieldDefaulted(TiffTag.BITSPERSAMPLE)[0].ToInt();
        int samples = tiff.GetFieldDefaulted(TiffTag.SAMPLESPERPIXEL)[0].ToInt();
        int photo = tiff.GetField(TiffTag.PHOTOMETRIC)[0].ToInt();
        bool palette = photo == (int)Photometric.PALETTE;
        double[,]? map = null;
        if (palette)
        {
            FieldValue[] fields = tiff.GetField(TiffTag.COLORMAP);
            map = new double[1 << bits, 3];
            for (int c = 0; c < 3; c++)
            {
                short[] channel = fields[c].ToShortArray();
                for (int i = 0; i < map.GetLength(0); i++)
                    map[i, c] = (ushort)channel[i] / 65535.0;
            }
        }
        // CMYK (5), CIELab (8) and ICCLab (9) pages keep their samples, as readtif answers them (open item 352).
        bool direct = !tiff.IsTiled() && bits is 1 or 2 or 4 or 8 or 16 && (palette || photo is 0 or 1 or 2 or 5 or 8 or 9);
        int channels = palette || photo is 0 or 1 ? 1 : photo == 5 ? Math.Max(1, samples) : 3;
        var image = new ImageBuffer(height, width, channels) { Class = bits == 16 ? ImageClass.UInt16 : bits == 1 && !palette ? ImageClass.Logical : ImageClass.UInt8 };
        ImageBuffer? alpha = samples > channels && !palette ? new ImageBuffer(height, width, 1) { Class = image.Class } : null;
        try
        {
            if (!direct)
            {
                if (palette || bits > 8)
                    throw new InvalidDataException("This TIFF layout cannot preserve its native samples.");
                int[] raster = new int[checked(width * height)];
                if (!tiff.ReadRGBAImageOriented(width, height, raster, Orientation.TOPLEFT))
                    throw new InvalidDataException("Cannot decode TIFF pixels.");
                for (int p = 0; p < raster.Length; p++)
                {
                    image.Pixels[p * channels] = Tiff.GetR(raster[p]) / 255.0;
                    if (channels == 3)
                    {
                        image.Pixels[p * 3 + 1] = Tiff.GetG(raster[p]) / 255.0;
                        image.Pixels[p * 3 + 2] = Tiff.GetB(raster[p]) / 255.0;
                    }
                    if (alpha is not null)
                        alpha.Pixels[p] = Tiff.GetA(raster[p]) / 255.0;
                }
            }
            else
            {
                bool separate = tiff.GetFieldDefaulted(TiffTag.PLANARCONFIG)[0].ToInt() == (int)PlanarConfig.SEPARATE;
                byte[] scan = new byte[tiff.ScanlineSize()];
                for (int r = 0; r < height; r++)
                for (short plane = 0; plane < (separate ? samples : 1); plane++)
                {
                    if (!tiff.ReadScanline(scan, r, plane))
                        throw new InvalidDataException("Truncated TIFF scanline.");
                    for (int x = 0; x < width; x++)
                    for (int channel = 0; channel < (separate ? 1 : samples); channel++)
                    {
                        int c = separate ? plane : channel, sample = separate ? x : x * samples + channel;
                        int raw = bits == 16 ? BitConverter.ToUInt16(scan, sample * 2) : bits == 8 ? scan[sample] : (scan[sample * bits / 8] >> (8 - bits - (sample * bits % 8))) & ((1 << bits) - 1);
                        if (photo == 8 && bits is 8 or 16)
                        {
                            // readtif's cielab2icclab: a* and b* move by half the range; a 16-bit L* is scaled to 65280.
                            raw = c is 1 or 2 ? raw ^ (bits == 16 ? 0x8000 : 0x80)
                                : c == 0 && bits == 16 ? (int)Math.Round(raw * (65280.0 / 65535), MidpointRounding.AwayFromZero) : raw;
                        }

                        double normalized = raw / (palette ? bits == 16 ? 65535.0 : 255.0 : (1 << bits) - 1.0);
                        if (c < channels)
                            image.Pixels[(r * width + x) * channels + c] = photo == 0 ? 1 - normalized : normalized;
                        else if (c == channels && alpha is not null)
                            alpha.Pixels[r * width + x] = normalized;
                    }
                }
            }
            return (image, map, alpha);
        }
        catch { image.Dispose(); alpha?.Dispose(); throw; }
    }

    /// <summary>A page's photometric interpretation (8 is CIELab, which readtif warns about converting).</summary>
    public static int PhotometricOf(string path, int page = 0)
    {
        using Tiff tiff = Tiff.Open(path, "r") ?? throw new InvalidDataException("Cannot open TIFF.");
        return page >= 0 && page <= short.MaxValue && tiff.SetDirectory((short)page)
            ? tiff.GetFieldDefaulted(TiffTag.PHOTOMETRIC)?[0].ToInt() ?? -1
            : -1;
    }

    /// <summary>
    /// Every page's tags as R2025b's imtifinfo reports them (open item 352, ADR 0389), with the TIFF
    /// defaults for a tag the page does not hold.
    /// </summary>
    public static IReadOnlyList<TiffPageInfo> Describe(string path)
    {
        byte[] head = new byte[4];
        using (FileStream stream = File.OpenRead(path))
        {
            stream.ReadExactly(head);
        }

        // "c" keeps libtiff from chopping one uncompressed strip into 8 KB strips, so RowsPerStrip is the file's.
        using Tiff tiff = Tiff.Open(path, "rc") ?? throw new InvalidDataException("Cannot open TIFF.");
        var pages = new List<TiffPageInfo>();
        short page = 0;
        do
        {
            int Int(TiffTag tag, int fallback) => tiff.GetField(tag) is { Length: > 0 } f ? f[0].ToInt() : fallback;
            double? Real(TiffTag tag) => tiff.GetField(tag) is { Length: > 0 } f ? f[0].ToDouble() : null;
            long[] Longs(TiffTag tag)
            {
                if (tiff.GetField(tag) is not { Length: > 0 } f)
                {
                    return [];
                }

                return f[0].Value switch
                {
                    long[] l => l,
                    ulong[] ul => [.. ul.Select(static v => (long)v)],
                    int[] i => [.. i.Select(static v => (long)v)],
                    uint[] ui => [.. ui.Select(static v => (long)v)],
                    _ => f.Length > 1 ? [f[1].ToLong()] : [f[0].ToLong()],
                };
            }

            int samples = Int(TiffTag.SAMPLESPERPIXEL, 1);
            int bits = Int(TiffTag.BITSPERSAMPLE, 1);
            int photometric = Int(TiffTag.PHOTOMETRIC, -1);
            double[,]? colormap = null;
            if (photometric == (int)Photometric.PALETTE && tiff.GetField(TiffTag.COLORMAP) is { Length: >= 3 } fields)
            {
                colormap = new double[1 << bits, 3];
                for (int c = 0; c < 3; c++)
                {
                    short[] channel = fields[c].ToShortArray();
                    for (int i = 0; i < colormap.GetLength(0) && i < channel.Length; i++)
                    {
                        colormap[i, c] = (ushort)channel[i] / 65535.0;
                    }
                }
            }

            byte[]? jpegTables = tiff.GetField(TiffTag.JPEGTABLES) is { Length: >= 2 } tables ? tables[1].GetBytes() : null;
            bool tiled = tiff.IsTiled();
            pages.Add(new TiffPageInfo(
                Width: Int(TiffTag.IMAGEWIDTH, 0),
                Height: Int(TiffTag.IMAGELENGTH, 0),
                BitsPerSample: bits,
                SamplesPerPixel: samples,
                Compression: Int(TiffTag.COMPRESSION, 1),
                Photometric: photometric,
                StripOffsets: tiled ? [] : Longs(TiffTag.STRIPOFFSETS),
                StripByteCounts: tiled ? [] : Longs(TiffTag.STRIPBYTECOUNTS),
                RowsPerStrip: tiled ? null : Int(TiffTag.ROWSPERSTRIP, int.MaxValue),
                XResolution: Real(TiffTag.XRESOLUTION),
                YResolution: Real(TiffTag.YRESOLUTION),
                ResolutionUnit: Int(TiffTag.RESOLUTIONUNIT, 2),
                Colormap: colormap,
                PlanarConfiguration: Int(TiffTag.PLANARCONFIG, 1),
                TileWidth: tiled ? Int(TiffTag.TILEWIDTH, 0) : null,
                TileLength: tiled ? Int(TiffTag.TILELENGTH, 0) : null,
                TileOffsets: tiled ? Longs(TiffTag.TILEOFFSETS) : [],
                TileByteCounts: tiled ? Longs(TiffTag.TILEBYTECOUNTS) : [],
                Orientation: Int(TiffTag.ORIENTATION, 1),
                NewSubFileType: Int(TiffTag.SUBFILETYPE, 0),
                FillOrder: Int(TiffTag.FILLORDER, 1),
                Thresholding: Int(TiffTag.THRESHHOLDING, 1),
                Offset: tiff.CurrentDirOffset(),
                Description: tiff.GetField(TiffTag.IMAGEDESCRIPTION) is { Length: > 0 } d ? d[0].ToString() : null,
                JpegTables: jpegTables,
                BigEndian: tiff.IsBigEndian(),
                Signature: head));
            page++;
        }
        while (tiff.ReadDirectory());

        return pages;
    }

    public static int FrameCount(string path)
    {
        using Tiff tiff = Tiff.Open(path, "r") ?? throw new InvalidDataException("Cannot open TIFF.");
        return tiff.NumberOfDirectories();
    }

    public static void Write(string path, ImageBuffer image, bool append = false, double[,]? map = null) =>
        Write(path, image, append, map, null);

    /// <summary>
    /// Writes a page with writetif's options when <paramref name="options"/> is given (open item 352,
    /// ADR 0389): its compression, strip height (by default 8192 bytes' worth of samples a row, which
    /// is <c>floor(8192 / (width * samples))</c> rows whatever the depth), resolution, description and
    /// colour space. Without options the page is LZW with libtiff's strips and no resolution, as before.
    /// </summary>
    public static void Write(string path, ImageBuffer image, bool append, double[,]? map, TiffWriteOptions? options)
    {
        bool fresh = !(append && File.Exists(path));
        WritePage(path, image, fresh, map, options);
        byte[] written = File.ReadAllBytes(path);
        byte[] laidOut = ShortByteCounts(fresh ? CloseHeaderGap(written) : written);
        if (!ReferenceEquals(laidOut, written))
        {
            File.WriteAllBytes(path, laidOut);
        }
    }

    /// <summary>
    /// libtiff.net leaves eight unused bytes after a new file's eight-byte header (a BigTIFF header's
    /// room) and puts the first strip at 16; libtiff, as R2025b's wtifc runs it, puts it at 8. Takes
    /// the gap out and moves every offset in the file's directories back by eight, so StripOffsets,
    /// Offset and FileSize read as R2025b's (open item 363, ADR 0400). A file that does not have the
    /// gap, or whose directories are not the classic little-endian kind libtiff.net writes, is
    /// answered unchanged.
    /// </summary>
    private static byte[] CloseHeaderGap(byte[] file)
    {
        const int Gap = 8;
        if (!IsClassicLittleEndian(file) || file.Length < 16 || file.AsSpan(8, Gap).ContainsAnyExcept((byte)0))
        {
            return file;
        }

        // Walk every directory first: a pointer into the gap, or one past the end, leaves the file alone.
        var directories = new List<int>();
        long next = ReadU32(file, 4);
        while (next != 0)
        {
            if (next < 16 || next + 2 > file.Length || directories.Contains((int)next) || directories.Count > 65535)
            {
                return file;
            }

            directories.Add((int)next);
            int count = ReadU16(file, (int)next);
            if (next + 2 + (12L * count) + 4 > file.Length)
            {
                return file;
            }

            next = ReadU32(file, (int)next + 2 + (12 * count));
        }

        foreach (int directory in directories)
        {
            int count = ReadU16(file, directory);
            for (int e = 0; e < count; e++)
            {
                int entry = directory + 2 + (12 * e);
                int tag = ReadU16(file, entry), type = ReadU16(file, entry + 2);
                long values = ReadU32(file, entry + 4);
                int width = type switch { 1 or 2 or 6 or 7 => 1, 3 or 8 => 2, 4 or 9 or 11 or 13 => 4, 5 or 10 or 12 => 8, _ => 0 };
                if (width == 0)
                {
                    return file;
                }

                long bytes = values * width;
                int at = entry + 8;
                if (bytes > 4)
                {
                    long offset = ReadU32(file, at);
                    if (offset < 16 || offset + bytes > file.Length)
                    {
                        return file;
                    }

                    WriteU32(file, at, (uint)(offset - Gap));
                    at = (int)offset;
                }

                // The tags whose values are themselves places in the file: strips, tiles, free space,
                // sub-directories, a JPEG stream.
                if (tag is 273 or 288 or 324 or 330 or 513 && type is 3 or 4 or 13)
                {
                    for (int v = 0; v < values; v++)
                    {
                        if (type == 3)
                        {
                            int place = ReadU16(file, at + (2 * v));
                            WriteU16(file, at + (2 * v), place >= 16 ? place - Gap : place);
                        }
                        else
                        {
                            long place = ReadU32(file, at + (4 * v));
                            WriteU32(file, at + (4 * v), (uint)(place >= 16 ? place - Gap : place));
                        }
                    }
                }
            }

            int link = directory + 2 + (12 * count);
            long following = ReadU32(file, link);
            WriteU32(file, link, (uint)(following == 0 ? 0 : following - Gap));
        }

        WriteU32(file, 4, (uint)(directories.Count == 0 ? 0 : directories[0] - Gap));
        byte[] closed = new byte[file.Length - Gap];
        file.AsSpan(0, 8).CopyTo(closed);
        file.AsSpan(16).CopyTo(closed.AsSpan(8));
        return closed;
    }

    private static bool IsClassicLittleEndian(byte[] file) =>
        file.Length >= 8 && file[0] == (byte)'I' && file[1] == (byte)'I' && ReadU16(file, 2) == 42;

    /// <summary>
    /// libtiff writes a page's StripByteCounts as SHORT values when it has more than one strip and every
    /// count fits in sixteen bits, and libtiff.net as LONG; with three strips or more that is the
    /// difference of the values' room after the directory (R2025b's file is that much shorter). libtiff
    /// also writes a resolution in lowest terms. Rewrites the last directory, when it and its values
    /// close the file, with SHORT counts, fractions in lowest terms and its values after it in libtiff's
    /// order (open item 363, ADR 0400). Anything else is answered unchanged.
    /// </summary>
    private static byte[] ShortByteCounts(byte[] file)
    {
        if (!IsClassicLittleEndian(file))
        {
            return file;
        }

        // The last directory of the chain.
        long at = ReadU32(file, 4), last = 0;
        int guard = 0;
        while (at != 0)
        {
            if (at < 8 || at + 6 > file.Length || ++guard > 65536)
            {
                return file;
            }

            last = at;
            int n = ReadU16(file, (int)at);
            if (at + 2 + (12L * n) + 4 > file.Length)
            {
                return file;
            }

            at = ReadU32(file, (int)at + 2 + (12 * n));
        }

        if (last == 0)
        {
            return file;
        }

        int start = (int)last, count = ReadU16(file, start), dataStart = start + 2 + (12 * count) + 4;
        var entries = new List<(int Tag, int Type, long Values, byte[] Payload)>(count);
        bool rewrite = false;
        for (int e = 0; e < count; e++)
        {
            int entry = start + 2 + (12 * e);
            int tag = ReadU16(file, entry), type = ReadU16(file, entry + 2);
            long values = ReadU32(file, entry + 4);
            int width = type switch { 1 or 2 or 6 or 7 => 1, 3 or 8 => 2, 4 or 9 or 11 or 13 => 4, 5 or 10 or 12 => 8, _ => 0 };
            long bytes = values * width;
            if (width == 0 || bytes > int.MaxValue)
            {
                return file;
            }

            int from = entry + 8;
            if (bytes > 4)
            {
                long offset = ReadU32(file, from);
                if (offset < dataStart || offset + bytes > file.Length)
                {
                    return file;
                }

                from = (int)offset;
            }

            byte[] payload = file.AsSpan(from, (int)bytes).ToArray();
            if (type == 5)
            {
                rewrite |= LowestTerms(payload);
            }

            if (tag == 279 && type == 4 && values > 1)
            {
                var shorts = new byte[values * 2];
                bool fits = true;
                for (int v = 0; v < values && fits; v++)
                {
                    long countOf = ReadU32(payload, 4 * v);
                    fits = countOf <= ushort.MaxValue;
                    WriteU16(shorts, 2 * v, (int)countOf);
                }

                if (fits)
                {
                    entries.Add((tag, 3, values, shorts));
                    rewrite = true;
                    continue;
                }
            }

            entries.Add((tag, type, values, payload));
        }

        if (!rewrite)
        {
            return file;
        }

        // The directory keeps its entries; the values too long for an entry follow it, each at an even
        // place, in the order of libtiff's field bits (the resolution before the strips' counts, the
        // counts before their offsets, the tags libtiff keeps as custom fields last).
        using var tail = new MemoryStream();
        var directory = new byte[2 + (12 * count) + 4];
        WriteU16(directory, 0, count);
        WriteU32(directory, 2 + (12 * count), 0);
        tail.Write(directory);
        foreach (int e in Enumerable.Range(0, count).OrderBy(e => LibtiffFieldRank(entries[e].Tag)).ThenBy(e => entries[e].Tag))
        {
            (int tag, int type, long values, byte[] payload) = entries[e];
            int entry = 2 + (12 * e);
            WriteU16(directory, entry, tag);
            WriteU16(directory, entry + 2, type);
            WriteU32(directory, entry + 4, (uint)values);
            if (payload.Length <= 4)
            {
                payload.CopyTo(directory, entry + 8);
                continue;
            }

            if (((start + tail.Length) & 1) != 0)
            {
                tail.WriteByte(0);
            }

            WriteU32(directory, entry + 8, (uint)(start + tail.Length));
            tail.Write(payload);
        }

        byte[] laidOut = new byte[start + tail.Length];
        file.AsSpan(0, start).CopyTo(laidOut);
        tail.ToArray().CopyTo(laidOut, start);
        directory.CopyTo(laidOut, start);
        return laidOut;
    }

    /// <summary>
    /// Puts each unsigned fraction of a RATIONAL value in lowest terms, as libtiff writes 72 (72/1);
    /// libtiff.net scales by 2^24 (1207959552/16777216). True when one changed.
    /// </summary>
    private static bool LowestTerms(byte[] payload)
    {
        bool changed = false;
        for (int at = 0; at + 8 <= payload.Length; at += 8)
        {
            long numerator = ReadU32(payload, at), denominator = ReadU32(payload, at + 4);
            long common = (long)System.Numerics.BigInteger.GreatestCommonDivisor(numerator, denominator);
            if (common > 1)
            {
                WriteU32(payload, at, (uint)(numerator / common));
                WriteU32(payload, at + 4, (uint)(denominator / common));
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>The order libtiff's directory writer visits a tag in: its FIELD_ bit, custom tags last.</summary>
    private static int LibtiffFieldRank(int tag) => tag switch
    {
        256 or 257 => 1,
        282 or 283 => 3,
        286 or 287 => 4,
        254 => 5,
        258 => 6,
        259 => 7,
        262 => 8,
        263 => 9,
        266 => 10,
        274 => 15,
        277 => 16,
        278 => 17,
        280 => 18,
        281 => 19,
        284 => 20,
        296 => 22,
        297 => 23,
        279 => 24,
        273 => 25,
        320 => 26,
        338 => 31,
        339 => 32,
        _ => 100,
    };

    private static int ReadU16(byte[] file, int at) => file[at] | (file[at + 1] << 8);

    private static long ReadU32(byte[] file, int at) => (uint)(file[at] | (file[at + 1] << 8) | (file[at + 2] << 16) | (file[at + 3] << 24));

    private static void WriteU16(byte[] file, int at, int value)
    {
        file[at] = (byte)value;
        file[at + 1] = (byte)(value >> 8);
    }

    private static void WriteU32(byte[] file, int at, uint value)
    {
        file[at] = (byte)value;
        file[at + 1] = (byte)(value >> 8);
        file[at + 2] = (byte)(value >> 16);
        file[at + 3] = (byte)(value >> 24);
    }

    private static void WritePage(string path, ImageBuffer image, bool fresh, double[,]? map, TiffWriteOptions? options)
    {
        using Tiff tiff = Tiff.Open(path, fresh ? "w" : "a") ?? throw new IOException("Cannot create TIFF.");
        // A logical picture is a 1-bit file, as R2025b's writetif writes it: CCITT 1D, white is zero, and
        // no palette even when a map is given; it reads back logical (open item 344, ADR 0380).
        if (image.Class == ImageClass.Logical && image.Channels == 1)
        {
            WriteOneBit(tiff, image, options);
            return;
        }

        int bits = image.Class == ImageClass.UInt16 ? 16 : 8, samples = map is null ? image.Channels : 1;
        tiff.SetField(TiffTag.IMAGEWIDTH, image.Width);
        tiff.SetField(TiffTag.IMAGELENGTH, image.Height);
        tiff.SetField(TiffTag.SAMPLESPERPIXEL, samples);
        tiff.SetField(TiffTag.BITSPERSAMPLE, bits);
        tiff.SetField(TiffTag.ORIENTATION, Orientation.TOPLEFT);
        tiff.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
        Photometric photometric = map is not null ? Photometric.PALETTE
            : samples == 1 ? Photometric.MINISBLACK : samples == 4 ? Photometric.SEPARATED : Photometric.RGB;
        if (options?.Photometric is int forced && samples == 3)
        {
            photometric = (Photometric)forced;
        }

        tiff.SetField(TiffTag.PHOTOMETRIC, photometric);
        if (photometric == Photometric.SEPARATED)
        {
            tiff.SetField(TiffTag.INKSET, InkSet.CMYK);
        }

        if (options is null)
        {
            tiff.SetField(TiffTag.COMPRESSION, Compression.LZW);
            tiff.SetField(TiffTag.ROWSPERSTRIP, tiff.DefaultStripSize(0));
        }
        else
        {
            SetOptions(tiff, options, image.Width, samples);
        }
        if (map is not null)
        {
            short[][] colors = [new short[1 << bits], new short[1 << bits], new short[1 << bits]];
            for (int i = 0; i < map.GetLength(0); i++)
            for (int c = 0; c < 3; c++)
                colors[c][i] = unchecked((short)(ushort)Math.Round(Math.Clamp(map[i, c], 0, 1) * 65535));
            tiff.SetField(TiffTag.COLORMAP, colors[0], colors[1], colors[2]);
        }
        byte[] row = new byte[image.Width * samples * (bits / 8)];
        for (int r = 0; r < image.Height; r++)
        {
            for (int x = 0; x < image.Width * samples; x++)
            {
                double value = image.Pixels[r * image.Width * image.Channels + x];
                int raw = map is not null && image.Class == ImageClass.Double ? (int)value - 1 : (int)Math.Round(Math.Clamp(value, 0, 1) * ((1 << bits) - 1));
                if (bits == 8)
                    row[x] = (byte)raw;
                else
                {
                    row[x * 2] = (byte)raw;
                    row[x * 2 + 1] = (byte)(raw >> 8);
                }
            }
            if (!tiff.WriteScanline(row, r))
                throw new IOException("Cannot write TIFF scanline.");
        }
        if (!tiff.WriteDirectory())
            throw new IOException("Cannot write TIFF directory.");
    }

    /// <summary>The compression, strips, resolution and description writetif's options ask for.</summary>
    private static void SetOptions(Tiff tiff, TiffWriteOptions options, int width, int samples)
    {
        Compression compression = options.Compression switch
        {
            "none" => Compression.NONE,
            "ccitt" => Compression.CCITTRLE,
            "fax3" => Compression.CCITTFAX3,
            "fax4" => Compression.CCITTFAX4,
            "lzw" => Compression.LZW,
            "deflate" => Compression.ADOBE_DEFLATE,
            "jpeg" => Compression.JPEG,
            _ => Compression.PACKBITS,
        };
        tiff.SetField(TiffTag.COMPRESSION, compression);
        if (compression == Compression.JPEG)
        {
            tiff.SetField(TiffTag.JPEGQUALITY, 75);
        }

        int rows = options.RowsPerStrip ?? Math.Max(1, 8192 / Math.Max(1, width * samples));
        tiff.SetField(TiffTag.ROWSPERSTRIP, rows);
        tiff.SetField(TiffTag.XRESOLUTION, options.XResolution);
        tiff.SetField(TiffTag.YRESOLUTION, options.YResolution);
        tiff.SetField(TiffTag.RESOLUTIONUNIT, ResUnit.INCH);
        if (!string.IsNullOrEmpty(options.Description))
        {
            tiff.SetField(TiffTag.IMAGEDESCRIPTION, options.Description);
        }
    }

    private static void WriteOneBit(Tiff tiff, ImageBuffer image, TiffWriteOptions? options)
    {
        tiff.SetField(TiffTag.IMAGEWIDTH, image.Width);
        tiff.SetField(TiffTag.IMAGELENGTH, image.Height);
        tiff.SetField(TiffTag.SAMPLESPERPIXEL, 1);
        tiff.SetField(TiffTag.BITSPERSAMPLE, 1);
        tiff.SetField(TiffTag.ORIENTATION, Orientation.TOPLEFT);
        tiff.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
        tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISWHITE);
        if (options is null)
        {
            tiff.SetField(TiffTag.COMPRESSION, Compression.CCITTRLE);
            tiff.SetField(TiffTag.ROWSPERSTRIP, image.Height);
        }
        else
        {
            SetOptions(tiff, options, image.Width, 1);
        }
        byte[] row = new byte[(image.Width + 7) / 8];
        for (int r = 0; r < image.Height; r++)
        {
            Array.Clear(row);
            for (int x = 0; x < image.Width; x++)
            {
                // White is zero: a set bit is a false (black) pixel.
                if (image.Pixels[(r * image.Width) + x] == 0)
                    row[x / 8] |= (byte)(0x80 >> (x % 8));
            }
            if (!tiff.WriteScanline(row, r))
                throw new IOException("Cannot write TIFF scanline.");
        }
        if (!tiff.WriteDirectory())
            throw new IOException("Cannot write TIFF directory.");
    }
}

/// <summary>writetif's options for one page (open item 352, ADR 0389).</summary>
/// <param name="Compression">packbits, ccitt, deflate, fax3, fax4, jpeg, lzw or none.</param>
/// <param name="Description">The ImageDescription tag, or null.</param>
/// <param name="XResolution">The XResolution tag (dots an inch).</param>
/// <param name="YResolution">The YResolution tag (dots an inch).</param>
/// <param name="RowsPerStrip">The RowsPerStrip tag, or null for 8192 bytes' worth of rows.</param>
/// <param name="Photometric">A three-sample page's photometric interpretation when not RGB (8 CIELab, 9 ICCLab), or null.</param>
public sealed record TiffWriteOptions(
    string Compression, string? Description, double XResolution, double YResolution, int? RowsPerStrip, int? Photometric);

/// <summary>One page's tags as imtifinfo reports them (open item 352, ADR 0389).</summary>
public sealed record TiffPageInfo(
    int Width, int Height, int BitsPerSample, int SamplesPerPixel, int Compression, int Photometric,
    long[] StripOffsets, long[] StripByteCounts, int? RowsPerStrip, double? XResolution, double? YResolution,
    int ResolutionUnit, double[,]? Colormap, int PlanarConfiguration, int? TileWidth, int? TileLength,
    long[] TileOffsets, long[] TileByteCounts, int Orientation, int NewSubFileType, int FillOrder, int Thresholding,
    long Offset, string? Description, byte[]? JpegTables, bool BigEndian, byte[] Signature);