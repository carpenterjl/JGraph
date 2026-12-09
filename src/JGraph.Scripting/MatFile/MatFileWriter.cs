using System.IO;
using System.Numerics;
using System.Text;
using JGraph.Scripting.Jgs;
using static JGraph.Scripting.MatFile.MatConstants;

namespace JGraph.Scripting.MatFile;

/// <summary>
/// Writes level-5 MAT-files that real MATLAB opens: numbers in every integer and floating class,
/// complex values, logicals, char rows and char matrices, N-D shapes, sparse matrices, cell arrays
/// and struct arrays. Elements go out uncompressed — MATLAB reads those unconditionally — in
/// little-endian order, which is the order this codebase runs in; the reader takes either.
/// </summary>
/// <remarks>
/// <para>
/// This writes version 5; version 7.3 is <see cref="MatV73Writer"/>'s, for MATLAB code only (ADR
/// 0235, lifting ADR 0065's refusal once R2025b had loaded its files). Types this writer has no
/// element for — maps, .NET values — are refused by name rather than flattened into numbers; a
/// string array, a datetime and a duration are JGraph's own object elements, written in MATLAB code
/// (ADR 0235) and refused in JGS.
/// </para>
/// <para>
/// An instance of a user class and a function handle are written too (V6, ADR 0167, appendix A
/// #111 and #113), in the format's own object and function elements: an object is its class name
/// and its properties laid out as a struct's fields; a handle is the struct <c>functions</c>
/// reports (<c>function</c>, <c>type</c>, <c>file</c>, and for an anonymous function the
/// <c>workspace</c> it captured). Two names over one handle object share one element id, kept in
/// the second word of the array flags, so the reader hands back one instance for both; a handle
/// met a second time is written as its id alone, which is also what stops a cycle. MATLAB keeps
/// its own objects in an opaque subsystem this does not write, so it reads these elements as
/// old-style objects at best — the recorded shortfall; JGraph reads them as what they were.
/// </para>
/// </remarks>
internal static class MatFileWriter
{
    /// <summary>What one write remembers across its elements: the handle objects met so far, by element id, and the function form.</summary>
    private sealed class Session
    {
        public readonly Dictionary<JgsObject, int> Handles = new(ReferenceEqualityComparer.Instance);

        /// <summary>Whether a function handle is written in MATLAB's own form (<see cref="WriteMatlabFunction"/>) rather than this build's.</summary>
        public bool MatlabFunctions;
    }

    /// <summary>Writes <paramref name="variables"/> to <paramref name="path"/>, in order.</summary>
    /// <exception cref="NotSupportedException">A value has no MAT representation.</exception>
    public static void Write(string path, IEnumerable<(string Name, JgsValue Value)> variables) =>
        Write(path, variables, matlabFunctions: false);

    /// <summary>
    /// <see cref="Write(string, IEnumerable{ValueTuple{string, JgsValue}})"/>, with function handles
    /// in MATLAB's own form when <paramref name="matlabFunctions"/> is set: the form MATLAB reads,
    /// which a figure file for it needs (open item 77), where this build's own form is refused by
    /// MATLAB's loader whole ("Cannot read file").
    /// </summary>
    public static void Write(string path, IEnumerable<(string Name, JgsValue Value)> variables, bool matlabFunctions)
    {
        var session = new Session { MatlabFunctions = matlabFunctions };
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = new BinaryWriter(stream);

        // 116 text bytes, 8 subsystem-offset bytes, version, endian tag.
        byte[] description = Encoding.ASCII.GetBytes(
            "MATLAB 5.0 MAT-file, Created by JGraph on " +
            DateTime.Now.ToString("ddd MMM dd HH:mm:ss yyyy", System.Globalization.CultureInfo.InvariantCulture));
        var header = new byte[116];
        Array.Fill(header, (byte)' ');
        Array.Copy(description, header, Math.Min(description.Length, header.Length));
        writer.Write(header);
        writer.Write(new byte[8]);
        writer.Write((ushort)0x0100);
        writer.Write((byte)'I');
        writer.Write((byte)'M');

        foreach ((string name, JgsValue value) in variables)
        {
            byte[] matrix = MatrixElement(session, name, value);
            writer.Write(MiMatrix);
            writer.Write(matrix.Length);
            writer.Write(matrix);
        }
    }

    /// <summary>
    /// Writes <paramref name="variables"/> into an existing file, keeping the names it does not
    /// mention. There is no way to splice one variable into a v5 file in place — the format is a
    /// flat run of elements with no directory — so appending is honestly a read, a merge and a
    /// rewrite, which is also why a name being appended replaces the one already there.
    /// </summary>
    public static void Append(string path, IEnumerable<(string Name, JgsValue Value)> variables)
    {
        var merged = new List<(string Name, JgsValue Value)>();
        if (File.Exists(path))
        {
            merged.AddRange(MatFileReader.Read(path));
        }

        foreach ((string name, JgsValue value) in variables)
        {
            merged.RemoveAll(existing => string.Equals(existing.Name, name, StringComparison.Ordinal));
            merged.Add((name, value));
        }

        Write(path, merged);
    }

    /// <summary>
    /// Why <paramref name="value"/> cannot be written, or null when it can. A reason rather than a
    /// bare no, because "cannot be saved" without the type name sends a script author looking in the
    /// wrong place.
    /// </summary>
    public static string? WhyNotWritable(JgsValue value) =>
        WhyNotWritable(value, new HashSet<JgsObject>(ReferenceEqualityComparer.Instance));

    /// <summary>
    /// <see cref="WhyNotWritable(JgsValue)"/> with the handle objects already being asked about:
    /// a handle whose property holds itself, or two that hold each other, is asked once.
    /// </summary>
    private static string? WhyNotWritable(JgsValue value, HashSet<JgsObject> asking)
    {
        // A .NET value lives in the process that made it; there is nothing a file could keep of it
        // that would come back as the same object (ADR 0174).
        if (value.Type == JgsType.External)
        {
            return $"a {value.AsExternal.ClassName}, a .NET value, which a MAT-file cannot hold";
        }

        // In the MATLAB dialect a string array, a datetime and a duration are written anywhere as the
        // object elements a table's have been since open item 128 (open item 131: R2025b saves them
        // bare); the JGS dialect keeps refusing them. MATLAB code running now, not a dialect a session
        // built on this thread left behind (open item 164, ADR 0362).
        bool ownElements = JgsRunningDialect.ThreadRunsMatlab;
        if (value.IsStringArray && !ownElements)
        {
            return "a string array, which only version 7.3 MAT-files can hold — convert it with cellstr or char";
        }

        if (value.IsDatetime && !ownElements)
        {
            return "a datetime, which a version 5 MAT-file cannot hold — convert it with datenum or string";
        }

        if (value.IsDuration && !ownElements)
        {
            return "a duration, which a version 5 MAT-file cannot hold — convert it with seconds or string";
        }

        if (value.IsStringArray || value.IsDatetime || value.IsDuration)
        {
            return null;
        }

        // An instance of a user class is written as its properties, so it is refused only for what
        // one of them holds (V6, #111); a function handle for what it captured, or for being a
        // kind — a bound method, an inline — that has no text to re-make it from (#113).
        if (value.Type == JgsType.Object)
        {
            return asking.Add(value.AsObject)
                ? value.AsObject.Fields.Values.Select(held => WhyNotWritable(held, asking)).FirstOrDefault(static why => why is not null)
                : null;
        }

        if (value.Type == JgsType.Function)
        {
            return value.AsCallable switch
            {
                AnonymousFunction anonymous => anonymous.CapturedVariables
                    .Select(captured => WhyNotWritable(captured.Value, asking))
                    .FirstOrDefault(static why => why is not null),
                NamedHandle or UserFunction or BuiltinFunction => null,
                _ => "a function handle with no name or text to save it by, which cannot be written to a MAT-file",
            };
        }

        // A table is written as JGraph's own object element (open item 128), its string and time
        // variables inside it; any other variable is asked about as itself.
        if (value.Type == JgsType.Table)
        {
            JGraph.Data.Table table = value.AsTable;
            foreach (JGraph.Data.TableColumn column in table.Columns)
            {
                JgsValue held = JgsBuiltins.TableColumnValue(table, column.Name, 0, 0);
                if (!held.IsStringArray && !held.IsDatetime && !held.IsDuration && WhyNotWritable(held, asking) is { } why)
                {
                    return why;
                }
            }

            return null;
        }

        // An empty function handle is a function element with no body (open item 388, ADR 0413).
        if (JgsBuiltins.IsEmptyFunctionHandle(value))
        {
            return null;
        }

        // A class name means the value is standing in for a built-in object — a containers.Map, an
        // MException. Version 5 has no element for one, and the storage underneath is an
        // implementation detail that would come back as a bare number, so the name is what the
        // refusal should say.
        if (value.ClassName is string className)
        {
            return $"a {className}, which cannot be written to a MAT-file";
        }

        switch (value.Type)
        {
            case JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.String or JgsType.Sparse:
                return null;
            case JgsType.Array:
                return CharMatrixRows(value) is null && value.ArrayLength > 0 && AllStrings(value)
                    ? "a ragged array of text, which has no MAT-file shape"
                    : null;
            case JgsType.Cell:
                return value.AsCell.Select(held => WhyNotWritable(held, asking)).FirstOrDefault(static why => why is not null);
            case JgsType.Struct:
                return value.AsStructArray.Elements
                    .SelectMany(static element => element.Values)
                    .Select(held => WhyNotWritable(held, asking))
                    .FirstOrDefault(static why => why is not null);
            default:
                return $"a {value.TypeName}, which cannot be written to a MAT-file";
        }
    }

    private static byte[] MatrixElement(Session session, string name, JgsValue value)
    {
        using var buffer = new MemoryStream();
        using var w = new BinaryWriter(buffer);

        // Reached only inside a table, which is the one place they are written (open item 128).
        if (value.IsStringArray)
        {
            WriteStringArray(session, w, name, value);
            w.Flush();
            return buffer.ToArray();
        }

        if (value.IsDatetime || value.IsDuration)
        {
            WriteTime(session, w, name, value);
            w.Flush();
            return buffer.ToArray();
        }

        // A calendarDuration was written as the struct it is kept in and came back a struct (open
        // item 131); in the MATLAB dialect it is an object element of its class, read back as itself.
        if (JgsBuiltins.IsCalendarDuration(value) && JgsRunningDialect.ThreadRunsMatlab)
        {
            WriteFlags(w, MxObject);
            WriteDimensions(w, [1, 1]);
            WriteName(w, name);
            WriteDataElement(w, MiInt8, Encoding.ASCII.GetBytes("calendarDuration"));
            string[] names = ["components", "format"];
            WriteFieldNames(w, names);

            // The components are the struct the value is kept in, written as one.
            using (var nested = new MemoryStream())
            using (var inner = new BinaryWriter(nested))
            {
                WriteStruct(session, inner, string.Empty, value);
                inner.Flush();
                w.Write(MiMatrix);
                w.Write((int)nested.Length);
                w.Write(nested.ToArray());
            }

            WriteNested(session, w, JgsValue.Str(value.TimeTag!.Format));
            w.Flush();
            return buffer.ToArray();
        }

        // An empty function handle: R2025b writes the function class, its size and its name, and
        // nothing after them (open item 388, ADR 0413; probe p12f_save, -v6 and -v7 alike).
        if (JgsBuiltins.IsEmptyFunctionHandle(value))
        {
            WriteFlags(w, MxFunction);
            WriteDimensions(w, value.Dims);
            WriteName(w, name);
            w.Flush();
            return buffer.ToArray();
        }

        switch (value.Type)
        {
            case JgsType.Table:
                WriteTable(session, w, name, value.AsTable);
                break;
            case JgsType.Number:
                WriteNumeric(w, name, [value.AsNumber], null, [1, 1], value.NumericClass);
                break;
            case JgsType.Bool:
                WriteLogical(w, name, [value.AsNumber != 0], [1, 1]);
                break;
            case JgsType.Complex:
                WriteNumeric(w, name, [value.AsComplex.Real], [value.AsComplex.Imaginary], [1, 1],
                    value.NumericClass == JgsNumericClass.Single ? JgsNumericClass.Single : JgsNumericClass.Double); // open item 346, ADR 0381
                break;
            case JgsType.String:
                WriteChar(w, name, [value.AsString]);
                break;
            case JgsType.Array when value.IsCategorical:
                WriteCategorical(session, w, name, value);
                break;
            case JgsType.Array:
                WriteArray(w, name, value);
                break;
            case JgsType.Sparse when value.IsComplexSparse:
                WriteComplexSparse(w, name, value.AsComplexSparse, value.NumericClass == JgsNumericClass.Single); // open item 298, ADR 0364
                break;
            case JgsType.Sparse:
                WriteSparse(w, name, value.AsSparse, value.IsLogicalSparse, value.NumericClass == JgsNumericClass.Single);
                break;
            case JgsType.Cell:
                WriteCell(session, w, name, value);
                break;
            case JgsType.Struct:
                WriteStruct(session, w, name, value);
                break;
            case JgsType.Object:
                WriteObject(session, w, name, value.AsObject);
                break;
            case JgsType.Function:
                WriteFunction(session, w, name, value);
                break;
            default:
                throw new NotSupportedException($"A {value.TypeName} cannot be saved to a MAT-file.");
        }

        w.Flush();
        return buffer.ToArray();
    }

    private static void WriteArray(BinaryWriter w, string name, JgsValue value)
    {
        // A matrix built as an array of row arrays (the shape older code produces) reports the row
        // count as its length, so it has to be flattened down its columns before anything else looks
        // at it. A flat shaped array already stores itself that way and is left alone, packed buffer
        // and all — the difference shows in whether the element count matches the two dimensions.
        if (JgsMatrix.IsMatrix(value) && value.ArrayLength != JgsMatrix.RowCount(value) * JgsMatrix.ColCount(value))
        {
            int matrixRows = JgsMatrix.RowCount(value);
            int matrixCols = JgsMatrix.ColCount(value);
            var flat = new JgsValue[matrixRows * matrixCols];
            for (int c = 0; c < matrixCols; c++)
            {
                for (int r = 0; r < matrixRows; r++)
                {
                    flat[r + (c * matrixRows)] = JgsMatrix.At(value, r, c);
                }
            }

            JgsValue flattened = JgsValue.Shaped(flat, matrixRows, matrixCols);
            flattened.SetNumericClass(value.NumericClass);
            WriteArray(w, name, flattened);
            return;
        }

        int count = value.ArrayLength;
        int[] dims = value.Dims;

        if (CharMatrixRows(value) is string[] rows)
        {
            WriteChar(w, name, rows);
            return;
        }

        // Asking each element rather than the storage: a packed complex array reads as a buffer of
        // plain numbers when every imaginary part is zero, which is the answer that should be written.
        bool allBool = count > 0 && (!value.IsPacked || value.PackedKind == JgsPackedKind.Bool);
        bool anyComplex = false;
        for (int i = 0; i < count && (allBool || !anyComplex); i++)
        {
            JgsType elementType = value.ElementAt(i).Type;
            allBool &= elementType == JgsType.Bool;
            anyComplex |= elementType == JgsType.Complex;
        }

        // complex(1, 0) is saved complex, and loads complex in R2025b (open item 298, ADR 0364).
        anyComplex |= JgsBuiltins.IsZeroImagFlagged(value);

        if (allBool)
        {
            var bits = new bool[count];
            for (int i = 0; i < count; i++)
            {
                bits[i] = value.ElementAt(i).AsNumber != 0;
            }

            WriteLogical(w, name, bits, dims);
            return;
        }

        var real = new double[count];
        double[]? imaginary = anyComplex ? new double[count] : null;
        for (int i = 0; i < count; i++)
        {
            JgsValue element = value.ElementAt(i);
            if (element.Type == JgsType.Complex)
            {
                Complex c = element.AsComplex;
                real[i] = c.Real;
                imaginary![i] = c.Imaginary;
            }
            else
            {
                real[i] = element.AsNumber;
            }
        }

        // A complex array is double or single: there is no complex integer class here to write. A
        // complex single is single, as R2025b writes it (open item 346, ADR 0381; probe p8b_b).
        WriteNumeric(w, name, real, imaginary, dims,
            anyComplex && value.NumericClass != JgsNumericClass.Single ? JgsNumericClass.Double : value.NumericClass);
    }

    /// <summary>
    /// The rows of a char matrix, or null when <paramref name="value"/> is not one.
    /// </summary>
    /// <remarks>
    /// Since M105 a char matrix says so itself, so this asks the tag rather than sniffing for a column
    /// of equal-length strings — which is what it had to do while a char matrix <em>was</em> that
    /// column, and which could not tell one from an ordinary array that happened to hold text.
    /// </remarks>
    private static string[]? CharMatrixRows(JgsValue value) =>
        value.IsCharMatrix && value.ArrayLength > 0 ? value.CharMatrixRows() : null;

    private static bool AllStrings(JgsValue value)
    {
        if (value.IsPacked)
        {
            return false;
        }

        for (int i = 0; i < value.ArrayLength; i++)
        {
            if (value.ElementAt(i).Type != JgsType.String)
            {
                return false;
            }
        }

        return true;
    }

    private static void WriteNumeric(
        BinaryWriter w, string name, double[] real, double[]? imaginary, int[] dims, JgsNumericClass numericClass)
    {
        (int arrayClass, int dataType, _) = EncodingOf(numericClass);
        WriteFlags(w, arrayClass | (imaginary is not null ? FlagComplex : 0));
        WriteDimensions(w, dims);
        WriteName(w, name);
        WriteTypedData(w, real, dataType);
        if (imaginary is not null)
        {
            WriteTypedData(w, imaginary, dataType);
        }
    }

    private static void WriteLogical(BinaryWriter w, string name, bool[] bits, int[] dims)
    {
        WriteFlags(w, MxUInt8 | FlagLogical);
        WriteDimensions(w, dims);
        WriteName(w, name);
        var bytes = new byte[bits.Length];
        for (int i = 0; i < bits.Length; i++)
        {
            bytes[i] = bits[i] ? (byte)1 : (byte)0;
        }

        WriteDataElement(w, MiUInt8, bytes);
    }

    /// <summary>Writes text as a char array; several equal-length rows become a char matrix.</summary>
    private static void WriteChar(BinaryWriter w, string name, string[] rows)
    {
        int width = rows.Length == 0 ? 0 : rows[0].Length;
        WriteFlags(w, MxChar);
        WriteDimensions(w, [width == 0 ? 0 : rows.Length, width]);
        WriteName(w, name);

        // Down the columns, like every other array: row r of column c is the (c*rows + r)th unit.
        var bytes = new byte[rows.Length * width * 2];
        int at = 0;
        for (int c = 0; c < width; c++)
        {
            foreach (string row in rows)
            {
                bytes[at++] = (byte)(row[c] & 0xFF);
                bytes[at++] = (byte)(row[c] >> 8);
            }
        }

        // Sixteen-bit units either way; the type says what they are. MATLAB reads miUINT16 units
        // in the machine's own code page - a unit past 255 loses its high byte, measured in R2025b
        // (probe u7b_char) - and miUTF16 units as the UTF-16 they are, which is what it writes
        // itself once a char is past ASCII.
        WriteDataElement(w, Array.Exists(rows, static row => row.AsSpan().ContainsAnyExceptInRange('\0', '\x7F')) ? MiUtf16 : MiUInt16, bytes);
    }

    private static void WriteSparse(BinaryWriter w, string name, JGraph.Numerics.Sparse.CscMatrix matrix,
        bool logical = false, bool single = false)
    {
        // The array-flags word carries nzmax for a sparse array, where it is unused otherwise. A
        // logical matrix is the sparse class with the logical bit and its values one byte each; a
        // single one is the single class with the sparse-data bit and its values four bytes each, as
        // R2025b writes them (-v6, open item 331, ADR 0369).
        w.Write(MiUInt32);
        w.Write(8);
        w.Write(logical ? MxSparse | FlagLogical | FlagSparseData : single ? MxSingle | FlagSparseData : MxSparse);
        w.Write(Math.Max(matrix.NonZeroCount, 1));

        WriteDimensions(w, [matrix.Rows, matrix.Cols]);
        WriteName(w, name);
        WriteInt32Data(w, matrix.RowIndices, matrix.NonZeroCount);
        WriteInt32Data(w, matrix.ColumnStarts, matrix.Cols + 1);
        WriteTypedData(w, matrix.Values.AsSpan(0, matrix.NonZeroCount).ToArray(), logical ? MiUInt8 : single ? MiSingle : MiDouble);
    }

    /// <summary>
    /// A complex sparse array: the real sparse layout with the complex flag and an imaginary part. A
    /// single one is the single class with the sparse-data bit and both parts four bytes a value, as
    /// R2025b writes it (open item 345, ADR 0381; its -v6 file's flags are 0x1807).
    /// </summary>
    private static void WriteComplexSparse(BinaryWriter w, string name, JgsComplexSparse matrix, bool single = false)
    {
        w.Write(MiUInt32);
        w.Write(8);
        w.Write(single ? MxSingle | FlagComplex | FlagSparseData : MxSparse | FlagComplex);
        w.Write(Math.Max(matrix.NonZeroCount, 1));

        WriteDimensions(w, [matrix.Rows, matrix.Cols]);
        WriteName(w, name);
        WriteInt32Data(w, matrix.RowIndices, matrix.NonZeroCount);
        WriteInt32Data(w, matrix.ColumnStarts, matrix.Cols + 1);
        WriteTypedData(w, Array.ConvertAll(matrix.Values, static v => v.Real), single ? MiSingle : MiDouble);
        WriteTypedData(w, Array.ConvertAll(matrix.Values, static v => v.Imaginary), single ? MiSingle : MiDouble);
    }

    private static void WriteCell(Session session, BinaryWriter w, string name, JgsValue value)
    {
        JgsValue[] elements = value.AsCell;
        WriteFlags(w, MxCell);
        WriteDimensions(w, elements.Length == 0 ? [0, 0] : value.Dims);
        WriteName(w, name);
        foreach (JgsValue element in elements)
        {
            WriteNested(session, w, element);
        }
    }

    private static void WriteStruct(Session session, BinaryWriter w, string name, JgsValue value)
    {
        JgsStructArray payload = value.AsStructArray;
        string[] names = payload.FieldNames;

        WriteFlags(w, MxStruct);
        WriteDimensions(w, payload.Length == 0 ? [0, 0] : value.Dims);
        WriteName(w, name);
        WriteFieldNames(w, names);

        // Element by element, each element's fields consecutively — the order the reader expects.
        foreach (Dictionary<string, JgsValue> element in payload.Elements)
        {
            WriteFields(session, w, names, element);
        }
    }

    /// <summary>
    /// An instance of a user class (V6, #111): the object element — the class name ahead of the
    /// fields — with the properties as the fields. A handle object carries an element id in the
    /// flags' second word, the same id at every mention, so the reader hands back one instance
    /// for every name and slot that held it; a mention after the first carries the id and no
    /// fields. A deleted handle is marked, and loads deleted.
    /// </summary>
    private static void WriteObject(Session session, BinaryWriter w, string name, JgsObject instance)
    {
        bool seen = false;
        int id = 0;
        if (instance.Class.IsHandle)
        {
            seen = session.Handles.TryGetValue(instance, out id);
            if (!seen)
            {
                id = session.Handles.Count + 1;
                session.Handles[instance] = id;
            }
        }

        WriteFlags(w, MxObject | (instance.Deleted ? FlagDeletedHandle : 0), id);
        WriteDimensions(w, [1, 1]);
        WriteName(w, name);
        WriteDataElement(w, MiInt8, Encoding.ASCII.GetBytes(instance.Class.Name));

        // A Transient property is not saved (U6), so load finds its default. An enumeration member
        // is its name (packages plan, P2: pkg.E.B loads as the member B), written as a field of its
        // own that no class declares.
        string[] names = seen ? [] : [.. instance.Fields.Keys.Where(name => instance.Class.Property(name) is not { Transient: true })];
        IReadOnlyDictionary<string, JgsValue> fields = instance.Fields;
        if (!seen && instance.EnumerationName is { } member)
        {
            names = [EnumerationMemberField, .. names];
            fields = new Dictionary<string, JgsValue>(instance.Fields, StringComparer.Ordinal) { [EnumerationMemberField] = JgsValue.Str(member) };
        }

        WriteFieldNames(w, names);
        if (!seen)
        {
            WriteFields(session, w, names, fields);
        }
    }

    /// <summary>The field under which an enumeration member's name is saved beside its properties (P2).</summary>
    internal const string EnumerationMemberField = "__enumerationMember";

    /// <summary>
    /// A categorical (open item 122): an object element of class <c>categorical</c> whose fields are
    /// the codes in the array's shape, the category names as a column, and the two flags. JGraph
    /// reads it back as the categorical it was; MATLAB keeps its own categoricals in the subsystem
    /// this writer does not write, so it reads this as an old-style object at best.
    /// </summary>
    private static void WriteCategorical(Session session, BinaryWriter w, string name, JgsValue value)
    {
        JgsCategoricalTag tag = value.CategoricalTag!;
        JgsValue codes = JgsCategorical.ToDouble(value);
        JgsValue names = JgsCategorical.CategoriesColumn(tag);
        WriteFlags(w, MxObject);
        WriteDimensions(w, [1, 1]);
        WriteName(w, name);
        WriteDataElement(w, MiInt8, Encoding.ASCII.GetBytes("categorical"));
        string[] fields = ["codes", "categoryNames", "isOrdinal", "isProtected"];
        WriteFieldNames(w, fields);
        WriteFields(session, w, fields, new Dictionary<string, JgsValue>(StringComparer.Ordinal)
        {
            ["codes"] = codes,
            ["categoryNames"] = names,
            ["isOrdinal"] = JgsValue.Bool(tag.Ordinal),
            ["isProtected"] = JgsValue.Bool(tag.Protected),
        });
    }

    /// <summary>
    /// A table or timetable (open item 128): an object element of its class whose fields are the
    /// variable names, a cell of the variables' values, the row names, the row count, the row times,
    /// and the properties a script can set. JGraph reads it back as the table it was; MATLAB keeps its
    /// own tables in the subsystem this writer does not write, so it reads this as an old-style object
    /// at best, as it does a categorical.
    /// </summary>
    private static void WriteTable(Session session, BinaryWriter w, string name, JGraph.Data.Table table)
    {
        static JgsValue Row(IEnumerable<string> texts)
        {
            JgsValue[] cells = [.. texts.Select(JgsValue.Str)];
            JgsValue cell = JgsValue.Cell(cells);
            cell.Reshape(cells.Length == 0 ? 0 : 1, cells.Length);
            return cell;
        }

        JgsValue data = JgsValue.Cell([.. table.Columns.Select(c => JgsBuiltins.TableColumnValue(table, c.Name, 0, 0))]);
        data.Reshape(table.ColumnCount == 0 ? 0 : 1, table.ColumnCount);
        JgsValue rowNames = Row(table.RowNames ?? []);
        if (table.RowNames is { Count: > 0 })
        {
            rowNames.Reshape(table.RowNames.Count, 1);
        }

        var fields = new Dictionary<string, JgsValue>(StringComparer.Ordinal)
        {
            ["varNames"] = Row(table.ColumnNames),
            ["data"] = data,
            ["rowNames"] = rowNames,
            ["nrows"] = JgsValue.Number(table.RowCount),
            ["rowTimes"] = table.RowTimes is { } times ? JgsBuiltins.TableColumnValue(new JGraph.Data.Table([times]), times.Name, 0, 0) : JgsValue.Array([]),
            ["rowTimesName"] = JgsValue.Str(table.RowTimes?.Name ?? string.Empty),
            ["description"] = JgsValue.Str(table.Description ?? string.Empty),
            ["units"] = Row(table.VariableUnits ?? []),
            ["descriptions"] = Row(table.VariableDescriptions ?? []),
            ["dimNames"] = Row(table.DimensionNames ?? []),
        };

        WriteFlags(w, MxObject);
        WriteDimensions(w, [1, 1]);
        WriteName(w, name);
        WriteDataElement(w, MiInt8, Encoding.ASCII.GetBytes(table.RowTimes is null ? "table" : "timetable"));
        string[] names = [.. fields.Keys];
        WriteFieldNames(w, names);
        WriteFields(session, w, names, fields);
    }

    /// <summary>A string array inside a table: an object element of class <c>string</c> holding its texts and which are missing.</summary>
    private static void WriteStringArray(Session session, BinaryWriter w, string name, JgsValue value)
    {
        int count = value.ArrayLength;
        var texts = new JgsValue[count];
        var missing = new JgsValue[count];
        for (int i = 0; i < count; i++)
        {
            string text = value.ElementAt(i).AsString;
            missing[i] = JgsValue.Bool(text == JgsBuiltins.MissingSentinel);
            texts[i] = JgsValue.Str(text == JgsBuiltins.MissingSentinel ? string.Empty : text);
        }

        JgsValue textCell = JgsValue.Cell(texts);
        textCell.Reshape(value.Rows, value.Cols);
        JgsValue mask = count == 0 ? JgsValue.Array([]) : JgsMatrix.FromElements(missing, value.Rows, value.Cols);
        WriteFlags(w, MxObject);
        WriteDimensions(w, [1, 1]);
        WriteName(w, name);
        WriteDataElement(w, MiInt8, Encoding.ASCII.GetBytes("string"));
        string[] names = ["text", "missing"];
        WriteFieldNames(w, names);
        WriteFields(session, w, names, new Dictionary<string, JgsValue>(StringComparer.Ordinal) { ["text"] = textCell, ["missing"] = mask });
    }

    /// <summary>A datetime or duration inside a table: an object element of its class holding its milliseconds and its tag.</summary>
    private static void WriteTime(Session session, BinaryWriter w, string name, JgsValue value)
    {
        JgsTimeTag tag = value.TimeTag!;
        double[] ms = JgsBuiltins.TimeMs(value);
        int[] dims = value.Type == JgsType.Array ? value.Dims : [1, 1];
        var fields = new Dictionary<string, JgsValue>(StringComparer.Ordinal)
        {
            ["data"] = JgsMatrix.FromColumnMajorDims(ms, dims),
            ["format"] = JgsValue.Str(tag.Format),
            ["timeZone"] = JgsValue.Str(tag.TimeZone ?? string.Empty),
            ["formatSet"] = JgsValue.Bool(tag.FormatSet),
        };
        WriteFlags(w, MxObject);
        WriteDimensions(w, [1, 1]);
        WriteName(w, name);
        WriteDataElement(w, MiInt8, Encoding.ASCII.GetBytes(tag.Kind == JgsTimeKind.Datetime ? "datetime" : "duration"));
        string[] names = [.. fields.Keys];
        WriteFieldNames(w, names);
        WriteFields(session, w, names, fields);
    }

    /// <summary>
    /// A function handle (V6, #113): the function element holding the struct <c>functions</c>
    /// reports — the text or name, the kind, the file (none: a loaded handle's names come from where
    /// it is loaded), and an anonymous function's captured workspace, whose values load as fresh
    /// values the way every saved value does.
    /// </summary>
    private static void WriteFunction(Session session, BinaryWriter w, string name, JgsValue value)
    {
        if (session.MatlabFunctions)
        {
            WriteMatlabFunction(session, w, name, value);
            return;
        }

        var body = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
        switch (value.AsCallable)
        {
            case AnonymousFunction anonymous:
            {
                body["function"] = JgsValue.Str(anonymous.Text);
                body["type"] = JgsValue.Str("anonymous");
                body["file"] = JgsValue.Str(string.Empty);
                var captured = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
                foreach ((string captive, JgsValue held) in anonymous.CapturedVariables)
                {
                    captured[captive] = held;
                }

                body["workspace"] = JgsValue.Struct(captured);
                break;
            }

            case NamedHandle or UserFunction or BuiltinFunction:
                body["function"] = JgsValue.Str(value.AsCallable.Name);
                body["type"] = JgsValue.Str("simple");
                body["file"] = JgsValue.Str(string.Empty);
                break;
            default:
                throw new NotSupportedException("A function handle with no name or text to save it by cannot be saved to a MAT-file.");
        }

        WriteFlags(w, MxFunction);
        WriteDimensions(w, [1, 1]);
        WriteName(w, name);
        string[] names = [.. body.Keys];
        WriteFieldNames(w, names);
        WriteFields(session, w, names, body);
    }

    /// <summary>
    /// A function handle as R2025b writes one (probe <c>oi77_fh</c>, read off a <c>-v6</c> file): the
    /// function element holds one nested struct of <c>matlabroot</c>, <c>separator</c>, <c>sentinel</c>
    /// (<c>'@'</c>) and <c>function_handle</c>, itself the struct <c>functions</c> reports - the
    /// name or text, the kind, the file (none here: the handle is re-made where it is loaded) and,
    /// for an anonymous function, an empty <c>within_file_path</c>. MATLAB keeps an anonymous
    /// function's workspace as an object of its own in the subsystem; the cell of one struct that
    /// <c>functions</c> answers in its place is an access violation in R2025b's loader (probe
    /// <c>oi77_verify</c>), so no workspace is written and a captured variable is lost to MATLAB.
    /// </summary>
    private static void WriteMatlabFunction(Session session, BinaryWriter w, string name, JgsValue value)
    {
        var described = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
        switch (value.AsCallable)
        {
            case AnonymousFunction anonymous:
                described["function"] = JgsValue.Str(anonymous.Text);
                described["type"] = JgsValue.Str("anonymous");
                described["file"] = JgsValue.Str(string.Empty);
                described["within_file_path"] = JgsValue.Str(string.Empty);
                break;

            case NamedHandle or UserFunction or BuiltinFunction:
                described["function"] = JgsValue.Str(value.AsCallable.Name);
                described["type"] = JgsValue.Str("simple");
                described["file"] = JgsValue.Str(string.Empty);
                break;
            default:
                throw new NotSupportedException("A function handle with no name or text to save it by cannot be saved to a MAT-file.");
        }

        var outer = new Dictionary<string, JgsValue>(StringComparer.Ordinal)
        {
            ["matlabroot"] = JgsValue.Str(string.Empty),
            ["separator"] = JgsValue.Str("\\"),
            ["sentinel"] = JgsValue.Str("@"),
            ["function_handle"] = JgsValue.Struct(described),
        };

        WriteFlags(w, MxFunction);
        WriteDimensions(w, [1, 1]);
        WriteName(w, name);
        WriteNested(session, w, JgsValue.Struct(outer));
    }

    /// <summary>Field name length (a small element), then the names in fixed 32-byte slots.</summary>
    private static void WriteFieldNames(BinaryWriter w, string[] names)
    {
        // The small form: the type and a size of four bytes share the first word. The size written
        // here was the slot length until U7b; MATLAB read the file all the same, and it was not the format.
        w.Write((4 << 16) | MiInt32);
        w.Write(FieldNameLength);

        var slots = new byte[names.Length * FieldNameLength];
        for (int i = 0; i < names.Length; i++)
        {
            byte[] encoded = Encoding.ASCII.GetBytes(names[i]);
            if (encoded.Length >= FieldNameLength)
            {
                throw new NotSupportedException($"Field name '{names[i]}' is too long for a MAT-file (31 characters max).");
            }

            Array.Copy(encoded, 0, slots, i * FieldNameLength, encoded.Length);
        }

        WriteDataElement(w, MiInt8, slots);
    }

    private static void WriteFields(Session session, BinaryWriter w, string[] names, IReadOnlyDictionary<string, JgsValue> element)
    {
        foreach (string field in names)
        {
            WriteNested(session, w, element.TryGetValue(field, out JgsValue? stored) && stored is not null
                ? stored
                : JgsValue.Array([]));
        }
    }

    private static void WriteNested(Session session, BinaryWriter w, JgsValue value)
    {
        byte[] nested = MatrixElement(session, string.Empty, value);
        w.Write(MiMatrix);
        w.Write(nested.Length);
        w.Write(nested);
    }

    // --- Subelement plumbing ---------------------------------------------------------------------

    /// <summary>The array class and data encoding a numeric class is stored as, so <c>int8</c> stays int8.</summary>
    private static (int ArrayClass, int DataType, int Width) EncodingOf(JgsNumericClass numericClass) => numericClass switch
    {
        JgsNumericClass.Single => (MxSingle, MiSingle, 4),
        JgsNumericClass.Int8 => (MxInt8, MiInt8, 1),
        JgsNumericClass.UInt8 => (MxUInt8, MiUInt8, 1),
        JgsNumericClass.Int16 => (MxInt16, MiInt16, 2),
        JgsNumericClass.UInt16 => (MxUInt16, MiUInt16, 2),
        JgsNumericClass.Int32 => (MxInt32, MiInt32, 4),
        JgsNumericClass.UInt32 => (MxUInt32, MiUInt32, 4),
        JgsNumericClass.Int64 => (MxInt64, MiInt64, 8),
        JgsNumericClass.UInt64 => (MxUInt64, MiUInt64, 8),
        _ => (MxDouble, MiDouble, 8),
    };

    /// <summary>The array flags: the class and its bits, then the second word — nzmax for a sparse array, an object's element id here, zero otherwise.</summary>
    private static void WriteFlags(BinaryWriter w, int flags, int second = 0)
    {
        w.Write(MiUInt32);
        w.Write(8);
        w.Write(flags);
        w.Write(second);
    }

    private static void WriteDimensions(BinaryWriter w, int[] dims)
    {
        w.Write(MiInt32);
        w.Write(dims.Length * 4);
        foreach (int dim in dims)
        {
            w.Write(dim);
        }

        if (dims.Length % 2 != 0)
        {
            w.Write(0); // subelements are padded to eight bytes
        }
    }

    private static void WriteName(BinaryWriter w, string name) =>
        WriteDataElement(w, MiInt8, Encoding.ASCII.GetBytes(name));

    private static void WriteInt32Data(BinaryWriter w, int[] values, int count)
    {
        w.Write(MiInt32);
        w.Write(count * 4);
        for (int i = 0; i < count; i++)
        {
            w.Write(values[i]);
        }

        if (count % 2 != 0)
        {
            w.Write(0);
        }
    }

    /// <summary>Writes the values in the encoding their class calls for; the caller already ordered them by column.</summary>
    private static void WriteTypedData(BinaryWriter w, double[] values, int dataType)
    {
        int width = dataType switch
        {
            MiInt8 or MiUInt8 => 1,
            MiInt16 or MiUInt16 => 2,
            MiSingle or MiInt32 or MiUInt32 => 4,
            _ => 8,
        };

        w.Write(dataType);
        w.Write(values.Length * width);
        foreach (double value in values)
        {
            switch (dataType)
            {
                case MiSingle: w.Write((float)value); break;
                case MiInt8: w.Write((sbyte)value); break;
                case MiUInt8: w.Write((byte)value); break;
                case MiInt16: w.Write((short)value); break;
                case MiUInt16: w.Write((ushort)value); break;
                case MiInt32: w.Write((int)value); break;
                case MiUInt32: w.Write((uint)value); break;
                case MiInt64: w.Write((long)value); break;
                case MiUInt64: w.Write((ulong)value); break;
                default: w.Write(value); break;
            }
        }

        int pad = (8 - (values.Length * width % 8)) % 8;
        for (int i = 0; i < pad; i++)
        {
            w.Write((byte)0);
        }
    }

    private static void WriteDataElement(BinaryWriter w, int type, byte[] data)
    {
        w.Write(type);
        w.Write(data.Length);
        w.Write(data);
        int pad = (8 - (data.Length % 8)) % 8;
        for (int i = 0; i < pad; i++)
        {
            w.Write((byte)0);
        }
    }
}
