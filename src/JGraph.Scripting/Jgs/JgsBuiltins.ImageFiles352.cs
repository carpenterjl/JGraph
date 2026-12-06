using System.Globalization;
using JGraph.Imaging;
using JGraph.Imaging.Codecs;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The image file leftovers of open item 352 (ADR 0389), in MATLAB code: writetif's and writegif's
/// options as R2025b's writetif.m and writegif.m take them (a 4-D GIF written as indices among them),
/// readgif's Frames and readbmp's refusal of anything but AutoOrient, and imfinfo's full field lists
/// for a BMP (imbmpinfo), a GIF (imgifinfo) and a TIFF (imtifinfo).
/// </summary>
internal static partial class JgsBuiltins
{
    private static readonly string[] GifWriteParameters =
        ["writemode", "comment", "disposalmethod", "delaytime", "transparentcolor", "loopcount", "location", "screensize", "backgroundcolor"];

    private static readonly string[] TifWriteParameters =
        ["compression", "description", "resolution", "rowsperstrip", "writemode", "colorspace"];

    private static readonly string[] TifCompressions = ["packbits", "ccitt", "deflate", "fax3", "fax4", "jpeg", "lzw", "none"];

    private static readonly string[] GifDisposals = ["leaveinplace", "restorebg", "restoreprevious", "donotspecify"];

    private static bool IsImageTextArgument(JgsValue value) => value.Type == JgsType.String || IsStringScalar(value);

    /// <summary>
    /// imwrite of a TIFF or GIF in MATLAB code, with every option writetif or writegif takes: true when
    /// the call was one (and is done), false for anything else, which the general road writes.
    /// </summary>
    private static bool MatlabImwriteTifOrGif(IReadOnlyList<JgsValue> args, JGraphScriptGlobals host, int line, int col)
    {
        if (args.Count < 2 || args[0].Type == JgsType.Image)
        {
            return false;
        }

        JgsValue? map = null;
        int at = 1;
        if (!IsImageTextArgument(args[1]))
        {
            if (args.Count < 3 || !IsImageTextArgument(args[2]))
            {
                return false;
            }

            map = args[1];
            at = 2;
        }

        string file = TextOf(args[at]);
        var rest = args.Skip(at + 1).ToList();
        string extension = Path.GetExtension(file).ToLowerInvariant();
        if (rest.Count % 2 == 1 && IsImageTextArgument(rest[0]) && TextOf(rest[0]).ToLowerInvariant() is "gif" or "tif" or "tiff")
        {
            extension = "." + TextOf(rest[0]).ToLowerInvariant();
            rest.RemoveAt(0);
        }

        bool gif = extension == ".gif";
        if (!gif && extension is not (".tif" or ".tiff"))
        {
            return false;
        }

        // imwrite's own checks: a name that is not text, and a colour map without three columns.
        for (int k = 0; k < rest.Count; k += 2)
        {
            if (!IsImageTextArgument(rest[k]))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:imagesci:imwrite:invalidArguments", "Invalid input combination.");
            }
        }

        ImArray? mapArray = null;
        if (map is not null)
        {
            mapArray = ReadImArray(map);
            if (mapArray.Count == 0)
            {
                mapArray = null;
            }
            else if (mapArray.Dims.Length < 2 || mapArray.Dims[1] != 3)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:imagesci:imwrite:invalidColormap", "Colormap must have three columns.");
            }
        }

        WarnMatlabSignedPixels(host, args[0], file);
        RefuseMatlabImwriteClass(args[0], file, line, col);
        string path = host.ResolveForWrite(file);
        if (gif)
        {
            MatlabWritegif(args[0], mapArray, path, rest, host, line, col);
        }
        else
        {
            MatlabWritetif(args[0], mapArray, path, rest, host, line, col);
        }

        return true;
    }

    /// <summary>
    /// The name-value pairs as writegif and writetif read them: each name lower-cased and completed to
    /// the one parameter it starts (two or more is <c>ambiguousParameterName</c>); a name no parameter
    /// starts is writegif's <c>unrecognizedParameterName</c> and writetif's inputParser refusal.
    /// </summary>
    private static Dictionary<string, JgsValue> WriterParameters(
        List<JgsValue> rest, string[] names, bool unknownRefusedByName, int line, int col)
    {
        var values = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
        for (int k = 0; k < rest.Count; k += 2)
        {
            string given = TextOf(rest[k]);
            string prop = given.ToLowerInvariant();
            string[] matches = [.. names.Where(n => n.StartsWith(prop, StringComparison.Ordinal))];
            if (matches.Length > 1 || (prop.Length == 0 && names.Length > 1))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:imagesci:validate:ambiguousParameterName",
                    $"Unrecognized argument name: '{prop}'.");
            }

            if (matches.Length == 0)
            {
                throw unknownRefusedByName
                    ? new JgsRuntimeException(line, col, "MATLAB:imagesci:validate:unrecognizedParameterName",
                        $"Unrecognized parameter name '{prop}'.")
                    : new JgsRuntimeException(line, col, "MATLAB:InputParser:UnmatchedParameter",
                        $"'{given}' is not a recognized parameter. For a list of valid name-value pair arguments, see the documentation for this function.");
            }

            if (k + 1 >= rest.Count)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:InputParser:ParamMissingValue",
                    $"Expected a value to follow parameter name '{given}'.");
            }

            values[matches[0]] = rest[k + 1];
        }

        return values;
    }

    /// <summary>validateattributes' type refusal, as an inputParser parameter reports it.</summary>
    private static JgsRuntimeException ParameterTypeError(string parameter, string? variable, string types, JgsValue value, int line, int col) =>
        new(line, col, "MATLAB:invalidType",
            $"The value of '{parameter}' is invalid. Expected {variable ?? "input"} to be one of these types:\n\n{types}\n\nInstead its type was {ClassOf(value, JgsDialect.Matlab)}.");

    private static JgsRuntimeException ParameterError(string parameter, string id, string text, int line, int col) =>
        new(line, col, id, $"The value of '{parameter}' is invalid. {text}");

    /// <summary>validatestring: the one choice the text starts (case aside), or its refusal.</summary>
    private static string ChooseString(string text, string[] choices, string? variable, int line, int col)
    {
        string lower = text.ToLowerInvariant();
        string? exact = choices.FirstOrDefault(c => c == lower);
        if (exact is not null)
        {
            return exact;
        }

        string[] matches = [.. choices.Where(c => lower.Length > 0 && c.StartsWith(lower, StringComparison.Ordinal))];
        string list = string.Join(", ", choices.Select(static c => $"'{c}'"));
        string head = variable is null ? "Expected input to match one of these values:" : $"Expected {variable} to match one of these values:";
        if (matches.Length == 1)
        {
            return matches[0];
        }

        if (matches.Length > 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ambiguousStringChoice",
                $"{head}\n\n{list}\n\nThe input, '{text}', matched more than one valid value.");
        }

        throw new JgsRuntimeException(line, col, "MATLAB:unrecognizedStringChoice",
            $"{head}\n\n{list}\n\nThe input, '{text}', did not match any of the valid values.");
    }

    /// <summary>A text parameter: char or string, nonempty (writetif's and writegif's scalartext validators).</summary>
    private static string TextParameter(Dictionary<string, JgsValue> values, string name, string variable, int line, int col)
    {
        JgsValue value = values[name];
        if (!IsImageTextArgument(value))
        {
            throw ParameterTypeError(name, variable, "char, string", value, line, col);
        }

        string text = TextOf(value);
        if (text.Length == 0)
        {
            throw ParameterError(name, "MATLAB:expectedNonempty", $"Expected {variable} to be nonempty.", line, col);
        }

        return text;
    }

    /// <summary>A double parameter checked as writegif checks it: integer-valued, a scalar or a vector of two.</summary>
    private static double[] DoubleParameter(
        Dictionary<string, JgsValue> values, string name, string variable, bool scalar, bool integer, int line, int col)
    {
        JgsValue value = values[name];
        if (ClassOf(value, JgsDialect.Matlab) != "double")
        {
            throw ParameterTypeError(name, variable, "double", value, line, col);
        }

        ImArray array = ReadImArray(value);
        if (integer && array.Data.Any(static v => !double.IsFinite(v) || v != Math.Floor(v)))
        {
            throw ParameterError(name, "MATLAB:expectedInteger", $"Expected {variable} to be integer-valued.", line, col);
        }

        if (scalar && array.Count != 1)
        {
            throw ParameterError(name, "MATLAB:expectedScalar", $"Expected {variable} to be a scalar.", line, col);
        }

        if (!scalar && array.Count != 2)
        {
            throw ParameterError(name, "MATLAB:incorrectNumel", $"Expected {variable} to be an array with number of elements equal to 2.", line, col);
        }

        return array.Data;
    }

    private static int RoundHalfAway(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    /// <summary>writegif (R2025b's writegif.m, measured against wgifc's bytes): see ADR 0389.</summary>
    private static void MatlabWritegif(
        JgsValue data, ImArray? map, string path, List<JgsValue> rest, JGraphScriptGlobals host, int line, int col)
    {
        ImArray mat = ReadImArray(data);
        if (mat.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:expectedNonempty", "The value of 'mat' is invalid. Expected input to be nonempty.");
        }

        Dictionary<string, JgsValue> values = WriterParameters(rest, GifWriteParameters, unknownRefusedByName: true, line, col);
        string writeMode = values.ContainsKey("writemode")
            ? ChooseString(TextParameter(values, "writemode", "WRITEMODE", line, col), ["append", "overwrite"], null, line, col)
            : "overwrite";
        string? comment = null;
        if (values.TryGetValue("comment", out JgsValue? commentValue))
        {
            if (commentValue.Type == JgsType.Cell)
            {
                JgsValue[] lines = commentValue.AsCell;
                if (lines.Length == 0)
                {
                    throw ParameterError("comment", "MATLAB:expectedNonempty", "Expected COMMENT to be nonempty.", line, col);
                }

                if (lines.Any(static l => l.Type != JgsType.String))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:imagesci:writegif:badComment",
                        "'Comment' value must be a column vector cell array of character vectors, a character vector, or a string array.");
                }

                comment = string.Concat(lines.Select(static l => l.AsString + "\r\n"));
            }
            else if (IsImageTextArgument(commentValue))
            {
                comment = TextOf(commentValue);
                if (comment.Length == 0)
                {
                    throw ParameterError("comment", "MATLAB:expectedNonempty", "Expected COMMENT to be nonempty.", line, col);
                }
            }
            else
            {
                throw ParameterTypeError("comment", "COMMENT", "char, cell, string", commentValue, line, col);
            }
        }

        int disposal = 0;
        if (values.ContainsKey("disposalmethod"))
        {
            string raw = TextParameter(values, "disposalmethod", "DISPOSALMETHOD", line, col);
            ChooseString(raw, GifDisposals, null, line, col);

            // writegif switches on the text as given, so an abbreviation validatestring took is "not specified".
            disposal = raw.ToLowerInvariant() switch
            {
                "leaveinplace" => 1,
                "restorebg" => 2,
                "restoreprevious" => 3,
                _ => 0,
            };
        }

        double? delay = null;
        if (values.TryGetValue("delaytime", out JgsValue? delayValue))
        {
            if (ClassOf(delayValue, JgsDialect.Matlab) != "double")
            {
                throw ParameterTypeError("delaytime", null, "double", delayValue, line, col);
            }

            ImArray d = ReadImArray(delayValue);
            if (d.Count != 1)
            {
                throw ParameterError("delaytime", "MATLAB:expectedScalar", "Expected input to be a scalar.", line, col);
            }

            if (!(d.Data[0] >= 0))
            {
                throw ParameterError("delaytime", "MATLAB:notGreaterEqual", "Expected input to be a scalar with value >= 0.", line, col);
            }

            if (d.Data[0] > 655)
            {
                throw ParameterError("delaytime", "MATLAB:notLessEqual", "Expected input to be a scalar with value <= 655.", line, col);
            }

            delay = d.Data[0];
        }

        double? transparentGiven = values.ContainsKey("transparentcolor")
            ? DoubleParameter(values, "transparentcolor", "TRANSPARENTCOLOR", scalar: true, integer: true, line, col)[0]
            : null;
        double? loopGiven = null;
        if (values.TryGetValue("loopcount", out JgsValue? loopValue))
        {
            ImArray l = ReadImArray(loopValue);
            bool ok = l.IsNumeric && l.Count == 1 && (double.IsInfinity(l.Data[0]) || (l.Data[0] <= 65535 && l.Data[0] >= 0));
            if (!ok)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:InputParser:ArgumentFailedValidation",
                    "The value of 'loopcount' is invalid. It must satisfy the function: @(x)isnumeric(x)&&isscalar(x)&&(isinf(x)||(x<=65535&&x>=0)).");
            }

            loopGiven = l.Data[0];
        }

        double[] location = values.ContainsKey("location")
            ? DoubleParameter(values, "location", "LOCATION", scalar: false, integer: true, line, col)
            : [0, 0];
        double? backgroundGiven = values.ContainsKey("backgroundcolor")
            ? DoubleParameter(values, "backgroundcolor", "BACKGROUNDCOLOR", scalar: true, integer: true, line, col)[0]
            : null;
        double[]? screen = values.ContainsKey("screensize")
            ? DoubleParameter(values, "screensize", "SCREENSIZE", scalar: false, integer: true, line, col)
            : null;

        int[] dims = mat.Dims;
        int nd = dims.Length;
        if (nd == 3 || nd > 4)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:imagesci:writegif:badSize",
                $"{nd}-D data is not supported for GIF files. Image data must be either 2-D (single-frame) or 4-D "
                + "(multi-frame, with third dimension of 1), and either grayscale or indexed.");
        }

        if (nd == 4 && dims[2] != 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:imagesci:writegif:indexedOnly",
                "4-D data must contain only grayscale or indexed images. The third dimension must be 1.");
        }

        int mapPages = map is null ? 0 : map.Dims.Length >= 3 ? map.Dims[2] : 1;
        if (map is not null && map.Dims.Length == 3 && nd != 4)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:imagesci:writegif:badColormapForSingleFrame",
                "Colormap may be 3-D only if 4-D image data is provided.");
        }

        int mapRows = map?.Dims[0] ?? 0;
        if (map is not null && mapRows > 256)
        {
            Warn(host, "MATLAB:imagesci:writegif:tooManyColormapEntries",
                "GIF supports colormaps with a maximum of 256 colors. Colormap will be truncated.");
            mapRows = 256;
        }

        bool oneBased = mat.ClassName == "double";
        int background = backgroundGiven is double bg ? (int)bg - (oneBased ? 1 : 0) : 0;
        int loops = -1;
        if (loopGiven is double lc)
        {
            double rounded = Math.Round(lc, MidpointRounding.AwayFromZero);
            loops = double.IsPositiveInfinity(rounded) ? 0 : rounded == 0 ? -1 : (int)rounded;
        }

        bool append = writeMode == "append";
        if (append)
        {
            void InAppend(string name) => Warn(host, "MATLAB:imagesci:writegif:badParameterInAppendMode",
                $"The '{name}' parameter has no effect in append mode.");
            if (comment is not null)
            {
                InAppend("COMMENT");
                comment = null;
            }

            if (loopGiven is not null)
            {
                InAppend("LOOPCOUNT");
                loops = -1;
            }

            if (screen is not null)
            {
                InAppend("SCREENSIZE");
                screen = null;
            }

            if (backgroundGiven is not null)
            {
                InAppend("BACKGROUNDCOLOR");
                background = 0;
            }
        }

        int delayHundredths = delay is double dt ? RoundHalfAway(dt * 100) : 50;
        int transparent = transparentGiven is double tc ? RoundHalfAway(tc) - (oneBased ? 1 : 0) : -1;

        bool appendExisting = append && File.Exists(path);
        double[,]? Page(int page)
        {
            if (map is null)
            {
                return null;
            }

            int rows = mapRows;
            var table = new double[rows, 3];
            int offset = page * map.Dims[0] * 3;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < 3; c++)
                {
                    table[r, c] = map.Data[offset + (c * map.Dims[0]) + r];
                }
            }

            return table;
        }

        double[,]? global = Page(0);
        if (global is null && !append)
        {
            int levels = mat.IsLogical ? 2 : 256;
            global = new double[levels, 3];
            for (int i = 0; i < levels; i++)
            {
                global[i, 0] = global[i, 1] = global[i, 2] = i / (double)Math.Max(levels - 1, 1);
            }
        }
        else if (global is null && !appendExisting)
        {
            global = new double[256, 3];
            for (int i = 0; i < 256; i++)
            {
                global[i, 0] = global[i, 1] = global[i, 2] = i / 255.0;
            }
        }

        int tableLength = map is not null ? mapRows : append ? 256 : global!.GetLength(0);
        int rowsCount = dims[0];
        int colsCount = dims[1];
        int frames = nd == 4 ? dims[3] : 1;
        int plane = rowsCount * colsCount;
        bool outside = false;
        var frameList = new List<GifIndexedFrame>(frames);
        for (int f = 0; f < frames; f++)
        {
            var indices = new byte[plane];
            for (int c = 0; c < colsCount; c++)
            {
                for (int r = 0; r < rowsCount; r++)
                {
                    double x = mat.Data[(f * plane) + (c * rowsCount) + r] - (oneBased ? 1 : 0);
                    if (x >= tableLength)
                    {
                        x = tableLength - 1;
                        outside = true;
                    }
                    else if (x < 0)
                    {
                        x = 0;
                        outside = true;
                    }

                    indices[(r * colsCount) + c] = (byte)JgsNumericClasses.Convert(x, JgsNumericClass.UInt8);
                }
            }

            // A 3-D map gives each later frame its own table; an appended frame with a map carries it.
            double[,]? local = append && map is not null ? Page(Math.Min(f, mapPages - 1))
                : !append && mapPages > 1 && f > 0 ? Page(Math.Min(f, mapPages - 1))
                : null;
            frameList.Add(new GifIndexedFrame(indices, local));
        }

        if (outside)
        {
            Warn(host, "MATLAB:imagesci:writegif:dataOutOfRange", GifOutOfRangeText);
        }

        if (transparent >= tableLength || transparent < -1)
        {
            Warn(host, "MATLAB:imagesci:writegif:transparentcolorNotUsed", "'TransparentColor' property out of range and will have no effect.");
            transparent = -1;
        }

        if (background >= tableLength || background < -1)
        {
            Warn(host, "MATLAB:imagesci:writegif:backgroundcolorNotUsed", "'BackgroundColor' property out of range and will have no effect.");
            background = -1;
        }

        var settings = new GifWriteSettings
        {
            DelayHundredths = delayHundredths,
            LoopCount = loops,
            Transparent = transparent,
            Background = background,
            Disposal = disposal,
            Left = RoundHalfAway(location[0]),
            Top = RoundHalfAway(location[1]),
            ScreenWidth = screen is null ? null : RoundHalfAway(screen[0]),
            ScreenHeight = screen is null ? null : RoundHalfAway(screen[1]),
            Comment = comment,
        };
        try
        {
            GifEncoder.WriteMatlab(path, frameList, colsCount, rowsCount, global, settings, appendExisting);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new JgsRuntimeException(line, col, $"imwrite: cannot write '{path}': {ex.Message}");
        }
    }

    /// <summary>writetif (R2025b's writetif.m, with wtifc's refusals measured): see ADR 0389.</summary>
    private static void MatlabWritetif(
        JgsValue data, ImArray? map, string path, List<JgsValue> rest, JGraphScriptGlobals host, int line, int col)
    {
        ImArray x = ReadImArray(data);
        int[] dims = x.Dims;
        if (dims.Length > 3)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:imagesci:writetif:tooManyDims", $"{dims.Length}-D data not supported for TIFF files.");
        }

        int planes = dims.Length == 3 ? dims[2] : 1;
        if (planes is not (1 or 3 or 4))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:imagesci:writetif:invalidComponentsNumber",
                $"Writing TIFFs with {planes} components is not supported with IMWRITE. Use Tiff instead. Type \"help Tiff\" for more information.");
        }

        Dictionary<string, JgsValue> values = WriterParameters(rest, TifWriteParameters, unknownRefusedByName: false, line, col);
        bool logical2D = x.IsLogical && planes == 1 && map is null;
        string compression = logical2D ? "ccitt" : "packbits";
        if (values.ContainsKey("compression"))
        {
            compression = ChooseString(TextParameter(values, "compression", "COMPRESSION", line, col), TifCompressions, null, line, col);
        }

        string? description = values.ContainsKey("description") ? TextParameter(values, "description", "DESCRIPTION", line, col) : null;
        double xres = 72, yres = 72;
        if (values.TryGetValue("resolution", out JgsValue? resValue))
        {
            if (ClassOf(resValue, JgsDialect.Matlab) != "double")
            {
                throw ParameterTypeError("resolution", "RESOLUTION", "double", resValue, line, col);
            }

            ImArray res = ReadImArray(resValue);
            if (res.Count == 0)
            {
                throw ParameterError("resolution", "MATLAB:expectedNonempty", "Expected RESOLUTION to be nonempty.", line, col);
            }

            if (res.Dims.Count(static d => d != 1) > 1)
            {
                throw ParameterError("resolution", "MATLAB:expectedVector", "Expected RESOLUTION to be a vector.", line, col);
            }

            xres = res.Data[0];
            yres = res.Count >= 2 ? res.Data[1] : res.Data[0];
        }

        double rowsPerStrip = -1;
        if (values.TryGetValue("rowsperstrip", out JgsValue? rpsValue))
        {
            ImArray rps = ReadImArray(rpsValue);
            if (!rps.IsNumeric)
            {
                throw ParameterTypeError("rowsperstrip", "ROWSPERSTRIP", "numeric", rpsValue, line, col);
            }

            if (rps.Count != 1)
            {
                throw ParameterError("rowsperstrip", "MATLAB:expectedScalar", "Expected ROWSPERSTRIP to be a scalar.", line, col);
            }

            if (!(rps.Data[0] >= 1))
            {
                throw ParameterError("rowsperstrip", "MATLAB:notGreaterEqual", "Expected ROWSPERSTRIP to be a scalar with value >= 1.", line, col);
            }

            rowsPerStrip = rps.Data[0];
        }

        bool append = values.ContainsKey("writemode")
            && ChooseString(TextParameter(values, "writemode", "MODE", line, col), ["overwrite", "append"], null, line, col) == "append";
        string colorspace = planes == 1 ? "gray" : "rgb";
        if (values.ContainsKey("colorspace"))
        {
            colorspace = ChooseString(TextParameter(values, "colorspace", "COLORSPACE", line, col), ["gray", "rgb", "cielab", "icclab"], null, line, col);
        }

        if (colorspace != "gray" && dims.Length != 3)
        {
            Warn(host, "MATLAB:imagesci:writetif:ignoredColorspaceInput", "Colorspace parameter ignored since the image array is not M-by-N-by-3.");
        }

        if (compression == "jpeg")
        {
            if (rowsPerStrip % 8 != 0)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:imagesci:writetif:badRowsPerStripForJpegCompression",
                    "RowsPerStrip must be a multiple of 8 for JPEG compression.");
            }

            if (x.IsLogical)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:imagesci:writetif:badDatatypeForJpegCompression",
                    "JPEG compression cannot be used on logical data.");
            }
        }

        // writetif's colour spaces for a three-plane picture: CIELab and ICCLab samples (a double L* in
        // [0, 100] and a*, b* in [-128, 127] become eight-bit codes), CIELab's a* and b* stored signed;
        // 'gray' given for three planes is written as CIELab without that shift (wtifc, measured).
        int? photometric = null;
        JgsValue samplesValue = data;
        if (planes == 3 && colorspace is "cielab" or "icclab")
        {
            bool sixteen = x.ClassName == "uint16";
            double[] lab = (double[])x.Data.Clone();
            int plane = dims[0] * dims[1];
            if (x.ClassName == "double")
            {
                for (int i = 0; i < lab.Length; i++)
                {
                    double v = i < plane ? Math.Round(lab[i] * 255 / 100, MidpointRounding.AwayFromZero) : Math.Round(lab[i] + 128, MidpointRounding.AwayFromZero);
                    lab[i] = JgsNumericClasses.Convert(v, JgsNumericClass.UInt8);
                }
            }

            if (colorspace == "cielab")
            {
                double half = sixteen ? 32768 : 128;
                for (int i = 0; i < lab.Length; i++)
                {
                    if (i < plane)
                    {
                        if (sixteen)
                        {
                            lab[i] = JgsNumericClasses.Convert(Math.Round(lab[i] * (65535.0 / 65280), MidpointRounding.AwayFromZero), JgsNumericClass.UInt16);
                        }
                    }
                    else
                    {
                        lab[i] = lab[i] <= half - 1 ? lab[i] + half : lab[i] - half;
                    }
                }
            }

            samplesValue = Stamped(lab, dims, sixteen ? JgsNumericClass.UInt16 : JgsNumericClass.UInt8);
            photometric = colorspace == "cielab" ? 8 : 9;
        }
        else if (planes == 3 && colorspace == "gray")
        {
            photometric = 8;
        }

        if (x.IsLogical && planes != 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:imagesci:writetif:unsupportedData",
                "1-bit TIFF images having more than 1 channel are not supported.");
        }

        if (compression is "ccitt" or "fax3" or "fax4" && !x.IsLogical)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:imagesci:wtifc:notBinaryAndCCITT", "CCITT compression is only valid for bilevel images.");
        }

        if (compression == "jpeg" && x.ClassName == "uint16")
        {
            throw new JgsRuntimeException(line, col, "imageio:tiffutils:libtiffError",
                "TIFF library error - 'JPEGSetupEncode: BitsPerSample 16 not allowed for JPEG.'");
        }

        if (xres < 0 || yres < 0)
        {
            double bad = xres < 0 ? xres : yres;
            string tag = xres < 0 ? "XResolution" : "YResolution";
            throw new JgsRuntimeException(line, col, "imageio:tiffutils:libtiffError",
                $"TIFF library error - '_TIFFVSetField: {path}: Bad value {bad.ToString("F6", CultureInfo.InvariantCulture)} for \"{tag}\" tag.'");
        }

        double[,]? table = null;
        if (map is not null)
        {
            table = new double[map.Dims[0], 3];
            for (int r = 0; r < map.Dims[0]; r++)
            {
                for (int c = 0; c < 3; c++)
                {
                    table[r, c] = map.Data[(c * map.Dims[0]) + r];
                }
            }
        }

        using ImageBuffer image = TiffSamples(ReadImArray(samplesValue));
        var options = new TiffWriteOptions(compression, description, xres, yres,
            rowsPerStrip >= 1 ? (int)Math.Min(Math.Truncate(rowsPerStrip), int.MaxValue) : null, photometric);
        try
        {
            TiffCodec.Write(path, image, append, table, options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            throw new JgsRuntimeException(line, col, $"imwrite: cannot write '{path}': {ex.Message}");
        }
    }

    /// <summary>An M-by-N, M-by-N-by-3 or M-by-N-by-4 array as an image buffer of its own class.</summary>
    private static ImageBuffer TiffSamples(ImArray x)
    {
        int rows = x.Dims[0];
        int cols = x.Dims.Length > 1 ? x.Dims[1] : 1;
        int planes = x.Dims.Length > 2 ? x.Dims[2] : 1;
        ImageClass carried = x.ClassName switch
        {
            "logical" => ImageClass.Logical,
            "uint8" => ImageClass.UInt8,
            "uint16" => ImageClass.UInt16,
            _ => ImageClass.Double,
        };
        var image = new ImageBuffer(rows, cols, planes) { Class = carried };
        for (int p = 0; p < planes; p++)
        {
            for (int c = 0; c < cols; c++)
            {
                for (int r = 0; r < rows; r++)
                {
                    double v = x.Data[(p * rows * cols) + (c * rows) + r];
                    image[r, c, p] = carried == ImageClass.Logical ? (v != 0 ? 1 : 0) : carried.FromNative(v);
                }
            }
        }

        return image;
    }

    /// <summary>
    /// imread of a GIF or BMP in MATLAB code, with readgif's and readbmp's argument rules: null for any
    /// other file (or a BMP the BMP reader does not take), which the general road reads.
    /// </summary>
    private static JgsValue[]? MatlabImreadGifOrBmp(
        IReadOnlyList<JgsValue> args, int wanted, JGraphScriptGlobals host, JgsRunningDialect dialect, int line, int col)
    {
        if (args.Count < 1 || !IsImageTextArgument(args[0]))
        {
            return null;
        }

        string path = host.Resolve(TextOf(args[0]));
        byte[] head = new byte[6];
        try
        {
            using FileStream stream = File.OpenRead(path);
            if (stream.Read(head, 0, 6) < 2)
            {
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        bool gif = GifFile.IsGif(head);
        bool bmp = head[0] == (byte)'B' && head[1] == (byte)'M';
        if (!gif && !bmp)
        {
            return null;
        }

        var rest = args.Skip(1).ToList();
        if (rest.Count > 0 && IsImageTextArgument(rest[0]) && TextOf(rest[0]).ToLowerInvariant() is "gif" or "bmp")
        {
            rest.RemoveAt(0);
        }

        // readgif: a number first is the frames; readbmp's arguments block has no positional argument.
        if (rest.Count > 0 && !IsImageTextArgument(rest[0]))
        {
            if (bmp)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
            }

            rest.Insert(0, JgsValue.Str("Frames"));
        }

        JgsValue? frames = null;
        for (int k = 0; k < rest.Count; k += 2)
        {
            string name = IsImageTextArgument(rest[k]) ? TextOf(rest[k]) : "";
            bool isFrames = gif && name.Equals("Frames", StringComparison.OrdinalIgnoreCase);
            bool isOrient = name.Equals("AutoOrient", StringComparison.OrdinalIgnoreCase);
            if (!isFrames && !isOrient)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", gif
                    ? $"Invalid argument name '{name}'. Name must be 'Frames' or 'AutoOrient'."
                    : $"Invalid argument name '{name}'. Use 'AutoOrient'.");
            }

            if (k + 1 >= rest.Count)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
            }

            JgsValue value = rest[k + 1];
            if (isOrient)
            {
                if (ClassOf(value, JgsDialect.Matlab) != "logical" || ReadImArray(value).Count != 1)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:validators:mustBeA",
                        "Invalid value for 'AutoOrient' argument. Value must be one of these types: 'logical'.");
                }
            }
            else
            {
                frames = value;
            }
        }

        try
        {
            if (bmp)
            {
                if (MatlabBmpOrGifSamples(path, 0, host) is not { } samples)
                {
                    return null;
                }

                return ImreadOutputs(samples.Image, samples.Palette, wanted, dialect);
            }

            byte[] bytes = File.ReadAllBytes(path);
            int count = GifFile.FrameCount(bytes);
            int[] chosen = GifFramesWanted(frames, count, line, col);
            (IReadOnlyList<ImageBuffer> pages, double[,] map) = GifFile.ReadFrames(bytes, [.. chosen.Select(static f => f - 1)]);
            if (pages.Count == 1)
            {
                return ImreadOutputs(pages[0], map, wanted, dialect);
            }

            int height = pages[0].Height;
            int width = pages[0].Width;
            var stack = new double[height * width * pages.Count];
            for (int p = 0; p < pages.Count; p++)
            {
                using ImageBuffer page = pages[p];
                for (int c = 0; c < width; c++)
                {
                    for (int r = 0; r < height; r++)
                    {
                        stack[(p * height * width) + (c * height) + r] = Math.Round(page[r, c, 0] * 255);
                    }
                }
            }

            JgsValue[] outputs = ImreadOutputs(null, map, wanted, dialect);
            outputs[0] = Stamped(stack, [height, width, 1, pages.Count], JgsNumericClass.UInt8);
            return outputs;
        }
        catch (ImageFileRefusal refusal)
        {
            throw new JgsRuntimeException(line, col, refusal.Identifier, refusal.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new JgsRuntimeException(line, col, $"imread: cannot read '{path}': {ex.Message}");
        }
    }

    /// <summary>imread's outputs: the samples (or a placeholder when null), the map, and an empty alpha.</summary>
    private static JgsValue[] ImreadOutputs(ImageBuffer? image, double[,]? palette, int wanted, JgsRunningDialect dialect)
    {
        JgsValue empty = JgsMatrix.Build(0, 0, static (_, _) => 0.0);
        JgsValue picture = image is null ? empty : ImreadPicture(image, dialect);
        if (wanted < 2)
        {
            return [picture];
        }

        JgsValue map = palette is null ? empty : JgsMatrix.Build(palette.GetLength(0), 3, (r, c) => palette[r, c]);
        return wanted < 3 ? [picture, map] : [picture, map, empty];
    }

    /// <summary>
    /// readgif's frames, one-based: its validateFrames (numeric, char or string, nonempty, a vector;
    /// 'all' by validatestring, though only 'all' itself means every frame and any other text is read as
    /// its character codes), then the range check (<c>frameCount</c>) and the index's own refusal of a
    /// fraction.
    /// </summary>
    private static int[] GifFramesWanted(JgsValue? frames, int count, int line, int col)
    {
        if (frames is null)
        {
            return [1];
        }

        string className = ClassOf(frames, JgsDialect.Matlab);
        bool text = className is "char" or "string";
        if (!text && JgsNumericClasses.Parse(className) is null)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:invalidType",
                "Invalid value for 'Frames' argument. Expected input to be one of these types:\n\n"
                + "double, single, uint8, uint16, uint32, uint64, int8, int16, int32, int64, char, string\n\n"
                + $"Instead its type was {className}.");
        }

        double[] wantedFrames;
        if (text)
        {
            string value = TextOf(frames);
            if (value.Length == 0)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:expectedNonempty", "Invalid value for 'Frames' argument. Expected input to be nonempty.");
            }

            ChooseString(value, ["all"], "Frames", line, col);
            if (value == "all")
            {
                return [.. Enumerable.Range(1, count)];
            }

            wantedFrames = [.. value.Select(static ch => (double)ch)];
        }
        else
        {
            // The arguments block makes a 0-by-0 a 1-by-0 (then refused as empty) and refuses a matrix.
            ImArray array = ReadImArray(frames);
            if (array.Count == 0)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:expectedNonempty", "Invalid value for 'Frames' argument. Expected input to be nonempty.");
            }

            if (array.Dims.Count(static d => d != 1) > 1)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:validation:IncompatibleSize", "Invalid value for 'Frames' argument. Value must be a vector.");
            }

            wantedFrames = array.Data;
        }

        if (wantedFrames.Any(f => !(f >= 1) || f > count))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:imagesci:readgif:frameCount", $"Frames must be in the range 1 to {count}.");
        }

        if (wantedFrames.Any(static f => f != Math.Floor(f)))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:badsubscript",
                "Index in position 4 is invalid. Array indices must be positive integers or logical values.");
        }

        return [.. wantedFrames.Select(static f => (int)f)];
    }

    private static JgsValue UInt8Scalar(double value) => JgsNumericClasses.Stamp(JgsValue.Number(value), JgsNumericClass.UInt8);

    private static JgsValue UInt16Scalar(double value) => JgsNumericClasses.Stamp(JgsValue.Number(value), JgsNumericClass.UInt16);

    private static JgsValue EmptyDouble() => JgsMatrix.Build(0, 0, static (_, _) => 0.0);

    private static JgsValue RowOf(IReadOnlyList<double> values) =>
        values.Count == 1 ? JgsValue.Number(values[0]) : JgsMatrix.FromColumnMajorDims([.. values], [1, values.Count]);

    private static JgsValue MatrixOf(double[,] m) => JgsMatrix.Build(m.GetLength(0), m.GetLength(1), (r, c) => m[r, c]);

    /// <summary>initializeMetadataStruct's FileModDate: <c>datestr</c> of the file's time.</summary>
    private static string FileModDate(string path) =>
        File.GetLastWriteTime(path).ToString("dd-MMM-yyyy HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>One struct array from entries that may hold different fields, in the order first met; a missing field is <c>[]</c>.</summary>
    private static JgsValue InfoStructArray(List<List<(string Name, JgsValue Value)>> entries)
    {
        var order = new List<string>();
        foreach (List<(string Name, JgsValue Value)> entry in entries)
        {
            foreach ((string name, _) in entry)
            {
                if (!order.Contains(name))
                {
                    order.Add(name);
                }
            }
        }

        var built = new Dictionary<string, JgsValue>[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            var fields = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
            foreach (string name in order)
            {
                fields[name] = EmptyDouble();
            }

            foreach ((string name, JgsValue value) in entries[i])
            {
                fields[name] = value;
            }

            built[i] = fields;
        }

        return JgsValue.StructArray(new JgsStructArray(built, [.. order]), built.Length, 1);
    }

    /// <summary>imfinfo of a GIF in MATLAB code: imgifinfo's fields, one entry a frame (open item 352).</summary>
    private static JgsValue MatlabGifInfo(string path, byte[] bytes)
    {
        (IReadOnlyList<GifFrame> frames, _) = GifFile.Parse(bytes);
        GifHeader header = GifFile.Describe(bytes);
        string full = Path.GetFullPath(path);
        string modified = FileModDate(path);
        var entries = new List<List<(string, JgsValue)>>();
        foreach (GifFrame frame in frames)
        {
            entries.Add(
            [
                ("Filename", JgsValue.Str(full)),
                ("FileModDate", JgsValue.Str(modified)),
                ("FileSize", JgsValue.Number(bytes.Length)),
                ("Format", JgsValue.Str(header.Signature)),
                ("FormatVersion", JgsValue.Str(header.Version)),
                ("Left", UInt16Scalar(frame.Left + 1)),
                ("Top", UInt16Scalar(frame.Top + 1)),
                ("Width", UInt16Scalar(frame.Width)),
                ("Height", UInt16Scalar(frame.Height)),
                ("BitDepth", JgsValue.Number(frame.BitDepth)),
                ("ColorType", JgsValue.Str("indexed")),
                ("FormatSignature", JgsValue.Str(header.Signature + header.Version)),
                ("BackgroundColor", header.Background is int b ? UInt8Scalar(Math.Min(b + 1, 255)) : EmptyDouble()),
                ("AspectRatio", UInt8Scalar(header.Aspect)),
                ("ColorTable", MatrixOf(frame.Table)),
                ("Interlaced", JgsValue.Str(frame.Interlaced ? "yes" : "no")),
            ]);
        }

        // The control block's fields are added as imgifinfo first assigns them, frame by frame:
        // DelayTime, TransparentColor (only where the block has one), DisposalMethod.
        var dynamicOrder = new List<string>();
        for (int i = 0; i < frames.Count; i++)
        {
            GifFrame frame = frames[i];
            if (frame.Disposal is not int disposal)
            {
                continue;
            }

            var assigned = new List<(string, JgsValue)> { ("DelayTime", JgsValue.Number(frame.Delay ?? 0)) };
            if (frame.Transparent is int t)
            {
                assigned.Add(("TransparentColor", JgsValue.Number(t + 1)));
            }

            assigned.Add(("DisposalMethod", JgsValue.Str(disposal switch
            {
                0 => "DoNotspecify",
                1 => "LeaveInPlace",
                2 => "RestoreBG",
                3 => "RestorePrevious",
                _ => "UnknownMethod",
            })));
            foreach ((string name, _) in assigned)
            {
                if (!dynamicOrder.Contains(name))
                {
                    dynamicOrder.Add(name);
                }
            }

            entries[i].AddRange(assigned);
        }

        // Each entry lists the dynamic fields in the order they were first met, before the comment.
        for (int i = 0; i < entries.Count; i++)
        {
            List<(string Name, JgsValue Value)> entry = entries[i];
            var dynamicPart = new List<(string, JgsValue)>();
            foreach (string name in dynamicOrder)
            {
                int at = entry.FindIndex(e => e.Name == name);
                dynamicPart.Add((name, at >= 0 ? entry[at].Value : EmptyDouble()));
            }

            entry.RemoveAll(e => dynamicOrder.Contains(e.Name));
            entry.AddRange(dynamicPart);
            if (header.Comment is not null)
            {
                entry.Add(("CommentExtension", JgsValue.Str(header.Comment)));
            }

            entry.Add(("AutoOrientedWidth", UInt16Scalar(frames[i].Width)));
            entry.Add(("AutoOrientedHeight", UInt16Scalar(frames[i].Height)));
        }

        return InfoStructArray(entries);
    }

    /// <summary>imfinfo of a BMP in MATLAB code: imbmpinfo's fields for the header's version (open item 352).</summary>
    private static JgsValue MatlabBmpInfo(string path, byte[] bytes, BmpHeader header)
    {
        uint U32(int at) => at + 4 <= bytes.Length ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)) : 0;
        int I32(int at) => at + 4 <= bytes.Length ? System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at)) : 0;
        int U16(int at) => at + 2 <= bytes.Length ? System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at)) : 0;

        int size = header.HeaderSize;
        if (header.Os2)
        {
            return MatlabOs2BmpInfo(path, bytes, header);
        }

        bool bitfields = size >= 40 && header.Compression == 3;
        string version = size switch
        {
            12 => "Version 2 (Microsoft Windows 2.x)",
            108 => "Version 4 (Microsoft Windows 95)",
            124 => "Version 5 (Microsoft Windows 2000)",
            _ => bitfields ? "Version 3 (Microsoft Windows NT)" : "Version 3 (Microsoft Windows 3.x)",
        };

        // NumColormapEntries counts the bytes between where imbmpinfo's reads stop and the pixels.
        long readTo = size == 12 ? 26 : size is 40 or 56 ? (bitfields ? 66 : 54) : 14 + size;
        long entrySize = size == 12 ? 3 : 4;
        double entries = bitfields && size is 40 or 56 ? 0 : Math.Floor((header.DataOffset - readTo) / (double)entrySize);
        if (bitfields && size == 108)
        {
            entries = Math.Floor((header.DataOffset - readTo) / 4.0);
        }

        JgsValue colormap = header.Map is { } map && entries > 0 ? MatrixOf(map) : EmptyDouble();
        string colorType = entries > 0 ? "indexed" : header.BitDepth <= 8 ? "grayscale" : "truecolor";
        string compression = size == 12 ? "none" : header.Compression switch
        {
            0 => "none",
            1 => "8-bit RLE",
            2 => "4-bit RLE",
            3 => "bitfields",
            _ => "24-bit RLE",
        };

        var masks = new double[] { U32(54), U32(58), U32(62) };
        bool masksRead = bitfields || size >= 108;
        var entry = new List<(string, JgsValue)>
        {
            ("Filename", JgsValue.Str(Path.GetFullPath(path))),
            ("FileModDate", JgsValue.Str(FileModDate(path))),
            ("FileSize", JgsValue.Number(header.FileSize)),
            ("Format", JgsValue.Str("bmp")),
            ("FormatVersion", JgsValue.Str(version)),
            ("Width", JgsValue.Number(header.Width)),
            ("Height", JgsValue.Number(header.Height)),
            ("BitDepth", JgsValue.Number(header.BitDepth)),
            ("ColorType", JgsValue.Str(colorType)),
            ("FormatSignature", JgsValue.Str("BM")),
            ("NumColormapEntries", JgsValue.Number(entries)),
            ("Colormap", colormap),
            ("RedMask", masksRead ? JgsValue.Number(masks[0]) : EmptyDouble()),
            ("GreenMask", masksRead ? JgsValue.Number(masks[1]) : EmptyDouble()),
            ("BlueMask", masksRead ? JgsValue.Number(masks[2]) : EmptyDouble()),
            ("ImageDataOffset", JgsValue.Number(header.DataOffset)),
            ("BitmapHeaderSize", JgsValue.Number(size)),
            ("NumPlanes", JgsValue.Number(size == 12 ? U16(22) : U16(26))),
            ("CompressionType", JgsValue.Str(compression)),
        };
        if (size != 12)
        {
            entry.Add(("BitmapSize", JgsValue.Number(U32(34))));
            entry.Add(("HorzResolution", JgsValue.Number(I32(38))));
            entry.Add(("VertResolution", JgsValue.Number(I32(42))));
            entry.Add(("NumColorsUsed", JgsValue.Number(U32(46))));
            entry.Add(("NumImportantColors", JgsValue.Number(U32(50))));
        }

        if (size >= 108)
        {
            entry.Add(("AlphaMask", JgsValue.Number(U32(66))));
            entry.Add(("ColorspaceType", JgsValue.Str(U32(70) switch
            {
                0 => "Calibrated RGB",
                1934772034 => "sRGB",
                1466527264 => "Windows default",
                1279872587 => "Linked profile",
                1296188740 => "Embedded profile",
                _ => "Unknown",
            })));
            string[] names = ["RedX", "RedY", "RedZ", "GreenX", "GreenY", "GreenZ", "BlueX", "BlueY", "BlueZ"];
            for (int i = 0; i < names.Length; i++)
            {
                entry.Add((names[i], JgsValue.Number(I32(74 + (4 * i)))));
            }

            entry.Add(("GammaRed", JgsValue.Number(U32(110))));
            entry.Add(("GammaGreen", JgsValue.Number(U32(114))));
            entry.Add(("GammaBlue", JgsValue.Number(U32(118))));
        }

        if (size >= 124)
        {
            entry.Add(("Intent", JgsValue.Str(U32(122) switch
            {
                0 => "None",
                1 => "Graphic: Saturation",
                2 => "Proof: Relative Colorimetric",
                4 => "Picture: Perceptual",
                8 => "Match: Absolute Colorimetric",
                _ => "",
            })));
            entry.Add(("ProfileDataOffset", JgsValue.Number(U32(126))));
            entry.Add(("ProfileSize", JgsValue.Number(U32(130))));
        }

        entry.Add(("AutoOrientedWidth", JgsValue.Number(header.Width)));
        entry.Add(("AutoOrientedHeight", JgsValue.Number(header.Height)));
        return InfoStructArray([entry]);
    }

    /// <summary>Whether the bytes begin with a TIFF signature (either byte order).</summary>
    private static bool IsTiffBytes(byte[] bytes) =>
        bytes.Length >= 4 && ((bytes[0] == 0x49 && bytes[1] == 0x49 && bytes[2] == 42 && bytes[3] == 0)
            || (bytes[0] == 0x4D && bytes[1] == 0x4D && bytes[2] == 0 && bytes[3] == 42));

    /// <summary>imfinfo of a TIFF in MATLAB code: imtifinfo's fields, one entry a page (open item 352).</summary>
    private static JgsValue MatlabTiffInfo(string path, long fileSize)
    {
        IReadOnlyList<TiffPageInfo> pages = TiffCodec.Describe(path);
        string full = Path.GetFullPath(path);
        string modified = FileModDate(path);
        var entries = new List<List<(string, JgsValue)>>();
        foreach (TiffPageInfo page in pages)
        {
            int samples = page.SamplesPerPixel;
            double[] Repeat(double v) => [.. Enumerable.Repeat(v, samples)];
            bool swapped = page.Orientation is >= 5 and <= 8;
            JgsValue Longs(long[] values) => values.Length == 0 ? EmptyDouble() : RowOf([.. values.Select(static v => (double)v)]);
            var entry = new List<(string, JgsValue)>
            {
                ("Filename", JgsValue.Str(full)),
                ("FileModDate", JgsValue.Str(modified)),
                ("FileSize", JgsValue.Number(fileSize)),
                ("Format", JgsValue.Str("tif")),
                ("FormatVersion", EmptyDouble()),
                ("Width", JgsValue.Number(page.Width)),
                ("Height", JgsValue.Number(page.Height)),
                ("BitDepth", JgsValue.Number(page.BitsPerSample * samples)),
                ("ColorType", JgsValue.Str(page.Photometric switch
                {
                    0 or 1 => "grayscale",
                    2 => "truecolor",
                    3 => "indexed",
                    5 => "CMYK",
                    6 => "YCbCr",
                    8 => "CIELab",
                    9 => "ICCLab",
                    _ => "unknown",
                })),
                ("FormatSignature", RowOf([.. page.Signature.Select(static b => (double)b)])),
                ("ByteOrder", JgsValue.Str(page.BigEndian ? "big-endian" : "little-endian")),
                ("NewSubFileType", JgsValue.Number(page.NewSubFileType)),
                ("BitsPerSample", RowOf(Repeat(page.BitsPerSample))),
                ("Compression", JgsValue.Str(page.Compression switch
                {
                    1 => "Uncompressed",
                    2 => "CCITT 1D",
                    3 => "Group 3 Fax",
                    4 => "Group 4 Fax",
                    5 => "LZW",
                    6 => "OJPEG",
                    7 => "JPEG",
                    8 or 32946 => "Deflate",
                    32773 => "PackBits",
                    _ => "unknown",
                })),
                ("PhotometricInterpretation", JgsValue.Str(page.Photometric switch
                {
                    0 => "WhiteIsZero",
                    1 => "BlackIsZero",
                    2 => "RGB",
                    3 => "RGB Palette",
                    4 => "Transparency mask",
                    5 => "CMYK",
                    6 => "YCbCr",
                    8 => "CIELab",
                    9 => "ICCLab",
                    10 => "ITULab",
                    _ => "unknown",
                })),
                ("StripOffsets", Longs(page.StripOffsets)),
                ("SamplesPerPixel", JgsValue.Number(samples)),
                ("RowsPerStrip", page.RowsPerStrip is int rps ? JgsValue.Number(rps) : EmptyDouble()),
                ("StripByteCounts", Longs(page.StripByteCounts)),
                ("XResolution", page.XResolution is double xr ? JgsValue.Number(xr) : EmptyDouble()),
                ("YResolution", page.YResolution is double yr ? JgsValue.Number(yr) : EmptyDouble()),
                ("ResolutionUnit", JgsValue.Str(page.ResolutionUnit switch { 1 => "None", 3 => "Centimeter", _ => "Inch" })),
                ("Colormap", page.Colormap is { } map ? MatrixOf(map) : EmptyDouble()),
                ("PlanarConfiguration", JgsValue.Str(page.PlanarConfiguration == 2 ? "Planar" : "Chunky")),
                ("TileWidth", page.TileWidth is int tw ? JgsValue.Number(tw) : EmptyDouble()),
                ("TileLength", page.TileLength is int tl ? JgsValue.Number(tl) : EmptyDouble()),
                ("TileOffsets", Longs(page.TileOffsets)),
                ("TileByteCounts", Longs(page.TileByteCounts)),
                ("Orientation", JgsValue.Number(page.Orientation)),
                ("AutoOrientedWidth", JgsValue.Number(swapped ? page.Height : page.Width)),
                ("AutoOrientedHeight", JgsValue.Number(swapped ? page.Width : page.Height)),
                ("FillOrder", JgsValue.Number(page.FillOrder)),
                ("GrayResponseUnit", JgsValue.Number(0.01)),
                ("MaxSampleValue", RowOf(Repeat(Math.Pow(2, page.BitsPerSample) - 1))),
                ("MinSampleValue", RowOf(Repeat(0))),
                ("Thresholding", JgsValue.Number(page.Thresholding)),
                ("Offset", JgsValue.Number(page.Offset)),
            };
            if (page.Description is not null)
            {
                entry.Add(("ImageDescription", JgsValue.Str(page.Description)));
            }

            if (page.JpegTables is { } tables)
            {
                entry.Add(("JPEGTables", RowOf([.. tables.Select(static b => (double)b)])));
            }

            entries.Add(entry);
        }

        return InfoStructArray(entries);
    }
}
