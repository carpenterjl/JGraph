// SPDX-License-Identifier: MIT
// Copyright (c) JGraph contributors

using System.Text;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// Indexed writes into text and cells: <c>s(k) = "c"</c> on a string array, <c>c(k) = 'x'</c> on a
/// char row, and <c>c(k) = {v}</c> on a cell. The three share one shape — read the subscripts, grow or
/// delete, write — and differ in what a right-hand side may be and what a grown slot is filled with.
/// </summary>
/// <remarks>
/// A string array stores one <see cref="JgsType.String"/> element per string. The plain array write
/// stored whatever it was handed, so <c>x(2) = "c"</c> — whose right-hand side is itself a 1-by-1
/// string array — put an array inside an array; the display hid it, <c>isequal</c> said false, and
/// <c>strlength</c> died on the cast (audit 6.1). The reconciliation below hands the array write a
/// plain element in every case MATLAB accepts, and MATLAB's own refusal otherwise.
///
/// The rules here were measured in MATLAB R2025b, not inferred: a number written into a string array
/// is spelled as <c>string</c> spells it and NaN is the missing string; a string written into a
/// double array is read as <c>str2double</c> reads it, and into an integer, single or logical array
/// is refused; a string written into a char row spreads its characters; a slot a string array grows
/// into is the missing string, a char row's is <c>char(0)</c>, and a cell's is <c>[]</c>.
/// </remarks>
internal sealed partial class Interpreter
{
    private const string CountMismatch =
        "Unable to perform assignment because the left and right sides have a different number of elements.";

    /// <summary>
    /// An empty number, logical or char that a write does not delete with (open item 366, ADR 0402): R2025b counts
    /// it before it converts it. A string, time, categorical, struct or cell empty keeps its own refusal.
    /// </summary>
    private static bool IsEmptyPlainWritten(JgsValue rhs) =>
        !rhs.IsStringArray && !rhs.IsTime && !rhs.IsCategorical
        && ((rhs.Type == JgsType.Array && rhs.ArrayLength == 0) || (rhs.Type == JgsType.String && rhs.AsString.Length == 0));

    /// <summary>The count mismatch of a text or cell write, with R2025b's identifier in MATLAB code (open item 366, ADR 0402).</summary>
    private static JgsRuntimeException TextCountMismatch(Node at) => JgsRunningDialect.ThreadIsMatlab
        ? new JgsRuntimeException(at.Line, at.Column, "MATLAB:matrix:singleSubscriptNumelMismatch", CountMismatch)
        : new JgsRuntimeException(at.Line, at.Column, CountMismatch);

    /// <summary>
    /// The value an <c>A(...) = rhs</c> write actually stores when either side is a string array: the
    /// element of a 1-by-1 string array rather than the array, a number spelled as text for a string
    /// array target, a text read as a number for a double target, and MATLAB's refusal for the
    /// pairs it does not convert. Anything else passes through unchanged.
    /// </summary>
    private JgsValue ReconcileWrittenValue(JgsValue target, JgsValue rhs, Node at)
    {
        // R2025b's empty sizes: char's empty of an empty string or time into a char matrix, one empty text of an
        // empty char row into a string or time (open item 373, ADR 0410).
        rhs = EmptyAsCharFor(target, rhs);
        rhs = EmptyCharAsText(target, rhs);

        // [] on the right is a deletion for every target; the write paths handle it themselves. An empty
        // time that is not a deletion is converted, and refused, as any time is (open item 366, ADR 0402).
        if (rhs.Type == JgsType.Array && rhs.ArrayLength == 0 && !rhs.IsStringArray
            && !(rhs.IsTime && !target.IsTime && Dialect.IsMatlab && !DeletionSyntaxAllows))
        {
            // A datetime takes no number, an empty one that does not delete included (probe p10b2 vr36).
            if (target.IsDatetime && Dialect.IsMatlab && !DeletionSyntaxAllows && IsPlainNumeric(rhs))
            {
                throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:datetime:InvalidNumericAssignment", NumericIntoDatetime);
            }

            return rhs;
        }

        // A non-empty time, calendar duration or categorical written into a string array is what string makes of it,
        // and a string array, time or categorical written into a char matrix is char's block of it (open item 381, ADR 0418).
        if (Dialect.IsMatlab && target.IsStringArray && IsTextConvertedWrite381(rhs))
        {
            rhs = ConvertedByBuiltin381("string", rhs, at);
        }
        else if (Dialect.IsMatlab && target.IsCharMatrix && !target.IsStringArray && (IsTextConvertedWrite381(rhs) || (rhs.IsStringArray && rhs.ArrayLength > 0)))
        {
            return IntoNumericArray(target, CharWritten381(rhs, at), at);
        }

        // A datetime or a duration takes text, its own kind, and (a duration) a count of days, in
        // milliseconds (V6, #128, #129; Interpreter.TimeWrites.cs).
        if (target.IsTime)
        {
            return IntoTimeArray(target, rhs, at);
        }

        if (target.IsStringArray)
        {
            return StringElementsFor(rhs, at);
        }

        if (!rhs.IsStringArray)
        {
            return Dialect.IsMatlab ? IntoNumericArray(target, rhs, at) : rhs;
        }

        // A string written into a char matrix is its characters (c(1, 2) = "x" is measured to work).
        if (target.IsCharMatrix)
        {
            string chars = string.Concat(Array.ConvertAll(rhs.BoxedElements(), static e => e.AsString));
            return chars.Length == 1
                ? JgsValue.Number(chars[0])
                : JgsValue.Array(Array.ConvertAll(chars.ToCharArray(), static ch => JgsValue.Number(ch)));
        }

        if (JgsBuiltins.IsLogicalValue(target))
        {
            throw NotConvertible("string", "logical", at);
        }

        if (target.NumericClass != JgsNumericClass.Double)
        {
            throw NotConvertible("string", target.NumericClass.MatlabName(), at);
        }

        // Into a double array a string is read as a number: n(2) = "5" stores 5, n(2) = "a" NaN
        // (measured). A missing string spells nothing and is NaN too.
        JgsValue[] numbers = Array.ConvertAll(rhs.BoxedElements(), static e =>
            JgsBuiltins.IsMissingText(e.AsString) ? JgsValue.Number(double.NaN) : JgsBuiltins.NumberSpelledBy(e.AsString));
        if (numbers.Length == 1)
        {
            return numbers[0];
        }

        JgsValue shaped = JgsValue.Array(numbers);
        shaped.Reshape(rhs.Rows, rhs.Cols);
        return shaped;
    }

    /// <summary>
    /// A char row written into a numeric or char array is its character codes (n(2) = '5' stores 53,
    /// measured), and a cell is refused in MATLAB's words. Everything else is stored as it is.
    /// </summary>
    private static JgsValue IntoNumericArray(JgsValue target, JgsValue rhs, Node at)
    {
        if (rhs.Type == JgsType.String)
        {
            string chars = rhs.AsString;
            return chars.Length == 1
                ? JgsValue.Number(chars[0])
                : JgsValue.Array(Array.ConvertAll(chars.ToCharArray(), static ch => JgsValue.Number(ch)));
        }

        if (rhs.Type == JgsType.Cell)
        {
            string kind = JgsBuiltins.IsLogicalValue(target) ? "logical"
                : target.IsCharMatrix ? "char"
                : target.NumericClass.MatlabName();
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:invalidConversion", $"Conversion to {kind} from cell is not possible."); // the identifier: open item 320
        }

        // A datetime or a duration has no place in a numeric array (V6; measured: x = []; x(2) = datetime(...)).
        if (rhs.IsTime)
        {
            string kind = JgsBuiltins.IsLogicalValue(target) ? "logical"
                : target.IsCharMatrix ? "char"
                : target.NumericClass.MatlabName();
            throw NotConvertible(JgsBuiltins.TimeClassName(rhs), kind, at);
        }

        // V6 (#157): a number written into a logical array is converted into it - nonzero is
        // true - and the array stays logical (measured; it became a double array of 0, 1 and
        // the number). NaN has no logical value, in R2025b's words.
        if (JgsBuiltins.IsLogicalValue(target) && !JgsBuiltins.IsLogicalValue(rhs)
            && rhs.Type is JgsType.Number or JgsType.Array && !rhs.IsStringArray && !rhs.IsTime)
        {
            return AsLogical(rhs, at);
        }

        return rhs;
    }

    /// <summary>A number or numeric array as the logical it converts to: nonzero is true.</summary>
    private static JgsValue AsLogical(JgsValue value, Node at)
    {
        static JgsValue One(JgsValue element, Node at) => element.Type switch
        {
            JgsType.Bool => element,
            JgsType.Number when double.IsNaN(element.AsNumber) =>
                throw new JgsRuntimeException(at.Line, at.Column, "NaN's cannot be converted to logicals."),
            JgsType.Number => JgsValue.Bool(element.AsNumber != 0),
            JgsType.Complex => throw new JgsRuntimeException(at.Line, at.Column,
                "Complex values cannot be converted to logicals."),
            _ => element,
        };

        if (value.Type != JgsType.Array)
        {
            return One(value, at);
        }

        var flags = new JgsValue[value.ArrayLength];
        for (int i = 0; i < flags.Length; i++)
        {
            flags[i] = One(value.ElementAt(i), at);
        }

        JgsValue converted = JgsValue.Array(flags);
        converted.ReshapeDims(value.Dims);
        return converted;
    }

    /// <summary>
    /// What a right-hand side contributes to a string array: one string element when it stands for one
    /// string, an array of string elements in its own shape otherwise.
    /// </summary>
    private static JgsValue StringElementsFor(JgsValue rhs, Node at)
    {
        if (rhs.IsStringArray)
        {
            return rhs.ArrayLength == 1 ? rhs.ElementAt(0) : rhs;
        }

        switch (rhs.Type)
        {
            case JgsType.String:
                return rhs; // a char row is one string, the missing sentinel included

            case JgsType.Number or JgsType.Bool or JgsType.Complex:
                return TextElementOf(rhs);

            case JgsType.Array when rhs.IsCharMatrix:
            {
                string[] rows = rhs.CharMatrixRows();
                return rows.Length == 1
                    ? JgsValue.Str(rows[0])
                    : JgsValue.StringArray(Array.ConvertAll(rows, JgsValue.Str), rows.Length, 1);
            }

            case JgsType.Array:
            {
                JgsValue[] texts = Array.ConvertAll(rhs.BoxedElements(), TextElementOf);
                return texts.Length == 1 ? texts[0] : JgsValue.StringArray(texts, rhs.Rows, rhs.Cols);
            }

            case JgsType.Cell:
            {
                JgsValue[] pieces = rhs.AsCell;
                var texts = new JgsValue[pieces.Length];
                for (int i = 0; i < pieces.Length; i++)
                {
                    JgsValue piece = pieces[i];
                    bool scalar = piece.Type is JgsType.String or JgsType.Number or JgsType.Bool or JgsType.Complex
                        || (piece.IsStringArray && piece.ArrayLength == 1);
                    if (!scalar)
                    {
                        throw new JgsRuntimeException(at.Line, at.Column,
                            $"Conversion from cell failed. Element {i + 1} must be convertible to a string scalar.");
                    }

                    texts[i] = piece.IsStringArray ? piece.ElementAt(0) : piece.Type == JgsType.String ? piece : TextElementOf(piece);
                }

                return texts.Length == 1 ? texts[0] : JgsValue.StringArray(texts, rhs.Rows, rhs.Cols);
            }

            default:
                throw NotConvertible(MatlabClassWord(rhs), "string", at);
        }
    }

    /// <summary>A number, logical or complex as a string array element: NaN is missing, true is "true".</summary>
    private static JgsValue TextElementOf(JgsValue value) => value.Type == JgsType.Bool
        ? JgsValue.Str(value.AsBool ? "true" : "false")
        : JgsBuiltins.StringElementOf(value);

    private static JgsRuntimeException NotConvertible(string from, string to, Node at, (string Id, string Message)? cause = null)
    {
        string message = $"Unable to perform assignment because value of type '{from}' is not convertible to '{to}'.";
        if (!JgsRunningDialect.ThreadIsMatlab)
        {
            return new(at.Line, at.Column, "MATLAB:UnableToConvert", message); // R2025b's identifier (open item 320)
        }

        // R2025b's refusal carries the conversion's own error as its cause (open item 381, ADR 0418; probe p12d7).
        (string causeId, string causeText) = cause ?? ConversionCause381(from, to);
        JgsValue thrown = JgsBuiltins.MakeException("MATLAB:UnableToConvert", message);
        thrown.WritableStruct()["cause"] = JgsValue.Cell([JgsBuiltins.MakeException(causeId, causeText)]);
        return new(at.Line, at.Column, "MATLAB:UnableToConvert", message) { Carried = thrown };
    }

    /// <summary>
    /// The cause of R2025b's <c>MATLAB:UnableToConvert</c>: a time or calendar duration into a double array is its
    /// class's <c>InvalidNumericConversion</c>, every other pair <c>MATLAB:invalidConversion</c> (probe p12d7).
    /// </summary>
    private static (string Id, string Message) ConversionCause381(string from, string to) => (from, to) switch
    {
        ("duration", "double") => ("MATLAB:duration:InvalidNumericConversion",
            "Undefined function 'double' for input arguments of type 'duration'. To convert from durations to numeric, use the SECONDS, MINUTES, HOURS, DAYS, or YEARS functions."),
        ("datetime", "double") => ("MATLAB:datetime:InvalidNumericConversion",
            "Undefined function 'double' for input arguments of type 'datetime'. To convert from datetimes to numeric, first subtract off a datetime origin, then convert to numeric using the SECONDS, MINUTES, HOURS, DAYS, or YEARS functions."),
        ("calendarDuration", "double") => ("MATLAB:calendarDuration:InvalidNumericConversion",
            "Undefined function 'double' for input arguments of type 'calendarDuration'. To convert from calendar durations to numeric, use the SPLIT function or else use the CALDAYS, CALWEEKS, CALMONTHS, CALQUARTERS, or CALYEARS functions."),
        _ => ("MATLAB:invalidConversion", $"Conversion to {to} from {from} is not possible."),
    };

    /// <summary>MATLAB's word for a value's class, for the messages that name one.</summary>
    private static string MatlabClassWord(JgsValue value) => value switch
    {
        { IsStringArray: true } => "string",
        { Type: JgsType.Cell } => "cell",
        { Type: JgsType.Bool } => "logical",
        { Type: JgsType.Struct } => "struct",
        { Type: JgsType.Function } => "function_handle",
        { Type: JgsType.String } => "char",
        { Type: JgsType.Number or JgsType.Complex or JgsType.Array } => value.NumericClass.MatlabName(),
        _ => value.TypeName,
    };

    // --- char rows ----------------------------------------------------------------------------

    /// <summary>
    /// <c>c(k) = 'x'</c> on a char row (MATLAB): the characters are written by position, the row grows
    /// with <c>char(0)</c> past its end, and <c>c(k) = []</c> or <c>c(k) = ''</c> deletes. A char row
    /// is an immutable string here, so every write rebuilds it and rebinds the name.
    /// </summary>
    private JgsValue AssignIntoCharRow(
        Expr target, JgsValue callee, IReadOnlyList<Expr> subscripts, TokenType op, JgsValue rhs, Node at, JgsEnvironment env)
    {
        if (op != TokenType.Assign)
        {
            throw new JgsRuntimeException(at.Line, at.Column, "A char row takes a plain assignment, c(k) = 'x'.");
        }

        string text = callee.AsString;
        Expr subscript = subscripts[0];

        // c(1, :) = [], c(:, :) = [] and c(1, 2) = [] delete from the 1-by-n matrix the row is: 0-by-n,
        // 0-by-n and badnullassign (open item 366, ADR 0402: probe p10b1 chr_e_r1, chr_e_cc, chr_e_b).
        if (Dialect.IsMatlab && subscripts.Count == 2 && rhs.Type == JgsType.Array && rhs.ArrayLength == 0
            && !rhs.IsStringArray && DeletionSyntaxAllows)
        {
            return AssignIntoCharRowAsMatrix(target, text, subscripts, rhs, at, env);
        }

        if (subscripts.Count == 2)
        {
            // c(1, k): the one row there is. Growing a char row downwards into a char matrix by
            // assignment is not done here; char() and [;] build one.
            int[] extents = [1, text.Length];
            JgsValue? rowIndex = EvaluateIndexArgument(subscripts[0], extents, 0, env);
            int[] rowPicks = WritePicks(rowIndex, 1, at);

            // An empty string, time or categorical is char's empty of it against the block (open item 373, ADR 0410).
            if (Dialect.IsMatlab && EmptyCharShapeOf(rhs) is not null)
            {
                RefuseEmptyCharShapeIntoBlock(rhs, rowPicks.Length, WritePicks(EvaluateIndexArgument(subscripts[1], extents, 1, env), text.Length, at).Length, at);
            }

            // An empty text that does not delete ('' in a variable, "", char(zeros(0, 0))) is R2025b's 0-by-0
            // against the block it names (open item 366, ADR 0402; probe p10b1 chr_eq_*, chr_dq_*, chr_ch00_*).
            if (Dialect.IsMatlab && (IsEmptyCharRow(rhs)
                || (rhs.IsStringArray && rhs.ArrayLength == 1 && rhs.ElementAt(0).AsString.Length == 0 && !JgsBuiltins.IsMissingText(rhs.ElementAt(0).AsString))))
            {
                int[] colPicks = WritePicks(EvaluateIndexArgument(subscripts[1], extents, 1, env), text.Length, at);
                if (rowPicks.Length * colPicks.Length != 0)
                {
                    throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:subsassigndimmismatch",
                        $"Unable to perform assignment because the size of the left side is {rowPicks.Length}-by-{colPicks.Length} and the size of the right side is 0-by-0.");
                }
            }
            if (rowPicks.Length != 1 || rowPicks[0] != 0)
            {
                return AssignIntoCharRowAsMatrix(target, text, subscripts, rhs, at, env);
            }

            subscript = subscripts[1];
        }
        else if (subscripts.Count != 1)
        {
            return AssignIntoCharRowAsMatrix(target, text, subscripts, rhs, at, env);
        }

        JgsValue? index = EvaluateIndexArgument(subscript, text.Length, env);
        bool deleting = ((rhs.Type == JgsType.Array && rhs.ArrayLength == 0 && !rhs.IsStringArray)
            || (rhs.Type == JgsType.String && rhs.AsString.Length == 0)) && DeletionSyntaxAllows; // open item 366, ADR 0402
        if (deleting)
        {
            string kept = string.Empty;
            if (index is not null)
            {
                RefuseNonPositive(index, 0, at);
                RefuseDeletionPastEnd(index, text.Length, at); // c(5) = [] on three (open item 366, ADR 0402)
                var drop = new HashSet<int>(ComputePicks(AsIndexArray(index), text.Length, "char", at.Line, at.Column));
                var builder = new StringBuilder(text.Length);
                for (int i = 0; i < text.Length; i++)
                {
                    if (!drop.Contains(i))
                    {
                        builder.Append(text[i]);
                    }
                }

                kept = builder.ToString();
            }

            JgsValue shortened = JgsValue.Str(kept);
            StoreBack(target, shortened, at, env);
            return rhs;
        }

        // A string array, time or categorical is char's block of it in MATLAB code (open item 381, ADR 0418).
        JgsValue asChars = Dialect.IsMatlab ? CharWritten381(rhs, at) : rhs;
        char[] written = CharsWritten(asChars, at);
        int[] picks = WritePicks(index, text.Length, at);
        if (subscripts.Count == 2 && written.Length != 1 && !asChars.IsStringArray)
        {
            RefuseMisfit([1, picks.Length], WrittenDims(asChars), false, at); // c(1, k) fits the block (ADR 0354)
        }

        if (written.Length != 1 && written.Length != picks.Length)
        {
            throw TextCountMismatch(at);
        }

        int needed = Math.Max(text.Length, Highest(picks) + 1);
        var chars = new char[needed];
        text.CopyTo(0, chars, 0, text.Length);
        for (int i = text.Length; i < needed; i++)
        {
            chars[i] = '\0'; // a grown char row is padded with char(0) (measured: double(c) shows 0)
        }

        for (int i = 0; i < picks.Length; i++)
        {
            chars[picks[i]] = written[written.Length == 1 ? 0 : i];
        }

        JgsValue rebuilt = JgsValue.Str(new string(chars));
        StoreBack(target, rebuilt, at, env);
        return rhs;
    }

    /// <summary>
    /// A write that takes a char row out of its one row (V6, #53): <c>x = 'ab'; x(2, 1) = 'c'</c>
    /// and <c>x(1, 2, 2) = 'c'</c>. The row is read as the 1-by-n char matrix it is, written by the
    /// ordinary array roads — which grow it, pad it with <c>char(0)</c> and keep it char — and what
    /// comes back is stored through the target's entry; a result that is still one row is a char
    /// row again, since that is the one representation a char row has here.
    /// </summary>
    private JgsValue AssignIntoCharRowAsMatrix(
        Expr target, string text, IReadOnlyList<Expr> subscripts, JgsValue rhs, Node at, JgsEnvironment env)
    {
        JgsValue current = JgsValue.CharMatrix(text.Length == 0 ? [] : [text]); // '' is the 0-by-0 (ADR 0354)
        var scratch = new JgsEnvironment(env);
        scratch.Declare(LevelSlot, current);
        var slot = new VariableExpr(LevelSlot) { Line = at.Line, Column = at.Column };
        IndexWrite(slot, subscripts, TokenType.Assign, rhs, at, scratch);

        scratch.TryGet(LevelSlot, out JgsValue written);
        StoreBack(target, JgsBuiltins.WrapCharMatrix(written), at, env);
        return rhs;
    }

    /// <summary>The characters a right-hand side writes into a char row: text as itself, numbers as codes.</summary>
    private static char[] CharsWritten(JgsValue rhs, Node at)
    {
        if (rhs.IsStringArray)
        {
            // A string spreads its characters over the slots (c(2:3) = "xy" is measured to work); a
            // missing string has none to give.
            var builder = new StringBuilder();
            int k = 0;
            foreach (JgsValue element in rhs.BoxedElements())
            {
                k++;
                if (JgsBuiltins.IsMissingText(element.AsString))
                {
                    throw NotConvertible("string", "char", at, ("MATLAB:string:CannotConvertMissingElementToChar", // ADR 0418
                        $"Conversion of element {k} from <missing> to character vector is not supported."));
                }

                builder.Append(element.AsString);
            }

            return builder.ToString().ToCharArray();
        }

        if (rhs.Type == JgsType.String)
        {
            return rhs.AsString.ToCharArray();
        }

        if (rhs.IsCharMatrix)
        {
            return rhs.CharMatrixText().ToCharArray();
        }

        // A time has no characters to give; R2025b's refusal is the count mismatch (measured).
        if (rhs.IsTime)
        {
            throw TextCountMismatch(at);
        }

        if (rhs.Type is JgsType.Number or JgsType.Complex || (rhs.Type == JgsType.Array && !JgsBuiltins.IsLogicalValue(rhs)))
        {
            JgsValue[] numbers = rhs.Type == JgsType.Array ? rhs.BoxedElements() : [rhs];
            return Array.ConvertAll(numbers, static n => (char)(int)(n.Type == JgsType.Complex ? n.AsComplex.Real : n.AsNumber));
        }

        throw JgsRunningDialect.ThreadIsMatlab
            ? new JgsRuntimeException(at.Line, at.Column, "MATLAB:invalidConversion", // open item 366, ADR 0402
                $"Conversion to char from {JgsBuiltins.ClassOf(rhs, JgsDialect.Matlab)} is not possible.")
            : new JgsRuntimeException(at.Line, at.Column, $"Conversion to char from {MatlabClassWord(rhs)} is not possible.");
    }

    // --- cells --------------------------------------------------------------------------------

    /// <summary>
    /// <c>c(k) = {v}</c> and <c>c(i, j) = {v}</c>: the cells on the right are written into the slots on
    /// the left, a one-cell right-hand side fills every slot, <c>[]</c> deletes, and a write past the
    /// end grows the cell with empty <c>[]</c> cells — the <c>c(end + 1) = {v}</c> idiom.
    /// </summary>
    private JgsValue AssignIntoCellParen(
        Expr target, JgsValue callee, IReadOnlyList<Expr> subscripts, TokenType op, JgsValue rhs, Node at, JgsEnvironment env,
        ref ScopeHolds holds)
    {
        if (op != TokenType.Assign)
        {
            throw new JgsRuntimeException(at.Line, at.Column, "A cell takes a plain assignment, c(k) = {v}.");
        }

        bool deleting = rhs.Type == JgsType.Array && rhs.ArrayLength == 0 && !rhs.IsStringArray && DeletionSyntaxAllows; // ADR 0402
        // An empty that is not a deletion is counted before it is converted: c(2) = zeros(0, 0) is the
        // count mismatch, c([]) = int8([]) writes nothing (open item 366, ADR 0402: probe p10b1 cel_z00_*).
        if (!deleting && rhs.Type != JgsType.Cell && Dialect.IsMatlab && IsEmptyPlainWritten(rhs))
        {
            int[] emptyShape = JgsBuiltins.SizeDims(rhs); // its own shape, which the size refusals name (cel_z10_*)
            rhs = JgsValue.Cell(System.Array.Empty<JgsValue>());
            rhs.Reshape(emptyShape.Length == 2 ? emptyShape[0] : 0, emptyShape.Length == 2 ? emptyShape[1] : 0);
        }

        if (!deleting && rhs.Type != JgsType.Cell)
        {
            throw rhs.IsStringArray
                ? NotConvertible("string", "cell", at)
                : Dialect.IsMatlab && rhs.IsTime
                ? NotConvertible(JgsBuiltins.ClassOf(rhs, JgsDialect.Matlab), "cell", at) // open item 366, ADR 0402
                : Dialect.IsMatlab
                ? new JgsRuntimeException(at.Line, at.Column, "MATLAB:invalidConversion", // R2025b's identifier (ADR 0354)
                    $"Conversion to cell from {MatlabClassWord(rhs)} is not possible.")
                : new JgsRuntimeException(at.Line, at.Column,
                    $"Conversion to cell from {MatlabClassWord(rhs)} is not possible.");
        }

        HoldOverlap(callee, ref rhs, null, null, ref holds); // M10: c([2 3 1]) = c reads what it read
        return subscripts.Count switch
        {
            1 => AssignCellLinear(target, callee, subscripts[0], deleting, rhs, at, env),
            2 => AssignCellTwoSubscripts(target, callee, subscripts, deleting, rhs, at, env),
            _ => AssignCellNd(target, callee, subscripts, deleting, rhs, at, env),
        };
    }

    /// <summary>
    /// <c>c(i, j, k) = {v}</c> (V6): the N-subscript array road's growth and scatter over a cell's
    /// slots - new slots hold <c>[]</c>, the written ones a share of the right-hand cell's children.
    /// </summary>
    private JgsValue AssignCellNd(
        Expr target, JgsValue callee, IReadOnlyList<Expr> subscripts, bool deleting, JgsValue rhs, Node at, JgsEnvironment env)
    {
        if (deleting)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                "Deleting from a cell by three or more subscripts is not supported; delete whole rows or columns.");
        }

        int count = subscripts.Count;
        int[] extents = SubscriptExtents(callee.Dims, count);
        int[] grown = (int[])extents.Clone();
        var picks = new int[count][];
        int wanted = 1;
        for (int i = 0; i < count; i++)
        {
            picks[i] = WritePicks(EvaluateIndexArgument(subscripts[i], extents, i, env), extents[i], at, i + 1);
            grown[i] = Math.Max(extents[i], Highest(picks[i]) + 1);
            wanted = checked(wanted * picks[i].Length);
        }

        if (Dialect.IsMatlab && rhs.AsCell.Length != 1)
        {
            RefuseMisfit(System.Array.ConvertAll(picks, static p => p.Length), rhs.Dims, IsShapelessTarget(callee), at); // open item 285
        }

        CheckCellCount(wanted, rhs.AsCell, at); // M14: before the cell grows
        var strides = new int[count];
        int total = 1;
        for (int i = 0; i < count; i++)
        {
            strides[i] = total;
            total = checked(total * grown[i]);
        }

        JgsValue[] cells = callee.WritableCell(); // M7: the write gate
        if (!extents.AsSpan().SequenceEqual(grown))
        {
            var elements = new JgsValue[total];
            for (int i = 0; i < elements.Length; i++)
            {
                elements[i] = EmptyBracket();
            }

            for (int n = 0; n < cells.Length; n++)
            {
                int left = n, slot = 0;
                for (int d = 0; d < count; d++)
                {
                    slot += (left % extents[d]) * strides[d];
                    left /= extents[d];
                }

                elements[slot] = cells[n];
            }

            JgsValue widened = JgsValue.Cell(elements);
            widened.ReshapeDims(grown);
            callee = Stored(target, widened, at, env);
            cells = callee.WritableCell();
        }

        var slots = new int[wanted];
        var counter = new int[count];
        for (int n = 0; n < wanted; n++)
        {
            int slot = 0;
            for (int d = 0; d < count; d++)
            {
                slot += picks[d][counter[d]] * strides[d];
            }

            slots[n] = slot;
            for (int d = 0; d < count; d++)
            {
                if (++counter[d] < picks[d].Length)
                {
                    break;
                }

                counter[d] = 0;
            }
        }

        WriteCells(cells, slots, rhs.AsCell, at);
        return rhs;
    }

    private JgsValue AssignCellLinear(
        Expr target, JgsValue callee, Expr subscript, bool deleting, JgsValue rhs, Node at, JgsEnvironment env)
    {
        JgsValue[] cells = callee.WritableCell(); // M7: the write gate
        JgsValue? index = EvaluateIndexArgument(subscript, cells.Length, env);
        bool column = callee.Cols == 1 && callee.Rows != 1;

        if (deleting)
        {
            JgsValue emptied;
            if (index is null)
            {
                emptied = ShapedCell([], 0, 0);
            }
            else
            {
                if (callee.Rows > 1 && callee.Cols > 1)
                {
                    throw new JgsRuntimeException(at.Line, at.Column,
                        "Deleting from a cell matrix takes a whole row or column: c(i, :) = [] or c(:, j) = [].");
                }

                RefuseNonPositive(index, 0, at);
                RefuseDeletionPastEnd(index, cells.Length, at); // c(5) = [] on three (open item 366, ADR 0402)
                var drop = new HashSet<int>(ComputePicks(AsIndexArray(index), cells.Length, "cell", at.Line, at.Column));
                var kept = new List<JgsValue>(cells.Length);
                for (int i = 0; i < cells.Length; i++)
                {
                    if (!drop.Contains(i))
                    {
                        kept.Add(cells[i]);
                    }
                }

                emptied = column ? ShapedCell(kept, kept.Count, 1) : ShapedCell(kept, 1, kept.Count);
            }

            StoreBack(target, emptied, at, env);
            return rhs;
        }

        int[] picks = WritePicks(index, cells.Length, at);
        CheckCellCount(picks.Length, rhs.AsCell, at); // M14: before the cell grows
        int needed = Highest(picks) + 1;
        if (needed > cells.Length)
        {
            if (callee.Rows > 1 && callee.Cols > 1)
            {
                throw new JgsRuntimeException(at.Line, at.Column, "Attempt to grow array along ambiguous dimension.");
            }

            var grown = new JgsValue[needed];
            Array.Copy(cells, grown, cells.Length);
            for (int i = cells.Length; i < needed; i++)
            {
                grown[i] = EmptyBracket();
            }

            callee = Stored(target, column ? ShapedCell(grown, needed, 1) : ShapedCell(grown, 1, needed), at, env);
            cells = callee.WritableCell();
        }

        WriteCells(cells, picks, rhs.AsCell, at);
        return rhs;
    }

    private JgsValue AssignCellTwoSubscripts(
        Expr target, JgsValue callee, IReadOnlyList<Expr> subscripts, bool deleting, JgsValue rhs, Node at, JgsEnvironment env)
    {
        int rows = callee.Rows;
        int cols = callee.Cols;
        int[] extents = [rows, cols];
        JgsValue? rowIndex = EvaluateIndexArgument(subscripts[0], extents, 0, env);
        JgsValue? colIndex = EvaluateIndexArgument(subscripts[1], extents, 1, env);
        JgsValue[] cells = callee.WritableCell(); // M7: the write gate

        if (deleting)
        {
            bool deletingRows = colIndex is null;

            // c(:, :) = [] takes every row, c(1, 2) = [] is badnullassign, past the end subsdeldimmismatch,
            // and what is left keeps its shape: c(1, :) = [] on a 1-by-3 is 0-by-3 (open item 366, ADR 0402).
            if (Dialect.IsMatlab)
            {
                if (rowIndex is not null && colIndex is not null)
                {
                    throw NullAssignmentOneNonColon(at);
                }

                if (rowIndex is not null || colIndex is not null)
                {
                    RefuseNonPositive(deletingRows ? rowIndex! : colIndex!, deletingRows ? 1 : 2, at);
                    RefuseDeletionPastEnd(deletingRows ? rowIndex! : colIndex!, deletingRows ? rows : cols, at);
                }

                int[] leftRows = rowIndex is null && colIndex is null ? []
                    : deletingRows ? Remaining(rows, [.. ComputePicks(AsIndexArray(rowIndex!), rows, "row", at.Line, at.Column)]) : AllPicks(rows);
                int[] leftCols = deletingRows ? AllPicks(cols) : Remaining(cols, [.. ComputePicks(AsIndexArray(colIndex!), cols, "column", at.Line, at.Column)]);
                var left = new JgsValue[leftRows.Length * leftCols.Length];
                for (int c = 0; c < leftCols.Length; c++)
                {
                    for (int r = 0; r < leftRows.Length; r++)
                    {
                        left[r + (c * leftRows.Length)] = cells[leftRows[r] + (leftCols[c] * rows)];
                    }
                }

                JgsValue shaped = JgsValue.Cell(left);
                shaped.Reshape(leftRows.Length, leftCols.Length);
                StoreBack(target, shaped, at, env);
                return rhs;
            }

            if (deletingRows == (rowIndex is null))
            {
                throw new JgsRuntimeException(at.Line, at.Column,
                    "Deleting from a cell matrix takes a whole row or column: c(i, :) = [] or c(:, j) = [].");
            }

            var drop = new HashSet<int>(deletingRows
                ? ComputePicks(AsIndexArray(rowIndex!), rows, "row", at.Line, at.Column)
                : ComputePicks(AsIndexArray(colIndex!), cols, "column", at.Line, at.Column));
            int[] keptRows = deletingRows ? Remaining(rows, drop) : AllPicks(rows);
            int[] keptCols = deletingRows ? AllPicks(cols) : Remaining(cols, drop);
            var kept = new JgsValue[keptRows.Length * keptCols.Length];
            for (int c = 0; c < keptCols.Length; c++)
            {
                for (int r = 0; r < keptRows.Length; r++)
                {
                    kept[r + (c * keptRows.Length)] = cells[keptRows[r] + (keptCols[c] * rows)];
                }
            }

            StoreBack(target, ShapedCell(kept, keptRows.Length, keptCols.Length), at, env);
            return rhs;
        }

        bool shapeless = rows == 0 && cols == 0;
        (int Rows, int Cols)? spread = Dialect.IsMatlab && shapeless ? ShapelessColonExtents(rhs) : null; // ADR 0354
        (int[] rowPicks, int[] colPicks) = ShapelessPicks(
            shapeless, rowIndex, colIndex, rows, cols, spread?.Rows ?? rhs.Rows, spread?.Cols ?? rhs.Cols, rhs.AsCell.Length, at);
        if (Dialect.IsMatlab && rhs.AsCell.Length != 1)
        {
            RefuseMisfit([rowPicks.Length, colPicks.Length], rhs.Dims, shapeless, at); // open item 285
        }

        CheckCellCount(rowPicks.Length * colPicks.Length, rhs.AsCell, at); // M14: before the cell grows
        int neededRows = Math.Max(rows, Highest(rowPicks) + 1);
        int neededCols = Math.Max(cols, Highest(colPicks) + 1);
        if (neededRows > rows || neededCols > cols)
        {
            var grown = new JgsValue[neededRows * neededCols];
            for (int c = 0; c < neededCols; c++)
            {
                for (int r = 0; r < neededRows; r++)
                {
                    grown[r + (c * neededRows)] = r < rows && c < cols ? cells[r + (c * rows)] : EmptyBracket();
                }
            }

            callee = Stored(target, ShapedCell(grown, neededRows, neededCols), at, env);
            cells = callee.WritableCell();
            rows = neededRows;
        }

        var slots = new int[rowPicks.Length * colPicks.Length];
        for (int c = 0; c < colPicks.Length; c++)
        {
            for (int r = 0; r < rowPicks.Length; r++)
            {
                slots[r + (c * rowPicks.Length)] = rowPicks[r] + (colPicks[c] * rows);
            }
        }

        WriteCells(cells, slots, rhs.AsCell, at);
        return rhs;
    }

    /// <summary>M14's count check for a cell write: one cell fills every slot, otherwise one each.</summary>
    private static void CheckCellCount(int slots, JgsValue[] source, Node at)
    {
        if (source.Length != 1 && source.Length != slots)
        {
            throw TextCountMismatch(at);
        }
    }

    /// <summary>Writes the cells of a right-hand side into the chosen slots: one fills all, else one each.</summary>
    private static void WriteCells(JgsValue[] cells, int[] slots, JgsValue[] source, Node at)
    {
        CheckCellCount(slots.Length, source, at);

        for (int i = 0; i < slots.Length; i++)
        {
            // M2: the written slots are entries over the right-hand cell's children — `c(1:2) = d`
            // must not put d's own wrappers into c, or a write through either would move both.
            cells[slots[i]] = JgsValue.Share(source[source.Length == 1 ? 0 : i]);
        }
    }

}
