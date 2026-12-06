using System.Buffers.Binary;

namespace JGraph.Imaging.Codecs;

/// <summary>One frame of a GIF file, as imgifinfo describes it and gifread decodes it.</summary>
/// <param name="Left">The frame's left edge, zero-based.</param>
/// <param name="Top">The frame's top edge, zero-based.</param>
/// <param name="Width">The frame's width.</param>
/// <param name="Height">The frame's height.</param>
/// <param name="Indices">The frame's indices, row by row.</param>
/// <param name="Table">The colour table the frame uses: its own, the file's, or black and white.</param>
/// <param name="TableKind">1 the file's (global) table, 2 the frame's own (local), 3 the default.</param>
/// <param name="BitDepth">The bits of the table the frame uses.</param>
/// <param name="Transparent">The transparent index, or null when the frame has none.</param>
/// <param name="Disposal">The disposal method of the frame's graphic control block, or null without one.</param>
/// <param name="Delay">The delay of the frame's graphic control block in hundredths, or null without one.</param>
/// <param name="Interlaced">Whether the frame's rows are stored interlaced.</param>
public sealed record GifFrame(
    int Left, int Top, int Width, int Height, byte[] Indices, double[,] Table, int TableKind, int BitDepth,
    int? Transparent, int? Disposal, int? Delay = null, bool Interlaced = false);

/// <summary>
/// What imgifinfo reads from a GIF's header and comment blocks (open item 352, ADR 0389): the version,
/// the background index (null without a global table), the aspect byte, and the comment text as its
/// loop reads it (the first size byte skipped, then every byte up to a zero).
/// </summary>
public sealed record GifHeader(string Signature, string Version, int? Background, int Aspect, string? Comment);

/// <summary>
/// GIF files read as R2025b's readgif reads them (open item 344, ADR 0380): the frames' indices and the
/// first frame's colour table, a later frame composed over the earlier ones by its disposal method and
/// transparent index, and recast onto the first frame's table when the frames' tables differ.
/// </summary>
/// <remarks>
/// readgif.m and imgifinfo.m are transcribed: the canvas is the frames' bounding box; the first frame is
/// placed as it is; a later frame's disposal method (none written means RestorePrevious) says what its
/// transparent pixels show (the background index when the file has a global table, the previous
/// frame, or the last frame not disposed). When not every frame uses the global table (or not every
/// one the default table), a frame is painted through its own table and matched back onto the first
/// frame's, where R2025b calls rgb2ind; the nearest colour is taken here (the first of equals), which
/// is rgb2ind's answer for a colour the table holds and not measured for one it does not.
/// </remarks>
public static class GifFile
{
    /// <summary>True when the bytes begin with a GIF signature.</summary>
    public static bool IsGif(byte[] bytes) =>
        bytes is { Length: >= 6 } && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F';

    /// <summary>The file's frames, with the background index when the file has a global table.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a GIF or hold no frame.</exception>
    public static (IReadOnlyList<GifFrame> Frames, int? Background) Parse(byte[] bytes)
    {
        if (!IsGif(bytes) || bytes.Length < 13)
        {
            throw new InvalidDataException("Not a GIF file.");
        }

        int packed = bytes[10];
        bool hasGlobal = (packed & 0x80) != 0;
        int globalBits = (packed & 7) + 1;
        int at = 13;
        double[,]? global = null;
        if (hasGlobal)
        {
            global = Table(bytes, ref at, globalBits);
        }

        int? background = hasGlobal ? bytes[11] : null;
        var frames = new List<GifFrame>();
        int? pendingTransparent = null;
        int? pendingDisposal = null;
        int? pendingDelay = null;
        while (at < bytes.Length)
        {
            int separator = bytes[at++];
            if (separator == 0x3B)
            {
                break;
            }

            if (separator == 0x21)
            {
                if (at >= bytes.Length)
                {
                    break;
                }

                int label = bytes[at++];
                if (label == 0xF9 && at + 5 <= bytes.Length)
                {
                    int flags = bytes[at + 1];
                    pendingDisposal = (flags >> 2) & 7;
                    pendingTransparent = (flags & 1) != 0 ? bytes[at + 4] : null;
                    pendingDelay = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 2));
                }

                SkipBlocks(bytes, ref at);
                continue;
            }

            if (separator != 0x2C || at + 9 > bytes.Length)
            {
                break;
            }

            int left = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));
            int top = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 2));
            int width = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 4));
            int height = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 6));
            int local = bytes[at + 8];
            at += 9;
            double[,] table;
            int kind;
            int bits;
            if ((local & 0x80) != 0)
            {
                bits = (local & 7) + 1;
                table = Table(bytes, ref at, bits);
                kind = 2;
            }
            else if (global is not null)
            {
                bits = globalBits;
                table = global;
                kind = 1;
            }
            else
            {
                bits = 1;
                table = new double[,] { { 0, 0, 0 }, { 1, 1, 1 } };
                kind = 3;
            }

            int minimum = at < bytes.Length ? bytes[at++] : 2;
            var data = new List<byte>();
            while (at < bytes.Length)
            {
                int size = bytes[at++];
                if (size == 0)
                {
                    break;
                }

                int take = Math.Min(size, bytes.Length - at);
                data.AddRange(bytes.AsSpan(at, take).ToArray());
                at += take;
            }

            byte[] indices = Lzw([.. data], minimum, width * height);
            if ((local & 0x40) != 0)
            {
                indices = Deinterlace(indices, width, height);
            }

            frames.Add(new GifFrame(left, top, width, height, indices, table, kind, bits, pendingTransparent, pendingDisposal,
                pendingDelay, (local & 0x40) != 0));
            pendingTransparent = null;
            pendingDisposal = null;
            pendingDelay = null;
        }

        if (frames.Count == 0)
        {
            throw new InvalidDataException("The GIF file holds no image.");
        }

        return (frames, background);
    }

    /// <summary>
    /// readgif's answer for one frame (zero-based): the composed canvas of indices, as uint8, and the
    /// first frame's colour table.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The frame is past the file's last.</exception>
    public static (ImageBuffer Indices, double[,] Map) Read(byte[] bytes, int frame)
    {
        int count = Parse(bytes).Frames.Count;
        if (frame < 0 || frame >= count)
        {
            throw new ArgumentOutOfRangeException(nameof(frame), frame, $"The file has {count} frame(s).");
        }

        (IReadOnlyList<byte[]> canvases, double[,] map, int height, int width) = Compose(bytes, frame);
        return (CanvasImage(canvases[frame], height, width), map);
    }

    /// <summary>
    /// readgif's answer for several frames (zero-based, in the order asked, repeats allowed): each
    /// frame's composed canvas of indices as a uint8 page, the canvas's height and width, and the first
    /// frame's colour table. The caller checks the frames are in range.
    /// </summary>
    public static (IReadOnlyList<ImageBuffer> Pages, double[,] Map) ReadFrames(byte[] bytes, IReadOnlyList<int> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        int last = frames.Count == 0 ? 0 : frames.Max();
        (IReadOnlyList<byte[]> canvases, double[,] map, int height, int width) = Compose(bytes, last);
        var pages = new List<ImageBuffer>(frames.Count);
        foreach (int frame in frames)
        {
            pages.Add(CanvasImage(canvases[frame], height, width));
        }

        return (pages, map);
    }

    /// <summary>The number of frames the file holds.</summary>
    public static int FrameCount(byte[] bytes) => Parse(bytes).Frames.Count;

    /// <summary>
    /// imgifinfo's file-level answers: the signature and version, the background index (null without a
    /// global table), the aspect byte, and the comment text, read as imgifinfo reads a comment block
    /// (its first size byte skipped, then every byte up to a zero, several blocks joined).
    /// </summary>
    public static GifHeader Describe(byte[] bytes)
    {
        if (!IsGif(bytes) || bytes.Length < 13)
        {
            throw new InvalidDataException("Not a GIF file.");
        }

        string signature = System.Text.Encoding.Latin1.GetString(bytes, 0, 3);
        string version = System.Text.Encoding.Latin1.GetString(bytes, 3, 3);
        int packed = bytes[10];
        bool hasGlobal = (packed & 0x80) != 0;
        int at = 13 + (hasGlobal ? 3 * (1 << ((packed & 7) + 1)) : 0);
        var comment = new System.Text.StringBuilder();
        bool anyComment = false;
        while (at < bytes.Length)
        {
            int separator = bytes[at++];
            if (separator == 0x3B)
            {
                break;
            }

            if (separator == 0x21 && at < bytes.Length)
            {
                int label = bytes[at++];
                if (label == 0xFE)
                {
                    at++; // imgifinfo's "pointer": the first size byte
                    while (at < bytes.Length && bytes[at] != 0)
                    {
                        comment.Append((char)bytes[at++]);
                        anyComment = true;
                    }

                    at++;
                    continue;
                }

                SkipBlocks(bytes, ref at);
                continue;
            }

            if (separator != 0x2C || at + 9 > bytes.Length)
            {
                break;
            }

            int local = bytes[at + 8];
            at += 9;
            if ((local & 0x80) != 0)
            {
                at += 3 * (1 << ((local & 7) + 1));
            }

            at++;
            SkipBlocks(bytes, ref at);
        }

        return new GifHeader(signature, version, hasGlobal ? bytes[11] : null, bytes[12], anyComment ? comment.ToString() : null);
    }

    private static ImageBuffer CanvasImage(byte[] canvas, int height, int width)
    {
        var image = new ImageBuffer(height, width, 1) { Class = ImageClass.UInt8 };
        Span<double> pixels = image.Pixels;
        for (int p = 0; p < canvas.Length; p++)
        {
            pixels[p] = canvas[p] / 255.0;
        }

        GC.KeepAlive(image);
        return image;
    }

    /// <summary>The composed canvases of frames 0 to <paramref name="last"/>, as readgif builds them one after another.</summary>
    private static (IReadOnlyList<byte[]> Canvases, double[,] Map, int Height, int Width) Compose(byte[] bytes, int last)
    {
        (IReadOnlyList<GifFrame> frames, int? backgroundByte) = Parse(bytes);

        // imgifinfo's BackgroundColor is the byte plus one in uint8, which saturates, and readgif takes one away.
        int? background = backgroundByte is int b ? Math.Min(b + 1, 255) - 1 : null;
        int height = frames.Max(static f => f.Top + f.Height);
        int width = frames.Max(static f => f.Left + f.Width);
        double[,] map = frames[0].Table;
        bool recast = !(frames.All(static f => f.TableKind == 1) || frames.All(static f => f.TableKind == 3));

        byte[] previous = new byte[height * width];
        Place(previous, width, frames[0], frames[0].Indices);
        byte[] undisposed = previous;
        var canvases = new List<byte[]> { previous };
        for (int j = 1; j <= last; j++)
        {
            GifFrame current = frames[j];
            byte[] canvas = new byte[height * width];
            Place(canvas, width, current, current.Indices);
            bool[]? transparent = null;
            if (current.Transparent is int t)
            {
                transparent = new bool[canvas.Length];
                for (int p = 0; p < canvas.Length; p++)
                {
                    transparent[p] = canvas[p] == t;
                }
            }

            if (recast)
            {
                Recast(canvas, height, width, current.Table, map);
            }

            int disposal = current.Disposal is int d and <= 3 ? d : 3;
            byte[] next = (byte[])previous.Clone();
            if (transparent is not null)
            {
                for (int p = 0; p < canvas.Length; p++)
                {
                    if (!transparent[p])
                    {
                        continue;
                    }

                    switch (disposal)
                    {
                        case 0:
                            canvas[p] = background is int b0 ? (byte)b0 : previous[p];
                            break;
                        case 1:
                            canvas[p] = previous[p];
                            break;
                        case 2:
                            if (background is int b2)
                            {
                                canvas[p] = (byte)b2;
                            }

                            break;
                        default:
                            canvas[p] = undisposed[p];
                            break;
                    }
                }
            }

            for (int r = current.Top; r < current.Top + current.Height; r++)
            {
                Array.Copy(canvas, (r * width) + current.Left, next, (r * width) + current.Left, current.Width);
            }

            if (disposal is 0 or 1)
            {
                undisposed = next;
            }

            previous = next;
            canvases.Add(next);
        }

        return (canvases, map, height, width);
    }

    private static void Place(byte[] canvas, int canvasWidth, GifFrame frame, byte[] indices)
    {
        for (int r = 0; r < frame.Height; r++)
        {
            Array.Copy(indices, r * frame.Width, canvas, ((frame.Top + r) * canvasWidth) + frame.Left, frame.Width);
        }
    }

    /// <summary>
    /// <c>rgb2ind(ind2rgb(X, table), map)</c>, which dithers (open item 352, ADR 0389): each index is
    /// painted through its table (clamped to the table's last row) as eight-bit levels and indexed by
    /// <see cref="Dither"/>, R2025b's ditherc as measured.
    /// </summary>
    private static void Recast(byte[] canvas, int height, int width, double[,] table, double[,] map)
    {
        int last = table.GetLength(0) - 1;
        var rgb = new int[canvas.Length, 3];
        for (int p = 0; p < canvas.Length; p++)
        {
            int row = Math.Min((int)canvas[p], last);
            for (int c = 0; c < 3; c++)
            {
                rgb[p, c] = (int)Math.Round(table[row, c] * 255, MidpointRounding.AwayFromZero);
            }
        }

        int[] indices = Dither(rgb, height, width, map);
        for (int p = 0; p < canvas.Length; p++)
        {
            canvas[p] = (byte)indices[p];
        }
    }

    /// <summary>
    /// R2025b's <c>dither(RGB, map)</c> (ditherc, compiled; its rules fitted to 480 measured pixels over
    /// four maps and confirmed on readgif's recasts, open item 352): Floyd-Steinberg error diffusion down
    /// each column in turn, column by column, with the next pixel down taking 7/16 of the error, the
    /// pixels up, level and down in the next column 3/16, 5/16 and 1/16, each share rounded half away
    /// from zero to an integer; a pixel plus its error is clamped to [0, 255] and indexed through a
    /// 32-level inverse colour map (each cell's centre, <c>8 q + 4</c>, matched to the nearest map
    /// colour, the first of equals), the map's levels <c>round(255 x)</c>.
    /// </summary>
    /// <param name="rgb">Eight-bit colours, one row a pixel, row by row.</param>
    /// <param name="height">The picture's height.</param>
    /// <param name="width">The picture's width.</param>
    /// <param name="map">The colour map, n-by-3 in [0, 1].</param>
    /// <returns>Each pixel's zero-based index, row by row.</returns>
    public static int[] Dither(int[,] rgb, int height, int width, double[,] map)
    {
        ArgumentNullException.ThrowIfNull(rgb);
        ArgumentNullException.ThrowIfNull(map);
        int entries = map.GetLength(0);
        var levels = new int[entries, 3];
        for (int m = 0; m < entries; m++)
        {
            for (int c = 0; c < 3; c++)
            {
                levels[m, c] = (int)Math.Round(Math.Clamp(map[m, c], 0, 1) * 255, MidpointRounding.AwayFromZero);
            }
        }

        var inverse = new int[32 * 32 * 32];
        Array.Fill(inverse, -1);
        int Lookup(int r, int g, int b)
        {
            int cell = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
            if (inverse[cell] < 0)
            {
                int cr = ((r >> 3) << 3) + 4, cg = ((g >> 3) << 3) + 4, cb = ((b >> 3) << 3) + 4;
                int best = 0;
                long bestDistance = long.MaxValue;
                for (int m = 0; m < entries; m++)
                {
                    long dr = cr - levels[m, 0], dg = cg - levels[m, 1], db = cb - levels[m, 2];
                    long distance = (dr * dr) + (dg * dg) + (db * db);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = m;
                    }
                }

                inverse[cell] = best;
            }

            return inverse[cell];
        }

        static int Share(int error, int weight)
        {
            int scaled = error * weight;
            int magnitude = ((Math.Abs(scaled) * 2) + 16) / 32;
            return scaled < 0 ? -magnitude : magnitude;
        }

        var error = new int[height + 2, width + 2, 3];
        var indices = new int[height * width];
        Span<int> pixel = stackalloc int[3];
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                int at = (y * width) + x;
                for (int c = 0; c < 3; c++)
                {
                    pixel[c] = Math.Clamp(rgb[at, c] + error[y + 1, x + 1, c], 0, 255);
                }

                int index = Lookup(pixel[0], pixel[1], pixel[2]);
                indices[at] = index;
                for (int c = 0; c < 3; c++)
                {
                    int e = pixel[c] - levels[index, c];
                    error[y + 2, x + 1, c] += Share(e, 7);
                    error[y, x + 2, c] += Share(e, 3);
                    error[y + 1, x + 2, c] += Share(e, 5);
                    error[y + 2, x + 2, c] += Share(e, 1);
                }
            }
        }

        return indices;
    }

    /// <summary>
    /// R2025b's <c>dither(RGB, map, 5, 4)</c>, which <c>rgb2ind(RGB, map, 'nodither')</c> calls (ditherc with
    /// fewer error bits than map bits, so no error is spread; open item 363, ADR 0400, fitted to every
    /// pixel of single-pixel lookups over eight maps and gray, red and ordering sweeps): each level is
    /// rounded to five bits, <c>round(31 v / 255)</c>, and so is each map level, <c>round(31 x)</c> (half
    /// up); a pixel's index is the map entry nearest the centre of its five-bit cell (the cell plus one
    /// half), the first of equals.
    /// </summary>
    /// <param name="rgb">Eight-bit colours, one row a pixel.</param>
    /// <param name="map">The colour map, n-by-3 in [0, 1].</param>
    /// <returns>Each pixel's zero-based index, in the order given.</returns>
    public static int[] DitherUndithered(int[,] rgb, double[,] map)
    {
        ArgumentNullException.ThrowIfNull(rgb);
        ArgumentNullException.ThrowIfNull(map);
        int entries = map.GetLength(0);
        var levels = new int[entries, 3];
        for (int m = 0; m < entries; m++)
        {
            for (int c = 0; c < 3; c++)
            {
                levels[m, c] = (int)Math.Floor((Math.Clamp(map[m, c], 0, 1) * 31) + 0.5);
            }
        }

        var inverse = new int[32 * 32 * 32];
        Array.Fill(inverse, -1);
        int pixels = rgb.GetLength(0);
        var indices = new int[pixels];
        for (int p = 0; p < pixels; p++)
        {
            int qr = Five(rgb[p, 0]), qg = Five(rgb[p, 1]), qb = Five(rgb[p, 2]);
            int cell = (qr << 10) | (qg << 5) | qb;
            if (inverse[cell] < 0)
            {
                // In half-steps, so the cell's centre is an integer.
                int best = 0;
                long bestDistance = long.MaxValue;
                for (int m = 0; m < entries; m++)
                {
                    long dr = (2 * qr) + 1 - (2 * levels[m, 0]);
                    long dg = (2 * qg) + 1 - (2 * levels[m, 1]);
                    long db = (2 * qb) + 1 - (2 * levels[m, 2]);
                    long distance = (dr * dr) + (dg * dg) + (db * db);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = m;
                    }
                }

                inverse[cell] = best;
            }

            indices[p] = inverse[cell];
        }

        return indices;

        static int Five(int level) => ((31 * Math.Clamp(level, 0, 255)) + 127) / 255;
    }

    private static double[,] Table(byte[] bytes, ref int at, int bits)
    {
        int entries = 1 << bits;
        var table = new double[entries, 3];
        for (int i = 0; i < entries; i++)
        {
            for (int c = 0; c < 3; c++)
            {
                int position = at + (3 * i) + c;
                table[i, c] = position < bytes.Length ? bytes[position] / 255.0 : 0;
            }
        }

        at += 3 * entries;
        return table;
    }

    private static void SkipBlocks(byte[] bytes, ref int at)
    {
        while (at < bytes.Length)
        {
            int size = bytes[at++];
            if (size == 0)
            {
                return;
            }

            at += size;
        }
    }

    /// <summary>A frame's rows in their display order, from the four passes an interlaced frame stores.</summary>
    private static byte[] Deinterlace(byte[] indices, int width, int height)
    {
        var rows = new byte[indices.Length];
        int source = 0;
        foreach ((int start, int step) in new[] { (0, 8), (4, 8), (2, 4), (1, 2) })
        {
            for (int r = start; r < height; r += step)
            {
                Array.Copy(indices, source * width, rows, r * width, width);
                source++;
            }
        }

        return rows;
    }

    /// <summary>GIF's variable-width LZW decoded to <paramref name="count"/> indices (zeros past the data).</summary>
    private static byte[] Lzw(byte[] data, int minimum, int count)
    {
        var output = new byte[count];
        minimum = Math.Clamp(minimum, 2, 11);
        int clear = 1 << minimum;
        int end = clear + 1;
        var prefix = new int[4096];
        var suffix = new byte[4096];
        var first = new byte[4096];
        for (int code = 0; code < clear; code++)
        {
            suffix[code] = (byte)code;
            first[code] = (byte)code;
            prefix[code] = -1;
        }

        var stack = new byte[4097];
        int width = minimum + 1;
        int next = end + 1;
        int previous = -1;
        int written = 0;
        long bitBuffer = 0;
        int bitCount = 0;
        int at = 0;
        while (written < count)
        {
            while (bitCount < width && at < data.Length)
            {
                bitBuffer |= (long)data[at++] << bitCount;
                bitCount += 8;
            }

            if (bitCount < width)
            {
                break;
            }

            int code = (int)(bitBuffer & ((1 << width) - 1));
            bitBuffer >>= width;
            bitCount -= width;
            if (code == clear)
            {
                width = minimum + 1;
                next = end + 1;
                previous = -1;
                continue;
            }

            if (code == end)
            {
                break;
            }

            int depth = 0;
            int walk;
            if (previous < 0)
            {
                if (code >= clear)
                {
                    break;
                }

                output[written++] = (byte)code;
                previous = code;
                continue;
            }

            if (code < next)
            {
                walk = code;
            }
            else if (code == next)
            {
                // The code being defined now: the previous string plus its own first byte.
                stack[depth++] = first[previous];
                walk = previous;
            }
            else
            {
                break;
            }

            while (walk >= 0 && depth < stack.Length)
            {
                stack[depth++] = suffix[walk];
                walk = prefix[walk];
            }

            byte head = stack[depth - 1];
            while (depth > 0 && written < count)
            {
                output[written++] = stack[--depth];
            }

            if (next < 4096)
            {
                prefix[next] = previous;
                suffix[next] = head;
                first[next] = first[previous];
                next++;
                if (next == 1 << width && width < 12)
                {
                    width++;
                }
            }

            previous = code;
        }

        return output;
    }
}
