using System.Globalization;
using System.Numerics;
using System.Text;
using JGraph.Data;
using JGraph.Imaging;
using JGraph.Numerics;

namespace JGraph.Scripting.Jgs;

/// <summary>The runtime type of a <see cref="JgsValue"/>.</summary>
internal enum JgsType
{
    Null,
    Number,
    Complex,
    Bool,
    String,
    Array,
    Table,
    Image,
    Function,

    /// <summary>A MATLAB cell array: a list whose elements may be of any type, written <c>{1, 'two'}</c>.</summary>
    Cell,

    /// <summary>A MATLAB struct: named fields, written <c>s.field</c>.</summary>
    Struct,

    /// <summary>A sparse matrix (M42): compressed sparse column storage, built by <c>sparse</c>/<c>sprand</c>.</summary>
    Sparse,

    /// <summary>An instance of a user class (M68), defined by a <c>classdef</c> file.</summary>
    Object,

    /// <summary>
    /// A value that lives outside the language (interop plan, stage 1, ADR 0174): a .NET object, a
    /// .NET metaclass, a <c>NET.Assembly</c>. Its payload is an <see cref="IJgsExternal"/>, which
    /// says what class it is, whether it is a handle, and how it displays.
    /// </summary>
    External,
}

/// <summary>The element kind of a packed array: MATLAB doubles or a MATLAB-style logical mask.</summary>
internal enum JgsPackedKind : byte
{
    /// <summary>Elements read as <see cref="JgsType.Number"/> values.</summary>
    Number,

    /// <summary>Elements read as <see cref="JgsType.Bool"/> values (stored as 0.0 / 1.0).</summary>
    Bool,
}

/// <summary>
/// A dynamically-typed JGS runtime value: a null, a double, a boolean, a string, an array of values, a
/// data <see cref="Table"/>, or a callable function. Numbers and booleans are stored inline; the other
/// kinds hold a reference. Values are immutable except that an <see cref="JgsType.Array"/>'s elements can
/// be replaced in place (indexed assignment).
/// </summary>
/// <remarks>
/// A homogeneous numeric array may be <em>packed</em>: <see cref="Type"/> is still
/// <see cref="JgsType.Array"/>, but the reference slot holds a flat <see cref="NumericBuffer"/>
/// instead of a <c>JgsValue[]</c> — 8 bytes per element instead of a heap object each. Exactly one
/// wrapper ever exists per buffer (aliases share the wrapper, which is what gives arrays their
/// reference semantics), so <see cref="DemoteToBoxed"/> can swap the representation in place and
/// every alias sees the demotion. Code that has not been taught about packing must go through
/// <see cref="BoxedElements"/> / <see cref="ElementAt"/> / <see cref="ArrayLength"/>;
/// <see cref="AsArray"/> throws for packed values so a missed call site fails loudly instead of
/// silently misbehaving.
/// <para>
/// An array also carries a <see cref="Rows"/>-by-<see cref="Cols"/> shape over that flat storage,
/// column-major (ADR 0043). A value built by <see cref="Array"/> or <see cref="Packed"/> is a row —
/// 1-by-n — so nothing that does not ask for a shape sees one.
/// </para>
/// </remarks>
internal sealed class JgsValue
{
    /// <summary>The shared null value.</summary>
    public static readonly JgsValue Null = new(JgsType.Null, 0, null);

    /// <summary>The shared true value.</summary>
    public static readonly JgsValue True = new(JgsType.Bool, 1, null);

    /// <summary>The shared false value.</summary>
    public static readonly JgsValue False = new(JgsType.Bool, 0, null);

    private readonly double _number;
    private object? _reference; // mutable ONLY by DemoteToBoxed, TryGrowInPlace and CompactInPlace
    private readonly JgsPackedKind _packedKind;
    private int _rows; // mutable ONLY by Reshape and TryGrowInPlace
    private int _cols;

    // Growth capacity (M41): 0 means compact storage — the buffer is exactly Rows*Cols, column-major.
    // Non-zero means a packed numeric buffer laid out with this column stride, so the buffer holds
    // spare rows and columns and A(i, j) writes past the edge can grow the logical shape without
    // copying anything. Only TryGrowInPlace installs a stride; CompactInPlace and DemoteToBoxed
    // remove it, and AsBuffer compacts on sight so no raw-buffer consumer can ever see the slack.
    private int _strideRows;

    // The numeric class this value remembers being asked for (M47, ADR 0050). Double for everything
    // that never went through a class constructor, which is why nothing that ignores the tag ever
    // sees one. Mutable ONLY by SetNumericClass, at mint time, exactly like Reshape.
    private JgsNumericClass _numericClass;

    // The class name a struct answers to (M62). Null for every ordinary struct; set only where a
    // builtin mints something that is an object in MATLAB and a struct here — today that is
    // MException alone. M68 replaces this with a real object type, and the field names do not move.
    private string? _className;

    // Whether this array is a MATLAB string array (M63). False for every other array, which is why
    // nothing that ignores the tag ever sees one. Mutable ONLY by MarkStringArray, at mint time,
    // exactly like SetNumericClass.
    private bool _isStringArray;

    // Whether this array is a MATLAB char matrix (M105): a 2-D array whose elements are code points
    // rather than numbers. False for every other array. Mutable ONLY by MarkCharMatrix, at mint
    // time, exactly like MarkStringArray.
    private bool _isCharMatrix;

    // What kind of time this array is holding, and how it displays (M64). Null for every array that
    // is not a datetime or a duration — which is nearly all of them, and is why the numeric storage
    // underneath goes on behaving exactly as it did. Mutable ONLY by MarkTime, at mint time.
    private JgsTimeTag? _time;

    // What categories this array's codes count into (open item 115): null for every array that is
    // not a categorical. Like the time tag, the numeric storage underneath goes on behaving as it
    // did; the tag is the whole of what makes one a categorical. Mutable ONLY by MarkCategorical, at mint time.
    private JgsCategoricalTag? _categorical;

    // N-D shape (M41, ADR 0044): null for every 2-D value. When set (always length >= 3, trailing
    // singletons trimmed), it is the true size of the array, and _rows/_cols hold MATLAB's own 2-D
    // view of it — dims[0] rows by prod(dims[1..]) columns — so every two-subscript reader sees
    // exactly the fold MATLAB defines and only size/ndims/N-subscript indexing consult the truth.
    private int[]? _dims;

    // M6: whether this value's payload was ever stored by a road that did not take a counted share
    // — a JGS-dialect binding, or a store that keeps the caller's own wrapper. Sticky, and carried
    // to every payload this wrapper later adopts, because a detach or a growth swaps the payload
    // without passing the store again. An exposed payload is never freed by the disposal walk.
    private bool _exposed;

    // V10 (ADR 0171): whether a cell's or boxed array's slots hold something with an exact
    // lifetime — a handle, a scanned container, a tracked handle — so the slots carry an exact
    // count and are walked when it reaches zero. Set by the factory scan, a store through the
    // gate, or the shallow detach, and carried by Share; never set on a numeric array.
    private bool _tracked;

    // V10: whether this wrapper is an entry's own — bound to a name or held in a slot — so a
    // detach through it moves the old payload's exact count, where a transient share's does not.
    private bool _counted;

    private JgsValue(JgsType type, double number, object? reference, JgsPackedKind packedKind = JgsPackedKind.Number)
    {
        Type = type;
        _number = number;
        _reference = reference;
        _packedKind = packedKind;

        // An array (or cell) with no shape asked for is a row: 1-by-n, which is what a flat
        // literal means. Cells gained their shape in M41 so cell(r, c) can carry it the same way.
        _rows = 1;
        _cols = type is JgsType.Array or JgsType.Cell ? ElementCount(reference) : 0;
    }

    private JgsValue(JgsType type, object? reference, JgsPackedKind packedKind, int rows, int cols)
        : this(type, 0, reference, packedKind)
    {
        int count = ElementCount(reference);
        if ((long)rows * cols != count)
        {
            throw new ArgumentException($"A {rows}x{cols} shape does not describe {count} elements.", nameof(rows));
        }

        _rows = rows;
        _cols = cols;
    }

    /// <summary>
    /// M2's second wrapper over one payload: the same storage, the same shape and the same tags,
    /// held by an entry of its own. Only <see cref="Share"/> calls it, and only after counting the
    /// new holder — a wrapper minted here without the count would be exactly the aliasing the model
    /// exists to stop.
    /// </summary>
    private JgsValue(JgsValue source)
    {
        Type = source.Type;
        _number = source._number;
        _reference = source._reference;
        _packedKind = source._packedKind;
        _rows = source._rows;
        _cols = source._cols;
        _strideRows = source._strideRows;
        _numericClass = source._numericClass;
        _className = source._className;
        _isStringArray = source._isStringArray;
        _isCharMatrix = source._isCharMatrix;
        _time = source._time;
        _categorical = source._categorical;
        _dims = source._dims; // replaced, never written through, so the two may share the array
        _exposed = source._exposed;
        _tracked = source._tracked;
    }

    private static int ElementCount(object? reference) => reference switch
    {
        NumericBuffer buffer => buffer.Length,
        JgsPackedComplex complex => complex.Length,
        JgsValue[] elements => elements.Length,
        JgsStructArray structs => structs.Length,
        JgsObjectArray objects => objects.Length,
        _ => 0,
    };

    /// <summary>The runtime kind of this value.</summary>
    public JgsType Type { get; }

    /// <summary>Wraps a number.</summary>
    public static JgsValue Number(double value) => new(JgsType.Number, value, null);

    /// <summary>
    /// Wraps a complex number. A value with zero imaginary part normalizes to a plain
    /// <see cref="JgsType.Number"/>, so real-valued results of complex math flow back into every
    /// numeric path (comparisons, plotting, indexing) without special cases.
    /// </summary>
    public static JgsValue ComplexNum(Complex value) =>
        value.Imaginary == 0.0 ? Number(value.Real) : new(JgsType.Complex, 0, value);

    /// <summary>Returns the shared boolean value for <paramref name="value"/>.</summary>
    public static JgsValue Bool(bool value) => value ? True : False;

    /// <summary>Wraps a string.</summary>
    public static JgsValue Str(string value) => new(JgsType.String, 0, value);

    /// <summary>Wraps an array (the array is used directly, not copied).</summary>
    public static JgsValue Array(JgsValue[] elements) => Minted(new(JgsType.Array, 0, elements));

    /// <summary>
    /// V10: a container a factory just built is scanned for what has an exact lifetime — a handle
    /// object always (its holders are exact from birth), anything else only while something with a
    /// destructor is alive.
    /// </summary>
    private static JgsValue Minted(JgsValue built)
    {
        JgsLifetime.Minted(built);
        return built;
    }

    /// <summary>
    /// Wraps a packed numeric buffer as an array value. The buffer must be freshly created for this
    /// wrapper: the single-wrapper invariant (one <see cref="JgsValue"/> per buffer, ever) is what
    /// keeps aliasing and in-place demotion correct.
    /// </summary>
    public static JgsValue Packed(NumericBuffer buffer, JgsPackedKind kind = JgsPackedKind.Number) =>
        new(JgsType.Array, 0, buffer, kind);

    /// <summary>
    /// Wraps a packed complex array (planar re/im). The same single-wrapper invariant applies to
    /// the payload and both of its planes.
    /// </summary>
    public static JgsValue PackedComplexArray(JgsPackedComplex payload) =>
        new(JgsType.Array, 0, payload);

    /// <summary>
    /// Wraps a packed buffer as a <paramref name="rows"/>-by-<paramref name="cols"/> matrix. Elements
    /// are stored column-major, which is what MATLAB means by linear order: element <c>k</c> of
    /// <c>A(:)</c> is <c>A(k % rows, k / rows)</c>, so <c>A(:)</c> is a buffer clone rather than a
    /// gather and a MAT-file's own column-major payload writes straight out.
    /// </summary>
    public static JgsValue Shaped(NumericBuffer buffer, int rows, int cols, JgsPackedKind kind = JgsPackedKind.Number) =>
        new(JgsType.Array, buffer, kind, rows, cols);

    /// <summary>
    /// Wraps a boxed element array as a column-major matrix (the array is used directly). The kind
    /// is what an <em>empty</em> boxed array has to say for itself — a 0-by-0 logical holds no
    /// element that could say it — and is what every boxed element already says otherwise.
    /// </summary>
    public static JgsValue Shaped(JgsValue[] elements, int rows, int cols, JgsPackedKind kind = JgsPackedKind.Number) =>
        Minted(new(JgsType.Array, elements, kind, rows, cols));

    /// <summary>Wraps a packed planar complex payload as a column-major matrix.</summary>
    public static JgsValue ShapedComplex(JgsPackedComplex payload, int rows, int cols) =>
        new(JgsType.Array, payload, JgsPackedKind.Number, rows, cols);

    /// <summary>Wraps a data table.</summary>
    public static JgsValue Table(Table table) => new(JgsType.Table, 0, table);

    /// <summary>
    /// Wraps an image. The buffer is used directly (not copied); the single-wrapper convention means
    /// each image value owns its <see cref="ImageBuffer"/>, which the runtime disposes when the value
    /// leaves a completed run's locals.
    /// </summary>
    public static JgsValue Image(ImageBuffer image) => new(JgsType.Image, 0, image);

    /// <summary>Wraps a callable function.</summary>
    public static JgsValue Function(IJgsCallable callable) => new(JgsType.Function, 0, callable);

    /// <summary>
    /// Wraps a sparse matrix. <see cref="JGraph.Numerics.Sparse.CscMatrix"/> is immutable, so
    /// bindings share the instance freely — no copy-on-assign bookkeeping is needed.
    /// </summary>
    public static JgsValue Sparse(JGraph.Numerics.Sparse.CscMatrix matrix) => new(JgsType.Sparse, 0, matrix);

    /// <summary>
    /// The sparse payload (valid only for <see cref="JgsType.Sparse"/>). A complex sparse matrix has
    /// no real payload, and a verb that reads one here was not taught the complex kind: it is refused
    /// in words that say so (open item 298, ADR 0364), never read as its real parts.
    /// </summary>
    public JGraph.Numerics.Sparse.CscMatrix AsSparse => _reference as JGraph.Numerics.Sparse.CscMatrix
        ?? throw new JgsRuntimeException(0, 0,
            "This operation does not take a complex sparse matrix here; use full() first.");

    /// <summary>Wraps a complex sparse matrix (open item 298, ADR 0364).</summary>
    internal static JgsValue ComplexSparse(JgsComplexSparse matrix) => new(JgsType.Sparse, 0, matrix);

    /// <summary>
    /// Wraps a logical sparse matrix (open item 331, ADR 0369): the stored entries are ones, and the
    /// kind rides <see cref="PackedKind"/>, which a sparse value has no other use for.
    /// </summary>
    internal static JgsValue LogicalSparse(JGraph.Numerics.Sparse.CscMatrix matrix) =>
        new(JgsType.Sparse, 0, matrix, JgsPackedKind.Bool);

    /// <summary>Whether this is a logical sparse matrix (open item 331, ADR 0369).</summary>
    internal bool IsLogicalSparse => Type == JgsType.Sparse && _packedKind == JgsPackedKind.Bool;

    /// <summary>Whether this is a complex sparse matrix.</summary>
    internal bool IsComplexSparse => _reference is JgsComplexSparse;

    /// <summary>The complex sparse payload (valid only when <see cref="IsComplexSparse"/>).</summary>
    internal JgsComplexSparse AsComplexSparse => (JgsComplexSparse)_reference!;

    /// <summary>A sparse matrix's rows and columns, real or complex.</summary>
    internal (int Rows, int Cols) SparseExtent => _reference is JgsComplexSparse complex
        ? (complex.Rows, complex.Cols)
        : (AsSparse.Rows, AsSparse.Cols);

    /// <summary>
    /// Wraps a cell array (the array is used directly, not copied). Like an ordinary array it is
    /// mutable in place, so aliases in JGS see each other's writes; MATLAB copies on assignment.
    /// </summary>
    public static JgsValue Cell(JgsValue[] elements) => Minted(new(JgsType.Cell, 0, elements));

    /// <summary>Wraps a struct's fields (the dictionary is used directly, not copied).</summary>
    public static JgsValue Struct(Dictionary<string, JgsValue> fields) =>
        Minted(new(JgsType.Struct, new JgsStructArray([fields]), JgsPackedKind.Number, 1, 1));

    /// <summary>An empty struct, ready for fields to be assigned.</summary>
    public static JgsValue EmptyStruct() => Struct(new Dictionary<string, JgsValue>(StringComparer.Ordinal));

    /// <summary>Wraps an instance of a user class (M68). The instance is held, not copied.</summary>
    public static JgsValue Object(JgsObject instance) => Minted(new(JgsType.Object, 0, instance));

    /// <summary>
    /// The object payload (valid only for <see cref="JgsType.Object"/> holding one object). An array
    /// of objects (open item 65) has no one object to answer with, and says so rather than picking one.
    /// </summary>
    public JgsObject AsObject => _reference as JgsObject
        ?? throw new JgsRuntimeException(0, 0, "MATLAB:class:ObjectArrayNotSupported",
            $"This operation takes one object, but got a {_rows}x{_cols} array of {ClassName}; index one element first.");

    /// <summary>
    /// Wraps an array of objects of one value class as a <paramref name="rows"/>-by-<paramref name="cols"/>
    /// value (open item 65). The payload is used directly. One object is never wrapped this way: a
    /// 1-by-1 is the object itself, which is what <see cref="JgsObjectArray.ValueOf"/> decides.
    /// </summary>
    public static JgsValue ObjectArray(JgsObjectArray elements, int rows, int cols) =>
        new(JgsType.Object, elements, JgsPackedKind.Number, rows, cols);

    /// <summary>Whether this is an object value holding none or several objects (open item 65).</summary>
    public bool IsObjectArray => _reference is JgsObjectArray;

    /// <summary>The object-array payload (valid only when <see cref="IsObjectArray"/>).</summary>
    public JgsObjectArray AsObjectArray => (JgsObjectArray)_reference!;

    /// <summary>The class of an object value, one object or an array of them.</summary>
    public JgsClass ObjectClass => _reference is JgsObjectArray objects ? objects.Class : AsObject.Class;

    /// <summary>M7: the object array, ready for an element to be replaced, added or removed.</summary>
    internal JgsObjectArray WritableObjectArray()
    {
        Detach();
        return (JgsObjectArray)_reference!;
    }

    /// <summary>Wraps a value that lives outside the language (ADR 0174). The payload is held, not copied.</summary>
    public static JgsValue External(IJgsExternal payload) => new(JgsType.External, 0, payload);

    /// <summary>The external payload (valid only for <see cref="JgsType.External"/>).</summary>
    public IJgsExternal AsExternal => (IJgsExternal)_reference!;

    /// <summary>The external payload, or null for any other kind of value.</summary>
    public IJgsExternal? AsExternalOrNull() => _reference as IJgsExternal;

    /// <summary>
    /// Wraps a struct array as a <paramref name="rows"/>-by-<paramref name="cols"/> value (M65). The
    /// payload is used directly, so a caller holding it can write an element's field and the value
    /// sees the write — the reference semantics <c>S(k).f = v</c> depends on.
    /// </summary>
    public static JgsValue StructArray(JgsStructArray elements, int rows, int cols) =>
        Minted(new(JgsType.Struct, elements, JgsPackedKind.Number, rows, cols));

    /// <summary>A struct array of the given elements, as a row.</summary>
    public static JgsValue StructArray(Dictionary<string, JgsValue>[] elements) =>
        StructArray(new JgsStructArray(elements), elements.Length == 0 ? 0 : 1, elements.Length);

    /// <summary>
    /// M2: a wrapper of one's own over the same payload, with the payload's holder count raised.
    /// This is what binding a name, storing into an entry or opening a scope does in the MATLAB
    /// dialect instead of copying. A value whose payload is immutable — a number, a string, a
    /// table, a sparse matrix, a callable — is its own share and is handed back as it is.
    /// </summary>
    internal static JgsValue Share(JgsValue value)
    {
        // A handle is a reference: every holder holds the one object, so it is its own share and
        // no count is taken that a later write gate would read as "copy first" (V4, ADR 0165 — a
        // value object's copy shared its fields, and the first write through the handle it held
        // cloned the handle).
        if (value._reference is JgsObject { Class.IsHandle: true } || JgsBuiltins.IsHandleClass(value))
        {
            return value;
        }

        switch (value._reference)
        {
            case NumericBuffer:
            case JgsPackedComplex:
            case JgsValue[]:
            case JgsStructArray:
            case JgsObject:
            case JgsObjectArray:
                JgsHolders.Share(value._reference);
                return new JgsValue(value);
            default:
                return value;
        }
    }

    /// <summary>
    /// I6 (ADR 0327): what <c>x(:)</c> reads of a packed array without copying it — a wrapper of
    /// its own over the same buffer, the buffer's holder count raised, so the first write through
    /// either copies (M3). The wrapper is the one a clone would have had: the buffer's kind and
    /// nothing else, ready to be shaped as a column.
    /// </summary>
    internal static JgsValue SharedFlat(JgsValue packed)
    {
        var buffer = (NumericBuffer)packed._reference!;
        JgsHolders.Share(buffer);
        return new JgsValue(JgsType.Array, 0, buffer, packed._packedKind) { _exposed = packed._exposed };
    }

    /// <summary>Whether another entry holds this value's payload, so a write here must copy first.</summary>
    internal bool IsShared => JgsHolders.IsShared(_reference);

    /// <summary>The payload a scope's share was counted against (M5), or null for an immutable value.</summary>
    internal object? ScopePayload => _reference is NumericBuffer or JgsPackedComplex or JgsValue[]
        or JgsStructArray or JgsObject or JgsObjectArray ? _reference : null;

    /// <summary>
    /// M5's release: a scope that held this share lets go of <paramref name="payload"/>. A wrapper
    /// that has since swapped its storage (a compaction, a growth, a demotion) released the old
    /// payload when it swapped, so it must not be released twice.
    /// </summary>
    internal void ReleaseScopeShare(object payload)
    {
        if (ReferenceEquals(_reference, payload))
        {
            JgsHolders.Release(payload);
        }
    }

    /// <summary>
    /// M6's sticky mark: this payload was stored somewhere that kept the caller's own wrapper
    /// rather than taking a counted share, so the count cannot say how many can still read it and
    /// the disposal walk must leave it to the finalizer.
    /// </summary>
    internal void MarkExposed() => _exposed = true;

    /// <summary>Whether this value carries M6's exposed mark.</summary>
    internal bool IsExposed => _exposed;

    /// <summary>V10: whether a cell's or boxed array's slots hold something with an exact lifetime (see <see cref="JgsLifetime"/>).</summary>
    internal bool Tracked
    {
        get => _tracked;
        set => _tracked = value;
    }

    /// <summary>V10: whether this wrapper is an entry's own (bound to a name, or held in a slot).</summary>
    internal bool Counted
    {
        get => _counted;
        set => _counted = value;
    }

    /// <summary>The slots of a cell or a boxed array, as they are (V10's walk; valid for those two).</summary>
    internal JgsValue[] Slots => (JgsValue[])_reference!;

    /// <summary>
    /// M3: before writing into the payload, give this wrapper one nobody else holds. A buffer and a
    /// complex pair copy their elements; a container copies its slots <em>shallowly</em> and shares
    /// each child, so a nested write detaches level by level on the way down rather than cloning a
    /// tree at the top.
    /// </summary>
    private void Detach()
    {
        object? payload = _reference;
        if (payload is null || !JgsHolders.IsShared(payload))
        {
            return;
        }

        _reference = PrivateCopy(payload);
        JgsHolders.Release(payload);
        if (_tracked || payload is JgsStructArray or JgsObject)
        {
            JgsLifetime.Detached(this, payload, _reference); // V10: the exact counts follow the copy
        }
    }

    private object PrivateCopy(object payload)
    {
        switch (payload)
        {
            case NumericBuffer buffer:
            {
                // The whole storage, slack included, so the growth stride stays meaningful.
                NumericBuffer copy = JgsPacking.Allocate(buffer.Length);
                buffer.AsSpan().CopyTo(copy.AsSpan());
                GC.KeepAlive(buffer);
                return copy;
            }

            case JgsPackedComplex complex:
            {
                NumericBuffer re = JgsPacking.Allocate(complex.Length);
                NumericBuffer im = JgsPacking.Allocate(complex.Length);
                complex.Re.AsSpan().CopyTo(re.AsSpan());
                complex.Im.AsSpan().CopyTo(im.AsSpan());
                GC.KeepAlive(complex);
                return new JgsPackedComplex(re, im, complex.PreserveComplex);
            }

            case JgsValue[] slots:
            {
                var copy = new JgsValue[slots.Length];
                for (int i = 0; i < slots.Length; i++)
                {
                    copy[i] = Share(slots[i]);
                }

                return copy;
            }

            case JgsStructArray structs:
            {
                var elements = new Dictionary<string, JgsValue>[structs.Length];
                for (int i = 0; i < elements.Length; i++)
                {
                    elements[i] = structs.Elements[i];
                    JgsHolders.Share(elements[i]); // the element dictionaries are payloads of their own
                }

                return new JgsStructArray(elements, structs.EmptyFields);
            }

            case JgsObject instance:
            {
                var copy = new JgsObject(instance.Class) { EnumerationName = instance.EnumerationName };
                foreach ((string name, JgsValue held) in instance.Fields)
                {
                    copy.Fields[name] = Share(held);
                }

                return copy;
            }

            case JgsObjectArray objects:
            {
                // The elements are payloads of their own (open item 65), shared into the copy as a
                // struct array's element dictionaries are.
                var elements = new JgsObject[objects.Length];
                for (int i = 0; i < elements.Length; i++)
                {
                    elements[i] = objects.Elements[i];
                    JgsHolders.Share(elements[i]);
                }

                return new JgsObjectArray(objects.Class, elements);
            }

            default:
                return payload;
        }
    }

    /// <summary>The cell array's elements (valid only for <see cref="JgsType.Cell"/>).</summary>
    public JgsValue[] AsCell => (JgsValue[])_reference!;

    /// <summary>
    /// M7: the cell's slots, ready to be written. Detaches first, so a write through this wrapper
    /// is never seen through another entry's.
    /// </summary>
    internal JgsValue[] WritableCell()
    {
        Detach();
        return (JgsValue[])_reference!;
    }

    /// <summary>M7: the boxed elements, ready to be written (see <see cref="WritableCell"/>).</summary>
    internal JgsValue[] WritableArray()
    {
        Detach();
        return AsArray;
    }

    /// <summary>M7: the packed buffer, ready to be written. Detaches, then compacts as usual.</summary>
    internal NumericBuffer WritableBuffer()
    {
        Detach();
        return AsBuffer;
    }

    /// <summary>M7: the complex planes, ready to be written.</summary>
    internal JgsPackedComplex WritablePlanes()
    {
        Detach();
        var planes = (JgsPackedComplex)_reference!;
        planes.PreserveComplex = false; // an indexed write keeps no zero-imaginary flag (ADR 0364)
        return planes;
    }

    /// <summary>M7: the struct array, ready for an element to be added, removed or replaced.</summary>
    internal JgsStructArray WritableStructArray()
    {
        Detach();
        return (JgsStructArray)_reference!;
    }

    /// <summary>
    /// M7: one struct element's fields, ready to be written. Detaches the array, then the element,
    /// because M3's shallow copy leaves the element dictionaries shared between the two arrays.
    /// </summary>
    internal Dictionary<string, JgsValue> WritableStruct(int index = 0)
    {
        JgsStructArray payload = WritableStructArray();
        if (payload.Length == 0)
        {
            return payload.NewElement(); // an empty array has no element to write; the caller's own
        }

        return payload.WritableElement(index);
    }

    /// <summary>M7: a value object's properties, ready to be written.</summary>
    internal Dictionary<string, JgsValue> WritableFields()
    {
        Detach();
        return ((JgsObject)_reference!).Fields;
    }

    /// <summary>The struct payload (valid only for <see cref="JgsType.Struct"/>).</summary>
    public JgsStructArray AsStructArray => (JgsStructArray)_reference!;

    /// <summary>
    /// The struct's fields, in insertion order — element one's for a struct array.
    /// </summary>
    /// <remarks>
    /// Reading the first element is what the ~60 call sites that predate M65 already did, because a
    /// struct array was a cell and they asked its first entry; every one of them is testing whether
    /// an options bag or a tagged struct carries a field, and every element carries the same fields.
    /// The places where the difference between one struct and many genuinely matters — the field
    /// write, the field read, <c>class</c>, <c>numel</c>, display — check
    /// <see cref="IsStructArray"/> first and never arrive here.
    /// <para>
    /// An empty struct array answers with a fresh dictionary carrying its field names, so a reader
    /// sees the shape an element would have had. Writes into that dictionary go nowhere, which is
    /// why nothing writes through this: the write paths hold the payload itself.
    /// </para>
    /// </remarks>
    public Dictionary<string, JgsValue> AsStruct
    {
        get
        {
            JgsStructArray payload = AsStructArray;
            return payload.Length > 0 ? payload.Elements[0] : payload.NewElement();
        }
    }

    /// <summary>Whether this is a struct value that is not a 1-by-1 (M65).</summary>
    public bool IsStructArray => Type == JgsType.Struct && AsStructArray.Length != 1;

    /// <summary>The numeric value (valid for <see cref="JgsType.Number"/> and <see cref="JgsType.Bool"/>).</summary>
    public double AsNumber => _number;

    /// <summary>The boolean value.</summary>
    public bool AsBool => _number != 0;

    /// <summary>The complex value (valid for <see cref="JgsType.Complex"/>; a Number reads as re+0i).</summary>
    public Complex AsComplex => Type == JgsType.Complex ? (Complex)_reference! : new Complex(_number, 0);

    /// <summary>The string value.</summary>
    public string AsString => (string)_reference!;

    /// <summary>
    /// The backing array (mutable in place for indexed assignment). Throws for a packed array —
    /// callers that can meet a packed value use <see cref="BoxedElements"/>, <see cref="ElementAt"/>,
    /// or <see cref="ArrayLength"/> instead, so an unmigrated call site fails loudly.
    /// </summary>
    public JgsValue[] AsArray => _reference is NumericBuffer or JgsPackedComplex
        ? throw new InvalidOperationException("A packed array was accessed as boxed elements — this call site must use BoxedElements/ElementAt/ArrayLength.")
        : (JgsValue[])_reference!;

    /// <summary>
    /// Compacts a growth-capacity buffer (see <see cref="TryGrowInPlace"/>) back to exactly
    /// Rows*Cols. This is the guard that lets every raw-buffer consumer stay ignorant of capacity:
    /// the only way to reach the buffer is through <see cref="AsBuffer"/>, and by then it is compact.
    /// </summary>
    private void CompactInPlace()
    {
        var strided = (NumericBuffer)_reference!;
        NumericBuffer compact = JgsPacking.Allocate(_rows * _cols);
        Span<double> source = strided.AsSpan();
        Span<double> destination = compact.AsSpan();
        for (int c = 0; c < _cols; c++)
        {
            source.Slice(c * _strideRows, _rows).CopyTo(destination.Slice(c * _rows, _rows));
        }

        GC.KeepAlive(strided);
        _reference = compact;
        _strideRows = 0;
        LetGo(strided);
    }

    /// <summary>
    /// M6: this wrapper stopped holding <paramref name="payload"/>. It is freed only when nobody
    /// else holds it and it carries no exposed mark; otherwise the count comes down and the
    /// storage lives on for whoever can still read it.
    /// </summary>
    private void LetGo(IDisposable payload)
    {
        if (JgsHolders.IsShared(payload))
        {
            JgsHolders.Release(payload);
            return;
        }

        if (!_exposed)
        {
            payload.Dispose();
        }
    }

    /// <summary>The storage slot of logical column-major element <paramref name="index"/>.</summary>
    private int StorageSlot(int index) =>
        _strideRows == 0 ? index : (index % _rows) + (index / _rows * _strideRows);

    /// <summary>
    /// Writes logical element <paramref name="index"/> of a packed real buffer, capacity-aware —
    /// the indexed-assignment path must not go through <see cref="AsBuffer"/>, whose compaction
    /// guard would undo the amortized growth it exists to make fast.
    /// </summary>
    internal void SetPackedNumber(int index, double value)
    {
        Detach(); // M3/M7: the check lives in the setter, so no caller can forget it
        var buffer = (NumericBuffer)_reference!;
        buffer.AsSpan()[StorageSlot(index)] = value;
    }

    /// <summary>
    /// Writes logical element <paramref name="index"/> of a packed complex array, both planes at
    /// once. M7's gate for the complex road: the two plane stores it replaces reached the buffers
    /// through a local and could not be gated where they were written.
    /// </summary>
    internal void SetPackedComplex(int index, Complex value)
    {
        Detach();
        var planes = (JgsPackedComplex)_reference!;
        planes.PreserveComplex = false; // an indexed write keeps no zero-imaginary flag (ADR 0364)
        planes.Re.AsSpan()[index] = value.Real;
        planes.Im.AsSpan()[index] = value.Imaginary;
        GC.KeepAlive(planes);
    }

    /// <summary>
    /// Writes one slot of a boxed element array or a cell (M7's gate for the slot roads). The
    /// exact lifetime of what was there and what is now (V10) moves with the write.
    /// </summary>
    internal void SetSlot(int index, JgsValue value)
    {
        Detach();
        var slots = (JgsValue[])_reference!;
        JgsValue old = slots[index];
        slots[index] = value;
        JgsLifetime.Stored(this, old, value);
    }

    /// <summary>
    /// Grows the logical shape in place to <paramref name="newRows"/>-by-<paramref name="newCols"/>,
    /// zero-filling, with geometric over-allocation so a loop that grows a matrix one row and column
    /// at a time costs amortized O(1) per element instead of a full copy per step. Only valid for a
    /// packed real buffer; anything else returns false and the caller rebuilds the slow way. The
    /// caller owns the semantics question: mutating in place is only safe where the wrapper is
    /// uniquely owned, which MATLAB's copy-on-assign guarantees and JGS's reference semantics do not.
    /// </summary>
    internal bool TryGrowInPlace(int newRows, int newCols)
    {
        if (_reference is not NumericBuffer buffer || Type != JgsType.Array || _dims is not null)
        {
            return false;
        }

        int stride = _strideRows == 0 ? _rows : _strideRows;
        int capCols = stride == 0 ? 0 : buffer.Length / stride;
        if (_strideRows > 0 && newRows <= stride && newCols <= capCols && !JgsHolders.IsShared(buffer))
        {
            // Fits in the slack. The buffer was zero-filled when the capacity was allocated and
            // logical writes never touch the slack, so the newly exposed cells are already zero.
            _rows = newRows;
            _cols = newCols;
            return true;
        }

        // Only a dimension that is actually growing earns slack — a row vector must not be handed
        // spare rows it will never use.
        int capRows = newRows <= stride ? stride : GrownDimension(newRows, stride);
        int grownCols = newCols <= capCols ? capCols : GrownDimension(newCols, capCols);
        if ((long)capRows * grownCols > 64_000_000)
        {
            // Past ~512 MB the slack itself is the problem; fall back to exact dimensions.
            capRows = newRows;
            grownCols = newCols;
            if ((long)capRows * grownCols > int.MaxValue)
            {
                return false;
            }
        }

        NumericBuffer grown = JgsPacking.Allocate(capRows * grownCols);
        Span<double> destination = grown.AsSpan();
        destination.Clear();
        Span<double> source = buffer.AsSpan();
        for (int c = 0; c < _cols; c++)
        {
            source.Slice(c * stride, _rows).CopyTo(destination.Slice(c * capRows, _rows));
        }

        GC.KeepAlive(buffer);
        _reference = grown;
        _strideRows = capRows == newRows && grown.Length == newRows * newCols ? 0 : capRows;
        _rows = newRows;
        _cols = newCols;
        LetGo(buffer); // M3: the grown buffer is this entry's own, whoever else held the old one
        return true;
    }

    /// <summary>Half-again growth with a small floor, so tiny matrices do not realloc per step.</summary>
    private static int GrownDimension(int needed, int current) =>
        System.Math.Max(needed, current + (current >> 1) + 8);

    /// <summary>Whether this array value is backed by a packed real-number buffer.</summary>
    public bool IsPacked => _reference is NumericBuffer;

    /// <summary>
    /// Whether the packed buffer holds growth slack (a column stride), so its storage is not the
    /// logical elements in order — the one thing an in-place kernel sweep must never be handed (Z2).
    /// </summary>
    internal bool HasGrowthCapacity => _strideRows > 0;

    /// <summary>Whether this array value is backed by a packed planar complex payload.</summary>
    public bool IsPackedComplex => _reference is JgsPackedComplex;

    /// <summary>
    /// Whether these two values are backed by the same storage — the same buffer, the same complex
    /// payload, or the same boxed element array — so that a write through one would be seen through
    /// the other.
    /// </summary>
    /// <remarks>
    /// Asked by <see cref="Interpreter.CopyForBinding"/>'s elision (M109) to prove an operator's
    /// answer is not its own operand wearing a new wrapper. It reads <c>_reference</c> directly
    /// rather than through <see cref="AsBuffer"/> on purpose: <c>AsBuffer</c> compacts growth
    /// capacity, which reallocates, and a question about identity must not move anything.
    /// </remarks>
    public bool SharesStorageWith(JgsValue other)
    {
        if (_reference is null || other._reference is null)
        {
            return false;
        }

        if (ReferenceEquals(_reference, other._reference))
        {
            return true;
        }

        // A complex value's storage is two buffers behind one payload object, so two distinct
        // payloads can still be one plane apiece of the same numbers.
        NumericBuffer? mineReal = _reference as NumericBuffer;
        NumericBuffer? theirsReal = other._reference as NumericBuffer;
        JgsPackedComplex? minePlanes = _reference as JgsPackedComplex;
        JgsPackedComplex? theirsPlanes = other._reference as JgsPackedComplex;

        if (minePlanes is not null && theirsPlanes is not null)
        {
            return ReferenceEquals(minePlanes.Re, theirsPlanes.Re) || ReferenceEquals(minePlanes.Re, theirsPlanes.Im)
                || ReferenceEquals(minePlanes.Im, theirsPlanes.Re) || ReferenceEquals(minePlanes.Im, theirsPlanes.Im);
        }

        if (minePlanes is not null && theirsReal is not null)
        {
            return ReferenceEquals(minePlanes.Re, theirsReal) || ReferenceEquals(minePlanes.Im, theirsReal);
        }

        if (theirsPlanes is not null && mineReal is not null)
        {
            return ReferenceEquals(theirsPlanes.Re, mineReal) || ReferenceEquals(theirsPlanes.Im, mineReal);
        }

        return false;
    }

    /// <summary>
    /// The packed buffer (valid only when <see cref="IsPacked"/>). Compacts growth capacity first,
    /// so raw-buffer consumers always see exactly Rows*Cols column-major elements.
    /// </summary>
    public NumericBuffer AsBuffer
    {
        get
        {
            if (_strideRows > 0)
            {
                CompactInPlace();
            }

            return (NumericBuffer)_reference!;
        }
    }

    /// <summary>The packed complex payload (valid only when <see cref="IsPackedComplex"/>).</summary>
    public JgsPackedComplex AsPackedComplex => (JgsPackedComplex)_reference!;

    /// <summary>The element kind of a packed array (valid only when <see cref="IsPacked"/>).</summary>
    public JgsPackedKind PackedKind => _packedKind;

    /// <summary>Element count of an array value, packed or boxed. Growth capacity does not count.</summary>
    public int ArrayLength => _reference switch
    {
        NumericBuffer buffer => _strideRows > 0 ? _rows * _cols : buffer.Length,
        JgsPackedComplex complex => complex.Length,

        // A struct array counts its elements too (M82). It reached the cast below and threw, which
        // nothing noticed while every caller was asking about a numeric array — and stopped being
        // true the moment a calendarDuration wore a time tag over struct storage.
        JgsStructArray structs => structs.Length,
        JgsObjectArray objects => objects.Length, // an array of objects counts its elements too (open item 65)
        _ => AsArray.Length,
    };

    /// <summary>Row count of an array value. A value built without a shape is a row, so this is 1.</summary>
    public int Rows => _rows;

    /// <summary>Column count of an array value; <c>Rows * Cols</c> is always <see cref="ArrayLength"/>.</summary>
    public int Cols => _cols;

    /// <summary>
    /// Whether this array is a matrix rather than a row: more than one row, which is the only case
    /// where the distinction between linear and two-subscript indexing can be observed.
    /// </summary>
    public bool IsShaped => _rows != 1;

    /// <summary>Whether this array carries three or more dimensions.</summary>
    public bool IsNd => _dims is not null;

    /// <summary>How many dimensions the array has (2 for everything that is not N-D).</summary>
    public int DimCount => _dims?.Length ?? 2;

    /// <summary>The array's size per dimension; a fresh copy, safe for callers to keep.</summary>
    public int[] Dims => _dims is int[] dims ? (int[])dims.Clone() : [_rows, _cols];

    /// <summary>
    /// Changes the shape in place to an arbitrary dimension list (column-major order unchanged).
    /// Trailing singleton dimensions beyond the second are trimmed, so <c>reshape(x, [n 1 1])</c>
    /// is the n-by-1 column it means; two significant dimensions land back in the plain 2-D shape.
    /// </summary>
    public void ReshapeDims(IReadOnlyList<int> size)
    {
        int significant = size.Count;
        while (significant > 2 && size[significant - 1] == 1)
        {
            significant--;
        }

        if (significant <= 2)
        {
            int rows = significant > 0 ? size[0] : 1;
            int cols = significant > 1 ? size[1] : 1;
            Reshape(rows, cols);
            return;
        }

        if (_strideRows > 0)
        {
            CompactInPlace();
        }

        long product = 1;
        var dims = new int[significant];
        for (int i = 0; i < significant; i++)
        {
            dims[i] = size[i];
            product *= size[i];
        }

        if (product != ArrayLength)
        {
            throw new InvalidOperationException(
                $"A {string.Join("x", dims)} shape does not describe {ArrayLength} elements.");
        }

        _dims = dims;
        _rows = dims[0];
        int fold = 1;
        for (int i = 1; i < significant; i++)
        {
            fold *= dims[i];
        }

        _cols = fold;
    }

    /// <summary>
    /// The numeric class this value carries — <see cref="JgsNumericClass.Double"/> unless a class
    /// constructor, an arithmetic result or an indexing read stamped it (M47).
    /// </summary>
    public JgsNumericClass NumericClass => _numericClass;

    /// <summary>
    /// Records the numeric class of a freshly-minted value. Mint-time only: a value already bound to
    /// a name must never change class under it, so every caller stamps a wrapper it has just built.
    /// </summary>
    public void SetNumericClass(JgsNumericClass numericClass) => _numericClass = numericClass;

    /// <summary>
    /// The class a struct answers to when it stands in for a MATLAB object, or null for the ordinary
    /// case. Only <c>class</c> and <c>isa</c> read it; everything else treats the value as the struct
    /// it is, which is exactly why <c>ME.message</c> needed no special case to work.
    /// </summary>
    /// <remarks>
    /// An object answers with its own class rather than with the tag, so that every reader of this
    /// property — <c>class</c>, <c>isa</c>, the handle-class rule, the error messages — learnt about
    /// user classes the moment the type existed, without any of them being edited (M68).
    /// </remarks>
    public string? ClassName => _reference switch
    {
        JgsObject instance => instance.Class.Name,
        JgsObjectArray objects => objects.Class.Name, // an array of objects is its class too (open item 65)
        IJgsExternal external => external.ClassName,
        _ => _className,
    };

    /// <summary>Records the class name of a freshly-minted struct. Mint-time only, like <see cref="SetNumericClass"/>.</summary>
    public void SetClassName(string? className) => _className = className;

    /// <summary>
    /// Whether this value is a MATLAB string array (M63): an <see cref="JgsType.Array"/> of
    /// <see cref="JgsType.String"/> elements that remembers being written with double quotes. A string
    /// <em>scalar</em> is the 1-by-1 case, which is MATLAB's own model rather than a convenience —
    /// <c>numel("abc")</c> is 1 because the string is one element, where <c>numel('abc')</c> is 3
    /// because the char row is three of them.
    /// </summary>
    public bool IsStringArray => _isStringArray;

    /// <summary>
    /// Marks a freshly-minted array as a string array and hands it back, so a mint site reads as one
    /// expression. Mint-time only, like <see cref="SetNumericClass"/>: a value already bound to a name
    /// must never change class under it.
    /// </summary>
    public JgsValue MarkStringArray()
    {
        _isStringArray = true;
        return this;
    }

    /// <summary>
    /// A string scalar: the 1-by-1 string array a double-quoted literal means. Every call site that
    /// wants MATLAB's <c>string("x")</c> goes through here rather than building the array by hand, so
    /// the shape and the tag can never disagree.
    /// </summary>
    public static JgsValue StringScalar(string text) => Array([Str(text)]).MarkStringArray();

    /// <summary>
    /// Whether this value is a MATLAB char matrix (M105): a 2-D array of <em>code points</em>, one
    /// element per character, which is what <c>char('a', 'bcd')</c> and <c>['ab'; 'cd']</c> build.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A char <em>row</em> is <see cref="JgsType.String"/> and always was — the whole text surface is
    /// built on it. This tag is only for the stack of them, and it says the elements underneath are
    /// characters rather than numbers. Storage is an ordinary numeric array, exactly as it is for the
    /// integer classes, which is what makes <c>A(2, 3)</c>, <c>A(:)</c>, <c>A'</c>, <c>double(A)</c>,
    /// <c>A == ' '</c> and <c>size(A)</c> all correct without a line of their own: they are the array
    /// machinery that was already there, reading a real 2-D shape.
    /// </para>
    /// <para>
    /// Before M105 a char matrix was an N-by-1 array of char <em>rows</em>, which is why
    /// <c>class</c> answered <c>double</c> and <c>size</c> answered N-by-1: nothing was 2-D about it,
    /// and <c>A(:, 2)</c> raised an index error rather than answering a column.
    /// </para>
    /// </remarks>
    public bool IsCharMatrix => _isCharMatrix;

    /// <summary>
    /// Marks a freshly-minted array as a char matrix and hands it back. Mint-time only, like
    /// <see cref="MarkStringArray"/>.
    /// </summary>
    public JgsValue MarkCharMatrix()
    {
        _isCharMatrix = true;
        return this;
    }

    /// <summary>
    /// The char matrix over <paramref name="rows"/>, space-padded to the longest — MATLAB's own rule,
    /// and the only way a stack of unequal rows can be rectangular. Every mint site goes through here
    /// rather than building the array by hand, so the shape, the padding and the tag cannot disagree.
    /// </summary>
    public static JgsValue CharMatrix(string[] rows)
    {
        int width = 0;
        foreach (string row in rows)
        {
            width = System.Math.Max(width, row.Length);
        }

        // Column-major, which is the storage every other array uses: element (r, c) sits at c*N + r.
        var codes = new double[rows.Length * width];
        for (int r = 0; r < rows.Length; r++)
        {
            string row = rows[r];
            for (int c = 0; c < width; c++)
            {
                codes[(c * rows.Length) + r] = c < row.Length ? row[c] : ' ';
            }
        }

        JgsValue matrix = JgsMatrix.FromColumnMajor(codes, rows.Length, width);
        matrix.Reshape(rows.Length, width);
        return matrix.MarkCharMatrix();
    }

    /// <summary>
    /// A char matrix read in storage order, which is the column-major run of its characters — what
    /// <c>A(:)'</c> spells, and what <c>fprintf('%s', A)</c> prints. For <c>['a  '; 'bcd']</c> that
    /// is <c>"ab c d"</c> and not either of the rows.
    /// </summary>
    public string CharMatrixText()
    {
        int count = ArrayLength;
        var run = new char[count];
        for (int i = 0; i < count; i++)
        {
            run[i] = (char)(int)ElementAt(i).AsNumber;
        }

        return new string(run);
    }

    /// <summary>The rows of a char matrix, read back as text — the inverse of <see cref="CharMatrix"/>.</summary>
    public string[] CharMatrixRows()
    {
        int height = Rows;
        int width = Cols;
        var rows = new string[height];
        for (int r = 0; r < height; r++)
        {
            var row = new char[width];
            for (int c = 0; c < width; c++)
            {
                row[c] = (char)(int)ElementAt((c * height) + r).AsNumber;
            }

            rows[r] = new string(row);
        }

        return rows;
    }

    /// <summary>A string array over <paramref name="elements"/> (each of which must be a string).</summary>
    public static JgsValue StringArray(JgsValue[] elements) => Array(elements).MarkStringArray();

    /// <summary>A string array laid out column-major as <paramref name="rows"/>-by-<paramref name="cols"/>.</summary>
    public static JgsValue StringArray(JgsValue[] elements, int rows, int cols) =>
        Shaped(elements, rows, cols).MarkStringArray();

    /// <summary>
    /// What kind of time this value holds, or null when it is not a time at all (M64). A datetime and
    /// a duration are both an ordinary numeric array of milliseconds underneath — every one of
    /// indexing, growth, reshaping, masks and concatenation is the array machinery that was already
    /// there — so this tag is the whole of what makes one a time.
    /// </summary>
    public JgsTimeTag? TimeTag => _time;

    /// <summary>Whether this value is a datetime or a duration.</summary>
    public bool IsTime => _time is not null;

    /// <summary>Whether this value is a <c>datetime</c>.</summary>
    public bool IsDatetime => _time is { Kind: JgsTimeKind.Datetime };

    /// <summary>Whether this value is a <c>duration</c>.</summary>
    public bool IsDuration => _time is { Kind: JgsTimeKind.Duration };

    /// <summary>The categories this array's codes count into, or null when it is not a categorical (open item 115).</summary>
    public JgsCategoricalTag? CategoricalTag => _categorical;

    /// <summary>Whether this value is a <c>categorical</c>.</summary>
    public bool IsCategorical => _categorical is not null;

    /// <summary>Marks a freshly-minted numeric array as a categorical and hands it back. Mint-time only, like <see cref="MarkTime"/>.</summary>
    public JgsValue MarkCategorical(JgsCategoricalTag tag)
    {
        _categorical = tag;
        return this;
    }

    /// <summary>
    /// Marks a freshly-minted array as a time and hands it back. Mint-time only, like
    /// <see cref="MarkStringArray"/> and <see cref="SetNumericClass"/>.
    /// </summary>
    public JgsValue MarkTime(JgsTimeTag tag)
    {
        _time = tag;
        return this;
    }

    /// <summary>
    /// The same time value under another tag, as a wrapper of its own (V6, #135): a share over the
    /// same payload when the payload is counted, a copy of the wrapper when it is not. The wrapper
    /// this is called on — which may be one a container holds, shared with every alias of the
    /// container — is left as it was.
    /// </summary>
    internal JgsValue WithTimeTag(JgsTimeTag tag)
    {
        JgsValue own = Share(this);
        if (ReferenceEquals(own, this))
        {
            own = new JgsValue(this);
        }

        own._time = tag;
        return own;
    }

    /// <summary>Gives this array the shape (2-D or N-D) of <paramref name="source"/>.</summary>
    internal void TakeShapeOf(JgsValue source)
    {
        if (source._dims is int[] dims)
        {
            ReshapeDims(dims);
        }
        else
        {
            Reshape(source._rows, source._cols);
        }
    }

    /// <summary>
    /// Changes the shape in place, keeping the elements and their column-major order. Every alias
    /// shares this wrapper (single-wrapper invariant), so all names see the new shape.
    /// </summary>
    public void Reshape(int rows, int cols)
    {
        if (_strideRows > 0)
        {
            CompactInPlace();
        }

        int count = ArrayLength;
        if ((long)rows * cols != count)
        {
            throw new InvalidOperationException($"A {rows}x{cols} shape does not describe {count} elements.");
        }

        _dims = null; // a two-dimensional reshape flattens away any higher shape
        _rows = rows;
        _cols = cols;
    }

    /// <summary>The column-major position of <c>(row, col)</c> in this array's storage.</summary>
    public int LinearIndex(int row, int col) => row + (col * _rows);

    /// <summary>Element <paramref name="index"/> of an array value, packed or boxed (0-based).</summary>
    /// <summary>
    /// Reads logical element <paramref name="index"/> of a packed real buffer as the raw double —
    /// what <see cref="ElementAt"/> reads before it wraps it, for a reader (the compiled loop's
    /// <c>v(i)</c>, ADR 0160) that keeps the number unboxed. Capacity-aware like
    /// <see cref="SetPackedNumber"/>. Valid only when <see cref="IsPacked"/>.
    /// </summary>
    internal double GetPackedNumber(int index) =>
        ((NumericBuffer)_reference!).AsSpan()[StorageSlot(index)];

    public JgsValue ElementAt(int index)
    {
        switch (_reference)
        {
            case NumericBuffer buffer:
                double raw = buffer.AsSpan()[StorageSlot(index)];
                return _packedKind == JgsPackedKind.Bool ? Bool(raw != 0) : Number(raw);
            case JgsPackedComplex complex:
                // ComplexNum normalizes zero-imaginary entries to numbers, matching the mixed
                // Number/Complex elements the boxed representation holds.
                return ComplexNum(new Complex(complex.Re.AsSpan()[index], complex.Im.AsSpan()[index]));
            default:
                return AsArray[index];
        }
    }

    /// <summary>
    /// The elements of an array value as a <c>JgsValue[]</c>: the live backing array when boxed, a
    /// fresh materialized copy when packed. Read-only use only — writes to a materialized copy are
    /// lost, which is exactly the bug the throwing <see cref="AsArray"/> exists to surface.
    /// </summary>
    public JgsValue[] BoxedElements() =>
        _reference is NumericBuffer or JgsPackedComplex ? MaterializeBoxed() : AsArray;

    /// <summary>A fresh boxed copy of a packed array's elements (the packed form is untouched).</summary>
    public JgsValue[] MaterializeBoxed()
    {
        if (_reference is JgsPackedComplex complex)
        {
            var boxed = new JgsValue[complex.Length];
            Span<double> re = complex.Re.AsSpan();
            Span<double> im = complex.Im.AsSpan();
            for (int i = 0; i < boxed.Length; i++)
            {
                boxed[i] = ComplexNum(new Complex(re[i], im[i]));
            }

            GC.KeepAlive(complex);
            return boxed;
        }

        var buffer = (NumericBuffer)_reference!;
        Span<double> span = buffer.AsSpan();
        int count = ArrayLength; // logical: growth capacity must not leak into the boxed copy
        var elements = new JgsValue[count];
        if (_packedKind == JgsPackedKind.Bool)
        {
            for (int i = 0; i < count; i++)
            {
                elements[i] = Bool(span[StorageSlot(i)] != 0);
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                elements[i] = Number(span[StorageSlot(i)]);
            }
        }

        GC.KeepAlive(buffer);
        return elements;
    }

    /// <summary>
    /// Converts a packed array to boxed in place, e.g. when a script writes a non-numeric value into
    /// one of its slots. Every alias shares this wrapper (single-wrapper invariant), so all names see
    /// the demoted array; the backing storage is disposed. No-op for already-boxed arrays. The shape
    /// rides on the wrapper, not the storage, so it survives the swap untouched.
    /// </summary>
    public void DemoteToBoxed()
    {
        if (_reference is NumericBuffer buffer)
        {
            _reference = MaterializeBoxed(); // stride-aware, so the boxed copy is exactly logical
            _strideRows = 0;
            LetGo(buffer);
        }
        else if (_reference is JgsPackedComplex complex)
        {
            _reference = MaterializeBoxed();
            LetGo(complex);
        }
    }

    /// <summary>The table value.</summary>
    public Table AsTable => (Table)_reference!;

    /// <summary>The image value.</summary>
    public ImageBuffer AsImage => (ImageBuffer)_reference!;

    /// <summary>The callable value.</summary>
    public IJgsCallable AsCallable => (IJgsCallable)_reference!;

    /// <summary>
    /// Whether the value is considered true in a boolean context. An array is truthy only when it is
    /// non-empty and every element is truthy (MATLAB semantics), so `if mask { … }` asks "all matched?"
    /// rather than "is the mask non-empty?". Use `length(a) &gt; 0` to test emptiness.
    /// </summary>
    public bool IsTruthy => _categorical is not null
        ? throw new JgsRuntimeException(0, 0, "MATLAB:invalidConversion", "Conversion to logical from categorical is not possible.")
        : Type == JgsType.Object && JgsRunningDialect.ThreadIsMatlab
        ? throw new JgsRuntimeException(0, 0, "MATLAB:invalidConversion", $"Conversion to logical from {ClassName} is not possible.") // if obj (open item 116)
        : Type switch
    {
        JgsType.Null => false,
        JgsType.Bool => _number != 0,
        JgsType.Number => _number != 0,
        JgsType.Complex => true, // zero-imaginary values normalize to Number, so any Complex is nonzero
        JgsType.String => AsString.Length > 0,
        JgsType.Array => _reference switch
        {
            // AsBuffer (not the pattern variable) so growth capacity is compacted out of the fold.
            NumericBuffer => PackedMath.AllNonZero(AsBuffer), // empty false, NaN nonzero — the boxed fold
            JgsPackedComplex complex => AllComplexNonZero(complex),
            _ => AllTruthy(AsArray),
        },

        // An OnOffSwitchState is the logical it is (open item 129). A .NET object is no condition:
        // `if obj` refuses as R2025b's conversion to logical does, rather than reading true as a
        // value of unknown kind would (ADR 0174).
        // A sparse matrix is true when it is not empty and every entry is non-zero, as an array is
        // (open item 331, ADR 0369): `if S(1, 1)` reads the 1-by-1 sparse matrix a subscript answers.
        JgsType.Sparse => SparseAllNonZero(),
        JgsType.External when _reference is OnOffSwitchStateValue states => states.AllOn,
        JgsType.External => throw new JgsRuntimeException(0, 0, "MATLAB:invalidConversion",
            $"Conversion to logical from {AsExternal.ClassName} is not possible."),
        _ => true,
    };

    /// <summary>Whether a sparse matrix, real or complex, is non-empty with every entry stored non-zero.</summary>
    private bool SparseAllNonZero()
    {
        (int rows, int cols) = SparseExtent;
        long total = (long)rows * cols;
        if (total == 0)
        {
            return false;
        }

        return _reference is JgsComplexSparse complex
            ? complex.NonZeroCount == total
            : AsSparse.NonZeroCount == total && System.Array.TrueForAll(AsSparse.Values, static v => v != 0);
    }

    /// <summary>An element is falsy only when both planes are exactly zero (it reads as Number 0).</summary>
    private static bool AllComplexNonZero(JgsPackedComplex complex)
    {
        if (complex.Length == 0)
        {
            return false;
        }

        Span<double> re = complex.Re.AsSpan();
        Span<double> im = complex.Im.AsSpan();
        for (int i = 0; i < re.Length; i++)
        {
            if (re[i] == 0 && im[i] == 0)
            {
                return false;
            }
        }

        GC.KeepAlive(complex);
        return true;
    }

    private static bool AllTruthy(JgsValue[] elements)
    {
        if (elements.Length == 0)
        {
            return false;
        }

        foreach (JgsValue element in elements)
        {
            if (!element.IsTruthy)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Shallow value equality, the semantics of scalar <c>==</c>: by value for numbers, logicals and
    /// strings, reference identity for arrays, tables and functions. Values of unrelated types are
    /// unequal, never an error. See the <c>isequal</c> builtin for deep equality.
    /// </summary>
    /// <remarks>
    /// A logical compares equal to the number it stands for, so <c>true == 1</c> — MATLAB treats
    /// logicals as numeric, ordering comparisons here already did, and a mask that could not be
    /// checked against <c>[1 0]</c> was the sharpest edge left in the model. NaN equals nothing,
    /// itself included, which is what every other language and MATLAB both say.
    /// </remarks>
    public static bool AreEqual(JgsValue left, JgsValue right)
    {
        if (left.Type is JgsType.Number or JgsType.Bool && right.Type is JgsType.Number or JgsType.Bool)
        {
            return left._number == right._number; // '==' on doubles, so NaN is unequal to itself
        }

        if (left.Type != right.Type)
        {
            return false;
        }

        return left.Type switch
        {
            JgsType.Null => true,
            JgsType.Complex => left.AsComplex.Equals(right.AsComplex),
            JgsType.String => string.Equals(left.AsString, right.AsString, StringComparison.Ordinal),

            // Two named handles are one value when they name the same thing from the same layer
            // (M145): isequal(@max, @max) is true without a table of handles behind it.
            JgsType.Function when left.AsCallable is NamedHandle named && right.AsCallable is NamedHandle other =>
                named.SameAs(other),
            _ => ReferenceEquals(left, right),
        };
    }

    /// <summary>The user-facing name of the value's type, for error messages.</summary>
    public string TypeName => Type switch
    {
        JgsType.Null => "null",
        JgsType.Number => "number",
        JgsType.Complex => "complex",
        JgsType.Bool => "bool",
        JgsType.String => "string",
        JgsType.Array when _categorical is not null => "categorical",
        JgsType.Array when _time is { Kind: JgsTimeKind.Datetime } => "datetime",
        JgsType.Array when _time is not null => "duration",
        JgsType.Array => _isStringArray ? "string array" : "array",
        JgsType.Table => "table",
        JgsType.Image => "image",
        JgsType.Function => "function",
        JgsType.Cell => "cell",
        JgsType.Struct => "struct",
        JgsType.Sparse => "sparse",
        JgsType.Object => ObjectClass.Name, // one object's class, or an array's (open item 116)
        JgsType.External => AsExternal.ClassName,
        _ => "value",
    };

    /// <summary>Formats the value for <c>print</c> and string concatenation.</summary>
    public string Display() => Type switch
    {
        JgsType.Null => "null",
        JgsType.Number => FormatNumber(_number),
        JgsType.Complex => FormatComplex(AsComplex),
        JgsType.Bool => _number != 0 ? "true" : "false",
        JgsType.String => AsString,
        JgsType.Array when _categorical is not null => JgsCategorical.Format(this),
        JgsType.Array when _time is not null => FormatTime(this),
        JgsType.Array when _isCharMatrix => FormatCharMatrix(this),
        JgsType.Array => _isStringArray ? FormatStringArray(this) : FormatArray(this),
        JgsType.Table => $"table[{AsTable.RowCount}x{AsTable.ColumnCount}]",
        JgsType.Image => FormatImage(AsImage),
        JgsType.Function => $"fn {AsCallable.Name}",
        JgsType.Cell => FormatCell(AsCell),

        // A calendarDuration is a struct array wearing a time tag (M82), and it shows itself as the
        // length of time it is rather than as the three numbers it keeps that length in.
        JgsType.Struct when _time is not null => FormatTime(this),
        JgsType.Struct => FormatStructValue(this),
        JgsType.Sparse when _reference is JgsComplexSparse complexSparse => FormatComplexSparse(complexSparse),
        JgsType.Sparse => FormatSparse(AsSparse, IsLogicalSparse ? "logical" : _numericClass == JgsNumericClass.Single ? "single" : "double"),
        JgsType.Object when _reference is JgsObjectArray objects => FormatObjectArray(objects, Dims),
        JgsType.Object => FormatObject(AsObject),
        JgsType.External => AsExternal.Display(),
        _ => "value",
    };

    /// <summary>
    /// A value shown inside a struct or a cell: a single OnOffSwitchState is its member's name there,
    /// as R2025b shows <c>v: on</c> and <c>{[on]}</c> (open item 132), not its block display; a class that
    /// gives a compact display of its own gives it there (secretID's, open item 310, ADR 0353).
    /// </summary>
    private static string NestedDisplay(JgsValue value, bool inCell = false) =>
        value._reference is OnOffSwitchStateValue { States.Length: 1 } state && value.Type == JgsType.External
            ? state.Summary()!
            : value.Type == JgsType.Object && JgsBuiltinClasses.CompactDisplay(value, inCell) is { } compact
                ? compact
                : JgsRunningDialect.ThreadIsMatlab && MatlabNestedSummary(value, inCell) is { } summary
                    ? summary
                    : value.Display();

    /// <summary>
    /// What R2025b shows for an object or a map inside a struct field or a cell (open items 317 and
    /// 319, ADR 0358, probes p317c and p319): its size and full class name, <c>[2×1 containers.Map]</c>
    /// in a field and <c>2×1 containers.Map</c> in a cell, whose braces this build's cell display writes
    /// itself, as it does for secretID's (ADR 0353). A deleted handle shows the same way; a member of
    /// an enumeration is its name, and in a cell a row of members is their names in brackets. Null
    /// for anything else, which keeps this build's display.
    /// </summary>
    private static string? MatlabNestedSummary(JgsValue value, bool inCell)
    {
        // An empty function handle: [] in a field when 0-by-0, else its size and class (open item 388,
        // ADR 0413, probe p12f1: f: [], g3: [0×3 function_handle], {0×0 function_handle}).
        if (JgsBuiltins.IsEmptyFunctionHandle(value))
        {
            string handleSize = JgsBuiltins.EmptyFunctionHandleSizeText(value);
            return inCell ? handleSize + " " + JgsBuiltins.FunctionHandleClassName
                : value.Dims is [0, 0] ? "[]"
                : "[" + handleSize + " " + JgsBuiltins.FunctionHandleClassName + "]";
        }

        int[] dims;
        string className;
        if (value.Type == JgsType.Struct && value.ClassName == JgsBuiltins.MapClassName && JgsBuiltins.IsKeyedCollection(value))
        {
            dims = [JgsBuiltins.EntryCount(value), 1];
            className = JgsBuiltins.MapClassName;
        }
        else if (JgsBuiltins.IsMetadataValue(value))
        {
            dims = JgsBuiltins.SizeDims(value);
            className = value.ClassName!;
        }
        else if (value.Type == JgsType.Object)
        {
            JgsObject[] members = value._reference is JgsObjectArray objects ? objects.Elements : [value.AsObject];
            dims = value._reference is JgsObjectArray ? value.Dims : [1, 1];
            className = value.ObjectClass.Name;
            if (value.ObjectClass.IsEnumeration && members.Length > 0 && dims is [1, _]
                && System.Array.TrueForAll(members, static m => m.EnumerationName is not null))
            {
                string names = string.Join("    ", members.Select(static m => m.EnumerationName));
                return inCell || members.Length > 1 ? "[" + names + "]" : names;
            }
        }
        else
        {
            return null;
        }

        string size = string.Join('×', dims);
        return inCell ? size + " " + className : "[" + size + " " + className + "]";
    }

    /// <summary>
    /// An array of objects as R2025b shows one (open item 65, probe <c>probe_65</c>): its size and
    /// short class name, then the property names and no values.
    /// </summary>
    private static string FormatObjectArray(JgsObjectArray objects, int[] dims)
    {
        var sb = new StringBuilder();
        if (objects.Class.IsEnumeration)
        {
            // An array of members: its size and class, then the names row by row (stage K9, measured).
            sb.Append("  ").Append(string.Join('×', dims)).Append(' ').Append(ShortClassName(objects.Class.Name)).Append(" enumeration array\n");
            int rows = dims[0];
            int cols = objects.Length / Math.Max(rows, 1);
            for (int r = 0; r < rows; r++)
            {
                sb.Append("\n    ").Append(string.Join("    ", Enumerable.Range(0, cols).Select(c => objects.Elements[r + (c * rows)].EnumerationName)));
            }

            return sb.Append('\n').ToString();
        }

        sb.Append("  ").Append(string.Join('×', dims)).Append(' ')
            .Append(ShortClassName(objects.Class.Name)).Append(" array with properties:\n");
        foreach (ClassProperty property in objects.Class.ListedProperties)
        {
            sb.Append("\n    ").Append(property.Spec.Name);
        }

        return sb.Append('\n').ToString();
    }

    /// <summary>The last part of a dotted class name: <c>Style</c> for <c>matlab.ui.style.Style</c>.</summary>
    private static string ShortClassName(string name) => name[(name.LastIndexOf('.') + 1)..];

    /// <summary>
    /// A <c>uistyle</c> as R2025b shows it (open item 65, probe <c>probe_65</c>): only the properties
    /// that are set, in its own order, and an offer of the rest — or every property when none or all
    /// of them are set.
    /// </summary>
    private static string FormatStyle(JgsObject style)
    {
        string[] order =
        [
            "BackgroundColor", "FontColor", "FontWeight", "FontAngle", "FontName", "HorizontalAlignment", "HorizontalClipping", "Icon", "IconAlignment", "Interpreter",
        ];
        static bool IsSet(JgsValue held) => held.Type switch
        {
            JgsType.String => held.AsString.Length > 0,
            JgsType.Array => held.ArrayLength > 0,
            _ => true,
        };
        static string Shown(JgsValue held) => held.Type switch
        {
            JgsType.String => "'" + held.AsString + "'",
            JgsType.Array when held.ArrayLength == 0 => "[]",
            JgsType.Array when held.Dims.Length == 3 => $"[{held.Dims[0]}×{held.Dims[1]}×{held.Dims[2]} double]",
            JgsType.Array when held.Rows == 1 && !held.IsStringArray && !held.IsCharMatrix =>
                "[" + string.Join(" ", Enumerable.Range(0, held.ArrayLength).Select(i => FormatNumber(held.ElementAt(i).AsNumber))) + "]",
            _ => Truncate(held.Display()),
        };

        var listed = new List<(string Name, JgsValue Held)>();
        foreach (string name in order)
        {
            if (style.Fields.TryGetValue(name, out JgsValue? held) && IsSet(held))
            {
                listed.Add((name, held));
            }
        }

        bool partial = listed.Count > 0 && listed.Count < order.Length;
        if (!partial)
        {
            listed.Clear();
            foreach (string name in order)
            {
                listed.Add((name, style.Fields.TryGetValue(name, out JgsValue? held) ? held : Str(string.Empty)));
            }
        }

        int widest = listed.Max(static entry => entry.Name.Length);
        var sb = new StringBuilder("  Style with properties:\n");
        foreach ((string name, JgsValue held) in listed)
        {
            sb.Append('\n').Append(' ', 4 + widest - name.Length).Append(name).Append(": ").Append(Shown(held));
        }

        if (partial)
        {
            sb.Append("\n\n   Use properties to show all properties");
        }

        return sb.Append('\n').ToString();
    }

    /// <summary>
    /// Formats an object as its class name followed by its properties, which is what MATLAB shows for
    /// a class that does not define its own <c>disp</c>. A class that does define one is displayed by
    /// that method instead, and the interpreter asks it before it ever reaches here.
    /// </summary>
    private static string FormatObject(JgsObject instance)
    {
        if (instance.Class.Name == JgsBuiltinClasses.Style)
        {
            return FormatStyle(instance);
        }

        if (instance.Class.Name == JgsDynamicProperties.ClassName)
        {
            return JgsDynamicProperties.Format(instance); // addprop's metaproperty (ADR 0414)
        }

        if (instance.Class.IsHandle && instance.Deleted)
        {
            return "  handle to deleted " + ShortClassName(instance.Class.Name) + "\n"; // R2025b's line (probe_116b)
        }

        // A member of an enumeration shows its class and its name (stage K9, measured).
        if (instance.EnumerationName is { } member)
        {
            return ShortClassName(instance.Class.Name) + " enumeration\n\n    " + member + "\n";
        }

        // The class without its package, as R2025b heads the display (compiler.build.Results shows
        // "Results with properties:", stage K6's fixture).
        var sb = new StringBuilder(ShortClassName(instance.Class.Name));
        sb.Append(" with properties:");

        // A custom component shows its class's own properties and its Position, then offers the
        // rest, as R2025b's display does (U10, probe u10_more).
        bool component = instance.Class.IsComponentContainer;
        foreach (ClassProperty property in instance.Class.ListedProperties)
        {
            if (component && property.Owner?.Name == JgsBuiltinClasses.ComponentContainer && property.Spec.Name != "Position")
            {
                continue;
            }

            // A property with a get method shows as that method's answer, a Dependent one included
            // (V6, #27, #28: R2025b's display runs every getter).
            if (instance.Class.DisplayValue(instance, property) is not { } held)
            {
                continue;
            }

            // An object inside an object is shown as MATLAB shows it, [1x1 Class], rather than
            // unfolded: a handle whose property holds itself would otherwise unfold for ever (V6, #111).
            string shown = held.Type == JgsType.Object
                ? held.IsObjectArray
                    ? $"[{held.Rows}×{held.Cols} {held.ObjectClass.Name}]" // an array of objects inside one (open item 116)
                    : $"[1×1 {held.AsObject.Class.Name}]"
                : held.Type == JgsType.String ? "'" + Truncate(held.AsString) + "'" // a char row, as R2025b shows one
                : held.IsStringArray && held.ArrayLength == 1 // a string scalar in its quotes (open item 173: secretID's Name: "x")
                    ? JgsBuiltins.IsMissingText(held.ElementAt(0).AsString) ? "<missing>" : "\"" + Truncate(held.ElementAt(0).AsString) + "\""
                : held.AsExternalOrNull() is OnOffSwitchStateValue { States.Length: 1 } state ? (state.AllOn ? "on" : "off") // k8_build: DebugBuild: off
                : Summary(held) ?? Truncate(held.Display());
            sb.Append("\n    ").Append(property.Spec.Name).Append(": ").Append(shown);
        }

        // The properties addprop gave a dynamicprops object, after the class's own (ADR 0414).
        if (JgsDynamicProperties.AnyInstanceProperties && !instance.Deleted)
        {
            foreach ((string name, JgsValue added) in JgsDynamicProperties.InstanceListedValues(Object(instance), 0, 0))
            {
                sb.Append("\n    ").Append(name).Append(": ")
                    .Append(added.Type == JgsType.String ? "'" + Truncate(added.AsString) + "'" : Summary(added) ?? Truncate(added.Display()));
            }
        }

        if (component)
        {
            sb.Append("\n\n  Show all properties");
        }

        // codeIssues shows its Issues table under the properties (App Designer window plan W10, measured).
        if (instance.Class.Name == JgsBuiltinClasses.CodeIssues)
        {
            sb.Append(JgsBuiltins.CodeIssuesFooter(instance));
        }

        // R2025b's options for a library add the class map as a group of its own (k8_build: main.options).
        if (instance.Class.Name == JgsBuiltinClasses.DotNetOptions)
        {
            sb.Append("\n\n   Class Map Information");
            foreach ((string cls, IReadOnlyList<string> files) in JgsBuiltins.ClassMapEntries(instance.Fields["ClassMap"]))
            {
                sb.Append("\n    ").Append(cls).Append(": ")
                    .Append(files.Count == 1 ? "{'" + Truncate(files[0]) + "'}" : "{" + files.Count + "×1 cell}");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// How R2025b's object display sums up a cell, a struct or a table held by a property (stage
    /// K6's fixture: <c>{}</c>, <c>{'autodetect'}</c>, <c>{2×1 cell}</c>, <c>[0×0 struct]</c>,
    /// <c>[1×2 table]</c>); null for anything shown as itself.
    /// </summary>
    private static string? Summary(JgsValue held)
    {
        int[] dims = held.Type is JgsType.Cell or JgsType.Struct or JgsType.Table ? JgsBuiltins.SizeDims(held) : [];
        string size = string.Join("×", dims);
        if (JgsBuiltins.IsKeyedCollection(held) && held.ClassName == JgsBuiltins.MapClassName)
        {
            return "[" + held.AsStruct["keys"].AsCell.Length + "×1 containers.Map]"; // a map's size is its count by 1 (k8_build)
        }

        // A string array of several elements is its size and class (codeIssues' Files: [10×1 string]; W10).
        if (held.Type == JgsType.Array && held.IsStringArray && held.ArrayLength != 1)
        {
            return "[" + held.Rows + "×" + held.Cols + " string]";
        }

        return held.Type switch
        {
            JgsType.Cell when dims is [0, 0] => "{}",
            JgsType.Cell when dims is [1, 1] && held.AsCell[0] is { Type: JgsType.String } only && !only.IsCharMatrix => "{'" + Truncate(only.AsString) + "'}",
            JgsType.Cell => "{" + size + " cell}",
            JgsType.Struct => "[" + size + " struct]",
            JgsType.Table => "[" + size + " table]",
            _ => null,
        };
    }

    /// <summary>
    /// One line of a property's value. R2025b shows the whole text (k14_production_server_archive's
    /// display row: a 1-by-1 cell holding an 85-character path, whole), so nothing is cut here.
    /// </summary>
    private static string Truncate(string text) => text.ReplaceLineEndings(" ");

    /// <summary>Formats a sparse matrix the way MATLAB does: one <c>(r,c)  v</c> line per nonzero.</summary>
    private static string FormatSparse(JGraph.Numerics.Sparse.CscMatrix matrix, string className)
    {
        var sb = new StringBuilder();
        sb.Append(matrix.Rows).Append('x').Append(matrix.Cols)
          .Append(" sparse ").Append(className).Append(", ").Append(matrix.NonZeroCount).Append(" nonzeros");
        int shown = 0;
        for (int c = 0; c < matrix.Cols && shown < DisplayMaxElements; c++)
        {
            for (int i = matrix.ColumnStarts[c]; i < matrix.ColumnStarts[c + 1] && shown < DisplayMaxElements; i++)
            {
                sb.Append("\n   (").Append(matrix.RowIndices[i] + 1).Append(',').Append(c + 1)
                  .Append(")  ").Append(FormatNumber(matrix.Values[i]));
                shown++;
            }
        }

        if (shown < matrix.NonZeroCount)
        {
            sb.Append("\n   ... (").Append(matrix.NonZeroCount - shown).Append(" more)");
        }

        return sb.ToString();
    }

    /// <summary>
    /// A complex sparse matrix as a real one is shown, its kind named and every stored value complex
    /// (<c>1+2i</c>, <c>3+0i</c>), as R2025b names a <c>sparse complex double</c> matrix and writes
    /// <c>3.0000 + 0.0000i</c> (open item 298, ADR 0364).
    /// </summary>
    private static string FormatComplexSparse(JgsComplexSparse matrix)
    {
        var sb = new StringBuilder();
        sb.Append(matrix.Rows).Append('x').Append(matrix.Cols)
          .Append(" sparse complex double, ").Append(matrix.NonZeroCount).Append(" nonzeros");
        int shown = 0;
        foreach ((int r, int c, Complex v) in matrix.Entries())
        {
            if (shown == DisplayMaxElements)
            {
                break;
            }

            sb.Append("\n   (").Append(r + 1).Append(',').Append(c + 1).Append(")  ").Append(FormatComplexAlways(v));
            shown++;
        }

        if (shown < matrix.NonZeroCount)
        {
            sb.Append("\n   ... (").Append(matrix.NonZeroCount - shown).Append(" more)");
        }

        return sb.ToString();
    }

    /// <summary>Formats a cell array as MATLAB writes one: <c>{1, 'two'}</c>, capped like an array.</summary>
    private static string FormatCell(JgsValue[] elements)
    {
        var sb = new StringBuilder("{");
        int shown = Math.Min(elements.Length, DisplayMaxElements);
        for (int i = 0; i < shown; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(elements[i].Type == JgsType.String ? $"'{elements[i].AsString}'" : NestedDisplay(elements[i], inCell: true));
        }

        if (shown < elements.Length)
        {
            sb.Append(", … (").Append(elements.Length).Append(" elements)");
        }

        return sb.Append('}').ToString();
    }

    /// <summary>
    /// A scalar struct writes its fields; anything else writes its size and field names, the way
    /// MATLAB does — dumping every element of a thousand-region <c>regionprops</c> result is not a
    /// display, it is a wall.
    /// </summary>
    private static string FormatStructValue(JgsValue value)
    {
        JgsStructArray payload = value.AsStructArray;
        if (payload.Length == 1)
        {
            return FormatStruct(payload.Elements[0]);
        }

        string size = string.Join('x', value.Dims);
        string[] fields = payload.FieldNames;
        return fields.Length == 0
            ? $"{size} struct array with no fields"
            : $"{size} struct array with fields: {string.Join(", ", fields)}";
    }

    private static string FormatStruct(Dictionary<string, JgsValue> fields)
    {
        var sb = new StringBuilder("struct(");
        bool first = true;
        foreach ((string name, JgsValue value) in fields)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            first = false;
            sb.Append(name).Append(": ").Append(NestedDisplay(value));
        }

        return sb.Append(')').ToString();
    }

    /// <summary>A constant-size label like <c>image[480x640x3]</c> — never dumps pixels.</summary>
    private static string FormatImage(ImageBuffer image) => image.Channels == 1
        ? $"image[{image.Height}x{image.Width}]"
        : $"image[{image.Height}x{image.Width}x{image.Channels}]";

    /// <summary>
    /// One number as display text. The three values that have a name rather than digits are spelled
    /// the way MATLAB spells them — <c>Inf</c>, <c>-Inf</c>, <c>NaN</c> — and everything else is laid
    /// out by whichever precision <c>format</c> has selected.
    /// </summary>
    /// <remarks>
    /// <para>
    /// .NET calls the first two "Infinity" and "-Infinity", and every one of the precision modes would
    /// have handed that spelling straight through, because a custom numeric format string answers the
    /// culture's symbol for a non-finite double rather than laying out digits. So <c>x = Inf</c>
    /// echoed <c>x = Infinity</c> while <c>sprintf</c> and <c>num2str</c> in the same session wrote
    /// <c>Inf</c> — one program with two spellings for one value. This is the single funnel every
    /// display reaches, so naming them here covers the echo, <c>disp</c>, an array, a cell, a struct
    /// field, a sparse entry and both halves of a complex number at once.
    /// </para>
    /// <para>
    /// It belongs here and not one level down in <see cref="JgsNumberFormat.Format"/>, even though
    /// that is where the precision modes live, because <c>writematrix</c> and <c>writecell</c> share
    /// that helper to write a CSV — and this program's own <c>readmatrix</c> parses ".NET"'s
    /// "Infinity" and not "Inf", so naming them there would write a file JGraph could no longer read
    /// back. That the file also disagrees with MATLAB, which writes and reads <c>Inf</c>, is a
    /// separate defect on the reader and is not this one's to fix.
    /// </para>
    /// </remarks>
    private static string FormatNumber(double value) =>
        double.IsNaN(value) ? "NaN"
        : double.IsPositiveInfinity(value) ? "Inf"
        : double.IsNegativeInfinity(value) ? "-Inf"
        : JgsNumberFormat.Format(value);

    /// <summary>Formats like MATLAB: <c>1.2i</c> when purely imaginary, else <c>0.5+1.2i</c> / <c>0.5-1.2i</c>.</summary>
    private static string FormatComplex(Complex value)
    {
        string imaginary = FormatNumber(Math.Abs(value.Imaginary)) + "i";
        if (value.Real == 0)
        {
            return value.Imaginary < 0 ? "-" + imaginary : imaginary;
        }

        return FormatNumber(value.Real) + (value.Imaginary < 0 ? "-" : "+") + imaginary;
    }

    /// <summary>Small arrays format in full; above the cap, a short prefix and the element count.</summary>
    private const int DisplayMaxElements = 1000;
    private const int DisplayPrefixElements = 10;

    /// <summary>
    /// Formats an array (packed or boxed) with bounded work: a million-sample signal displays as its
    /// first few elements plus a count, never a megabyte string that gets truncated downstream.
    /// </summary>
    private static string FormatArray(JgsValue array)
    {
        int count = array.ArrayLength;

        // complex(1, 0) is one value, shown as a complex scalar is (open item 298, ADR 0364).
        bool zeroImaginary = ShowsZeroImaginary(array);
        if (count == 1 && !array.IsNd && zeroImaginary)
        {
            return ElementDisplay(array, 0, zeroImaginary);
        }

        if (array.IsShaped)
        {
            return FormatMatrix(array);
        }

        int shown = count <= DisplayMaxElements ? count : DisplayPrefixElements;
        var sb = new StringBuilder("[");
        for (int i = 0; i < shown; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(ElementDisplay(array, i, zeroImaginary));
        }

        return shown < count
            ? sb.Append(", …] (").Append(count).Append(" elements)").ToString()
            : sb.Append(']').ToString();
    }

    /// <summary>
    /// A matrix prints the way it was written — rows separated by semicolons — because a column-major
    /// element run would be unreadable for the one value whose whole point is its layout.
    /// </summary>
    /// <summary>
    /// Formats a string array (M63). A string <em>scalar</em> formats as its bare text, which is what
    /// keeps <c>disp</c>, <c>sprintf</c>, and every builtin that reaches for <see cref="Display"/> as
    /// its last resort working the moment <c>"..."</c> stops being a char. Anything larger shows its
    /// elements quoted, because the quotes are the only thing on the page that says string rather
    /// than cell.
    /// </summary>
    /// <summary>
    /// Formats a char matrix (M105) as its rows rather than as the code points underneath — which is
    /// the whole reason the tag exists on the display path at all. The layout is the one every other
    /// matrix here uses, rows separated by semicolons, because this display is JGraph's own and not
    /// MATLAB's block form.
    /// </summary>
    private static string FormatCharMatrix(JgsValue array) =>
        string.Concat("[", string.Join("; ", array.CharMatrixRows()), "]");

    private static string FormatStringArray(JgsValue array)
    {
        int count = array.ArrayLength;
        if (count == 1)
        {
            return array.ElementAt(0).Display();
        }

        int shown = count <= DisplayMaxElements ? count : DisplayPrefixElements;
        var sb = new StringBuilder("[");
        for (int i = 0; i < shown; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append('"').Append(array.ElementAt(i).Display()).Append('"');
        }

        if (shown < count)
        {
            sb.Append(", ... (").Append(count - shown).Append(" more)");
        }

        return sb.Append(']').ToString();
    }

    /// <summary>
    /// Formats a datetime or a duration (M64) through its own <see cref="JgsTimeTag.Format"/>. A
    /// scalar formats bare, for the same reason a string scalar does: everything that falls back on
    /// <see cref="Display"/> — <c>disp</c>, <c>sprintf</c>'s <c>%s</c>, a title — wants the text and
    /// not a one-element list containing it.
    /// </summary>
    private static string FormatTime(JgsValue value)
    {
        JgsTimeTag tag = value._time!;

        // A calendarDuration keeps three numbers per element in a struct array rather than one
        // millisecond count, so its length and its elements are read from there (M82).
        bool calendar = tag.Kind == JgsTimeKind.CalendarDuration;
        int count = calendar ? value.AsStructArray.Length : value.ArrayLength;
        string One(int index) => calendar
            ? JgsBuiltins.TimeText(value, index)
            : JgsTime.Format(value.ElementAt(index).AsNumber, tag);

        if (count == 1)
        {
            return One(0);
        }

        if (count == 0)
        {
            return "[]";
        }

        int shown = count <= DisplayMaxElements ? count : DisplayPrefixElements;
        var sb = new StringBuilder("[");
        for (int i = 0; i < shown; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(One(i));
        }

        if (shown < count)
        {
            sb.Append(", ... (").Append(count - shown).Append(" more)");
        }

        return sb.Append(']').ToString();
    }

    private static string FormatMatrix(JgsValue matrix)
    {
        int rows = matrix.Rows;
        int cols = matrix.Cols;
        if ((long)rows * cols > DisplayMaxElements)
        {
            return $"[{rows}x{cols} matrix]";
        }

        bool zeroImaginary = ShowsZeroImaginary(matrix);
        var sb = new StringBuilder("[");
        for (int r = 0; r < rows; r++)
        {
            if (r > 0)
            {
                sb.Append("; ");
            }

            for (int c = 0; c < cols; c++)
            {
                if (c > 0)
                {
                    sb.Append(", ");
                }

                sb.Append(ElementDisplay(matrix, (c * rows) + r, zeroImaginary));
            }
        }

        return sb.Append(']').ToString();
    }

    /// <summary>
    /// One element as the array shows it. An array that keeps its complex flag with no imaginary
    /// part shows every element complex, <c>1+0i</c>, as R2025b shows <c>complex(1, 0)</c> as
    /// <c>1.0000 + 0.0000i</c> (open item 298, ADR 0364); an element read out of it is real.
    /// </summary>
    private static string ElementDisplay(JgsValue array, int index, bool zeroImaginary) =>
        zeroImaginary && array._reference is JgsPackedComplex planes
            ? FormatComplexAlways(new Complex(planes.Re.AsSpan()[index], planes.Im.AsSpan()[index]))
            : array.ElementAt(index).Display();

    /// <summary>Whether an array keeps its complex flag with every imaginary part zero.</summary>
    private static bool ShowsZeroImaginary(JgsValue array) =>
        array._reference is JgsPackedComplex { PreserveComplex: true } planes && !planes.Im.AsSpan().ContainsAnyExcept(0.0);

    /// <summary><see cref="FormatComplex"/>, with a zero imaginary part written out (<c>1+0i</c>).</summary>
    private static string FormatComplexAlways(Complex value) =>
        value.Imaginary == 0 ? FormatNumber(value.Real) + "+0i" : FormatComplex(value);
}
