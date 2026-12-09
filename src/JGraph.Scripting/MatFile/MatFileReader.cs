using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using JGraph.Scripting.Jgs;
using JGraph.Scripting.MatFile.Hdf5;
using static JGraph.Scripting.MatFile.MatConstants;

namespace JGraph.Scripting.MatFile;

/// <summary>
/// Reads level-5 MAT-files, including MATLAB's own: compressed and uncompressed elements, either
/// byte order, every integer/float numeric encoding, complex, logical, sparse, char matrices, cell
/// arrays, N-D shapes, and struct arrays; and, through an <see cref="IMatObjectBinder"/>, the
/// object and function elements <see cref="MatFileWriter"/> writes (V6, ADR 0167). Anything else
/// reports what it is rather than mis-reading it.
/// </summary>
/// <remarks>
/// An instance exists for the length of one buffer because byte order is a property of the buffer,
/// not of a call: a compressed element inflates to a second buffer that inherits the file's order,
/// so the swap decision has to travel with the bytes rather than be re-derived at each read. The
/// handle objects met so far travel with it too, so an alias inside a compressed element finds the
/// instance an earlier element made.
/// </remarks>
internal sealed class MatFileReader
{
    private readonly byte[] _bytes;

    /// <summary>Whether the file's byte order differs from this machine's, so every word needs reversing.</summary>
    private readonly bool _swap;

    private readonly IMatObjectBinder? _binder;

    /// <summary>The handle objects read so far, by the element id the writer gave them.</summary>
    private readonly Dictionary<int, JgsValue> _handles;

    /// <summary>
    /// What an opaque element stands for (U11): handed its class name and its content, the
    /// reference into the subsystem. Null refuses the element by name.
    /// </summary>
    private Func<string, JgsValue, JgsValue>? _opaque;

    private MatFileReader(byte[] bytes, bool swap, IMatObjectBinder? binder, Dictionary<int, JgsValue> handles)
    {
        _bytes = bytes;
        _swap = swap;
        _binder = binder;
        _handles = handles;
    }

    /// <summary>
    /// Reads a MATLAB-written file whose variables refer into its subsystem (U11, ADR 0210): the
    /// subsystem is decoded first, into the <see cref="MatMcos"/> returned beside the variables, and
    /// each opaque element read afterwards is resolved through it - a function handle's workspace to
    /// the struct of what it captured, anything else to the reference <see cref="MatMcos.Refs"/>
    /// reads back. A file with no subsystem answers a null store.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not a level-5 MAT-file, or is malformed.</exception>
    public static (IReadOnlyList<(string Name, JgsValue Value)> Variables, MatMcos? Store) ReadWithSubsystem(
        string path, IReadOnlySet<string>? wanted, IMatObjectBinder binder)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 128 || Hdf5File.Looks(bytes))
        {
            throw new InvalidDataException("Not a level-5 MAT-file.");
        }

        var reader = new MatFileReader(bytes, Swaps(bytes), binder, new Dictionary<int, JgsValue>());
        MatMcos? store = reader.ReadSubsystem();
        reader._opaque = store is null ? null : store.Opaque;
        return (reader.ReadVariables(128, wanted), store);
    }

    /// <summary>
    /// The subsystem the header's offset (bytes 116-123) points at: a <c>uint8</c> variable whose
    /// bytes are a small MAT stream of its own, whose one struct holds MATLAB's <c>FileWrapper__</c>
    /// object, whose content is the cell <see cref="MatMcos"/> decodes. No offset, no subsystem.
    /// </summary>
    private MatMcos? ReadSubsystem()
    {
        long offset = I64(116);
        if (offset <= 128 || offset >= _bytes.Length || offset == 0x2020202020202020)
        {
            return null;
        }

        (int type, int size, int dataStart, _) = ReadTag((int)offset);
        MatFileReader holder = this;
        int start = dataStart;
        int length = size;
        if (type == MiCompressed)
        {
            holder = new MatFileReader(Inflate(dataStart, size), _swap, _binder, _handles);
            (_, length, start, _) = holder.ReadTag(0);
        }
        else if (type != MiMatrix)
        {
            return null;
        }

        byte[] payload = holder.RawBytes(start, length);
        if (payload.Length < 16)
        {
            return null;
        }

        var inner = new MatFileReader(payload, _swap, _binder, _handles)
        {
            _opaque = static (_, content) => content, // the wrapper's content is what is wanted
        };
        foreach ((_, JgsValue value) in inner.ReadVariables(8, null))
        {
            if (value.Type == JgsType.Struct && !value.IsStructArray
                && value.AsStruct.TryGetValue("MCOS", out JgsValue? wrapper) && wrapper.Type == JgsType.Cell)
            {
                return new MatMcos(wrapper.AsCell, _binder);
            }
        }

        return null;
    }

    /// <summary>The bytes of a <c>uint8</c> matrix element, taken as they are rather than widened.</summary>
    private byte[] RawBytes(int start, int size)
    {
        int at = start;
        (_, _, _, at) = ReadTag(at); // flags
        (_, _, _, at) = ReadTag(at); // dimensions
        (_, _, _, at) = ReadTag(at); // name
        (int dataType, int dataSize, int dataStart, _) = ReadTag(at);
        if (dataType is not (MiUInt8 or MiInt8) || dataStart + dataSize > start + size)
        {
            return [];
        }

        return _bytes.AsSpan(dataStart, dataSize).ToArray();
    }

    /// <summary>
    /// Reads variables from <paramref name="path"/>, in file order. Naming <paramref name="wanted"/>
    /// reads only those: a variable nobody asked for is stepped over rather than decoded, so one the
    /// file holds in a form this cannot read never spoils a load that was not about it. An object
    /// or a function handle is built by <paramref name="binder"/>; with none, either is refused.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not a MAT-file, or holds an unsupported type.</exception>
    public static IReadOnlyList<(string Name, JgsValue Value)> Read(
        string path, IReadOnlySet<string>? wanted = null, IMatObjectBinder? binder = null)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 128)
        {
            throw new InvalidDataException("Not a MAT-file: the 128-byte header is missing.");
        }

        // The v7.3 format is HDF5 all the way down, and MATLAB writes its description text into a
        // userblock in front of it. Recognising the HDF5 signature is what tells the two apart; the
        // endian tag an HDF5 file has no reason to carry never comes into it.
        if (Hdf5File.Looks(bytes))
        {
            return MatV73Reader.Read(bytes, wanted);
        }

        var reader = new MatFileReader(bytes, Swaps(bytes), binder, new Dictionary<int, JgsValue>());
        return reader.ReadVariables(128, wanted);
    }

    /// <summary>
    /// What <paramref name="path"/> holds, by header alone: each variable's name, shape and class,
    /// read without decoding a value — what <c>whos(m)</c>, <c>who(m)</c> and <c>size(m, 'v')</c>
    /// on a <c>matfile</c> ask (V6, #112). An object's class is the name it was saved under.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not a MAT-file.</exception>
    public static IReadOnlyList<(string Name, int[] Dims, string Class)> Describe(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 128)
        {
            throw new InvalidDataException("Not a MAT-file: the 128-byte header is missing.");
        }

        if (Hdf5File.Looks(bytes))
        {
            return MatV73Reader.Describe(bytes);
        }

        var reader = new MatFileReader(bytes, Swaps(bytes), null, new Dictionary<int, JgsValue>());
        var described = new List<(string, int[], string)>();
        reader.WalkElements(128, (inner, start, _) => described.Add(inner.HeaderOf(start)));
        return described;
    }

    /// <summary>Whether the file's byte order differs from this machine's. Endian tag at 126: 'IM' little-endian, 'MI' big-endian.</summary>
    private static bool Swaps(byte[] bytes)
    {
        bool fileIsLittleEndian;
        if (bytes[126] == 'I' && bytes[127] == 'M')
        {
            fileIsLittleEndian = true;
        }
        else if (bytes[126] == 'M' && bytes[127] == 'I')
        {
            fileIsLittleEndian = false;
        }
        else
        {
            throw new InvalidDataException("Not a level-5 MAT-file (its endian tag is missing).");
        }

        return fileIsLittleEndian != BitConverter.IsLittleEndian;
    }

    private List<(string Name, JgsValue Value)> ReadVariables(int from, IReadOnlySet<string>? wanted)
    {
        var variables = new List<(string, JgsValue)>();
        WalkElements(from, (inner, start, size) => inner.Take(start, size, wanted, variables));
        return variables;
    }

    /// <summary>
    /// Visits every top-level matrix element, inflating a compressed one into a reader of its own
    /// first; <paramref name="visit"/> is handed the reader the element's bytes live in.
    /// </summary>
    private void WalkElements(int from, Action<MatFileReader, int, int> visit)
    {
        int at = from;
        while (at + 8 <= _bytes.Length)
        {
            (int type, int size, int dataStart, int next) = ReadTag(at);
            if (type == MiCompressed)
            {
                var inner = new MatFileReader(Inflate(dataStart, size), _swap, _binder, _handles) { _opaque = _opaque };
                (int innerType, int innerSize, int innerStart, _) = inner.ReadTag(0);
                if (innerType == MiMatrix)
                {
                    visit(inner, innerStart, innerSize);
                }
            }
            else if (type == MiMatrix)
            {
                visit(this, dataStart, size);
            }

            // Compressed top-level elements are not padded to an eight-byte boundary.
            at = type == MiCompressed ? dataStart + size : next;
        }
    }

    private void Take(
        int start, int size, IReadOnlySet<string>? wanted, List<(string, JgsValue)> into)
    {
        if (wanted is not null && !wanted.Contains(NameOf(start)))
        {
            return;
        }

        into.Add(ReadMatrix(start, size));
    }

    /// <summary>The name a variable's element carries, read without decoding what follows it.</summary>
    private string NameOf(int start)
    {
        int at = start;
        (_, _, _, at) = ReadTag(at); // Array flags.
        (_, _, _, at) = ReadTag(at); // Dimensions.
        (_, int nameSize, int nameStart, _) = ReadTag(at);
        return Encoding.ASCII.GetString(_bytes, nameStart, nameSize);
    }

    /// <summary>A variable's name, shape and class from its element's header, without decoding the value.</summary>
    private (string Name, int[] Dims, string Class) HeaderOf(int start)
    {
        int at = start;
        (_, _, int flagsStart, at) = ReadTag(at);
        int flags = I32(flagsStart);
        int arrayClass = flags & 0xFF;

        (_, int dimsSize, int dimsStart, at) = ReadTag(at);
        var dims = new int[dimsSize / 4];
        for (int i = 0; i < dims.Length; i++)
        {
            dims[i] = I32(dimsStart + (4 * i));
        }

        (_, int nameSize, int nameStart, at) = ReadTag(at);
        string name = Encoding.ASCII.GetString(_bytes, nameStart, nameSize);

        string className = arrayClass switch
        {
            _ when (flags & FlagLogical) != 0 => "logical",
            MxChar => "char",
            MxCell => "cell",
            MxStruct => "struct",
            MxFunction => "function_handle",
            MxObject => ReadText(ref at), // the class name element follows the variable's name
            MxSingle => "single",
            MxInt8 => "int8",
            MxUInt8 => "uint8",
            MxInt16 => "int16",
            MxUInt16 => "uint16",
            MxInt32 => "int32",
            MxUInt32 => "uint32",
            MxInt64 => "int64",
            MxUInt64 => "uint64",
            _ => "double",
        };

        return (name, dims, className);
    }

    /// <summary>One text element — a class name — as ASCII, stepping past it.</summary>
    private string ReadText(ref int at)
    {
        (_, int size, int start, int next) = ReadTag(at);
        at = next;
        return Encoding.ASCII.GetString(_bytes, start, size);
    }

    private byte[] Inflate(int start, int size)
    {
        using var compressed = new MemoryStream(_bytes, start, size);
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        zlib.CopyTo(inflated);
        return inflated.ToArray();
    }

    private (string Name, JgsValue Value) ReadMatrix(int start, int size)
    {
        // MATLAB writes an empty field - a struct tree's childless node - as a matrix element with
        // nothing in it (U11): the empty double it was.
        if (size == 0)
        {
            return (string.Empty, JgsValue.Array([]));
        }

        int at = start;
        int end = start + size;

        (int flagsType, _, int flagsStart, int afterFlags) = ReadTag(at);
        if (flagsType != MiUInt32)
        {
            throw new InvalidDataException("Malformed MAT-file: an array's flags are missing.");
        }

        int flags = I32(flagsStart);
        int arrayClass = flags & 0xFF;
        bool isComplex = (flags & FlagComplex) != 0;
        bool isLogical = (flags & FlagLogical) != 0;
        int second = I32(flagsStart + 4); // nzmax for a sparse array; an object's element id
        at = afterFlags;

        // An opaque element has no dimensions: its name, its type system and its class follow the
        // flags, then the content that refers into the subsystem (U11).
        if (arrayClass == MxOpaque)
        {
            string opaqueName = ReadText(ref at);
            ReadText(ref at); // the type system, 'MCOS'
            string opaqueClass = ReadText(ref at);
            (int contentType, int contentSize, int contentStart, _) = ReadTag(at);
            JgsValue content = contentType == MiMatrix ? ReadMatrix(contentStart, contentSize).Value : JgsValue.Array([]);
            return _opaque is { } resolve
                ? (opaqueName, resolve(opaqueClass, content))
                : throw new InvalidDataException(
                    $"MAT-file variable '{opaqueName}' holds a MATLAB {opaqueClass} object, which cannot be loaded.");
        }

        (int dimsType, int dimsSize, int dimsStart, int afterDims) = ReadTag(at);
        if (dimsType != MiInt32)
        {
            throw new InvalidDataException("Malformed MAT-file: an array's dimensions are missing.");
        }

        var dims = new int[dimsSize / 4];
        for (int i = 0; i < dims.Length; i++)
        {
            dims[i] = I32(dimsStart + (4 * i));
        }

        at = afterDims;

        (_, int nameSize, int nameStart, int afterName) = ReadTag(at);
        string name = Encoding.ASCII.GetString(_bytes, nameStart, nameSize);
        at = afterName;

        int rows = dims.Length > 0 ? dims[0] : 0;
        int cols = dims.Length > 1 ? dims[1] : 0;
        long count = rows;
        for (int i = 1; i < dims.Length; i++)
        {
            count *= dims[i];
        }

        JgsValue value = arrayClass switch
        {
            MxChar => ReadChar(ref at, rows, (int)count),
            MxCell => ReadCellArray(ref at, end, (int)count, dims),
            MxStruct => ReadStruct(ref at, end, (int)count, dims),
            // A logical sparse array carries the logical bit, a single one is the single class with
            // the sparse-data bit (open item 331, ADR 0369; R2025b's -v6 files).
            MxSparse when isLogical && !isComplex => JgsBuiltins.LogicalSparseOf(ReadSparse(ref at, rows, cols, false).AsSparse),
            MxSparse => ReadSparse(ref at, rows, cols, isComplex),
            MxSingle when (flags & FlagSparseData) != 0 => SingleSparseRead(ReadSparse(ref at, rows, cols, isComplex)),
            MxObject => ReadObject(ref at, end, name, second, (flags & FlagDeletedHandle) != 0),
            MxFunction when count == 0 => JgsBuiltins.EmptyFunctionHandleOfSize(dims), // no body (open item 388, ADR 0413)
            MxFunction => ReadFunction(ref at, end, name),
            MxDouble or MxSingle or MxInt8 or MxUInt8 or MxInt16 or MxUInt16
                or MxInt32 or MxUInt32 or MxInt64 or MxUInt64 =>
                ReadNumeric(ref at, arrayClass, rows, cols, isComplex, isLogical),
            _ => throw new InvalidDataException(
                $"MAT-file variable '{name}' uses an unsupported class ({arrayClass})."),
        };

        // The dims element is authoritative; a 2-D shape is already right, so only N-D needs saying.
        if (dims.Length > 2 && value.Type == JgsType.Array && value.ArrayLength == count)
        {
            value.ReshapeDims(dims);
        }

        return (name, value);
    }

    private JgsValue ReadNumeric(ref int at, int arrayClass, int rows, int cols, bool isComplex, bool isLogical)
    {
        double[] real = ReadNumericData(ref at);
        double[]? imaginary = isComplex ? ReadNumericData(ref at) : null;

        if ((long)rows * cols != real.Length)
        {
            rows = 1;
            cols = real.Length;
        }

        // A complex array saved with every imaginary part zero loads complex, flag and all
        // (R2025b; open item 298, ADR 0364).
        if (isComplex && arrayClass is (MxDouble or MxSingle) &&!imaginary!.AsSpan().ContainsAnyExcept(0.0))
        {
            return JgsBuiltins.ZeroImagFlaggedOf(real, [rows, cols], NumericClassOf(arrayClass));
        }

        if (isComplex)
        {
            var elements = new JgsValue[real.Length];
            for (int i = 0; i < real.Length; i++)
            {
                double im = imaginary![i];
                elements[i] = im == 0 ? JgsValue.Number(real[i]) : JgsValue.ComplexNum(new Complex(real[i], im));
            }

            JgsValue complex = elements.Length == 1 ? elements[0] : JgsMatrix.FromElements(elements, rows, cols);

            // A complex single loads single (open item 346, ADR 0381; probe p8b_b's v5_c_single_dense).
            return arrayClass == MxSingle ? JgsNumericClasses.Stamp(complex, JgsNumericClass.Single) : complex;
        }

        if (isLogical)
        {
            // A logical is a class, not a width: whatever integer type carried the bits on disk, what
            // comes back has to answer 'logical' to class(), which is what the Bool elements do.
            var mask = new JgsValue[real.Length];
            for (int i = 0; i < real.Length; i++)
            {
                mask[i] = JgsValue.Bool(real[i] != 0);
            }

            return real.Length == 1 && rows == 1 && cols == 1
                ? mask[0]
                : JgsMatrix.FromElements(mask, rows, cols);
        }

        // Column-major on disk is exactly how a shaped value stores itself, so this is a straight
        // adoption rather than a transpose (ADR 0043).
        JgsValue value = real.Length == 1 && rows == 1 && cols == 1
            ? JgsValue.Number(real[0])
            : JgsMatrix.FromColumnMajor(real, rows, cols);
        value.SetNumericClass(NumericClassOf(arrayClass));
        return value;
    }

    /// <summary>The class tag a stored array class means, so <c>int8</c> survives a round trip (M47).</summary>
    private static JgsNumericClass NumericClassOf(int arrayClass) => arrayClass switch
    {
        MxSingle => JgsNumericClass.Single,
        MxInt8 => JgsNumericClass.Int8,
        MxUInt8 => JgsNumericClass.UInt8,
        MxInt16 => JgsNumericClass.Int16,
        MxUInt16 => JgsNumericClass.UInt16,
        MxInt32 => JgsNumericClass.Int32,
        MxUInt32 => JgsNumericClass.UInt32,
        MxInt64 => JgsNumericClass.Int64,
        MxUInt64 => JgsNumericClass.UInt64,
        _ => JgsNumericClass.Double,
    };

    /// <summary>A sparse array read from a single sparse element, in the single class.</summary>
    private static JgsValue SingleSparseRead(JgsValue sparse) =>
        sparse.IsComplexSparse
            ? JgsBuiltins.SingleSparseOf(sparse.AsComplexSparse, keepFlag: true)
            : JgsBuiltins.SingleSparseOf(sparse.AsSparse);

    private JgsValue ReadSparse(ref int at, int rows, int cols, bool isComplex)
    {
        double[] rowIndices = ReadNumericData(ref at);
        double[] columnStarts = ReadNumericData(ref at);
        double[] values = ReadNumericData(ref at);

        // A complex sparse matrix loads complex, flag and all (open item 298, ADR 0364).
        if (isComplex)
        {
            double[] imaginary = ReadNumericData(ref at);
            var entries = new List<(int Row, int Col, Complex Value)>(values.Length);
            for (int c = 0; c + 1 < columnStarts.Length; c++)
            {
                for (int k = (int)columnStarts[c]; k < (int)columnStarts[c + 1] && k < values.Length; k++)
                {
                    entries.Add(((int)rowIndices[k], c, new Complex(values[k], k < imaginary.Length ? imaginary[k] : 0)));
                }
            }

            try
            {
                return JgsValue.ComplexSparse(JgsComplexSparse.FromTriplets(rows, cols, entries));
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new InvalidDataException("Malformed MAT-file: a sparse matrix indexes outside itself.");
            }
        }

        // Compressed sparse column on disk is the same layout CscMatrix keeps, but its constructor
        // takes triplets, which also re-checks the file's arithmetic instead of trusting it.
        var triplets = new List<(int Row, int Col, double Value)>(values.Length);
        for (int c = 0; c + 1 < columnStarts.Length; c++)
        {
            for (int k = (int)columnStarts[c]; k < (int)columnStarts[c + 1] && k < values.Length; k++)
            {
                triplets.Add(((int)rowIndices[k], c, values[k]));
            }
        }

        try
        {
            return JgsValue.Sparse(JGraph.Numerics.Sparse.CscMatrix.FromTriplets(rows, cols, triplets));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("Malformed MAT-file: a sparse matrix indexes outside itself.");
        }
    }

    private JgsValue ReadChar(ref int at, int rows, int count)
    {
        (int type, int size, int dataStart, int next) = ReadTag(at);
        at = next;

        var sb = new StringBuilder(Math.Max(count, 0));
        switch (type)
        {
            case MiUInt16 or MiUtf16: // 17 is what MATLAB writes once a char is past ASCII
                for (int i = 0; i + 1 < size; i += 2)
                {
                    sb.Append((char)U16(dataStart + i));
                }

                break;
            case MiUtf8:
                sb.Append(Encoding.UTF8.GetString(_bytes, dataStart, size));
                break;
            case MiUtf32:
                for (int i = 0; i + 3 < size; i += 4)
                {
                    sb.Append(char.ConvertFromUtf32(I32(dataStart + i)));
                }

                break;
            case MiInt8 or MiUInt8:
                sb.Append(Encoding.ASCII.GetString(_bytes, dataStart, size));
                break;
            default:
                throw new InvalidDataException($"MAT-file text uses an unsupported encoding ({type}).");
        }

        string text = sb.ToString();
        if (rows <= 1 || text.Length != count || count == 0)
        {
            return JgsValue.Str(text);
        }

        // A char matrix is stored down its columns, which since M105 is exactly how JGraph holds one
        // too — so the transpose this used to do is now only the read back into rows that
        // JgsValue.CharMatrix takes.
        int width = count / rows;
        var lines = new string[rows];
        for (int r = 0; r < rows; r++)
        {
            var row = new char[width];
            for (int c = 0; c < width; c++)
            {
                row[c] = text[(c * rows) + r];
            }

            lines[r] = new string(row);
        }

        return JgsValue.CharMatrix(lines);
    }

    private JgsValue ReadCellArray(ref int at, int end, int count, int[] dims)
    {
        var elements = new List<JgsValue>(Math.Max(count, 0));
        while (at + 8 <= end && elements.Count < count)
        {
            (int type, int size, int dataStart, int next) = ReadTag(at);
            if (type != MiMatrix)
            {
                throw new InvalidDataException("Malformed MAT-file: a cell element is not a matrix.");
            }

            elements.Add(ReadMatrix(dataStart, size).Value);
            at = next;
        }

        JgsValue cell = JgsValue.Cell([.. elements]);
        if (elements.Count == count)
        {
            cell.ReshapeDims(dims);
        }

        return cell;
    }

    private JgsValue ReadStruct(ref int at, int end, int count, int[] dims)
    {
        string[] names = ReadFieldNames(ref at);
        var elements = new Dictionary<string, JgsValue>[Math.Max(count, 0)];
        for (int e = 0; e < elements.Length; e++)
        {
            elements[e] = ReadFields(ref at, end, names);
        }

        if (count == 1)
        {
            return JgsValue.Struct(elements[0]);
        }

        // A struct array keeps the shape the file gives it: a figure file's children stand in a
        // column (open item 77); an N-D shape is read as a row, as it was.
        (int rows, int cols) = dims.Length == 2 && dims[0] * dims[1] == count ? (dims[0], dims[1]) : (count == 0 ? 0 : 1, count);
        return JgsValue.StructArray(new JgsStructArray(elements, names), rows, cols);
    }

    /// <summary>
    /// An object element (V6, #111): the class name, then the properties as a struct's fields. A
    /// handle's element id names the instance every mention of it shares — the instance is made
    /// before its properties are read, so a property that holds the object itself finds it — and a
    /// mention after the first carries no fields and answers the instance already made. Without a
    /// binder the element is refused by name, as it always was.
    /// </summary>
    private JgsValue ReadObject(ref int at, int end, string name, int id, bool deleted)
    {
        string className = ReadText(ref at);
        if (className == "categorical")
        {
            // What JGraph's writer makes of a categorical (open item 122): codes, names and flags.
            Dictionary<string, JgsValue> saved = ReadFields(ref at, end, ReadFieldNames(ref at));
            if (saved.TryGetValue("codes", out JgsValue? codes) && saved.TryGetValue("categoryNames", out JgsValue? categoryNames))
            {
                string[] categories = categoryNames.Type == JgsType.Cell ? [.. categoryNames.AsCell.Select(static c => c.AsString)] : [];
                bool ordinal = saved.TryGetValue("isOrdinal", out JgsValue? o) && o.AsNumber != 0;
                bool isProtected = saved.TryGetValue("isProtected", out JgsValue? p) && p.AsNumber != 0;
                JgsValue shaped = codes.Type == JgsType.Array ? codes : JgsMatrix.FromColumnMajor([codes.AsNumber], 1, 1);
                return JgsCategorical.FromCodesLike(JgsCategorical.CodesOf(shaped), shaped, new JgsCategoricalTag(categories, ordinal, isProtected));
            }

            throw new InvalidDataException($"MAT-file variable '{name}' holds a categorical this reader does not know.");
        }

        // What JGraph's writer makes of a calendarDuration (open item 131): its components and format.
        if (className == "calendarDuration")
        {
            Dictionary<string, JgsValue> saved = ReadFields(ref at, end, ReadFieldNames(ref at));
            if (!saved.TryGetValue("components", out JgsValue? components) || components.Type != JgsType.Struct)
            {
                throw new InvalidDataException($"MAT-file variable '{name}' holds a calendarDuration this reader does not know.");
            }

            string format = saved.TryGetValue("format", out JgsValue? f) && f.Type == JgsType.String ? f.AsString : "ymdt";
            return components.MarkTime(new JgsTimeTag(JgsTimeKind.CalendarDuration, format));
        }

        // What JGraph's writer makes of a table and of the strings and times inside one (open item 128).
        if (className is "table" or "timetable" or "string" or "datetime" or "duration")
        {
            Dictionary<string, JgsValue> saved = ReadFields(ref at, end, ReadFieldNames(ref at));
            return className switch
            {
                "string" => SavedStrings(saved, name),
                "datetime" or "duration" => SavedTimes(saved, className, name),
                _ => SavedTable(saved, name),
            };
        }

        if (_binder is null)
        {
            throw new InvalidDataException(
                $"MAT-file variable '{name}' holds a class object, which cannot be loaded.");
        }

        string[] names = ReadFieldNames(ref at);
        if (id > 0 && _handles.TryGetValue(id, out JgsValue? known))
        {
            ReadFields(ref at, end, names); // the writer sends none; stepping past any is harmless
            return known;
        }

        // An enumeration member saved by name is the class's member of that name (P2).
        if (Array.IndexOf(names, MatFileWriter.EnumerationMemberField) >= 0)
        {
            Dictionary<string, JgsValue> saved = ReadFields(ref at, end, names);
            if (saved.TryGetValue(MatFileWriter.EnumerationMemberField, out JgsValue? memberName) && memberName.Type == JgsType.String
                && _binder.EnumerationMember(className, memberName.AsString, name) is { } member)
            {
                return member;
            }

            JgsValue stand = _binder.NewObject(className, deleted, name);
            _binder.SetProperties(stand, saved);
            return stand;
        }

        JgsValue instance = _binder.NewObject(className, deleted, name);
        if (id > 0)
        {
            _handles[id] = instance;
        }

        _binder.SetProperties(instance, ReadFields(ref at, end, names));
        return instance;
    }

    /// <summary>The texts of a saved string array, the missing ones the missing string again.</summary>
    private static JgsValue SavedStrings(Dictionary<string, JgsValue> saved, string name)
    {
        if (!saved.TryGetValue("text", out JgsValue? text) || text.Type != JgsType.Cell)
        {
            throw new InvalidDataException($"MAT-file variable '{name}' holds strings this reader does not know.");
        }

        JgsValue[] texts = text.AsCell;
        JgsValue? missing = saved.TryGetValue("missing", out JgsValue? m) ? m : null;
        var elements = new JgsValue[texts.Length];
        for (int i = 0; i < elements.Length; i++)
        {
            bool gone = missing is not null && (missing.Type == JgsType.Array ? missing.ElementAt(i).AsNumber != 0 : missing.AsNumber != 0);
            elements[i] = JgsValue.Str(gone ? JgsBuiltins.MissingSentinel : texts[i].AsString);
        }

        return JgsValue.StringArray(elements, text.Rows, text.Cols);
    }

    /// <summary>A saved datetime or duration: its milliseconds in their shape, wearing the tag they were saved with.</summary>
    private static JgsValue SavedTimes(Dictionary<string, JgsValue> saved, string className, string name)
    {
        if (!saved.TryGetValue("data", out JgsValue? data))
        {
            throw new InvalidDataException($"MAT-file variable '{name}' holds a {className} this reader does not know.");
        }

        string format = saved.TryGetValue("format", out JgsValue? f) && f.Type == JgsType.String ? f.AsString
            : className == "datetime" ? JgsTime.DefaultDatetimeFormat : JgsTime.DefaultDurationFormat;
        string? zone = saved.TryGetValue("timeZone", out JgsValue? z) && z.Type == JgsType.String && z.AsString.Length > 0 ? z.AsString : null;
        bool formatSet = saved.TryGetValue("formatSet", out JgsValue? s) && s.AsNumber != 0;
        double[] ms = data.Type == JgsType.Array ? JgsBuiltins.TimeMs(data) : [data.AsNumber];
        int[] dims = data.Type == JgsType.Array ? data.Dims : [1, 1];
        var tag = new JgsTimeTag(className == "datetime" ? JgsTimeKind.Datetime : JgsTimeKind.Duration, format, zone, formatSet);
        return JgsMatrix.FromColumnMajorDims(ms, dims).MarkTime(tag);
    }

    /// <summary>A saved table or timetable: its variables, row names, row times and properties as they were.</summary>
    private static JgsValue SavedTable(Dictionary<string, JgsValue> saved, string name)
    {
        static string[] Texts(Dictionary<string, JgsValue> fields, string key) =>
            fields.TryGetValue(key, out JgsValue? value) && value.Type == JgsType.Cell ? [.. value.AsCell.Select(static e => e.AsString)] : [];

        string[] variables = Texts(saved, "varNames");
        JgsValue[] data = saved.TryGetValue("data", out JgsValue? held) && held.Type == JgsType.Cell ? held.AsCell : [];
        if (data.Length != variables.Length)
        {
            throw new InvalidDataException($"MAT-file variable '{name}' holds a table this reader does not know.");
        }

        var columns = new JGraph.Data.TableColumn[variables.Length];
        for (int v = 0; v < columns.Length; v++)
        {
            columns[v] = JgsBuiltins.TableColumnFrom("load", variables[v], data[v], 0, 0);
        }

        int rows = saved.TryGetValue("nrows", out JgsValue? count) ? (int)count.AsNumber : columns.Length > 0 ? columns[0].RowCount : 0;
        string[] rowNames = Texts(saved, "rowNames");
        string[] units = Texts(saved, "units");
        string[] descriptions = Texts(saved, "descriptions");
        string[] dimensions = Texts(saved, "dimNames");
        string description = saved.TryGetValue("description", out JgsValue? d) && d.Type == JgsType.String ? d.AsString : string.Empty;
        JGraph.Data.TableColumn? rowTimes = saved.TryGetValue("rowTimes", out JgsValue? times) && times.IsTime
            ? new JgsTimeColumn(saved.TryGetValue("rowTimesName", out JgsValue? timesName) && timesName.Type == JgsType.String ? timesName.AsString : "Time", JgsBuiltins.TimeMs(times), times.TimeTag!)
            : null;
        return JgsValue.Table(new JGraph.Data.Table(columns, rows)
        {
            RowNames = rowNames.Length == 0 ? null : rowNames,
            RowTimes = rowTimes,
            DimensionNames = dimensions.Length == 2 ? dimensions : null,
            VariableUnits = units.Length == 0 ? null : units,
            VariableDescriptions = descriptions.Length == 0 ? null : descriptions,
            Description = description.Length == 0 ? null : description,
        });
    }

    /// <summary>A function element (V6, #113): the struct <c>functions</c> reports, handed to the binder to re-make.</summary>
    private JgsValue ReadFunction(ref int at, int end, string name)
    {
        if (_binder is null)
        {
            throw new InvalidDataException(
                $"MAT-file variable '{name}' holds a function handle, which cannot be loaded.");
        }

        // MATLAB's own form nests one struct - matlabroot, separator, sentinel and function_handle,
        // the struct functions() reports - where this build's writer puts the fields directly (U11).
        Dictionary<string, JgsValue> body;
        (int firstType, int firstSize, int firstStart, _) = ReadTag(at);
        if (firstType == MiMatrix)
        {
            JgsValue outer = ReadMatrix(firstStart, firstSize).Value;
            body = outer.Type == JgsType.Struct && !outer.IsStructArray
                   && outer.AsStruct.TryGetValue("function_handle", out JgsValue? described)
                   && described.Type == JgsType.Struct && !described.IsStructArray
                ? new Dictionary<string, JgsValue>(described.AsStruct, StringComparer.Ordinal)
                : throw new InvalidDataException($"MAT-file variable '{name}' is a function handle with no function.");
            if (body.TryGetValue("function", out JgsValue? saved) && saved.Type == JgsType.String)
            {
                body["function"] = JgsValue.Str(MatMcos.FunctionText(saved.AsString));
            }
        }
        else
        {
            body = ReadFields(ref at, end, ReadFieldNames(ref at));
        }

        string text = body.TryGetValue("function", out JgsValue? function) && function.Type == JgsType.String
            ? function.AsString
            : throw new InvalidDataException($"MAT-file variable '{name}' is a function handle with no function.");
        string type = body.TryGetValue("type", out JgsValue? kind) && kind.Type == JgsType.String ? kind.AsString : "simple";

        // The captured variables: a struct (this build's form), or the cell of one struct that
        // functions() answers and this build's MATLAB-form writer puts there (open item 77).
        IReadOnlyDictionary<string, JgsValue>? workspace = null;
        if (body.TryGetValue("workspace", out JgsValue? captured))
        {
            if (captured.Type == JgsType.Cell && captured.AsCell.Length == 1)
            {
                captured = captured.AsCell[0];
            }

            if (captured.Type == JgsType.Struct && !captured.IsStructArray)
            {
                workspace = captured.AsStruct;
            }
        }
        return _binder.Function(text, type, workspace, name);
    }

    /// <summary>The field-name-length element, then the names in their fixed slots.</summary>
    private string[] ReadFieldNames(ref int at)
    {
        (_, _, int lengthStart, int afterLength) = ReadTag(at);
        int slot = I32(lengthStart);
        at = afterLength;

        (_, int namesSize, int namesStart, int afterNames) = ReadTag(at);
        at = afterNames;
        int fieldCount = slot > 0 ? namesSize / slot : 0;
        var names = new string[fieldCount];
        for (int i = 0; i < fieldCount; i++)
        {
            names[i] = Encoding.ASCII.GetString(_bytes, namesStart + (i * slot), slot).TrimEnd('\0');
        }

        return names;
    }

    /// <summary>
    /// One element's fields, consecutively, in the order the names were declared — so an empty
    /// struct array still declares its fields even though no values follow.
    /// </summary>
    private Dictionary<string, JgsValue> ReadFields(ref int at, int end, string[] names)
    {
        var fields = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
        foreach (string field in names)
        {
            if (at + 8 > end)
            {
                throw new InvalidDataException("Malformed MAT-file: a struct array ends mid-element.");
            }

            (int type, int size, int dataStart, int next) = ReadTag(at);
            if (type != MiMatrix)
            {
                throw new InvalidDataException("Malformed MAT-file: a struct field is not a matrix.");
            }

            fields[field] = ReadMatrix(dataStart, size).Value;
            at = next;
        }

        return fields;
    }

    /// <summary>Reads one numeric subelement, widening whatever integer encoding it uses to doubles.</summary>
    private double[] ReadNumericData(ref int at)
    {
        (int type, int size, int dataStart, int next) = ReadTag(at);
        at = next;

        Func<int, double> read;
        int width;
        switch (type)
        {
            case MiDouble: read = i => BitConverter.Int64BitsToDouble(I64(i)); width = 8; break;
            case MiSingle: read = i => BitConverter.Int32BitsToSingle(I32(i)); width = 4; break;
            case MiInt8: read = i => (sbyte)_bytes[i]; width = 1; break;
            case MiUInt8: read = i => _bytes[i]; width = 1; break;
            case MiInt16: read = i => (short)U16(i); width = 2; break;
            case MiUInt16: read = i => U16(i); width = 2; break;
            case MiInt32: read = i => I32(i); width = 4; break;
            case MiUInt32: read = i => (uint)I32(i); width = 4; break;
            case MiInt64: read = i => I64(i); width = 8; break;
            case MiUInt64: read = i => (ulong)I64(i); width = 8; break;
            default:
                throw new InvalidDataException($"MAT-file data uses an unsupported encoding ({type}).");
        }

        var values = new double[size / width];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = read(dataStart + (i * width));
        }

        return values;
    }

    /// <summary>
    /// Reads a tag at <paramref name="at"/>: either the normal 8-byte form or the small-element
    /// form, where sizes of 4 bytes or less pack the data into the tag itself.
    /// </summary>
    private (int Type, int Size, int DataStart, int Next) ReadTag(int at)
    {
        int first = I32(at);
        int small = (first >> 16) & 0xFFFF;
        if (small != 0)
        {
            // Small-element form: the data lives inside the 8-byte tag itself.
            return (first & 0xFFFF, small, at + 4, at + 8);
        }

        int size = I32(at + 4);
        return (first, size, at + 8, at + 8 + size + Pad(size));
    }

    private int I32(int at)
    {
        int value = BitConverter.ToInt32(_bytes, at);
        return _swap ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    private long I64(int at)
    {
        long value = BitConverter.ToInt64(_bytes, at);
        return _swap ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    private ushort U16(int at)
    {
        ushort value = BitConverter.ToUInt16(_bytes, at);
        return _swap ? BinaryPrimitives.ReverseEndianness(value) : value;
    }

    private static int Pad(int size) => (8 - (size % 8)) % 8;
}
