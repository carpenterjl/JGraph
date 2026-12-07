namespace JGraph.Scripting.Jgs;

/// <summary>
/// The indexed-image leftovers of open item 376 (ADR 0404), in MATLAB code: <c>imapprox</c>,
/// <c>cmpermute</c> and <c>cmunique</c> as R2025b's imapprox.m, cmpermute.m and cmunique.m answer them
/// (each output's class and index base included), and <c>ind2gray</c>'s argument checks as its
/// parse_inputs and iptcheckmap run them.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// <c>[R, G, B] = ind2rgb(X, map)</c>: ind2rgb.m's three outputs are its picture's planes. One output
    /// is the picture itself.
    /// </summary>
    private static JgsValue[] Ind2rgbPlanes(JgsValue rgb, int wanted)
    {
        if (wanted < 2)
        {
            return [rgb];
        }

        ImArray picture = IndexedArg(rgb);
        int height = picture.Dims[0];
        int width = picture.Dims.Length > 1 ? picture.Dims[1] : 1;
        int pixels = height * width;
        if (!picture.HasData || picture.Data.Length != pixels * 3)
        {
            return [rgb];
        }

        var planes = new JgsValue[Math.Min(wanted, 3)];
        for (int ch = 0; ch < planes.Length; ch++)
        {
            planes[ch] = ImArrayOut(picture.Data.AsSpan(ch * pixels, pixels).ToArray(), [height, width], JgsNumericClass.Double, false);
        }

        return planes;
    }

    /// <summary>
    /// ind2rgbPreProcess's clamp (<c>max(1, min(X, n))</c>, a NaN the last entry) leaves a fractional
    /// index fractional, and <c>cm(X, 1)</c> refuses it.
    /// </summary>
    private static void RefuseFractionalIndices(double[] oneBased, int entries, int line, int col)
    {
        foreach (double v in oneBased)
        {
            double index = double.IsNaN(v) ? entries : Math.Max(1, Math.Min(v, entries));
            if (index != Math.Floor(index))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:badsubscript",
                    "Index in position 1 is invalid. Array indices must be positive integers or logical values.");
            }
        }
    }

    /// <summary>One argument of an indexed-image helper, an image value read as its numbers.</summary>
    private static ImArray IndexedArg(JgsValue value) =>
        ReadImArray(value.Type == JgsType.Image ? ImageNumbers(value) : value);

    /// <summary>
    /// validateattributes' class refusal for input number 1, X: its "Instead" sentence is left out for a
    /// char or a cell, as validateattributes leaves it out.
    /// </summary>
    private static JgsRuntimeException IndexedTypeRefusal(string function, string listed, string actual, int line, int col)
    {
        string text = $"Expected input number 1, X, to be one of these types:\n\n{listed}";
        if (actual is not ("char" or "cell"))
        {
            text += $"\n\nInstead its type was {actual}.";
        }

        return new JgsRuntimeException(line, col, $"MATLAB:{function}:invalidType", text);
    }

    /// <summary><c>uint8(v)</c>: rounded half away from zero, saturated, NaN as zero.</summary>
    private static double ToUInt8Sample(double v) =>
        double.IsNaN(v) ? 0 : Math.Clamp(Math.Round(v, MidpointRounding.AwayFromZero), 0, 255);

    private static bool IsFloatClass(string className) => className is "double" or "single";

    private static JgsRuntimeException NotPositiveIndex(int line, int col) =>
        new(line, col, "MATLAB:badsubscript", "Array indices must be positive integers or logical values.");

    private static JgsRuntimeException IndexPastEnd(int count, int line, int col) =>
        new(line, col, "MATLAB:badsubscript", $"Index exceeds the number of array elements. Index must not exceed {count}.");

    /// <summary>
    /// <c>table(a)</c> after imapprox's and cmpermute's promotion (<c>double(a) + 1</c> for any plane
    /// that is not double): one entry of <paramref name="table"/> a pixel, in the plane's shape.
    /// </summary>
    private static double[] TakeByPlane(double[] table, ImArray a, int line, int col)
    {
        bool promote = a.ClassName != "double";
        var taken = new double[a.Data.Length];
        for (int i = 0; i < taken.Length; i++)
        {
            double index = promote ? a.Data[i] + 1 : a.Data[i];
            if (double.IsNaN(index) || index < 1 || index != Math.Floor(index))
            {
                throw NotPositiveIndex(line, col);
            }

            if (index > table.Length)
            {
                throw IndexPastEnd(table.Length, line, col);
            }

            taken[i] = table[(int)index - 1];
        }

        return taken;
    }

    /// <summary>A plane's height and width as ind2rgb takes them (every later dimension in the width).</summary>
    private static (int Height, int Width) PlaneShape(ImArray a)
    {
        int height = a.Dims[0];
        int width = height == 0 ? (a.Dims.Length > 1 ? a.Dims[1] : 0) : a.Count / height;
        return (height, width);
    }

    /// <summary>
    /// <c>dither(ind2rgb(a, cm), map)</c>: ind2rgb reads an integer or logical plane from zero and a
    /// floating one from one, clamped to the map (a NaN is the last entry, as min and max leave it), and
    /// dither hands the eight-bit picture to ditherc with its own checks of the map.
    /// </summary>
    private static ImArray ImapproxDither(ImArray a, ImArray cm, ImArray map, int line, int col)
    {
        (int height, int width) = PlaneShape(a);
        int rows = cm.Dims[0];
        int pixels = height * width;
        bool fromOne = IsFloatClass(a.ClassName);
        var rgb = new double[pixels * 3];
        for (int p = 0; p < pixels; p++)
        {
            double index = fromOne ? a.Data[p] : a.Data[p] + 1;
            index = double.IsNaN(index) ? rows : Math.Max(1, Math.Min(index, rows));
            if (index != Math.Floor(index) || rows == 0)
            {
                // cm(indexedImage, 1): a subscript, so the position is named.
                throw new JgsRuntimeException(line, col, "MATLAB:badsubscript",
                    "Index in position 1 is invalid. Array indices must be positive integers or logical values.");
            }

            for (int ch = 0; ch < 3; ch++)
            {
                rgb[p + (ch * pixels)] = cm.Data[(int)index - 1 + (ch * rows)];
            }
        }

        var picture = new ImArray
        {
            ClassName = "double",
            Data = rgb,
            Dims = [height, width, 3],
            Class = JgsNumericClass.Double,
            IsNumeric = true,
        };
        JgsValue x = Rgb2indDither(picture, Gray8(picture), height, width, map, noDither: false, line, col);
        return IndexedArg(x);
    }

    /// <summary>
    /// For each row of <paramref name="from"/>, the first row of <paramref name="to"/> nearest it in the
    /// summed absolute difference of the three channels (imapprox's <c>[~, loc] = min(…)</c>), one-based.
    /// </summary>
    private static double[] NearestRows(double[,] to, double[,] from)
    {
        int m = to.GetLength(0);
        var loc = new double[from.GetLength(0)];
        for (int j = 0; j < loc.Length; j++)
        {
            double best = double.NaN;
            int at = 0;
            for (int i = 0; i < m; i++)
            {
                double d = Math.Abs(to[i, 0] - from[j, 0]) + Math.Abs(to[i, 1] - from[j, 1]) + Math.Abs(to[i, 2] - from[j, 2]);
                if (double.IsNaN(best) ? !double.IsNaN(d) : d < best)
                {
                    best = d;
                    at = i;
                }
            }

            loc[j] = at + 1;
        }

        return loc;
    }

    /// <summary>The first letter of a dither option as imapprox tests it (<c>flag(1) == 'n'</c>).</summary>
    private static bool ImapproxNoDither(JgsValue? flag, bool lower, int line, int col)
    {
        if (flag is null)
        {
            return false;
        }

        if (IsStringScalar(flag) || flag.Type == JgsType.String)
        {
            string text = TextOf(flag);
            if (lower)
            {
                // [lower(flag) ' ']: the blank keeps an empty option readable.
                text = text.ToLowerInvariant() + " ";
            }

            if (text.Length == 0)
            {
                // flag(1) of the 0-by-0 '' (the count form does not pad it).
                throw new JgsRuntimeException(line, col, "MATLAB:badsubscript", "Index exceeds array bounds.");
            }

            return text[0] == 'n';
        }

        ImArray f = IndexedArg(flag);
        if (f.HasData && f.Count > 0)
        {
            return f.Data[0] == 'n';
        }

        return false;
    }

    /// <summary>
    /// <c>[Y, newmap] = imapprox(X, map, …)</c> in MATLAB code, as imapprox.m runs it (open item 376,
    /// ADR 0404): a colour count or tolerance cuts the map with rgb2ind and reads each pixel's entry
    /// ('nodither') or dithers the picture over the cut; a map finds each entry's nearest new entry or
    /// dithers; a dither option alone takes a map of more than 256 entries down to 256. Y is the plane
    /// it was given when nothing is cut; then uint8 zero-based when the new map has at most 256 entries
    /// and Y is not uint8 already, double one-based from a uint16 answer. Null when the plane or map
    /// holds no readable samples (sparse, complex), which the general road answers.
    /// </summary>
    private static JgsValue[]? MatlabImapproxOutputs(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        if (args.Count > 4)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
        }

        if (args.Count < 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
        }

        if (args.Count == 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:imapprox:obsoleteSyntax",
                "IMAPPROX(X,MAP) is a deprecated syntax. Specify additional parameters.");
        }

        ImArray a = IndexedArg(args[0]);
        ImArray cm = IndexedArg(args[1]);
        if (!a.HasData || !cm.HasData || cm.Dims.Length != 2 || cm.Dims[1] != 3)
        {
            return null;
        }

        int rows = cm.Dims[0];
        JgsValue n = args[2];
        JgsValue? flag = args.Count > 3 ? args[3] : null;
        ImArray? c = null;
        JgsValue mapOut;
        int mapRows;

        if (IsStringScalar(n) || n.Type == JgsType.String)
        {
            // imapprox(X, map, 'dither_option'): remove entries until 256 remain.
            if (rows <= 256)
            {
                mapOut = args[1];
                mapRows = rows;
            }
            else
            {
                int extra = rows - 256;
                var removed = new bool[rows];
                var ndx = new int[extra];
                for (int k = 1; k <= extra; k++)
                {
                    ndx[k - 1] = (int)Math.Floor((k / (double)(extra + 1) * rows) + 1);
                    removed[ndx[k - 1] - 1] = true;
                }

                double[,] full = MapRows(cm.Data, rows);
                var kept = new List<int>();
                for (int r = 0; r < rows; r++)
                {
                    if (!removed[r])
                    {
                        kept.Add(r);
                    }
                }

                mapRows = kept.Count;
                var keptMap = new double[mapRows, 3];
                var keptData = new double[mapRows * 3];
                for (int k = 0; k < mapRows; k++)
                {
                    for (int ch = 0; ch < 3; ch++)
                    {
                        keptMap[k, ch] = full[kept[k], ch];
                        keptData[k + (ch * mapRows)] = full[kept[k], ch];
                    }
                }

                var mapArray = new ImArray
                {
                    ClassName = cm.ClassName,
                    Data = keptData,
                    Dims = [mapRows, 3],
                    Class = cm.Class,
                    IsNumeric = cm.IsNumeric,
                };
                mapOut = ImArrayOut(mapArray);

                if (ImapproxNoDither(n, lower: true, line, col))
                {
                    var gone = new double[extra, 3];
                    for (int j = 0; j < extra; j++)
                    {
                        for (int ch = 0; ch < 3; ch++)
                        {
                            gone[j, ch] = full[ndx[j] - 1, ch];
                        }
                    }

                    double[] loc = NearestRows(keptMap, gone);
                    var pos = new double[rows];
                    double run = 0;
                    for (int r = 0; r < rows; r++)
                    {
                        run += removed[r] ? 0 : 1;
                        pos[r] = run;
                    }

                    for (int j = 0; j < extra; j++)
                    {
                        pos[ndx[j] - 1] = loc[j];
                    }

                    c = new ImArray { ClassName = "double", Data = TakeByPlane(pos, a, line, col), Dims = a.Dims, Class = JgsNumericClass.Double, IsNumeric = true };
                }
                else
                {
                    c = ImapproxDither(a, cm, mapArray, line, col);
                }
            }
        }
        else if (IndexedArg(n) is { Count: 1 } scalar)
        {
            // imapprox(X, map, tol) or imapprox(X, map, n).
            if (!scalar.HasData || scalar.Data[0] > rows)
            {
                mapOut = args[1];
                mapRows = rows;
            }
            else
            {
                // The map as an M-by-1-by-3 picture, cut with rgb2ind(rgb, n, 'n').
                JgsValue picture = ImArrayOut((double[])cm.Data.Clone(), [rows, 1, 3], cm.Class, cm.IsLogical);
                JgsValue[] cut = MatlabRgb2indOutputs([picture, n, JgsValue.Str("n")], 2, line, col);
                mapOut = cut[1];
                ImArray newMap = IndexedArg(cut[1]);
                mapRows = newMap.Dims[0];
                if (ImapproxNoDither(flag, lower: false, line, col))
                {
                    ImArray ndx = IndexedArg(cut[0]);
                    c = new ImArray { ClassName = ndx.ClassName, Data = TakeByPlane(ndx.Data, a, line, col), Dims = a.Dims, Class = ndx.Class, IsNumeric = ndx.IsNumeric, IsLogical = ndx.IsLogical };
                }
                else
                {
                    c = ImapproxDither(a, cm, newMap, line, col);
                }
            }
        }
        else if (IndexedArg(n) is { HasData: true } given && given.Dims.Length == 2 && given.Dims[1] == 3)
        {
            // imapprox(X, map, newmap).
            mapOut = n;
            mapRows = given.Dims[0];
            if (ImapproxNoDither(flag, lower: true, line, col))
            {
                double[] loc = NearestRows(MapRows(given.Data, mapRows), MapRows(cm.Data, rows));
                c = new ImArray { ClassName = "double", Data = TakeByPlane(loc, a, line, col), Dims = a.Dims, Class = JgsNumericClass.Double, IsNumeric = true };
            }
            else
            {
                c = ImapproxDither(a, cm, given, line, col);
            }
        }
        else
        {
            throw new JgsRuntimeException(line, col, "MATLAB:UndefinedFunction", "Unrecognized function or variable 'c'.");
        }

        JgsValue y;
        ImArray plane = c ?? a;
        if (plane.ClassName != "uint8" && mapRows <= 256)
        {
            // im2uint8IndexedLocal: a floating plane moves to zero-based, any other is converted as it is.
            bool fromOne = IsFloatClass(plane.ClassName);
            y = ImArrayOut([.. plane.Data.Select(v => ToUInt8Sample(fromOne ? v - 1 : v))], plane.Dims, JgsNumericClass.UInt8, false);
        }
        else if (plane.ClassName == "uint16")
        {
            y = ImArrayOut([.. plane.Data.Select(static v => v + 1)], plane.Dims, JgsNumericClass.Double, false);
        }
        else
        {
            y = c is null ? args[0] : ImArrayOut(c);
        }

        return wanted < 2 ? [y] : [y, mapOut];
    }

    /// <summary>
    /// <c>[Y, newmap] = cmpermute(X, map, index)</c> in MATLAB code, as cmpermute.m runs it (open item
    /// 376, ADR 0404): X must be a real, full uint8 or double plane; Y is <c>pos(X)</c> for the inverse of
    /// the order (a repeated entry leaves zeros), uint8 zero-based for a uint8 plane and double
    /// one-based for a double one; the map's rows in the order's order. With no order the shuffle is
    /// the session generator's.
    /// </summary>
    private static JgsValue[] MatlabCmpermuteOutputs(IReadOnlyList<JgsValue> args, int wanted, int line, int col, Random random)
    {
        if (args.Count > 3)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
        }

        if (args.Count < 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
        }

        ImArray a = IndexedArg(args[0]);
        if (a.ClassName is not ("uint8" or "double"))
        {
            throw IndexedTypeRefusal("cmpermute", "uint8, double", a.ClassName, line, col);
        }

        if (a.IsSparse)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:cmpermute:expectedNonsparse", "Expected input number 1, X, to be nonsparse.");
        }

        if (a.IsComplex)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:cmpermute:expectedReal", "Expected input number 1, X, to be real.");
        }

        bool eight = a.ClassName == "uint8";
        ImArray cm = IndexedArg(args[1]);
        int n = cm.Dims[0];
        int cols = cm.Count == 0 || n == 0 ? (cm.Dims.Length > 1 ? cm.Dims[1] : 1) : cm.Count / n;

        double[] order;
        if (args.Count == 2)
        {
            // Off the session's own generator, so rng(seed) makes the shuffle repeatable.
            order = [.. Enumerable.Range(1, n).Select(static i => (double)i)];
            for (int i = n - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
        }
        else
        {
            ImArray given = IndexedArg(args[2]);
            int length = given.Count == 0 ? 0 : given.Dims.Max();
            if (length != n)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:cmpermute:wrongLength", "The length of INDEX must equal the number of rows of MAP.");
            }

            order = given.Data;
        }

        // pos(ndx) = 1:n, growing past n as an assignment does.
        var pos = new List<double>(new double[n]);
        for (int k = 0; k < order.Length; k++)
        {
            double index = order[k];
            if (double.IsNaN(index) || index < 1 || index != Math.Floor(index))
            {
                throw NotPositiveIndex(line, col);
            }

            while (pos.Count < index)
            {
                pos.Add(0);
            }

            pos[(int)index - 1] = k + 1;
        }

        double[] b = TakeByPlane([.. pos], a, line, col);

        var mapData = new double[order.Length * cols];
        for (int k = 0; k < order.Length; k++)
        {
            if (order[k] > n)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:badsubscript",
                    $"Index in position 1 exceeds array bounds. Index must not exceed {n}.");
            }

            for (int ch = 0; ch < cols; ch++)
            {
                mapData[k + (ch * order.Length)] = cm.Data[(int)order[k] - 1 + (ch * n)];
            }
        }

        JgsValue y = eight
            ? ImArrayOut([.. b.Select(static v => ToUInt8Sample(v - 1))], a.Dims, JgsNumericClass.UInt8, false)
            : ImArrayOut(b, a.Dims, JgsNumericClass.Double, false);
        if (wanted < 2)
        {
            return [y];
        }

        return [y, ImArrayOut(mapData, [order.Length, cols], cm.Class, cm.IsLogical)];
    }

    /// <summary>
    /// <c>[Y, newmap] = cmunique(…)</c> in MATLAB code, as cmunique.m runs it (open item 376, ADR 0404):
    /// X is a real, full double, uint8 or uint16 plane with its map, a truecolour picture or a greyscale
    /// one; the map is rounded to 1/1024, sorted by blue, green and red, merged and pruned
    /// (<see cref="Cmunique"/>); Y is uint8 zero-based when at most 256 entries remain, double one-based
    /// past that.
    /// </summary>
    private static JgsValue[]? MatlabCmuniqueOutputs(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        if (args.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
        }

        if (args.Count > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:tooManyInputs", "Too many input arguments.");
        }

        ImArray x = IndexedArg(args[0]);
        if (x.ClassName is not ("double" or "uint8" or "uint16"))
        {
            throw IndexedTypeRefusal("cmunique", "double, uint8, uint16", x.ClassName, line, col);
        }

        if (x.IsComplex)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:cmunique:expectedReal", "Expected input number 1, X, to be real.");
        }

        if (x.IsSparse)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:cmunique:expectedNonsparse", "Expected input number 1, X, to be nonsparse.");
        }

        if (!x.HasData)
        {
            return null;
        }

        double[] indices;
        double[,] map;
        int[] dims;
        if (args.Count == 1)
        {
            double scale = x.ClassName switch { "uint8" => 255, "uint16" => 65535, _ => 1 };
            int m = x.Dims[0];
            if (MatlabNdims(x.Dims) == 3)
            {
                // rgbToInd: reshape(rgb, m*n, 3), one entry a pixel.
                int width = x.Dims[1];
                int pixels = m * width;
                if (x.Count != pixels * 3)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:getReshapeDims:notSameNumel",
                        "Number of elements must not change. Use [] as one of the size inputs to automatically calculate the appropriate size for that dimension.");
                }

                map = new double[pixels, 3];
                for (int p = 0; p < pixels; p++)
                {
                    for (int ch = 0; ch < 3; ch++)
                    {
                        map[p, ch] = x.Data[p + (ch * pixels)] / scale;
                    }
                }

                dims = [m, width];
            }
            else
            {
                // grayToInd: repmat(I(:), 1, 3), [m, n] = size(I).
                int pixels = x.Count;
                map = new double[pixels, 3];
                for (int p = 0; p < pixels; p++)
                {
                    map[p, 0] = map[p, 1] = map[p, 2] = x.Data[p] / scale;
                }

                dims = [m, m == 0 ? (x.Dims.Length > 1 ? x.Dims[1] : 0) : pixels / m];
            }

            indices = [.. Enumerable.Range(1, map.GetLength(0)).Select(static i => (double)i)];
        }
        else
        {
            ImArray given = IndexedArg(args[1]);
            if (!given.HasData || given.Dims.Length != 2 || given.Dims[1] != 3)
            {
                return null;
            }

            int rows = given.Dims[0];
            map = MapRows(given.Data, rows);
            bool promote = x.ClassName != "double";
            indices = new double[x.Data.Length];
            for (int i = 0; i < indices.Length; i++)
            {
                double index = promote ? x.Data[i] + 1 : x.Data[i];
                if (double.IsNaN(index) || index < 1 || index != Math.Floor(index))
                {
                    throw NotPositiveIndex(line, col);
                }

                if (index > rows)
                {
                    throw IndexPastEnd(rows, line, col);
                }

                indices[i] = index;
            }

            dims = x.Dims;
        }

        (double[] c, double[,] unique) = Cmunique(indices, map);
        int used = unique.GetLength(0);
        var mapData = new double[used * 3];
        for (int k = 0; k < used; k++)
        {
            for (int ch = 0; ch < 3; ch++)
            {
                mapData[k + (ch * used)] = unique[k, ch];
            }
        }

        bool small = c.Length > 0 && c.Max() <= 256;
        JgsValue y = small
            ? ImArrayOut([.. c.Select(static v => v - 1)], dims, JgsNumericClass.UInt8, false)
            : ImArrayOut(c, dims, JgsNumericClass.Double, false);
        return wanted < 2 ? [y] : [y, ImArrayOut(mapData, [used, 3], JgsNumericClass.Double, false)];
    }

    /// <summary>
    /// <c>[X, map] = gray2ind(I, n)</c> in MATLAB code, as R2025b's gray2ind.m runs it (open item 376,
    /// ADR 0404): N checked by validateattributes and its range, I one of uint8, int16, uint16, double,
    /// logical or single, real and full; a mask is <c>n − 1</c> where it is set, any other picture
    /// <c>imlincomb((n − 1) / range, I)</c> (rounded half away from zero, saturated, NaN as zero; an int16
    /// picture moved to uint16 first). X is uint8 for at most 256 levels, uint16 past, zero-based, in the
    /// picture's shape; the map is <c>gray(n)</c>. Null when I holds no readable samples or N is not one
    /// number, which the general road answers.
    /// </summary>
    private static JgsValue[]? MatlabGray2indOutputs(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        if (args.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
        }

        if (args.Count > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:tooManyInputs", "Too many input arguments.");
        }

        ImArray image = IndexedArg(args[0]);
        double n = image.IsLogical ? 2 : 64;
        string nClass = "double";
        if (args.Count == 2)
        {
            ImArray given = IndexedArg(args[1]);
            if (!given.IsNumeric)
            {
                string text = "Expected input number 2, N, to be one of these types:\n\n" + Rgb2indMapTypes;
                if (given.ClassName is not ("char" or "cell"))
                {
                    text += $"\n\nInstead its type was {given.ClassName}.";
                }

                throw new JgsRuntimeException(line, col, "MATLAB:gray2ind:invalidType", text);
            }

            if (given.IsComplex)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:gray2ind:expectedReal", "Expected input number 2, N, to be real.");
            }

            if (given.HasData && given.Data.Any(static v => !double.IsFinite(v) || v != Math.Floor(v)))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:gray2ind:expectedInteger", "Expected input number 2, N, to be integer-valued.");
            }

            if (!given.HasData || given.Count != 1)
            {
                return null;
            }

            n = given.Data[0];
            nClass = given.ClassName;
            if (n < 1 || n > 65536)
            {
                throw new JgsRuntimeException(line, col, "images:gray2ind:inputOutOfRange",
                    "Input argument N to GRAY2IND must be an integer between 1 and 65536.");
            }
        }

        if (image.ClassName is not ("uint8" or "int16" or "uint16" or "double" or "logical" or "single"))
        {
            string text = "Expected input number 1, I, to be one of these types:\n\nuint8, int16, uint16, double, logical, single";
            if (image.ClassName is not ("char" or "cell"))
            {
                text += $"\n\nInstead its type was {image.ClassName}.";
            }

            throw new JgsRuntimeException(line, col, "MATLAB:gray2ind:invalidType", text);
        }

        if (image.IsComplex)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:gray2ind:expectedReal", "Expected input number 1, I, to be real.");
        }

        if (image.IsSparse)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:gray2ind:expectedNonsparse", "Expected input number 1, I, to be nonsparse.");
        }

        if (!image.HasData)
        {
            return null;
        }

        bool eight = n <= 256;
        double top = eight ? 255 : 65535;
        var x = new double[image.Data.Length];
        if (image.IsLogical)
        {
            // bw2index: uint8(BW) or uint16(BW), then X(BW) = n - 1.
            for (int i = 0; i < x.Length; i++)
            {
                x[i] = image.Data[i] != 0 ? n - 1 : 0;
            }
        }
        else
        {
            // imlincomb takes only a double K1: an integer or single N makes (n - 1) / range its class.
            if (nClass != "double")
            {
                throw new JgsRuntimeException(line, col, "MATLAB:imlincomb:invalidType",
                    $"Expected input number 1, K1, to be one of these types:\n\ndouble\n\nInstead its type was {nClass}.");
            }

            double range = image.ClassName switch { "uint8" => 255, "uint16" or "int16" => 65535, _ => 1 };
            double sf = (n - 1) / range;
            bool shift = image.ClassName == "int16";
            for (int i = 0; i < x.Length; i++)
            {
                double v = (shift ? image.Data[i] + 32768 : image.Data[i]) * sf;
                x[i] = double.IsNaN(v) ? 0 : Math.Clamp(Math.Round(v, MidpointRounding.AwayFromZero), 0, top);
            }
        }

        JgsValue plane = ImArrayOut(x, image.Dims, eight ? JgsNumericClass.UInt8 : JgsNumericClass.UInt16, false);
        if (wanted < 2)
        {
            return [plane];
        }

        // gray(n): (0:n-1)' / max(n - 1, 1) in each column.
        int levels = (int)n;
        var map = new double[levels * 3];
        for (int k = 0; k < levels; k++)
        {
            map[k] = map[k + levels] = map[k + (2 * levels)] = k / (double)Math.Max(levels - 1, 1);
        }

        return [plane, ImArrayOut(map, [levels, 3], JgsNumericClass.Double, false)];
    }

    /// <summary>
    /// <c>ind2gray(X, map)</c> in MATLAB code (open item 376, ADR 0404): parse_inputs' and iptcheckmap's
    /// checks, then a double, single or logical plane (a logical one warned about and read as
    /// <c>double(X)</c>, im2double's indexed reading of a mask) answered as ind2gray.m answers it:
    /// rgb2gray's colormap grey (<c>X * coef'</c> clamped to [0, 1]) of each pixel's entry, the plane
    /// clamped to the map, in the plane's class (a sparse plane gives a sparse answer, as <c>I = a</c>
    /// keeps it). Null for a uint8 or uint16 plane, which the general road answers through its lut.
    /// </summary>
    private static JgsValue? MatlabInd2gray(IReadOnlyList<JgsValue> args, int line, int col)
    {
        bool sparse = args.Count > 0 && args[0].Type == JgsType.Sparse && !args[0].IsComplexSparse;
        if (sparse)
        {
            args = [SparseDenseScalar(args[0]), .. args.Skip(1)];
        }

        ImArray? plane = MatlabInd2grayChecks(args, line, col);
        if (plane is null)
        {
            return null;
        }

        ImArray map = IndexedArg(args[1]);
        int entries = map.Dims[0];
        var grey = new double[entries];
        for (int k = 0; k < entries; k++)
        {
            // rgb2gray.m: the first row of inv(YIQ) written out in full, then min(max(I, 0), 1).
            double g = (0.29893602129377539 * map.Data[k]) + (0.58704307445112136 * map.Data[k + entries])
                + (0.11402090425510331 * map.Data[k + (2 * entries)]);
            grey[k] = Math.Min(Math.Max(g, 0), 1);
        }

        bool single = plane.ClassName == "single";
        var answer = new double[plane.Data.Length];
        for (int i = 0; i < answer.Length; i++)
        {
            double index = plane.Data[i];
            index = double.IsNaN(index) ? entries : Math.Max(1, Math.Min(index, entries));
            if (index != Math.Floor(index))
            {
                throw NotPositiveIndex(line, col);
            }

            double g = grey[(int)index - 1];
            answer[i] = single ? (float)g : g;
        }

        if (sparse && plane.Dims.Length == 2)
        {
            return JgsValue.Sparse(JGraph.Numerics.Sparse.CscMatrix.FromColumnMajor(answer, plane.Dims[0], plane.Dims[1]));
        }

        return ImArrayOut(answer, plane.Dims, single ? JgsNumericClass.Single : JgsNumericClass.Double, false);
    }

    /// <summary>
    /// ind2gray's parse_inputs in MATLAB code: X one of uint8, single, logical, double or uint16 and not
    /// empty, a logical plane warned about and read as <c>double(X)</c>, the map through
    /// iptcheckmap, and intlut's refusal of a complex integer plane. The plane to answer from for a
    /// floating or logical plane; null for a uint8 or uint16 one, or a plane without readable samples.
    /// </summary>
    private static ImArray? MatlabInd2grayChecks(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count < 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
        }

        if (args.Count > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:tooManyInputs", "Too many input arguments.");
        }

        ImArray x = IndexedArg(args[0]);
        if (x.ClassName is not ("uint8" or "single" or "logical" or "double" or "uint16"))
        {
            throw IndexedTypeRefusal("ind2gray", "uint8, single, logical, double, uint16", x.ClassName, line, col);
        }

        if (x.IsEmpty)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ind2gray:expectedNonempty", "Expected input number 1, X, to be nonempty.");
        }

        ImArray? replaced = x.ClassName is "double" or "single" && x.HasData && !x.IsSparse ? x : null;
        if (x.IsLogical)
        {
            if ((JgsLifetime.Current?.Interpreter.Host ?? JgsCallbackDispatcher.Current?.Interpreter?.Host) is { } host)
            {
                Warn(host, "images:ind2gray:invalidType",
                    "X should be a double, single, uint8, or uint16 array.  Convert your image to double using IM2DOUBLE(X,'INDEXED').");
            }

            // im2double(X, 'indexed') of a logical plane is double(X) with no offset, so both 0 and 1
            // read the map's first entry once clamped (measured: ind2gray(p > 0, map) is all map(1)'s grey).
            replaced = x.HasData
                ? new ImArray { ClassName = "double", Data = (double[])x.Data.Clone(), Dims = x.Dims, Class = JgsNumericClass.Double, IsNumeric = true }
                : null;
        }

        ImArray map = IndexedArg(args[1]);
        if (map.ClassName != "double" || map.IsEmpty || map.Dims.Length != 2 || map.IsComplex || map.Dims[1] != 3 || map.IsSparse)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:images:validate:badMapMatrix",
                "Function IND2GRAY expected input number 2, MAP, to be a valid colormap. Valid colormaps must be nonempty, double, 2-D matrices with 3 columns.");
        }

        if (map.Data.Any(static v => v < 0 || v > 1))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:images:validate:badMapValues",
                "Function IND2GRAY expected input number 2, MAP, to be a valid colormap. Valid colormaps cannot have values outside the range [0,1].");
        }

        if (x.IsComplex && x.ClassName is "uint8" or "uint16")
        {
            throw new JgsRuntimeException(line, col, "MATLAB:intlut:expectedReal", "Expected input number 1, A, to be real.");
        }

        return replaced;
    }
}
