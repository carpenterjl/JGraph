using System.Linq;
using System.Runtime.CompilerServices;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The string-array type (M63): the handful of names for which the difference between a string and a
/// char row <em>is</em> the answer, and the one pass that tells the other ~2,500 builtins they may
/// keep believing every piece of text is a char row.
/// </summary>
/// <remarks>
/// A string array is a <see cref="JgsType.Array"/> of <see cref="JgsType.String"/> elements carrying
/// <see cref="JgsValue.IsStringArray"/>. There is no new <c>JgsType</c> member, because the
/// representation was already there: <c>["a", "b"]</c> has built an array of strings since the MATLAB
/// dialect landed, and shape, indexing, growth, deletion, reshape, transpose, <c>end</c> and logical
/// masks all already worked on it. A new member would have had to reimplement every one of them.
/// </remarks>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// The builtins that must see a string scalar as the string it is, rather than the char row it
    /// stands for. Everything not on this list is handed the char, which is what let the milestone
    /// flip the meaning of <c>"..."</c> without touching the rest of the surface.
    /// </summary>
    /// <remarks>
    /// Most of these need no code of their own — <c>numel</c>, <c>size</c>, <c>isscalar</c> and the
    /// rest already answer correctly once they can see the 1-by-1 array, because that is genuinely
    /// what a string scalar is. They are on the list to stop the demotion, not to be special-cased.
    /// </remarks>
    internal static readonly HashSet<string> StringAwareBuiltins = new(StringComparer.Ordinal)
    {
        // What kind of thing is this? Demoted, every one of these would answer for the char row.
        "class", "isa", "isstring", "ischar", "isstr",

        // How big is it? A string scalar is one element; the char row it stands for is several, and
        // that is the single question on which the two representations genuinely disagree.
        "numel", "length", "size", "ndims", "isempty", "isscalar", "isvector", "isrow", "iscolumn",
        "height", "width",

        // The one text operation that has to tell a missing string from the text of one.
        "ismissing",

        // repmat answers in whichever container it was handed, so the two representations part
        // company at the answer as well as at the question: repmat('a', 1, 3) is the 1-by-3 char
        // 'aaa', where repmat("a", 1, 3) is three separate strings. Demoted, a string scalar took
        // the char road and came back as one longer piece of text.
        "repmat",

        // The class constructors read a string as the number it spells: double("5") is 5, where
        // the char row it would be demoted to is the code 53.
        "double", "single", "int8", "int16", "int32", "int64", "uint8", "uint16", "uint32", "uint64",

        // A field keeps the string it is given: struct('s', "text") and setfield(s, 'f', "text")
        // hold a string, where a demoted argument held the char row (open item 201, ADR 0351). Both
        // still take a field name written as a string.
        "struct", "setfield",

        // sprintf and fprintf refuse a string a numeric conversion meets, and read one under %f, %e
        // and %g as the number it spells (open item 306, ADR 0352); demoted, "5" was the code 53.
        "sprintf", "fprintf",

        // cell2struct reads a string array of names as the char matrix char makes of it, a missing
        // element refused (open item 317, ADR 0358).
        "cell2struct",

        // mustBeNonzeroLengthText refuses a missing string, which its char row would hide (open item 319).
        "mustBeNonzeroLengthText",
    };

    /// <summary>
    /// Whether <paramref name="value"/> is a string scalar — the 1-by-1 string array a double-quoted
    /// literal means.
    /// </summary>
    internal static bool IsStringScalar(JgsValue value) => value.IsStringArray && value.ArrayLength == 1;

    /// <summary>
    /// Whether <paramref name="value"/> reads as one piece of text: a char row or a string scalar.
    /// This is the question nearly every builtin is really asking when it tests for a string.
    /// </summary>
    internal static bool IsTextScalar(JgsValue value) =>
        value.Type == JgsType.String || IsStringScalar(value) || IsEmptyCharRow(value);

    /// <summary>
    /// Whether a value is the 1-by-0 char (<c>blanks(0)</c>, <c>x(1:0)</c>): a char row with no
    /// characters, held as a char matrix because <c>''</c> is the 0-by-0 one (open item 31).
    /// </summary>
    internal static bool IsEmptyCharRow(JgsValue value) =>
        value.IsCharMatrix && value.Rows == 1 && value.ArrayLength == 0 && value.Dims.Length <= 2;

    /// <summary>The text of a char row or a string scalar; anything else is a caller error.</summary>
    internal static string TextOf(JgsValue value) =>
        value.Type == JgsType.String ? value.AsString
        : IsEmptyCharRow(value) ? string.Empty
        : value.ElementAt(0).AsString;

    /// <summary>
    /// The elements of a value read as text, one entry per string: a char row is one, a string array
    /// is its elements, and a cell of char is its cells. Null when the value is none of those, so a
    /// caller can fall through to whatever it does for non-text.
    /// </summary>
    internal static string[]? TextElementsOf(JgsValue value)
    {
        if (value.Type == JgsType.String)
        {
            return [value.AsString];
        }

        if (value.IsStringArray)
        {
            return Array.ConvertAll(value.BoxedElements(), static e => e.AsString);
        }

        // A char matrix is its rows (M105), which is the same reading every other text container gets
        // here: one entry per element of the container, and a char matrix's elements are its rows.
        if (value.IsCharMatrix)
        {
            return value.CharMatrixRows();
        }

        if (value.Type == JgsType.Cell && Array.TrueForAll(value.AsCell, static e => e.Type == JgsType.String))
        {
            return Array.ConvertAll(value.AsCell, static e => e.AsString);
        }

        return null;
    }

    /// <summary>
    /// Registers the string-array surface and marks the string-aware names. Runs last, after every
    /// other define: three of the names below are re-declared by later registrars, and the mark has
    /// to land on whichever wrapper ends up holding the name.
    /// </summary>
    internal static void RegisterStringArrayBuiltins(JgsEnvironment env)
    {
        // strings(n) / strings(r, c): an array of empty strings, the way zeros(n) is one of zeros.
        env.Builtins.Register("strings", JgsValue.Function(new BuiltinFunction("strings", (args, line, col) =>
        {
            // strings(0, 0, 0), strings(2, 3, 0) and strings([0 0 0]): any number of sizes, or one size vector, as
            // zeros takes them (open item 373, ADR 0410; probe p11b5 cs10 to cs12).
            if (args.Count > 2 || (args.Count == 1 && args[0].Type == JgsType.Array && !args[0].IsStringArray && args[0].ArrayLength > 1))
            {
                int[] size = args.Count == 1
                    ? [.. args[0].BoxedElements().Select(e => (int)Math.Max(0, e.AsNumber))]
                    : [.. Enumerable.Range(0, args.Count).Select(i => Math.Max(0, Count("strings", args, i, line, col)))];
                int count = size.Aggregate(1, static (a, b) => a * b);
                var texts = new JgsValue[count];
                Array.Fill(texts, JgsValue.Str(string.Empty));
                JgsValue made = JgsValue.StringArray(texts);
                made.ReshapeDims(size);
                return made;
            }

            ArityRange("strings", args, 0, 2, line, col);
            int rows = args.Count == 0 ? 1 : Count("strings", args, 0, line, col);
            int cols = args.Count switch
            {
                0 => 1,
                1 => rows, // strings(n) is n-by-n, exactly as zeros(n) is
                _ => Count("strings", args, 1, line, col),
            };

            if (rows < 0 || cols < 0)
            {
                throw new JgsRuntimeException(line, col, "strings needs non-negative sizes.");
            }

            var empty = new JgsValue[rows * cols];
            Array.Fill(empty, JgsValue.Str(string.Empty));
            return JgsValue.StringArray(empty, rows, cols);
        })));
    }

    /// <summary>
    /// MATLAB's char matrix over several strings: as many rows as strings, as many columns as the
    /// longest, short rows padded with spaces. It is the reason <c>char</c> of a string array is
    /// rarely what a script wants and <c>cellstr</c> usually is.
    /// </summary>
    private static JgsValue PadIntoCharMatrix(string[] texts) => JgsValue.CharMatrix(texts);

    /// <summary>
    /// An empty char of a given shape (open item 31): the 1-by-0 char a char row's empty pick is, or
    /// the 0-by-n one <c>char(zeros(0, n))</c> is. 0-by-0 is <c>''</c>.
    /// </summary>
    internal static JgsValue EmptyChar(int rows, int cols)
    {
        if (rows == 0 && cols == 0)
        {
            return JgsValue.Str(string.Empty);
        }

        if (rows == 1 && cols == 0)
        {
            return JgsValue.CharMatrix([string.Empty]);
        }

        JgsValue empty = JgsMatrix.FromColumnMajor([], rows, cols);
        empty.Reshape(rows, cols);
        return empty.MarkCharMatrix();
    }

    /// <summary>
    /// Gives a value read out of a char matrix its character back (M105). One element is a one-character
    /// char row, a single row is the char row it spells, and anything taller stays a char matrix —
    /// which is exactly MATLAB's own reading, where <c>A(2, :)</c> is a 1-by-n char and <c>A(:, 2)</c>
    /// is an n-by-1 one.
    /// </summary>
    /// <remarks>
    /// Collapsing a one-row result to <see cref="JgsType.String"/> is what keeps the rest of the text
    /// surface working unchanged: <c>A(2, :)</c> comes back as the same char row a literal would have
    /// been, so every builtin that has always taken one goes on taking it.
    /// </remarks>
    internal static JgsValue WrapCharMatrix(JgsValue picked)
    {
        if (picked.Type == JgsType.Number)
        {
            return JgsValue.Str(((char)(int)picked.AsNumber).ToString());
        }

        if (picked.Type != JgsType.Array)
        {
            return picked;
        }

        // Only a genuinely 2-D single row collapses: a 1-by-n-by-m char keeps its dimensions, and
        // reading Rows alone would have flattened it into a char row.
        if (picked.Rows == 1 && picked.Dims.Length <= 2)
        {
            // An empty row is the 1-by-0 char, which '' (0-by-0) is not (open item 31, measured).
            if (picked.ArrayLength == 0)
            {
                return JgsValue.CharMatrix([string.Empty]);
            }

            var row = new char[picked.ArrayLength];
            for (int i = 0; i < row.Length; i++)
            {
                row[i] = (char)(int)picked.ElementAt(i).AsNumber;
            }

            return JgsValue.Str(new string(row));
        }

        return picked.MarkCharMatrix();
    }

    /// <summary>
    /// The builtins that rearrange a value without changing what its elements are — so a char matrix
    /// going in means a char matrix coming out, exactly as it does in MATLAB.
    /// </summary>
    /// <remarks>
    /// Every one of these already answered the right <em>shape</em> once a char matrix became a real
    /// 2-D array (M105); what each dropped was only the tag, because each mints a fresh wrapper from
    /// the code points. Retrofitting them by name here is the same move M63 made for the
    /// text-kind-preserving verbs, and for the same reason: fifteen call sites across five files
    /// would each have had to remember, and the sixteenth would not have.
    /// </remarks>
    private static readonly string[] CharPreservingBuiltins =
    [
        "sortrows", "fliplr", "flipud", "flip", "flipdim", "rot90", "circshift", "repmat",
        "horzcat", "vertcat", "cat", "sort", "unique", "permute", "ipermute", "squeeze",
        "shiftdim", "triu", "tril", "transpose", "ctranspose",
    ];

    /// <summary>Whether any argument is a char matrix.</summary>
    /// <remarks>
    /// Any argument, and not just the first: <c>cat</c> takes the dimension in front of the values,
    /// so asking <c>args[0]</c> alone would have missed <c>cat(1, A, A)</c>.
    /// </remarks>
    private static bool AnyCharMatrix(IReadOnlyList<JgsValue> args)
    {
        foreach (JgsValue arg in args)
        {
            if (arg.IsCharMatrix)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Wraps <see cref="CharPreservingBuiltins"/> so a char matrix argument produces a char answer.
    /// </summary>
    /// <remarks>
    /// Only the first output is re-tagged: <c>sort</c> and <c>unique</c> answer positions in their
    /// second and third, and those are numbers however char the first one is.
    /// </remarks>
    private static void KeepCharMatrixKind(JgsEnvironment env)
    {
        foreach (string name in CharPreservingBuiltins)
        {
            if (!env.TryGet(name, out JgsValue declared)
                || declared.Type != JgsType.Function
                || declared.AsCallable is not BuiltinFunction inner)
            {
                continue;
            }

            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, (args, line, col) =>
            {
                bool wasChar = AnyCharMatrix(args);
                JgsValue answer = inner.Call(args, line, col);
                return wasChar ? WrapCharMatrix(answer) : answer;
            })
            {
                // Every one of the inner builtin's flags is carried, not just the two that looked
                // relevant: a wrapper that forgets one silently changes how the name is called rather
                // than what it answers, which is the hardest kind of regression to see.
                KeepsStringArguments = inner.KeepsStringArguments,
                BindsAnsAsStatement = inner.BindsAnsAsStatement,
                AutoCallsBare = inner.AutoCallsBare,
                KnowsWhenDiscarded = inner.KnowsWhenDiscarded,
                MultiOutput = inner.MultiOutput is null ? null : (args, wanted, line, col) =>
                {
                    bool wasChar = AnyCharMatrix(args);
                    JgsValue[] outputs = inner.MultiOutput(args, wanted, line, col);
                    if (wasChar && outputs.Length > 0)
                    {
                        outputs[0] = WrapCharMatrix(outputs[0]);
                    }

                    return outputs;
                },
            }));
        }
    }

    // --- Operators ---------------------------------------------------------------------------------

    /// <summary>
    /// Whether <c>+</c> on this pair means string concatenation. MATLAB's rule is the string's, not
    /// the char's: <c>"a" + "b"</c> is <c>"ab"</c> while <c>'a' + 'b'</c> is 195, and the difference
    /// is exactly which of the two was written.
    /// </summary>
    internal static bool ConcatenatesWithPlus(JgsValue left, JgsValue right) =>
        left.IsStringArray || right.IsStringArray;

    /// <summary>
    /// <c>"a" + x</c> elementwise, with a scalar on either side expanding over the other — MATLAB's
    /// implicit expansion, restricted to the one shape combination string concatenation can meet.
    /// </summary>
    internal static JgsValue ConcatenateStrings(JgsValue left, JgsValue right, int line, int col) =>
        new StringConcatChain(left, right, line, col).Build();

    /// <summary>
    /// A chain of string <c>+</c> built once (ADR 0156, stage 09b): <c>"R" + string(ids') + "-" + sv</c>
    /// makes each answer string a single time where three pairs made two intermediate string arrays
    /// and every string in them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything the pairs did that anything can see is still done, at the same point: the
    /// interpreter hands each operand over as soon as it has evaluated it, and
    /// <see cref="Append"/> converts it and checks its shape against the answer so far then and
    /// there, so a pair that does not fit throws its own error, at its own node, before the next
    /// operand is evaluated. What is no longer done is building the intermediate answers, which
    /// nothing could hold: they were temporaries of one expression.
    /// </para>
    /// <para>
    /// The running shape is the intermediate answer's shape, and indexing each operand by implicit
    /// expansion from the final element is indexing it from the intermediate element that element
    /// was built from, because an operand with more than one row has as many rows as every answer
    /// after it. A missing operand makes the element missing, and so does an intermediate text that
    /// spells the missing sentinel, which the next pair read back as the missing string.
    /// </para>
    /// </remarks>
    internal sealed class StringConcatChain
    {
        private static long _fusedBuilds;

        private readonly List<(string?[] Texts, int Rows, int Cols)> _sides = new(4);
        private int _rows;
        private int _cols;

        public StringConcatChain(JgsValue left, JgsValue right, int line, int col)
        {
            (string?[] Texts, int Rows, int Cols) a = ConcatSide(left, line, col);
            (string?[] Texts, int Rows, int Cols) b = ConcatSide(right, line, col);

            // Implicit expansion over both dimensions: ["a" "b"] + ["1"; "2"] is 2-by-2 (measured).
            _rows = Expand("+", a.Rows, b.Rows, line, col);
            _cols = Expand("+", a.Cols, b.Cols, line, col);
            _sides.Add(a);
            _sides.Add(b);
        }

        /// <summary>Whether the interpreter folds a chain of <c>+</c> at all; a test lever, on by default.</summary>
        internal static bool Enabled { get; set; } = true;

        /// <summary>How many answers of three or more operands have been built at once (tests read it).</summary>
        internal static long FusedBuilds => Interlocked.Read(ref _fusedBuilds);

        /// <summary>
        /// The next operand of the chain: converted and shape-checked now, exactly as the pair
        /// joining it to the answer so far would have been. Converting the answer so far could not
        /// throw — it is a string array — so the operand's conversion and the two expansions are
        /// all of that pair's checks, in their order.
        /// </summary>
        public void Append(JgsValue right, int line, int col)
        {
            (string?[] Texts, int Rows, int Cols) b = ConcatSide(right, line, col);
            _rows = Expand("+", _rows, b.Rows, line, col);
            _cols = Expand("+", _cols, b.Cols, line, col);
            _sides.Add(b);
        }

        /// <summary>The answer: every element built once from its operands' texts.</summary>
        public JgsValue Build()
        {
            int rows = _rows;
            int cols = _cols;
            var joined = new JgsValue[rows * cols];
            // Every element is built from its own operands' texts, so the elements take a block per
            // thread (I7, ADR 0326); element i is row i % rows, column i / rows, as the loops had it.
            if (_sides.Count == 2)
            {
                (string?[] a, int aRows, int aCols) = _sides[0];
                (string?[] b, int bRows, int bCols) = _sides[1];
                JgsTextKernels.For(joined.Length, [MethodImpl(MethodImplOptions.AggressiveOptimization)] (start, length) =>
                {
                    for (int i = start; i < start + length; i++)
                    {
                        int r = i % rows;
                        int c = i / rows;
                        string? x = a[(aRows == 1 ? 0 : r) + ((aCols == 1 ? 0 : c) * aRows)];
                        string? y = b[(bRows == 1 ? 0 : r) + ((bCols == 1 ? 0 : c) * bRows)];

                        // A missing string joined to anything is missing (measured).
                        joined[i] = JgsValue.Str(x is null || y is null ? MissingSentinel : x + y);
                    }
                });

                return JgsValue.StringArray(joined, rows, cols);
            }

            int count = _sides.Count;
            var texts = new string?[count][];
            var sideRows = new int[count];
            var sideCols = new int[count];
            for (int s = 0; s < count; s++)
            {
                (texts[s], sideRows[s], sideCols[s]) = _sides[s];
            }

            JgsTextKernels.For(joined.Length, [MethodImpl(MethodImplOptions.AggressiveOptimization)] (start, span) =>
            {
                char[] scratch = new char[64];
                for (int i = start; i < start + span; i++)
                {
                    int r = i % rows;
                    int c = i / rows;
                    int length = 0;
                    bool missing = false;
                    for (int s = 0; s < count; s++)
                    {
                        string? piece = texts[s][(sideRows[s] == 1 ? 0 : r) + ((sideCols[s] == 1 ? 0 : c) * sideRows[s])];
                        if (piece is null)
                        {
                            missing = true;
                            break;
                        }

                        if (length + piece.Length > scratch.Length)
                        {
                            Array.Resize(ref scratch, Math.Max(scratch.Length * 2, length + piece.Length));
                        }

                        piece.CopyTo(0, scratch, length, piece.Length);
                        length += piece.Length;

                        // The pairs stored each intermediate answer as its text and read it back as the
                        // next pair's left side, where a text spelling the sentinel is the missing
                        // string: "<miss" + "ing>" + "x" was missing, so it still is.
                        if (s > 0 && s < count - 1 && length == MissingSentinel.Length
                            && scratch.AsSpan(0, length).SequenceEqual(MissingSentinel))
                        {
                            missing = true;
                            break;
                        }
                    }

                    joined[i] = JgsValue.Str(missing ? MissingSentinel : new string(scratch, 0, length));
                }
            });

            Interlocked.Increment(ref _fusedBuilds);
            return JgsValue.StringArray(joined, rows, cols);
        }
    }

    /// <summary>
    /// One side of a string <c>+</c>: its texts (null for a missing string) and its shape. A number
    /// is written as <c>string</c> writes it, so "abc" + pi is "abc3.1416"; a cell contributes the
    /// text of each element.
    /// </summary>
    private static (string?[] Texts, int Rows, int Cols) ConcatSide(JgsValue value, int line, int col)
    {
        if (value.IsStringArray)
        {
            JgsValue[] elements = value.BoxedElements();
            var texts = new string?[elements.Length];
            JgsTextKernels.For(texts.Length, [MethodImpl(MethodImplOptions.AggressiveOptimization)] (start, length) =>
            {
                for (int i = start; i < start + length; i++)
                {
                    string text = elements[i].AsString;
                    texts[i] = IsMissingText(text) ? null : text;
                }
            });

            return (texts, value.Rows, value.Cols);
        }

        if (value.Type == JgsType.String)
        {
            return ([IsMissingText(value.AsString) ? null : value.AsString], 1, 1);
        }

        if (value.IsCharMatrix)
        {
            // Each row of a char matrix is one string: "abc" + ['ab'; 'cd'] is 2-by-1 (measured).
            string[] rows = value.CharMatrixRows();
            return (rows, rows.Length, 1);
        }

        if (value.Type == JgsType.Cell)
        {
            // Each cell must hold one string's worth: "abc" + {1; 2} is two strings, "abc" + {[1 2]}
            // is refused (measured).
            JgsValue[] cells = value.AsCell;
            var texts = new string?[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                JgsValue cell = cells[i];
                bool scalar = cell.Type is JgsType.String or JgsType.Number or JgsType.Bool or JgsType.Complex
                    || (cell.IsStringArray && cell.ArrayLength == 1);
                if (!scalar)
                {
                    throw new JgsRuntimeException(line, col,
                        $"Conversion from cell failed. Element {i + 1} must be convertible to a string scalar.");
                }

                texts[i] = PieceText(cell, line, col);
            }

            return (texts, value.Rows, value.Cols);
        }

        if (value.Type == JgsType.Array)
        {
            // A real array's numbers are written at one precision, as string() writes them (open item 3).
            if (RealArrayTexts(value) is { } texts)
            {
                return (texts, value.Rows, value.Cols);
            }

            // One complex element makes every element complex: "abc" + [1+2i 3] ends in "3+0i" (measured).
            JgsValue[] elements = value.BoxedElements();
            return (HasComplexElements(value)
                    ? Array.ConvertAll(elements, static e => (string?)ComplexText(e))
                    : Array.ConvertAll(elements, e => PieceText(e, line, col)),
                value.Rows, value.Cols);
        }

        return ([PieceText(value, line, col)], 1, 1);
    }

    /// <summary>
    /// The text a single piece of a concatenation contributes: a number as string() writes it, a
    /// logical as true or false, NaN and the missing string as null. A struct or a function has no
    /// text to give and is refused in MATLAB's words.
    /// </summary>
    private static string? PieceText(JgsValue piece, int line, int col)
    {
        switch (piece.Type)
        {
            case JgsType.String:
                return IsMissingText(piece.AsString) ? null : piece.AsString;
            case JgsType.Number or JgsType.Complex:
            {
                string text = StringElementOf(piece).AsString;
                return IsMissingText(text) ? null : text;
            }

            case JgsType.Bool:
                return piece.AsBool ? "true" : "false";
            case JgsType.Array when piece.IsStringArray && piece.ArrayLength == 1:
                return IsMissingText(piece.ElementAt(0).AsString) ? null : piece.ElementAt(0).AsString;
            default:
                throw new JgsRuntimeException(line, col,
                    $"Conversion to string from {MatlabKindWord(piece)} is not possible.");
        }
    }

    private static string MatlabKindWord(JgsValue value) => value.Type switch
    {
        JgsType.Cell => "cell",
        JgsType.Struct => "struct",
        JgsType.Function => "function_handle",
        JgsType.Bool => "logical",
        _ => value.TypeName,
    };
}
