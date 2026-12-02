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
        using Tiff tiff = Tiff.Open(path, append && File.Exists(path) ? "a" : "w") ?? throw new IOException("Cannot create TIFF.");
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