using System.Globalization;
using JGraph.Imaging;
using JGraph.Imaging.Codecs;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The image leftovers of open item 363 (ADR 0400), in MATLAB code: <c>rgb2ind</c> as R2025b's rgb2ind.m
/// answers it (its argument checks transcribed; the compiled cq and ditherc as measured), and imfinfo of
/// an OS/2 2.x BMP as imbmpinfo's readOS2v2Info describes it.
/// </summary>
internal static partial class JgsBuiltins
{
    private const string Rgb2indMapTypes = "double, single, uint8, uint16, uint32, uint64, int8, int16, int32, int64";

    /// <summary>
    /// <c>[X, map] = rgb2ind(RGB, …)</c> in MATLAB code: an empty map makes each pixel its own colour, a
    /// count of one or more is cq's minimum variance cut (<see cref="VarianceQuantizer"/>), a tolerance
    /// below one the uniform grid through cmunique, and a map is ditherc's (dithered, or its
    /// five-bit lookup for 'nodither'). X is zero-based uint8 for at most 256 colours and uint16 past
    /// that (a tolerance's double one-based indices past 256 colours, as cmunique leaves them).
    /// </summary>
    private static JgsValue[] MatlabRgb2indOutputs(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        if (args.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
        }

        if (args.Count > 3)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:tooManyInputs", "Too many input arguments.");
        }

        if (args.Count == 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:obsoleteSyntaxNeedMoreArgs",
                "RGB2IND(RGB) is a deprecated syntax. Specify number of colors, tolerance, or colormap.");
        }

        ImArray rgb = ReadImArray(args[0].Type == JgsType.Image ? ImageNumbers(args[0]) : args[0]);
        ImArray m = ReadImArray(IsStringScalar(args[1]) ? JgsValue.Str(TextOf(args[1])) : args[1]);
        int rgbDims = MatlabNdims(rgb.Dims);
        if ((rgbDims == 3 && rgb.Dims[2] != 3) || rgbDims > 3)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:rgbNotMbyNby3", "RGB image has to be M-by-N-by-3 array.");
        }

        CheckRgb2indMap(m, line, col);
        bool noDither = Rgb2indNoDither(args, line, col);
        int height = rgb.Dims[0];
        int width = rgb.Dims.Length > 1 ? rgb.Dims[1] : 1;
        int pixels = height * width;

        if (m.IsEmpty)
        {
            JgsValue[] each = Rgb2indEachPixel(rgb, pixels, line, col);
            return wanted < 2 ? [each[0]] : each;
        }

        // grayto8 for a uint16 or floating picture; any other class is left as it is.
        int[]? levels = Gray8(rgb);
        if (m.Count == 1)
        {
            double value = m.Data[0];
            JgsValue[] answer = value < 1
                ? Rgb2indTolerance(rgb, levels, height, width, value, noDither, line, col)
                : Rgb2indCount(rgb, levels, height, width, m, value, noDither, line, col);
            return wanted < 2 ? [answer[0]] : answer;
        }

        JgsValue x = Rgb2indDither(rgb, levels, height, width, m, noDither, line, col);
        return wanted < 2 ? [x] : [x, ImArrayOut(m)];
    }

    /// <summary>MATLAB's ndims: at least two, trailing singleton dimensions dropped.</summary>
    private static int MatlabNdims(int[] dims)
    {
        int n = dims.Length;
        while (n > 2 && dims[n - 1] == 1)
        {
            n--;
        }

        return Math.Max(2, n);
    }

    /// <summary>rgb2ind's parse_inputs checks of its second argument, in its order.</summary>
    private static void CheckRgb2indMap(ImArray m, int line, int col)
    {
        if (!m.IsNumeric && !m.IsLogical && !m.IsChar)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:math:mustBeNumericCharOrLogical",
                "Invalid data type. Argument must be numeric, char, or logical.");
        }

        int rows = m.Dims[0];
        int cols = m.Dims.Length > 1 ? m.Dims[1] : 1;
        if (m.Data.Any(static v => v < 0))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:negativeValuesInMap",
                "Colormap, Number of colors, or Tolerance have to be non-negative.");
        }

        // size(m,1)==1 & m~=round(m) & m > 1, which an if reads as true only when every element is.
        if (rows == 1 && m.Count > 0 && m.Data.All(static v => v != Math.Round(v, MidpointRounding.AwayFromZero) && v > 1))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:invalidNumberOfColors",
                "Number of colors in the colormap has to be a non-negative integer.");
        }

        if ((rows > 1 && cols > 1 && cols != 3) || MatlabNdims(m.Dims) > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:invalidMapSize",
                "Input colormap has to be a 2D array with at least 2 rows and exactly 3 columns.");
        }

        if (rows > 1 && m.Data.Any(static v => v > 1))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:invalidMapIntensities",
                "All colormap intensities must be between 0 and 1.");
        }

        if (!m.IsNumeric)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:invalidType",
                $"Expected MAP to be one of these types:\n\n{Rgb2indMapTypes}\n\nInstead its type was {m.ClassName}.");
        }

        if (m.Data.Any(static v => !double.IsFinite(v)))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:expectedFinite", "Expected MAP to be finite.");
        }
    }

    /// <summary>The dither option: 'dither' (the default) or 'nodither', completed as strmatch completes it.</summary>
    private static bool Rgb2indNoDither(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count < 3)
        {
            return false;
        }

        JgsValue option = args[2];
        if (!IsStringScalar(option) && (option.Type != JgsType.String || ClassOf(option, JgsDialect.Matlab) != "char"))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:ditherOptionNotString", "Dither option has to be a character vector.");
        }

        string text = TextOf(option);
        string lower = text.ToLowerInvariant();
        string[] matches = [.. new[] { "dither", "nodither" }.Where(s => s.StartsWith(lower, StringComparison.Ordinal))];
        if (matches.Length == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:unknownDitherOption", $"Unknown dither option: {text}");
        }

        if (matches.Length > 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:rgb2ind:ambiguousDitherOption", $"Ambiguous dither option: {text}");
        }

        return matches[0] == "nodither";
    }

    /// <summary>
    /// grayto8's eight-bit levels of a uint16 picture (<c>round(v / 257)</c>) or a floating one
    /// (<c>round(255 x)</c>, clamped, NaN as zero), a uint8 picture's own; null for any other class,
    /// which rgb2ind hands on unconverted.
    /// </summary>
    private static int[]? Gray8(ImArray image)
    {
        if (!image.IsNumeric || !image.HasData)
        {
            return null;
        }

        var levels = new int[image.Data.Length];
        switch (image.ClassName)
        {
            case "uint8":
                for (int i = 0; i < levels.Length; i++)
                {
                    levels[i] = (int)image.Data[i];
                }

                return levels;
            case "uint16":
                for (int i = 0; i < levels.Length; i++)
                {
                    levels[i] = ((int)image.Data[i] + 128) / 257;
                }

                return levels;
            case "double" or "single":
                for (int i = 0; i < levels.Length; i++)
                {
                    double v = image.Data[i];
                    levels[i] = double.IsNaN(v) ? 0 : (int)Math.Round(Math.Clamp(v, 0, 1) * 255, MidpointRounding.AwayFromZero);
                }

                return levels;
            default:
                return null;
        }
    }

    /// <summary>A pixel's three levels from column-major planes, one row a pixel in column-major order.</summary>
    private static int[,] PixelRows(int[] levels, int pixels, bool planar)
    {
        var rows = new int[pixels, 3];
        for (int p = 0; p < pixels; p++)
        {
            for (int c = 0; c < 3; c++)
            {
                rows[p, c] = levels[planar ? p + (c * pixels) : p];
            }
        }

        return rows;
    }

    /// <summary>X's class for a map of <paramref name="entries"/> rows: uint8 up to 256, uint16 past.</summary>
    private static JgsNumericClass IndexClassFor(int entries) => entries <= 256 ? JgsNumericClass.UInt8 : JgsNumericClass.UInt16;

    /// <summary><c>rgb2ind(RGB, [])</c>: every pixel its own entry, the map the pixels as rgb2ind's im2doubleLocal reads them.</summary>
    private static JgsValue[] Rgb2indEachPixel(ImArray rgb, int pixels, int line, int col)
    {
        if (rgb.Count != pixels * 3)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:getReshapeDims:notSameNumel",
                "Number of elements must not change. Use [] as one of the size inputs to automatically calculate the appropriate size for that dimension.");
        }

        double scale = rgb.ClassName switch
        {
            "uint8" => 255,
            "uint16" => 65535,
            "double" or "single" => 1,
            _ => throw new JgsRuntimeException(line, col, "MATLAB:unassignedOutputs",
                "Output argument \"d\" (and possibly others) not assigned a value in the execution with \"rgb2ind>im2doubleLocal\" function."),
        };

        var map = new double[pixels * 3];
        for (int i = 0; i < map.Length; i++)
        {
            map[i] = rgb.Data[i] / scale;
        }

        var x = new double[pixels];
        bool zeroBased = pixels <= 65536;
        for (int p = 0; p < pixels; p++)
        {
            x[p] = zeroBased ? p : p + 1;
        }

        JgsNumericClass cls = pixels <= 256 ? JgsNumericClass.UInt8 : pixels <= 65536 ? JgsNumericClass.UInt16 : JgsNumericClass.Double;
        return [ImArrayOut(x, [rgb.Dims[0], rgb.Dims.Length > 1 ? rgb.Dims[1] : 1], cls, false), ImArrayOut(map, [pixels, 3], JgsNumericClass.Double, false)];
    }

    /// <summary>
    /// dither(RGB, map) and dither(RGB, map, 5, 4) as rgb2ind calls them: dither.m's own checks, then
    /// ditherc's (a uint8 picture, a double map of at most 65536 entries). A two-dimensional picture
    /// (only the four-argument form lets one through) is an intensity image whose answer is
    /// <c>logical(index)</c>.
    /// </summary>
    private static JgsValue Rgb2indDither(ImArray rgb, int[]? levels, int height, int width, ImArray m, bool noDither, int line, int col)
    {
        bool flat = MatlabNdims(rgb.Dims) == 2;
        if (flat && !noDither)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:dither:imageMustBe3D",
                "DITHER(RGB,map): the RGB image has to be a three-dimensional array.");
        }

        // dither.m moves an int16 picture to uint16 and then to eight bits.
        if (levels is null && rgb.ClassName == "int16")
        {
            levels = [.. rgb.Data.Select(static v => (((int)v + 32768) + 128) / 257)];
        }

        int rows = m.Dims[0];
        int cols = m.Dims.Length > 1 ? m.Dims[1] : 1;
        if (cols != 3 || rows == 1 || MatlabNdims(m.Dims) > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:dither:colormapMustBe2D",
                "In function dither, input colormap has to be a 2D array with at least 2 rows and exactly 3 columns.");
        }

        if (levels is null)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ditherc:imageExpectedUINT8", "Input image must be uint8.");
        }

        if (m.ClassName != "double")
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ditherc:colormapMustBeReal", "Colormap must be real.");
        }

        if (rows > 65536)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ditherc:colormapTooManyEntries", "Colormap must not have more than 65536 entries.");
        }

        double[,] map = MapRows(m.Data, rows);
        int pixels = height * width;
        if (flat)
        {
            int[] grey = GifFile.DitherUndithered(PixelRows(levels, pixels, planar: false), map);
            return ImArrayOut([.. grey.Select(static i => i != 0 ? 1.0 : 0.0)], [height, width], JgsNumericClass.Double, true);
        }

        int[] indices = Ditherc(levels, height, width, map, noDither);
        return ImArrayOut([.. indices.Select(static i => (double)i)], [height, width], IndexClassFor(rows), false);
    }

    /// <summary>ditherc on a three-plane picture's levels: each pixel's zero-based index, column by column.</summary>
    private static int[] Ditherc(int[] levels, int height, int width, double[,] map, bool noDither)
    {
        int pixels = height * width;
        if (noDither)
        {
            return GifFile.DitherUndithered(PixelRows(levels, pixels, planar: true), map);
        }

        // GifFile.Dither takes the pixels row by row.
        var rowMajor = new int[pixels, 3];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                for (int c = 0; c < 3; c++)
                {
                    rowMajor[(y * width) + x, c] = levels[y + (x * height) + (c * pixels)];
                }
            }
        }

        int[] byRow = GifFile.Dither(rowMajor, height, width, map);
        var byColumn = new int[pixels];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byColumn[y + (x * height)] = byRow[(y * width) + x];
            }
        }

        return byColumn;
    }

    /// <summary>An n-by-3 map from its column-major samples.</summary>
    private static double[,] MapRows(double[] data, int rows)
    {
        var map = new double[rows, 3];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < 3; c++)
            {
                map[r, c] = data[r + (c * rows)];
            }
        }

        return map;
    }

    /// <summary>
    /// <c>rgb2ind(RGB, n)</c>: cq's minimum variance cut (its own refusals first), dithered over the cut's
    /// colours unless 'nodither' or a single colour.
    /// </summary>
    private static JgsValue[] Rgb2indCount(ImArray rgb, int[]? levels, int height, int width, ImArray m, double count, bool noDither, int line, int col)
    {
        if (MatlabNdims(rgb.Dims) != 3)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:images:cq:firstInputMustBe3DUint8", "First input must be a 3-D uint8 array.");
        }

        if (levels is null)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:images:cq:firstInputMustBeUint8", "First input must be a uint8 array.");
        }

        if (m.ClassName != "double")
        {
            throw new JgsRuntimeException(line, col, "MATLAB:images:cq:secondArgMustBeDoubleScalar", "Second argument must be a double scalar.");
        }

        if (count > 65536)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:images:cq:tooManyColors", "Too many colors specified.");
        }

        int pixels = height * width;
        var red = new byte[pixels];
        var green = new byte[pixels];
        var blue = new byte[pixels];
        for (int p = 0; p < pixels; p++)
        {
            red[p] = (byte)levels[p];
            green[p] = (byte)levels[p + pixels];
            blue[p] = (byte)levels[p + (2 * pixels)];
        }

        (int[,] cut, int[] tags) = VarianceQuantizer.Quantize(red, green, blue, (int)count);
        int entries = cut.GetLength(0);
        var map = new double[entries, 3];
        var mapData = new double[entries * 3];
        for (int k = 0; k < entries; k++)
        {
            for (int c = 0; c < 3; c++)
            {
                map[k, c] = cut[k, c] / 255.0;
                mapData[k + (c * entries)] = map[k, c];
            }
        }

        int[] indices = !noDither && entries > 1 ? Ditherc(levels, height, width, map, noDither: false) : tags;
        return [ImArrayOut([.. indices.Select(static i => (double)i)], [height, width], IndexClassFor(entries), false),
            ImArrayOut(mapData, [entries, 3], JgsNumericClass.Double, false)];
    }

    /// <summary>
    /// <c>rgb2ind(RGB, tol)</c>: the uniform grid of <c>round(1 / tol) + 1</c> levels a channel (at most
    /// 40, after rgb2ind's tooManyColors warning), each pixel's grid cell (or ditherc over the grid), then
    /// cmunique.
    /// </summary>
    private static JgsValue[] Rgb2indTolerance(ImArray rgb, int[]? levels, int height, int width, double tolerance, bool noDither, int line, int col)
    {
        double steps = Math.Round(1 / tolerance, MidpointRounding.AwayFromZero);
        if (steps > 39)
        {
            steps = 39;
            if ((JgsLifetime.Current?.Interpreter.Host ?? JgsCallbackDispatcher.Current?.Interpreter?.Host) is { } host)
            {
                Warn(host, "MATLAB:rgb2ind:tooManyColors",
                    $"Too many colors; increasing tolerance to {(1 / steps).ToString("G6", CultureInfo.InvariantCulture)}");
            }
        }

        int n = (int)steps;
        int side = n + 1;
        int entries = side * side * side;

        // meshgrid((0:N)/N): red runs along the second dimension, green the first, blue the third.
        var grid = new double[entries, 3];
        for (int b = 0; b < side; b++)
        {
            for (int r = 0; r < side; r++)
            {
                for (int g = 0; g < side; g++)
                {
                    int row = g + (side * r) + (side * side * b);
                    grid[row, 0] = r / (double)n;
                    grid[row, 1] = g / (double)n;
                    grid[row, 2] = b / (double)n;
                }
            }
        }

        bool flat = MatlabNdims(rgb.Dims) == 2;
        int pixels = height * width;
        double[] x;
        if (noDither)
        {
            if (levels is null)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:unassignedOutputs",
                    "Output argument \"d\" (and possibly others) not assigned a value in the execution with \"rgb2ind>im2doubleLocal\" function.");
            }

            if (flat)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:badsubscript",
                    "Index in position 3 exceeds array bounds. Index must not exceed 1.");
            }

            // RGB = round(im2doubleLocal(RGB) * N); X = B (N+1)^2 + R (N+1) + G + 1.
            x = new double[pixels];
            var cell = new double[3];
            for (int p = 0; p < pixels; p++)
            {
                for (int plane = 0; plane < 3; plane++)
                {
                    cell[plane] = Math.Round(levels[p + (plane * pixels)] / 255.0 * n, MidpointRounding.AwayFromZero);
                }

                x[p] = (cell[2] * side * side) + (cell[0] * side) + cell[1] + 1;
            }
        }
        else
        {
            if (flat)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:dither:imageMustBe3D",
                    "DITHER(RGB,map): the RGB image has to be a three-dimensional array.");
            }

            if (levels is null)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:ditherc:imageExpectedUINT8", "Input image must be uint8.");
            }

            x = [.. Ditherc(levels, height, width, grid, noDither: false).Select(static i => i + 1.0)];
        }

        (double[] c, double[,] map) = Cmunique(x, grid);
        int used = map.GetLength(0);
        var mapData = new double[used * 3];
        for (int k = 0; k < used; k++)
        {
            for (int ch = 0; ch < 3; ch++)
            {
                mapData[k + (ch * used)] = map[k, ch];
            }
        }

        bool small = c.Length > 0 && c.Max() <= 256;
        if (small)
        {
            for (int i = 0; i < c.Length; i++)
            {
                c[i] -= 1;
            }
        }

        return [ImArrayOut(c, [height, width], small ? JgsNumericClass.UInt8 : JgsNumericClass.Double, false),
            ImArrayOut(mapData, [used, 3], JgsNumericClass.Double, false)];
    }

    /// <summary>
    /// cmunique.m's two-argument form on one-based indices: the map rounded to multiples of 1/1024,
    /// sorted by blue, green and red (stable), equal rows merged and unused rows dropped.
    /// </summary>
    private static (double[] Indices, double[,] Map) Cmunique(double[] indices, double[,] map)
    {
        const double tol = 1.0 / 1024;
        int n = map.GetLength(0);
        var rounded = new double[n, 3];
        for (int i = 0; i < n; i++)
        {
            for (int c = 0; c < 3; c++)
            {
                rounded[i, c] = Math.Round(map[i, c] / tol, MidpointRounding.AwayFromZero) * tol;
            }
        }

        int[] order = [.. Enumerable.Range(0, n)
            .OrderBy(i => rounded[i, 2]).ThenBy(i => rounded[i, 1]).ThenBy(i => rounded[i, 0])];
        var position = new int[n];
        for (int k = 0; k < n; k++)
        {
            position[order[k]] = k;
        }

        var same = new bool[Math.Max(0, n - 1)];
        var loc = new int[n];
        int merged = 0;
        for (int k = 0; k < n; k++)
        {
            if (k > 0)
            {
                same[k - 1] = Math.Abs(rounded[order[k], 0] - rounded[order[k - 1], 0]) < tol
                    && Math.Abs(rounded[order[k], 1] - rounded[order[k - 1], 1]) < tol
                    && Math.Abs(rounded[order[k], 2] - rounded[order[k - 1], 2]) < tol;
                if (same[k - 1])
                {
                    merged++;
                }
            }

            loc[k] = k + 1 - merged;
        }

        var c1 = new double[indices.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            c1[i] = loc[position[(int)indices[i] - 1]];
        }

        // ndx(d) = []: the earlier row of each equal pair goes.
        var kept = new List<int>();
        for (int k = 0; k < n; k++)
        {
            if (k < n - 1 && same[k])
            {
                continue;
            }

            kept.Add(order[k]);
        }

        int rows = kept.Count;
        var counts = new int[rows + 1];
        foreach (double v in c1)
        {
            counts[(int)v]++;
        }

        var shift = new int[rows + 1];
        int unused = 0;
        for (int j = 1; j <= rows; j++)
        {
            if (counts[j] == 0)
            {
                unused++;
            }

            shift[j] = j - unused;
        }

        for (int i = 0; i < c1.Length; i++)
        {
            c1[i] = shift[(int)c1[i]];
        }

        var final = new List<int>();
        for (int j = 1; j <= rows; j++)
        {
            if (counts[j] > 0)
            {
                final.Add(kept[j - 1]);
            }
        }

        var result = new double[final.Count, 3];
        for (int k = 0; k < final.Count; k++)
        {
            for (int c = 0; c < 3; c++)
            {
                result[k, c] = rounded[final[k], c];
            }
        }

        return (c1, result);
    }

    /// <summary>
    /// imfinfo of an OS/2 2.x BMP in MATLAB code: imbmpinfo's readOS2v2Info fields (open item 363,
    /// ADR 0400), FileSize the file's own and a field the file ends before empty.
    /// </summary>
    private static JgsValue MatlabOs2BmpInfo(string path, byte[] bytes, BmpHeader header)
    {
        JgsValue U32(int at) => at + 4 <= bytes.Length
            ? JgsValue.Number(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at))) : EmptyDouble();
        JgsValue U16(int at) => at + 2 <= bytes.Length
            ? JgsValue.Number(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at))) : EmptyDouble();
        uint Raw(int at, int size) => size == 2
            ? System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at))
            : System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));

        // NumColormapEntries counts four-byte entries from where the header's reads stop (byte 78, or
        // the file's end) to the pixels, negative when the pixels start inside the header.
        double entries = Math.Floor((header.DataOffset - Math.Min(78, bytes.Length)) / 4.0);
        JgsValue colormap = header.Map is { } map && entries > 0 ? MatrixOf(map) : EmptyDouble();
        string colorType = entries > 0 ? "indexed" : header.BitDepth <= 8 ? "grayscale" : "truecolor";
        string compression = header.Compression switch
        {
            0 => "none",
            1 => "8-bit RLE",
            2 => "4-bit RLE",
            3 => "Huffman 1D",
            _ => "24-bit RLE",
        };

        string halftoning = Raw(60, 2) switch
        {
            0 => "none",
            1 => "error diffusion",
            2 => "PANDA",
            3 => "super-circle",
            _ => "unknown",
        };

        var entry = new List<(string, JgsValue)>
        {
            ("Filename", JgsValue.Str(Path.GetFullPath(path))),
            ("FileModDate", JgsValue.Str(FileModDate(path))),
            ("FileSize", JgsValue.Number(bytes.Length)),
            ("Format", JgsValue.Str("bmp")),
            ("FormatVersion", JgsValue.Str("OS/2 2.x")),
            ("Width", JgsValue.Number(header.Width)),
            ("Height", JgsValue.Number(header.Height)),
            ("BitDepth", JgsValue.Number(header.BitDepth)),
            ("ColorType", JgsValue.Str(colorType)),
            ("FormatSignature", JgsValue.Str("BM")),
            ("NumColormapEntries", JgsValue.Number(entries)),
            ("Colormap", colormap),
            ("RedMask", EmptyDouble()),
            ("GreenMask", EmptyDouble()),
            ("BlueMask", EmptyDouble()),
            ("ImageDataOffset", JgsValue.Number(header.DataOffset)),
            ("BitmapHeaderSize", JgsValue.Number(64)),
            ("NumPlanes", U16(26)),
            ("CompressionType", JgsValue.Str(compression)),
            ("BitmapSize", U32(34)),
            ("HorzResolution", U32(38)),
            ("VertResolution", U32(42)),
            ("NumColorsUsed", U32(46)),
            ("NumImportantColors", U32(50)),
            ("Units", JgsValue.Str(Raw(54, 2) == 0 ? "pixels/meter" : "unknown")),
            ("Recording", U16(58)),
            ("HalftoningAlgorithm", JgsValue.Str(halftoning)),
            ("HalftoneField1", U32(62)),
            ("HalftoneField2", U32(66)),
            ("ColorEncoding", JgsValue.Str(Raw(70, 4) == 0 ? "RGB" : "unknown")),
            ("ApplicationIdentifier", U32(74)),
            ("AutoOrientedWidth", JgsValue.Number(header.Width)),
            ("AutoOrientedHeight", JgsValue.Number(header.Height)),
        };
        return InfoStructArray([entry]);
    }
}
