using JGraph.Data;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// Arithmetic and math functions on tables and timetables in MATLAB code (open item 364, ADR 0401),
/// transcribed from R2025b's own tabular implementation (toolbox/matlab/datatypes/tabular/@tabular):
/// <c>binaryFunHelper</c> and <c>getTemplateForBinaryMath</c> for the operators and the two-operand
/// functions, <c>unaryFunHelper</c> for the elementwise and cumulative functions,
/// <c>reductionFunHelper</c> for the reductions, <c>diff.m</c>, and the units helpers under
/// <c>+matlab/+internal/+tabular/+math</c>.
/// </summary>
/// <remarks>
/// <para>
/// A function is applied to each variable in turn, as the variable's own class answers it (an int8
/// variable stays int8, a duration variable adds days, a categorical one refuses); a failure is
/// <c>MATLAB:table:math:VarFunFailed</c> carrying the variable's error as its cause. Two tables must
/// have the same variables (in any order: the second is read in the first's order) and agree on
/// their row labels (row names or row times in any order, the first table's order kept); an array
/// beside a table must be numeric or logical, 2-D, one row or the table's height, one column or the
/// table's width, and its columns go to the variables in order. The units follow R2025b's helpers:
/// <c>+</c>, <c>-</c>, <c>rem</c>, <c>mod</c>, <c>max</c> and <c>min</c> need matching units and
/// assume a missing one matches (<c>AssumeSameUnits</c>); <c>.*</c> keeps a unit only one side has,
/// <c>./</c> the left's where the right has none (<c>AssumeUnitless</c>); a power refuses a unit on its
/// exponent and answers none; comparisons need matching units and answer none; the logical verbs and
/// <c>atan2</c> answer none.
/// </para>
/// <para>
/// JGS code keeps its own answers: every entry here is asked in MATLAB code only.
/// </para>
/// </remarks>
internal static partial class JgsBuiltins
{
    /// <summary>Which of R2025b's units helpers a two-operand function uses.</summary>
    internal enum TableMathUnits
    {
        /// <summary><c>plusUnitsHelper</c>: plus, minus, rem, mod, max, min.</summary>
        Plus,

        /// <summary><c>timesUnitsHelper</c>.</summary>
        Times,

        /// <summary><c>divideUnitsHelper</c>: rdivide, ldivide.</summary>
        Divide,

        /// <summary><c>powerUnitsHelper</c>: power, nthroot, realpow, pow2.</summary>
        Power,

        /// <summary><c>relationalUnitsHelper</c>: the comparisons.</summary>
        Relational,

        /// <summary><c>logicalUnitsHelper</c>: and, or, xor, atan2, atan2d.</summary>
        Logical,
    }

    /// <summary>The two-operand functions R2025b defines on a table, with their units helpers.</summary>
    private static readonly (string Name, TableMathUnits Units)[] TableMathBinaryNames =
    [
        ("plus", TableMathUnits.Plus), ("minus", TableMathUnits.Plus), ("times", TableMathUnits.Times),
        ("rdivide", TableMathUnits.Divide), ("ldivide", TableMathUnits.Divide), ("power", TableMathUnits.Power),
        ("eq", TableMathUnits.Relational), ("ne", TableMathUnits.Relational), ("lt", TableMathUnits.Relational),
        ("le", TableMathUnits.Relational), ("gt", TableMathUnits.Relational), ("ge", TableMathUnits.Relational),
        ("and", TableMathUnits.Logical), ("or", TableMathUnits.Logical), ("xor", TableMathUnits.Logical),
        ("atan2", TableMathUnits.Logical), ("atan2d", TableMathUnits.Logical),
        ("rem", TableMathUnits.Plus), ("mod", TableMathUnits.Plus),
        ("nthroot", TableMathUnits.Power), ("realpow", TableMathUnits.Power),
    ];

    /// <summary>
    /// The one-operand functions R2025b defines on a table, elementwise: the ones that keep the
    /// variables' units (<c>unaryFunHelper</c>'s dropUnits false) are listed separately.
    /// </summary>
    private static readonly string[] TableMathUnaryNames =
    [
        "acos", "acosd", "acosh", "acot", "acotd", "acoth", "acsc", "acscd", "acsch", "asec", "asecd", "asech",
        "asin", "asind", "asinh", "atan", "atand", "atanh", "cos", "cosd", "cosh", "cospi", "cot", "cotd", "coth",
        "csc", "cscd", "csch", "exp", "expm1", "log", "log10", "log1p", "nextpow2", "reallog", "realsqrt",
        "sec", "secd", "sech", "sin", "sind", "sinh", "sinpi", "sqrt", "tan", "tand", "tanh", "not",
    ];

    private static readonly string[] TableMathUnaryUnitNames = ["abs", "ceil", "fix", "floor", "round"];

    /// <summary>The cumulative functions: dim-aware, sorted row times required; cumprod drops the units.</summary>
    private static readonly string[] TableMathCumulativeNames = ["cumsum", "cumprod", "cummax", "cummin"];

    /// <summary>The reductions over <c>reductionFunHelper</c> (max and min are asked by their own wrapper).</summary>
    private static readonly string[] TableMathReductionNames = ["sum", "mean", "median", "mode", "prod", "std", "var"];

    /// <summary>
    /// The functions R2025b does not define on a table and refuses as a builtin refuses any
    /// non-numeric argument (measured: sign, isnan, real; mtimes and the unary signs in their
    /// function forms).
    /// </summary>
    private static readonly string[] TableMathRefusedNames = ["sign", "isnan", "real", "uminus", "uplus", "mtimes", "mrdivide", "mldivide"];

    /// <summary>Whether a value is a table or timetable.</summary>
    internal static bool IsTabularValue(JgsValue value) => value.Type == JgsType.Table;

    /// <summary>
    /// Whether a table beside this left operand is left to the operand's own class: a duration,
    /// datetime, calendarDuration, categorical or other object on the left is the dispatching class,
    /// so its method (or the builtin, when it has none) answers, never the table's (measured:
    /// <c>seconds(1) + t</c> is <c>duration:AdditionNotDefined</c>, <c>atan2(seconds(1), t)</c>
    /// <c>mustBeFloat</c>, <c>rem(seconds(1), t)</c> <c>duration:InvalidComparison</c>).
    /// </summary>
    internal static bool TableMathYields(JgsValue left, JgsValue right) =>
        !IsTabularValue(left) && IsTabularValue(right)
        && (left.IsDuration || left.IsDatetime || left.IsCategorical || IsCalendarDuration(left) || left.Type == JgsType.Object);

    private static string TabularClass(JgsValue value) => value.AsTable.RowTimes is null ? "table" : "timetable";

    /// <summary>R2025b's refusal of a table under an operator or function it does not define on one.</summary>
    internal static JgsRuntimeException TableNotNumeric(int line, int col) =>
        new(line, col, "MATLAB:math:mustBeNumericCharOrLogical", "Invalid data type. Argument must be numeric, char, or logical.");

    /// <summary>
    /// A table operand under a binary operator, in MATLAB code: the elementwise operators are the
    /// table's (<see cref="TableBinary"/>), the matrix operators are refused as R2025b refuses them.
    /// </summary>
    internal static JgsValue TableOperator(TokenType op, JgsValue left, JgsValue right,
        Func<TokenType, JgsValue, JgsValue, JgsValue> apply, JGraphScriptGlobals? host, int line, int col)
    {
        (string Name, TableMathUnits Units)? named = op switch
        {
            TokenType.Plus => ("plus", TableMathUnits.Plus),
            TokenType.Minus => ("minus", TableMathUnits.Plus),
            TokenType.DotStar => ("times", TableMathUnits.Times),
            TokenType.DotSlash => ("rdivide", TableMathUnits.Divide),
            TokenType.DotBackslash => ("ldivide", TableMathUnits.Divide),
            TokenType.DotCaret => ("power", TableMathUnits.Power),
            TokenType.EqualEqual => ("eq", TableMathUnits.Relational),
            TokenType.BangEqual => ("ne", TableMathUnits.Relational),
            TokenType.Less => ("lt", TableMathUnits.Relational),
            TokenType.LessEqual => ("le", TableMathUnits.Relational),
            TokenType.Greater => ("gt", TableMathUnits.Relational),
            TokenType.GreaterEqual => ("ge", TableMathUnits.Relational),
            TokenType.Amp => ("and", TableMathUnits.Logical),
            TokenType.Pipe => ("or", TableMathUnits.Logical),
            _ => null,
        };

        if (named is not { } found)
        {
            if (op == TokenType.Caret)
            {
                // mpower reads the table as a number (measured: t ^ 1).
                string cls = TabularClass(IsTabularValue(left) ? left : right);
                throw new JgsRuntimeException(line, col, "MATLAB:table:InvalidNumericConversion",
                    $"Undefined function 'double' for input arguments of type '{cls}'. To convert to numeric, use the TABLE2ARRAY function, or extract data using dot or brace subscripting.");
            }

            throw TableNotNumeric(line, col); // *, /, \ (measured)
        }

        return TableBinary(found.Name, left, right, (l, r) => apply(op, l, r), found.Units, host, line, col);
    }

    // --- binaryFunHelper --------------------------------------------------------------------------

    /// <summary>
    /// R2025b's <c>tabular.binaryFunHelper</c>: <paramref name="fun"/> applied variable by variable to
    /// two tables, or to a table and an array's columns.
    /// </summary>
    internal static JgsValue TableBinary(string funName, JgsValue a, JgsValue b, Func<JgsValue, JgsValue, JgsValue> fun,
        TableMathUnits units, JGraphScriptGlobals? host, int line, int col, string? warnName = null)
    {
        warnName ??= funName;
        if (IsTabularValue(a) && IsTabularValue(b))
        {
            return TableBinaryBoth(funName, a.AsTable, b.AsTable, fun, units, host, line, col, warnName);
        }

        bool tabularFirst = IsTabularValue(a);
        Table t = (tabularFirst ? a : b).AsTable;
        JgsValue x = tabularFirst ? b : a;
        string tClass = TabularClass(tabularFirst ? a : b);

        // Only core numeric and logical arrays are allowed.
        string xClass = ClassOf(x, JgsDialect.Matlab);
        if (!TmNumericOrLogicalClass(xClass) || x.IsCategorical || x.IsTime || x.IsStringArray || x.IsCharMatrix)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:math:InvalidObjectArray",
                $"This operation is not defined between '{tClass}' and '{xClass}'. The input that is not a table or timetable must be a numeric or logical array.");
        }

        int[] sz = SizeDims(x);
        if (sz.Length > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:math:NDArray",
                "N-dimensional arrays are not supported for this operation when one of the inputs is a table.");
        }

        if (sz[0] != 1 && sz[0] != t.RowCount)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:math:ArrayWrongHeight",
                "The height of the array input must be the same as the height of the table or it must be 1.");
        }

        if (sz[1] != 1 && sz[1] != t.ColumnCount)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:math:ArrayWrongWidth",
                "The width of the array input must be the same as the width of the table or it must be 1.");
        }

        bool stride = sz[1] != 1; // implicit expansion: a column goes to every variable
        var columns = new TableColumn[t.ColumnCount];
        for (int v = 0; v < columns.Length; v++)
        {
            string name = t[v].Name;
            JgsValue data = TableColumnValue(t, name, line, col);
            JgsValue piece = stride ? TmColumnOf(x, v, line, col) : x;
            JgsValue answer = TmApply(funName, name, () => tabularFirst ? fun(data, piece) : fun(piece, data), line, col);
            if (SizeDims(answer)[0] != t.RowCount)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:math:FunWrongHeight",
                    $"Applying the function '{funName}' to variable '{name}' must return an output with the same height.");
            }

            columns[v] = TmColumn(name, answer, line, col);
        }

        IReadOnlyList<string>? outUnits = t.VariableUnits;
        if (TmHasUnits(t))
        {
            TmUnits tu = TmUnitsOf(t);
            TmUnits none = new(false, new string[t.ColumnCount], new bool[t.ColumnCount]);
            outUnits = tabularFirst
                ? TmUnitsHelper(units, tu, none, warnName, host, line, col)
                : TmUnitsHelper(units, none, tu, warnName, host, line, col);
        }

        return JgsValue.Table(TmRebuilt(t, columns, t.RowCount, t.RowNames, t.RowTimes, t.DimensionNames, outUnits, t.VariableDescriptions));
    }

    private static JgsValue TableBinaryBoth(string funName, Table a, Table b, Func<JgsValue, JgsValue, JgsValue> fun,
        TableMathUnits units, JGraphScriptGlobals? host, int line, int col, string warnName)
    {
        // getTemplateForBinaryMath: the same variables, in any order.
        var varOrder = new int[a.ColumnCount];
        int found = 0;
        for (int v = 0; v < a.ColumnCount; v++)
        {
            varOrder[v] = -1;
            for (int w = 0; w < b.ColumnCount; w++)
            {
                if (string.Equals(a[v].Name, b[w].Name, StringComparison.Ordinal))
                {
                    varOrder[v] = w;
                    found++;
                    break;
                }
            }
        }

        if (a.ColumnCount != b.ColumnCount || found != b.ColumnCount)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:math:DifferentVars", "Both tables must have the same variables.");
        }

        int[]? rowOrder = null;
        Table template;
        bool aLabels = TmHasRowLabels(a);
        bool bLabels = TmHasRowLabels(b);
        if (aLabels && bLabels)
        {
            if (a.RowCount != b.RowCount)
            {
                if (a.RowCount == 1 || b.RowCount == 1)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:table:math:ImplicitExpansionRowLabels",
                        "Both inputs must have the same height. Implicit expansion is not supported when the 1 row input has row labels.");
                }

                throw TmWrongHeight(line, col);
            }

            if (TmRowLabelKind(a) != TmRowLabelKind(b))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:math:MixedRowLabels", "Both inputs must have the same type of row labels.");
            }

            template = a;
            rowOrder = TmRowOrder(a, b, line, col);
        }
        else if (aLabels)
        {
            if (a.RowCount != b.RowCount && b.RowCount != 1)
            {
                throw TmWrongHeight(line, col);
            }

            template = a;
        }
        else if (bLabels)
        {
            if (a.RowCount != b.RowCount && a.RowCount != 1)
            {
                throw TmWrongHeight(line, col);
            }

            template = b;
        }
        else if (a.RowCount == b.RowCount || b.RowCount == 1)
        {
            template = a;
        }
        else if (a.RowCount == 1)
        {
            template = b;
        }
        else
        {
            throw TmWrongHeight(line, col);
        }

        // Units: B's in A's variable order, then the function's helper.
        IReadOnlyList<string>? outUnits = a.VariableUnits;
        if (TmHasUnits(a) || TmHasUnits(b))
        {
            TmUnits ua = TmUnitsOf(a);
            TmUnits ub = TmUnitsOf(b);
            if (ub.Has)
            {
                ub = new TmUnits(true, [.. varOrder.Select(w => ub.Units[w])], [.. varOrder.Select(w => ub.NonEmpty[w])]);
            }

            outUnits = TmUnitsHelper(units, ua, ub, warnName, host, line, col);
        }

        var columns = new TableColumn[a.ColumnCount];
        for (int v = 0; v < columns.Length; v++)
        {
            string name = a[v].Name;
            JgsValue left = TableColumnValue(a, name, line, col);
            JgsValue right = TableColumnValue(b, b[varOrder[v]].Name, line, col);
            if (rowOrder is not null)
            {
                right = JgsValueColumn.RowsOfValue(right, rowOrder);
            }

            JgsValue answer = TmApply(funName, name, () => fun(left, right), line, col);
            if (SizeDims(answer)[0] != template.RowCount)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:math:FunWrongHeight",
                    $"Applying the function '{funName}' to variable '{name}' must return an output with the same height.");
            }

            columns[v] = TmColumn(name, answer, line, col);
        }

        // The first non-default dimension names (a timetable's own are kept).
        IReadOnlyList<string>? dims = template.DimensionNames;
        if (template.RowTimes is null)
        {
            dims = a.RowTimes is null && a.DimensionNames is not null && !TmDefaultDims(a.DimensionNames) ? a.DimensionNames
                : b.RowTimes is null && b.DimensionNames is not null && !TmDefaultDims(b.DimensionNames) ? b.DimensionNames
                : template.DimensionNames;
        }

        Table built = new(columns, template.RowCount)
        {
            RowNames = template.RowNames,
            RowTimes = template.RowTimes,
            DimensionNames = dims,
            VariableUnits = outUnits,
            VariableDescriptions = a.VariableDescriptions ?? TmReordered(b.VariableDescriptions, varOrder),
            Description = string.IsNullOrEmpty(a.Description) ? b.Description : a.Description,
            UserData = a.UserData ?? b.UserData,
        };
        return JgsValue.Table(built);
    }

    private static IReadOnlyList<string>? TmReordered(IReadOnlyList<string>? perVariable, int[] order) =>
        perVariable is null ? null : [.. order.Select(w => w < perVariable.Count ? perVariable[w] : string.Empty)];

    private static bool TmDefaultDims(IReadOnlyList<string> dims) => dims.Count == 2 && dims[0] == "Row" && dims[1] == "Variables";

    private static JgsRuntimeException TmWrongHeight(int line, int col) =>
        new(line, col, "MATLAB:table:math:WrongHeight", "Both tables must have the same height for this operation.");

    private static bool TmHasRowLabels(Table t) => t.RowTimes is not null || t.RowNames is { Count: > 0 };

    private static string TmRowLabelKind(Table t) =>
        t.RowTimes is not TableColumn times ? "cell"
        : TableColumnValue(new Table([times]), times.Name, 0, 0).IsDatetime ? "datetime" : "duration";

    /// <summary>
    /// B's row for each of A's rows, by matching labels after a stable sort of each side (R2025b's
    /// <c>rowOrder(AOrder) = BOrder</c>), or DifferentRowLabels.
    /// </summary>
    private static int[] TmRowOrder(Table a, Table b, int line, int col)
    {
        int n = a.RowCount;
        int[] aOrder;
        int[] bOrder;
        bool same = true;
        if (a.RowTimes is null)
        {
            string[] la = [.. a.RowNames!];
            string[] lb = [.. b.RowNames!];
            aOrder = [.. Enumerable.Range(0, n).OrderBy(i => la[i], StringComparer.Ordinal)];
            bOrder = [.. Enumerable.Range(0, n).OrderBy(i => lb[i], StringComparer.Ordinal)];
            for (int k = 0; k < n && same; k++)
            {
                same = string.Equals(la[aOrder[k]], lb[bOrder[k]], StringComparison.Ordinal);
            }
        }
        else
        {
            double[] ta = TimeMs(TableColumnValue(new Table([a.RowTimes]), a.RowTimes.Name, line, col));
            double[] tb = TimeMs(TableColumnValue(new Table([b.RowTimes!]), b.RowTimes!.Name, line, col));
            static double Key(double d) => double.IsNaN(d) ? double.PositiveInfinity : d;
            aOrder = [.. Enumerable.Range(0, n).OrderBy(i => Key(ta[i])).ThenBy(i => double.IsNaN(ta[i]) ? 1 : 0)];
            bOrder = [.. Enumerable.Range(0, n).OrderBy(i => Key(tb[i])).ThenBy(i => double.IsNaN(tb[i]) ? 1 : 0)];
            for (int k = 0; k < n && same; k++)
            {
                same = ta[aOrder[k]] == tb[bOrder[k]]; // NaN is never equal (isequal)
            }
        }

        if (!same)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:math:DifferentRowLabels", "Both inputs must have the same row labels.");
        }

        var rowOrder = new int[n];
        for (int k = 0; k < n; k++)
        {
            rowOrder[aOrder[k]] = bOrder[k];
        }

        return rowOrder;
    }

    // --- units ------------------------------------------------------------------------------------

    /// <summary>A table's VariableUnits as R2025b's varDim holds them.</summary>
    private readonly record struct TmUnits(bool Has, string[] Units, bool[] NonEmpty);

    private static bool TmHasUnits(Table t) => t.VariableUnits is not null;

    private static TmUnits TmUnitsOf(Table t)
    {
        if (t.VariableUnits is not { } units)
        {
            return new TmUnits(false, new string[t.ColumnCount], new bool[t.ColumnCount]);
        }

        var all = new string[t.ColumnCount];
        var nonEmpty = new bool[t.ColumnCount];
        for (int v = 0; v < all.Length; v++)
        {
            all[v] = v < units.Count ? units[v] ?? string.Empty : string.Empty;
            nonEmpty[v] = all[v].Length > 0;
        }

        return new TmUnits(true, all, nonEmpty);
    }

    /// <summary>R2025b's units helper of <paramref name="kind"/>: the answer's units, null for none.</summary>
    private static string[]? TmUnitsHelper(TableMathUnits kind, TmUnits left, TmUnits right, string funName,
        JGraphScriptGlobals? host, int line, int col)
    {
        int n = Math.Max(left.Units.Length, right.Units.Length);
        string[]? units;
        bool warn = false;
        switch (kind)
        {
            case TableMathUnits.Plus:
                if (!left.Has)
                {
                    units = right.Has ? right.Units : null;
                    warn = right.NonEmpty.Any(static e => e);
                }
                else if (!right.Has)
                {
                    units = left.Units;
                    warn = left.NonEmpty.Any(static e => e);
                }
                else
                {
                    for (int v = 0; v < n; v++)
                    {
                        if (left.NonEmpty[v] && right.NonEmpty[v] && left.Units[v] != right.Units[v])
                        {
                            throw TmIncompatibleUnits(line, col);
                        }
                    }

                    units = [.. left.Units];
                    for (int v = 0; v < n; v++)
                    {
                        if (!left.NonEmpty[v])
                        {
                            units[v] = right.Units[v];
                        }

                        warn |= left.NonEmpty[v] != right.NonEmpty[v];
                    }
                }

                if (warn)
                {
                    TmWarn(host, "MATLAB:table:math:AssumeSameUnits",
                        $"One or more table variables have the VariableUnits defined for one input and not for the other. The operator '{funName}' assumes the undefined unit to match the other unit.");
                }

                return units;

            case TableMathUnits.Times:
                if (!left.Has)
                {
                    units = right.Has ? right.Units : null;
                    warn = right.NonEmpty.Any(static e => e);
                }
                else if (!right.Has)
                {
                    units = left.Units;
                    warn = left.NonEmpty.Any(static e => e);
                }
                else
                {
                    units = new string[n];
                    for (int v = 0; v < n; v++)
                    {
                        units[v] = left.NonEmpty[v] && !right.NonEmpty[v] ? left.Units[v]
                            : !left.NonEmpty[v] && right.NonEmpty[v] ? right.Units[v]
                            : string.Empty;
                        warn |= left.NonEmpty[v] != right.NonEmpty[v];
                    }
                }

                TmWarnUnitless(warn, funName, host);
                return units;

            case TableMathUnits.Divide:
                if (!left.Has)
                {
                    units = null;
                }
                else if (!right.Has)
                {
                    units = left.Units;
                    warn = left.NonEmpty.Any(static e => e);
                }
                else
                {
                    units = [.. left.Units];
                    for (int v = 0; v < n; v++)
                    {
                        if (right.NonEmpty[v])
                        {
                            units[v] = string.Empty;
                        }

                        warn |= left.NonEmpty[v] && !right.NonEmpty[v];
                    }
                }

                TmWarnUnitless(warn, funName, host);
                return units;

            case TableMathUnits.Power:
                if (right.Has && right.NonEmpty.Any(static e => e))
                {
                    throw TmIncompatibleUnits(line, col);
                }

                return null;

            case TableMathUnits.Relational:
                if (left.Has && right.Has)
                {
                    for (int v = 0; v < n; v++)
                    {
                        if (left.NonEmpty[v] && right.NonEmpty[v] && left.Units[v] != right.Units[v])
                        {
                            throw TmIncompatibleUnits(line, col);
                        }
                    }
                }

                return null;

            default:
                return null;
        }
    }

    private static void TmWarnUnitless(bool warn, string funName, JGraphScriptGlobals? host)
    {
        if (warn)
        {
            TmWarn(host, "MATLAB:table:math:AssumeUnitless",
                $"One or more table variables have the VariableUnits defined for one input and not for the other. The operator '{funName}' assumes the undefined unit to mean unitless.");
        }
    }

    private static void TmWarn(JGraphScriptGlobals? host, string id, string text)
    {
        if (host is not null)
        {
            Warn(host, id, text);
        }
    }

    private static JgsRuntimeException TmIncompatibleUnits(int line, int col) =>
        new(line, col, "MATLAB:table:math:IncompatibleUnits", "The input tables have incompatible VariableUnits for this operation.");

    // --- values and columns -----------------------------------------------------------------------

    private static bool TmNumericOrLogicalClass(string cls) => cls is "double" or "single" or "logical"
        or "int8" or "uint8" or "int16" or "uint16" or "int32" or "uint32" or "int64" or "uint64";

    private static bool TmIsNumeric(JgsValue value) =>
        ClassOf(value, JgsDialect.Matlab) is var cls && TmNumericOrLogicalClass(cls) && cls != "logical"
        && !value.IsCategorical && !value.IsTime && !value.IsCharMatrix;

    /// <summary>Column <paramref name="k"/> of a 2-D numeric or logical array, in its own class (sparse stays sparse).</summary>
    private static JgsValue TmColumnOf(JgsValue x, int k, int line, int col)
    {
        int[] sz = SizeDims(x);
        if (sz[1] == 1)
        {
            return x;
        }

        if (x.Type == JgsType.Sparse)
        {
            return DenseAsSparse(TmColumnOf(DenseValue(x), k, line, col), "plus", line, col) is var s ? SparseInClassOf(s, x) : x;
        }

        int rows = sz[0];
        var picked = new JgsValue[rows];
        for (int r = 0; r < rows; r++)
        {
            picked[r] = x.ElementAt((k * rows) + r);
        }

        return Interpreter.CarryValueTags(x, JgsMatrix.FromElements(picked, rows, 1));
    }

    /// <summary>A variable's answer as a table column of its own kind; a complex or sparse answer is held as it is.</summary>
    private static TableColumn TmColumn(string name, JgsValue value, int line, int col) =>
        value.Type == JgsType.Sparse || value.Type == JgsType.Table || McAnyComplex(value)
            ? new JgsValueColumn(name, value)
            : TableColumnFrom("table", name, value, line, col);

    /// <summary>Runs one variable's function; its error becomes R2025b's VarFunFailed with the error as cause.</summary>
    private static JgsValue TmApply(string funName, string varName, Func<JgsValue> body, int line, int col)
    {
        try
        {
            return body();
        }
        catch (JgsRuntimeException failure)
        {
            throw TmFailedWithCause("MATLAB:table:math:VarFunFailed",
                $"Applying the function '{funName}' to the variable '{varName}' generated an error.", failure, line, col);
        }
    }

    private static T TmApplyAll<T>(string id, string message, Func<T> body, int line, int col)
    {
        try
        {
            return body();
        }
        catch (JgsRuntimeException failure)
        {
            throw TmFailedWithCause(id, message, failure, line, col);
        }
    }

    private static JgsRuntimeException TmFailedWithCause(string id, string message, JgsRuntimeException failure, int line, int col)
    {
        JgsValue cause = failure.Carried as JgsValue ?? MakeException(failure.Identifier ?? string.Empty, failure.Message);
        JgsValue thrown = MakeException(id, message);
        thrown.WritableStruct()["cause"] = JgsValue.Cell([JgsValue.Share(cause)]);
        return new JgsRuntimeException(line, col, id, message) { Carried = thrown };
    }

    /// <summary>A table like <paramref name="t"/> with other columns, rows, labels, units and descriptions.</summary>
    private static Table TmRebuilt(Table t, IReadOnlyList<TableColumn> columns, int rows, IReadOnlyList<string>? rowNames,
        TableColumn? rowTimes, IReadOnlyList<string>? dims, IReadOnlyList<string>? units, IReadOnlyList<string>? descriptions) =>
        new(columns, rows)
        {
            RowNames = rowNames,
            RowTimes = rowTimes,
            DimensionNames = dims,
            VariableUnits = units,
            VariableDescriptions = descriptions,
            Description = t.Description,
            UserData = t.UserData,
        };

    /// <summary>The variables' values side by side, as R2025b's extractData joins them (the bracket's class rules).</summary>
    private static JgsValue TmExtractData(Table t, Interpreter interpreter, int line, int col)
    {
        if (t.ColumnCount == 0)
        {
            return JgsEmpty.Shaped(t.RowCount, 0);
        }

        JgsValue[] values = [.. t.Columns.Select(c => TableColumnValue(t, c.Name, line, col))];
        return interpreter.Concatenate([values], line, col);
    }

    /// <summary>R2025b's <c>validateTableAndDimUnary</c>: past dimension 1, every variable must be a column and not a table.</summary>
    private static void TmValidateDim(Table t, bool beyondFirst, int line, int col)
    {
        if (!beyondFirst)
        {
            return;
        }

        foreach (TableColumn column in t.Columns)
        {
            JgsValue v = TableColumnValue(t, column.Name, line, col);
            if (IsTabularValue(v))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:math:TabularVarAmbiguous",
                    "Variables cannot be tabular when the dimension input is greater than 1.");
            }

            if (SizeDims(v) is var d && (d.Length > 2 || d[1] != 1))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:math:MultiColumnVarAmbiguous",
                    "All variables must be column vectors when the dimension input is greater than 1.");
            }
        }
    }

    private static void TmRefuseTabularOptions(IReadOnlyList<JgsValue> rest, int line, int col)
    {
        for (int i = 0; i < rest.Count; i++)
        {
            if (IsTabularValue(rest[i]))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:math:TabularOption",
                    $"Argument at position {i + 2} cannot be of type '{TabularClass(rest[i])}'.");
            }
        }
    }

    private static void TmRefuseRowUnits(Table t, int line, int col)
    {
        if (t.VariableUnits is { } units && units.Distinct(StringComparer.Ordinal).Count() > 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:math:RowOperationUnitsMismatch",
                "Row operation requires all variables to have the same unit.");
        }
    }

    private static bool TmRowTimesSorted(Table t)
    {
        if (t.RowTimes is not TableColumn times)
        {
            return true;
        }

        double[] ms = TimeMs(TableColumnValue(new Table([times]), times.Name, 0, 0));
        for (int i = 1; i < ms.Length; i++)
        {
            if (!(ms[i] >= ms[i - 1]))
            {
                return false;
            }
        }

        return true;
    }

    private static double TmScalarDim(JgsValue dim) =>
        dim.Type is JgsType.Number or JgsType.Bool ? dim.AsNumber : SizeDims(dim).Aggregate(1, static (p, n) => p * n) == 1 ? dim.ElementAt(0).AsNumber : double.NaN;

    /// <summary>The columns of a 2-D value, one value each.</summary>
    private static JgsValue[] TmSplitColumns(JgsValue value, int line, int col)
    {
        int[] sz = SizeDims(value);
        var parts = new JgsValue[sz[1]];
        for (int k = 0; k < parts.Length; k++)
        {
            parts[k] = sz[1] == 1 ? value : TmColumnOf(value, k, line, col);
        }

        return parts;
    }

    // --- unaryFunHelper ---------------------------------------------------------------------------

    /// <summary>
    /// R2025b's <c>tabular.unaryFunHelper</c>: <paramref name="fun"/> over each variable (or, along
    /// dimension 2, over the variables side by side), the answer the size of what it was given.
    /// </summary>
    internal static JgsValue[] TableUnary(string funName, Table a, IReadOnlyList<JgsValue> mathArgs, int wanted,
        Func<JgsValue[], int, JgsValue[]> fun, bool requiresSort, bool supportsDim, bool dropUnits, Interpreter interpreter,
        int line, int col)
    {
        TmRefuseTabularOptions(mathArgs, line, col);
        JgsValue[] args = [.. mathArgs];
        double dim = 1;
        if (supportsDim)
        {
            if (args.Length > 0 && TmIsNumeric(args[0]))
            {
                dim = TmScalarDim(args[0]);
            }
            else
            {
                args = [JgsValue.Number(1), .. args];
            }
        }

        if (a.ColumnCount == 0)
        {
            TmApplyAll("MATLAB:table:math:FunFailed", $"Applying the function '{funName}' to the input table generated an error.",
                () => fun([JgsEmpty.Shaped(0, 0), .. args], wanted), line, col);
        }

        TmValidateDim(a, dim > 1, line, col);
        int outs = Math.Max(wanted, 1);
        var columns = new TableColumn[outs][];
        for (int o = 0; o < outs; o++)
        {
            columns[o] = new TableColumn[a.ColumnCount];
        }

        if (dim != 2)
        {
            if (dim == 1 && requiresSort && a.RowTimes is not null && !TmRowTimesSorted(a))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:math:UnsortedRowtimes",
                    $"Row times must be sorted (ascending) to use '{funName}' on a timetable input.");
            }

            for (int v = 0; v < a.ColumnCount; v++)
            {
                string name = a[v].Name;
                JgsValue data = TableColumnValue(a, name, line, col);
                JgsValue[] answers = TmApplyMany(funName, name, () => fun([data, .. args], outs), line, col);
                for (int o = 0; o < outs; o++)
                {
                    if (!SizeDims(data).SequenceEqual(SizeDims(answers[o])))
                    {
                        throw new JgsRuntimeException(line, col, "MATLAB:table:math:FunWrongSize", "The output of this function must match the size of the input.");
                    }

                    columns[o][v] = TmColumn(name, answers[o], line, col);
                }
            }
        }
        else
        {
            TmRefuseRowUnits(a, line, col);
            JgsValue data = TmExtractData(a, interpreter, line, col);
            JgsValue[] answers = TmApplyAll("MATLAB:table:math:RowFunFailed", $"Applying the function '{funName}' to the rows of the input table generated an error.",
                () => fun([data, .. args], outs), line, col);
            for (int o = 0; o < outs; o++)
            {
                JgsValue[] parts = TmSplitColumns(answers[o], line, col);
                for (int v = 0; v < a.ColumnCount && v < parts.Length; v++)
                {
                    columns[o][v] = TmColumn(a[v].Name, parts[v], line, col);
                }
            }
        }

        var results = new JgsValue[outs];
        for (int o = 0; o < outs; o++)
        {
            results[o] = JgsValue.Table(TmRebuilt(a, columns[o], a.RowCount, a.RowNames, a.RowTimes, a.DimensionNames,
                dropUnits ? null : a.VariableUnits, a.VariableDescriptions));
        }

        return results;
    }

    private static JgsValue[] TmApplyMany(string funName, string varName, Func<JgsValue[]> body, int line, int col)
    {
        try
        {
            return body();
        }
        catch (JgsRuntimeException failure)
        {
            throw TmFailedWithCause("MATLAB:table:math:VarFunFailed",
                $"Applying the function '{funName}' to the variable '{varName}' generated an error.", failure, line, col);
        }
    }

    // --- reductionFunHelper -----------------------------------------------------------------------

    /// <summary>
    /// R2025b's <c>tabular.reductionFunHelper</c>: <paramref name="fun"/> (called as
    /// <c>fun(data, dim, rest...)</c>) down each variable, across the rows, over everything, or not
    /// at all, by the dimension argument.
    /// </summary>
    internal static JgsValue[] TableReduction(string funName, Table a, IReadOnlyList<JgsValue> options, int wanted,
        Func<JgsValue[], int, JgsValue[]> fun, bool dropUnits, Interpreter interpreter, int line, int col)
    {
        TmRefuseTabularOptions(options, line, col);
        int outs = Math.Max(wanted, 1);

        // parseDim
        JgsValue dimArg = JgsValue.Number(1);
        bool[] working = [true, false]; // workingDim contains 1, 2
        bool beyondFirst = false; // validateTableAndDimUnary's 'all' or any(dim > 1)
        JgsValue[] rest = [.. options];
        if (rest.Length > 0)
        {
            JgsValue first = rest[0];
            bool text = (first.Type == JgsType.String && !first.IsStringArray) || (first.IsStringArray && first.ArrayLength == 1);
            if (text)
            {
                string word = first.IsStringArray ? first.ElementAt(0).AsString : first.AsString;
                if (word.Length > 0 && "all".StartsWith(word, StringComparison.OrdinalIgnoreCase))
                {
                    dimArg = first;
                    working = [true, true];
                    beyondFirst = true;
                    rest = rest[1..];
                }
            }
            else if (TmIsNumeric(first) || first.Type == JgsType.Sparse)
            {
                int[] sz = SizeDims(first);
                int count = sz.Aggregate(1, static (p, n) => p * n);
                if (count == 0)
                {
                    if (!(sz.Length == 2 && (sz[0] <= 1 || sz[1] <= 1) && (sz[0] == 1 || sz[1] == 1)))
                    {
                        throw new JgsRuntimeException(line, col, "MATLAB:getdimarg:invalidDim",
                            "Dimension argument must be a positive integer scalar or a vector of unique positive integers.");
                    }

                    working = [false, false];
                }
                else
                {
                    working = [false, false];
                    for (int i = 0; i < count; i++)
                    {
                        double d = first.Type is JgsType.Number or JgsType.Bool ? first.AsNumber : first.ElementAt(i).AsNumber;
                        beyondFirst |= d > 1;
                        if (d == Math.Floor(d) && d >= 1 && d <= 2)
                        {
                            working[(int)d - 1] = true;
                        }
                    }
                }

                dimArg = first;
                rest = rest[1..];
            }
        }

        TmValidateDim(a, beyondFirst, line, col);
        if (working[1] && TmHasUnits(a))
        {
            TmRefuseRowUnits(a, line, col);
        }

        JgsValue[] results;
        bool isTimetable = a.RowTimes is not null;
        string[] dimNames = [.. a.DimensionNames ?? [a.RowTimes?.Name ?? "Row", "Variables"]];
        if (working[0] && !working[1])
        {
            results = TmVarReduction(funName, a, dimArg, rest, outs, fun, isTimetable, dimNames, line, col);
        }
        else if (working[1] && !working[0])
        {
            JgsValue data = TmExtractData(a, interpreter, line, col);
            JgsValue[] answers = TmApplyAll("MATLAB:table:math:RowFunFailed", $"Applying the function '{funName}' to the rows of the input table generated an error.",
                () => fun([data, dimArg, .. rest], outs), line, col);
            foreach (JgsValue answer in answers.Take(outs))
            {
                int[] sz = SizeDims(answer);
                if (sz[0] != a.RowCount)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:table:math:RowReductionWrongHeight",
                        $"Applying the function '{funName}' to the rows of the input table must return an output with the same height.");
                }

                if (sz[1] > 1)
                {
                    throw TmReductionWrongWidth(funName, line, col);
                }
            }

            string name = TmUniqueName(funName, dimNames);
            string[]? unit = a.VariableUnits is { } u && a.ColumnCount > 0 ? [u.Distinct(StringComparer.Ordinal).OrderBy(static s => s, StringComparer.Ordinal).First()] : null;
            results = new JgsValue[outs];
            for (int o = 0; o < outs; o++)
            {
                results[o] = JgsValue.Table(TmRebuilt(a, [TmColumn(name, answers[o], line, col)], a.RowCount, a.RowNames, a.RowTimes,
                    a.DimensionNames, o == 0 ? unit : null, null));
            }
        }
        else if (working[0] && working[1])
        {
            if (a.ColumnCount == 0 && !isTimetable)
            {
                return TmEmptyReduction(funName, a, dimArg, rest, outs, fun, line, col);
            }

            JgsValue data = TmExtractData(a, interpreter, line, col);
            JgsValue[] answers = TmApplyAll("MATLAB:table:math:FunFailed", $"Applying the function '{funName}' to the input table generated an error.",
                () => fun([data, dimArg, .. rest], outs), line, col);
            int height = SizeDims(answers[0])[0];
            foreach (JgsValue answer in answers.Take(outs))
            {
                int[] sz = SizeDims(answer);
                if (sz[0] > 1)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:table:math:ReductionWrongHeight",
                        $"The function '{funName}' returned an output with more than one row when applied to the input table.");
                }

                if (sz[1] > 1)
                {
                    throw TmReductionWrongWidth(funName, line, col);
                }
            }

            string[] outDims = isTimetable ? ["Row", dimNames[1]] : dimNames;
            string name = TmUniqueName(funName, outDims);
            string[]? unit = a.VariableUnits is { } u && a.ColumnCount > 0 ? [u.Distinct(StringComparer.Ordinal).OrderBy(static s => s, StringComparer.Ordinal).First()] : null;
            results = new JgsValue[outs];
            for (int o = 0; o < outs; o++)
            {
                results[o] = JgsValue.Table(TmRebuilt(a, [TmColumn(name, answers[o], line, col)], height, null, null,
                    isTimetable ? TmNondefaultDims(outDims) : a.DimensionNames, o == 0 ? unit : null, null));
            }
        }
        else
        {
            // No reduction: each variable through the function, its height kept.
            if (a.ColumnCount == 0)
            {
                TmApplyAll("MATLAB:table:math:FunFailed", $"Applying the function '{funName}' to the input table generated an error.",
                    () => fun([JgsEmpty.Shaped(0, 0), dimArg, .. rest], outs), line, col);
                return [.. Enumerable.Repeat(JgsValue.Table(a), outs)];
            }

            var columns = new TableColumn[outs][];
            for (int o = 0; o < outs; o++)
            {
                columns[o] = new TableColumn[a.ColumnCount];
            }

            for (int v = 0; v < a.ColumnCount; v++)
            {
                string name = a[v].Name;
                JgsValue data = TableColumnValue(a, name, line, col);
                JgsValue[] answers = TmApplyMany(funName, name, () => fun([data, dimArg, .. rest], outs), line, col);
                for (int o = 0; o < outs; o++)
                {
                    if (SizeDims(answers[o])[0] != a.RowCount)
                    {
                        throw new JgsRuntimeException(line, col, "MATLAB:table:math:NoopReductionWrongHeight",
                            $"Applying the function '{funName}' to the input table with an empty vector of dimensions or a dimension argument greater than 2 must return an output with the same height.");
                    }

                    columns[o][v] = TmColumn(name, answers[o], line, col);
                }
            }

            results = new JgsValue[outs];
            for (int o = 0; o < outs; o++)
            {
                results[o] = JgsValue.Table(TmRebuilt(a, columns[o], a.RowCount, a.RowNames, a.RowTimes, a.DimensionNames,
                    o == 0 ? a.VariableUnits : null, o == 0 ? a.VariableDescriptions : null));
            }
        }

        if (dropUnits)
        {
            results[0] = JgsValue.Table(TmWithUnits(results[0].AsTable, null));
        }

        return results;
    }

    private static JgsRuntimeException TmReductionWrongWidth(string funName, int line, int col) =>
        new(line, col, "MATLAB:table:math:ReductionWrongWidth", $"The function '{funName}' returned an output with more than one column when applied to the input table.");

    private static string[]? TmNondefaultDims(string[] dims) => TmDefaultDims(dims) ? null : dims;

    private static string TmUniqueName(string name, IReadOnlyList<string> taken)
    {
        if (!taken.Contains(name, StringComparer.Ordinal))
        {
            return name;
        }

        for (int k = 1; ; k++)
        {
            string candidate = $"{name}_{k}";
            if (!taken.Contains(candidate, StringComparer.Ordinal))
            {
                return candidate;
            }
        }
    }

    internal static Table TmWithUnits(Table t, IReadOnlyList<string>? units) =>
        TmRebuilt(t, t.Columns, t.RowCount, t.RowNames, t.RowTimes, t.DimensionNames, units, t.VariableDescriptions);

    private static JgsValue[] TmEmptyReduction(string funName, Table a, JgsValue dimArg, JgsValue[] rest, int outs,
        Func<JgsValue[], int, JgsValue[]> fun, int line, int col)
    {
        TmApplyAll("MATLAB:table:math:FunFailed", $"Applying the function '{funName}' to the input table generated an error.",
            () => fun([JgsEmpty.Shaped(0, 0), dimArg, .. rest], outs), line, col);
        JgsValue empty = JgsValue.Table(TmRebuilt(a, [], 0, null, null, a.DimensionNames, null, null));
        return [.. Enumerable.Repeat(empty, outs)];
    }

    private static JgsValue[] TmVarReduction(string funName, Table a, JgsValue dimArg, JgsValue[] rest, int outs,
        Func<JgsValue[], int, JgsValue[]> fun, bool isTimetable, string[] dimNames, int line, int col)
    {
        if (a.ColumnCount == 0 && !isTimetable)
        {
            return TmEmptyReduction(funName, a, dimArg, rest, outs, fun, line, col);
        }

        var values = new JgsValue[outs][];
        for (int o = 0; o < outs; o++)
        {
            values[o] = new JgsValue[a.ColumnCount];
        }

        for (int v = 0; v < a.ColumnCount; v++)
        {
            string name = a[v].Name;
            JgsValue data = TableColumnValue(a, name, line, col);
            JgsValue[] answers = TmApplyMany(funName, name, () => fun([data, dimArg, .. rest], outs), line, col);
            for (int o = 0; o < outs; o++)
            {
                if (SizeDims(answers[o])[0] > 1)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:table:math:VarReductionWrongHeight",
                        $"The function '{funName}' returned an output with more than one row when applied to variable '{name}' in the input table.");
                }

                values[o][v] = answers[o];
            }
        }

        int height = a.ColumnCount == 0 ? 0 : SizeDims(values[0][0])[0];
        var results = new JgsValue[outs];
        for (int o = 0; o < outs; o++)
        {
            var columns = new TableColumn[a.ColumnCount];
            for (int v = 0; v < columns.Length; v++)
            {
                columns[v] = TmColumn(a[v].Name, values[o][v], line, col);
            }

            // A timetable answers a table: its row times gone, its second dimension name kept.
            IReadOnlyList<string>? dims = isTimetable ? TmNondefaultDims(["Row", dimNames[1]]) : a.DimensionNames;
            results[o] = JgsValue.Table(TmRebuilt(a, columns, height, null, null, dims,
                o == 0 ? a.VariableUnits : null, o == 0 ? a.VariableDescriptions : null));
        }

        return results;
    }

    // --- the wrappers ---------------------------------------------------------------------------

    /// <summary>
    /// Re-registers each function R2025b defines on a table so MATLAB code with a table argument
    /// reaches the table's answer; every other call goes to the function as it was. Registered last
    /// of the interpreter's builtins, so the function each variable is handed to is the session's own.
    /// </summary>
    internal static void RegisterTableMath(JgsEnvironment env, Interpreter interpreter, JGraphScriptGlobals? host)
    {
        void Wrap(string name, bool keepsStrings, Func<Func<JgsValue[], int, JgsValue[]>, IReadOnlyList<JgsValue>, int, int, int, JgsValue[]?> answer)
        {
            if (!env.Builtins.TryGet(name, out JgsValue existing) || existing.Type != JgsType.Function
                || existing.AsCallable is not BuiltinFunction inner)
            {
                return;
            }

            // A time or categorical on the left of a table is its own class's refusal (open item 374, ADR 0408).
            var measured = answer;
            answer = (call, args, wanted, line, col) => args.Count >= 2 && TimeLeftOfTableRefusal(name, args[0], args[1], line, col) is { } refusal
                ? throw refusal
                : measured(call, args, wanted, line, col);

            // Each variable goes to the verb under this wrapper; a variable that is itself a table goes
            // to the verb as the session has it, so it is the table's math again (measured: abs and sum
            // of a table inside a table).
            Func<JgsValue[], int, JgsValue[]> Through(int line, int col) => (a, outs) =>
                Call(a.Any(IsTabularValue) && env.Builtins.TryGet(name, out JgsValue now) && now.Type == JgsType.Function
                    && now.AsCallable is BuiltinFunction current ? current : inner, a, outs, line, col);

            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, (args, line, col) =>
                (JgsRunningDialect.ThreadIsMatlab && args.Any(IsTabularValue) ? answer(Through(line, col), args, 1, line, col) : null) is { } mine
                    ? mine[0]
                    : inner.Call(args, line, col))
            {
                MultiOutput = inner.MultiOutput is null
                    ? null
                    : (args, wanted, line, col) =>
                        (JgsRunningDialect.ThreadIsMatlab && args.Any(IsTabularValue) ? answer(Through(line, col), args, wanted, line, col) : null)
                        ?? inner.CallMultiple(args, wanted, line, col),
                BindsAnsAsStatement = inner.BindsAnsAsStatement,
                AutoCallsBare = inner.AutoCallsBare,
                KnowsWhenDiscarded = inner.KnowsWhenDiscarded,
                TakesOutputCount = inner.TakesOutputCount,
                ScriptFile = inner.ScriptFile,
                KeepsStringArguments = keepsStrings || inner.KeepsStringArguments,
            }));
        }

        static JgsValue[] Call(BuiltinFunction inner, JgsValue[] args, int outs, int line, int col) =>
            outs <= 1 ? [inner.Call(args, line, col)] : inner.CallMultiple(args, outs, line, col);

        static void NoExtraOutputs(int wanted, int line, int col)
        {
            if (wanted > 1)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:maxlhs", "Too many output arguments.");
            }
        }

        foreach ((string name, TableMathUnits units) in TableMathBinaryNames)
        {
            string fn = name;
            TableMathUnits rule = units;
            Wrap(fn, keepsStrings: true, (call, args, wanted, line, col) =>
            {
                if (args.Count < 2 || !(IsTabularValue(args[0]) || IsTabularValue(args[1])) || TableMathYields(args[0], args[1]))
                {
                    return null;
                }

                if (args.Count > 2)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
                }

                NoExtraOutputs(wanted, line, col);
                return [TableBinary(fn, args[0], args[1], (l, r) => call([l, r], 1)[0], rule, host, line, col)];
            });
        }

        // pow2(A) is one-operand (its units dropped), pow2(A, B) a power.
        Wrap("pow2", keepsStrings: false, (call, args, wanted, line, col) =>
        {
            if (args.Count == 1 && IsTabularValue(args[0]))
            {
                return TableUnary("pow2", args[0].AsTable, [], wanted, (a, outs) => call(a, outs),
                    requiresSort: false, supportsDim: false, dropUnits: true, interpreter, line, col);
            }

            if (args.Count == 2 && (IsTabularValue(args[0]) || IsTabularValue(args[1])) && !TableMathYields(args[0], args[1]))
            {
                NoExtraOutputs(wanted, line, col);
                return [TableBinary("pow2", args[0], args[1], (l, r) => call([l, r], 1)[0], TableMathUnits.Power, host, line, col)];
            }

            return null;
        });

        foreach (string name in TableMathUnaryNames.Concat(TableMathUnaryUnitNames))
        {
            string fn = name;
            bool drops = !TableMathUnaryUnitNames.Contains(fn);
            Wrap(fn, keepsStrings: false, (call, args, wanted, line, col) =>
            {
                TmRefuseTabularOptions([.. args.Skip(1)], line, col);
                return IsTabularValue(args[0])
                    ? TableUnary(fn, args[0].AsTable, [.. args.Skip(1)], wanted, (a, outs) => call(a, outs),
                        requiresSort: false, supportsDim: false, dropUnits: drops, interpreter, line, col)
                    : null;
            });
        }

        // log2(A) of a table takes no other argument; [F, E] = log2(A) answers two tables.
        Wrap("log2", keepsStrings: false, (call, args, wanted, line, col) =>
        {
            if (!IsTabularValue(args[0]))
            {
                return null;
            }

            if (args.Count > 1)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
            }

            return TableUnary("log2", args[0].AsTable, [], Math.Min(wanted, 2), (a, outs) => call(a, outs),
                requiresSort: false, supportsDim: false, dropUnits: true, interpreter, line, col);
        });

        foreach (string name in TableMathCumulativeNames)
        {
            string fn = name;
            Wrap(fn, keepsStrings: false, (call, args, wanted, line, col) =>
            {
                TmRefuseTabularOptions([.. args.Skip(1)], line, col);
                return IsTabularValue(args[0])
                    ? TableUnary(fn, args[0].AsTable, [.. args.Skip(1)], wanted, (a, outs) => call(a, outs),
                        requiresSort: true, supportsDim: true, dropUnits: fn == "cumprod", interpreter, line, col)
                    : null;
            });
        }

        foreach (string name in TableMathReductionNames)
        {
            string fn = name;
            Wrap(fn, keepsStrings: false, (call, args, wanted, line, col) =>
            {
                if (!IsTabularValue(args[0]))
                {
                    TmRefuseTabularOptions([.. args.Skip(1)], line, col);
                    return null;
                }

                Table a = args[0].AsTable;
                JgsValue[] options = [.. args.Skip(1)];
                if (fn is "std" or "var")
                {
                    // stdVarHelper: the weight first, then the reduction's own arguments.
                    TmRefuseTabularOptions(options, line, col);
                    JgsValue w = JgsValue.Number(0);
                    if (options.Length == 1 && TmIsNumeric(options[0]))
                    {
                        w = options[0];
                        options = [];
                    }
                    else if (options.Length > 1)
                    {
                        w = options[0];
                        options = options[1..];
                    }

                    JgsValue[] spread = TableReduction(fn, a, options, wanted,
                        (data, outs) => call([data[0], w, .. data.Skip(1)], outs), dropUnits: false, interpreter, line, col);
                    if (spread.Length > 1)
                    {
                        spread[1] = JgsValue.Table(TmWithUnits(spread[1].AsTable, spread[0].AsTable.VariableUnits));
                    }

                    if (fn == "var")
                    {
                        spread[0] = JgsValue.Table(TmWithUnits(spread[0].AsTable, null));
                    }

                    return spread;
                }

                JgsValue[] reduced = TableReduction(fn, a, options, wanted, (data, outs) => call(data, outs),
                    dropUnits: fn == "prod", interpreter, line, col);
                if (fn == "mode" && reduced.Length > 2)
                {
                    reduced[2] = JgsValue.Table(TmWithUnits(reduced[2].AsTable, reduced[0].AsTable.VariableUnits));
                }

                return reduced;
            });
        }

        foreach (string name in new[] { "max", "min" })
        {
            string fn = name;
            Wrap(fn, keepsStrings: false, (call, args, wanted, line, col) => TableMaxMin(fn, call, args, wanted, interpreter, host, line, col));
        }

        Wrap("diff", keepsStrings: false, (call, args, wanted, line, col) =>
            IsTabularValue(args[0]) ? [TableDiff(args[0].AsTable, [.. args.Skip(1)], call, interpreter, line, col)] : null);

        foreach (string name in TableMathRefusedNames)
        {
            Wrap(name, keepsStrings: false, (call, args, wanted, line, col) => throw TableNotNumeric(line, col));
        }
    }

    /// <summary>R2025b's tabular <c>max</c> and <c>min</c>: the two-operand form or a reduction (<c>minMaxValidationHelper</c>).</summary>
    private static JgsValue[]? TableMaxMin(string name, Func<JgsValue[], int, JgsValue[]> call, IReadOnlyList<JgsValue> args, int wanted,
        Interpreter interpreter, JGraphScriptGlobals? host, int line, int col)
    {
        JgsValue a = args[0];
        JgsValue[] varargin = [.. args.Skip(1)];
        bool isBinary = varargin.Length == 1 || !(varargin.Length == 0 || TmIsEmptyMatrix(varargin[0]));
        if (!IsTabularValue(a) && !(isBinary && IsTabularValue(varargin[0]) && !TableMathYields(a, varargin[0])))
        {
            // max(x, [], t) reaches the tabular method when x is a number or a duration, which refuses the table among
            // its options (open item 381, ADR 0418; probe p12d1 tb_max_u_e_t, p12d5 tb_min_1_e_t). A datetime answers first.
            if (!isBinary && varargin.Length > 1 && !a.IsDatetime && !a.IsCategorical && !IsCalendarDuration(a))
            {
                TmRefuseTabularOptions(varargin[1..], line, col);
            }

            return null;
        }

        if (isBinary)
        {
            if (wanted > 1)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:maxlhs", "Too many output arguments.");
            }

            JgsValue b = varargin[0];
            JgsValue[] tail = varargin[1..];
            if ((IsTabularValue(a) && a.AsTable.ColumnCount == 0) || (IsTabularValue(b) && b.AsTable.ColumnCount == 0))
            {
                JgsValue a0 = IsTabularValue(a) ? JgsValue.Number(0) : a;
                JgsValue b0 = IsTabularValue(b) ? JgsValue.Number(0) : b;
                TmApplyAll("MATLAB:table:math:FunFailed", $"Applying the function '{name}' to the input table generated an error.",
                    () => call([a0, b0, .. tail], 1)[0], line, col);
            }
        }

        if (varargin.Length > 1)
        {
            if (wanted == 2 && TmIsText(varargin[1], "all"))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:math:MinMaxAllLinearIndices",
                    $"Indices output I is not supported for tabular inputs when applying '{name}' over all elements.");
            }

            if (TmIsText(varargin[^1], "linear"))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:math:MinMaxLinearIndices", "Linear indices output I is not supported for tabular inputs.");
            }
        }

        if (isBinary)
        {
            JgsValue[] tail = varargin[1..];
            return [TableBinary(name, a, varargin[0], (l, r) => call([l, r, .. tail], 1)[0], TableMathUnits.Plus, host, line, col,
                warnName: $"@(a,b){name}(a,b,varargin{{2:end}})")];
        }

        if (!IsTabularValue(a))
        {
            return null;
        }

        return TableReduction(name, a.AsTable, varargin.Length > 0 ? varargin[1..] : [], wanted,
            (data, outs) => call([data[0], JgsEmpty.Shaped(0, 0), .. data.Skip(1)], outs),
            dropUnits: false, interpreter, line, col);
    }

    private static bool TmIsEmptyMatrix(JgsValue value) =>
        value.Type is JgsType.Array or JgsType.Cell or JgsType.String && !value.IsStringArray && SizeDims(value) is [0, 0];

    private static bool TmIsText(JgsValue value, string word) =>
        (value.Type == JgsType.String && !value.IsStringArray && value.AsString.Equals(word, StringComparison.OrdinalIgnoreCase))
        || (value.IsStringArray && value.ArrayLength == 1 && value.ElementAt(0).AsString.Equals(word, StringComparison.OrdinalIgnoreCase));

    // --- diff -------------------------------------------------------------------------------------

    /// <summary>R2025b's tabular <c>diff(a, n, dim)</c>.</summary>
    internal static JgsValue TableDiff(Table a, IReadOnlyList<JgsValue> rest, Func<JgsValue[], int, JgsValue[]> call, Interpreter interpreter, int line, int col)
    {
        if (rest.Count > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
        }

        if (a.RowTimes is not null && !TmRowTimesSorted(a))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:math:UnsortedRowtimes",
                "Invalid argument at position 1. Row times must be sorted (ascending) to use 'diff' on a timetable input.");
        }

        JgsValue n = rest.Count > 0 ? rest[0] : JgsValue.Number(1);
        JgsValue dim = rest.Count > 1 ? rest[1] : JgsValue.Number(1);
        if (TmIsNumeric(dim) && SizeDims(dim).Aggregate(1, static (p, k) => p * k) == 1 && TmScalarDim(dim) > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:math:DiffND",
                "Invalid argument at position 3. Dimension input cannot be greater than 2 to use 'diff' on a tabular input.");
        }

        TmRefuseTabularOptions(rest, line, col);
        double d = TmScalarDim(dim);
        TmValidateDim(a, d > 1, line, col);
        double order = TmScalarDim(n);
        if (d == 2)
        {
            JgsValue data = TmExtractData(a, interpreter, line, col);
            if (a.RowCount == 0)
            {
                TmApplyAll("MATLAB:table:math:RowFunFailed", "Applying the function 'diff' to the rows of the input table generated an error.",
                    () => call([data, n, dim], 1)[0], line, col);
                int keep0 = (int)Math.Max(0, a.ColumnCount - order);
                return JgsValue.Table(TmFirstVariables(a, keep0, null));
            }

            JgsValue answer = TmApplyAll("MATLAB:table:math:RowFunFailed", "Applying the function 'diff' to the rows of the input table generated an error.",
                () => call([data, n, dim], 1)[0], line, col);
            JgsValue[] parts = TmSplitColumns(answer, line, col);
            return JgsValue.Table(TmFirstVariables(a, parts.Length, parts));
        }

        if (a.ColumnCount == 0)
        {
            TmApplyAll("MATLAB:table:math:FunFailed", "Applying the function 'diff' to the input table generated an error.",
                () => call([JgsEmpty.Shaped(0, 0), n, dim], 1)[0], line, col);
            int rows = a.RowCount == 0 ? 0 : (int)Math.Max(1, a.RowCount - order);
            return JgsValue.Table(TmShortened(a, [], rows));
        }

        var columns = new TableColumn[a.ColumnCount];
        int height = -1;
        for (int v = 0; v < a.ColumnCount; v++)
        {
            string name = a[v].Name;
            JgsValue data = TableColumnValue(a, name, line, col);
            JgsValue answer = TmApply("diff", name, () => call([data, n, dim], 1)[0], line, col);
            height = SizeDims(answer)[0];
            columns[v] = TmColumn(name, answer, line, col);
        }

        return JgsValue.Table(TmShortened(a, columns, height));
    }

    /// <summary>The table's first <paramref name="rows"/> rows' labels with other columns.</summary>
    private static Table TmShortened(Table a, IReadOnlyList<TableColumn> columns, int rows)
    {
        Table labels = a.Select([.. Enumerable.Range(0, Math.Min(rows, a.RowCount))], []);
        return TmRebuilt(a, columns, rows, labels.RowNames, labels.RowTimes, a.DimensionNames, a.VariableUnits, a.VariableDescriptions);
    }

    /// <summary>The table's first <paramref name="count"/> variables, with new data when given.</summary>
    private static Table TmFirstVariables(Table a, int count, JgsValue[]? data)
    {
        var columns = new TableColumn[count];
        for (int v = 0; v < count; v++)
        {
            columns[v] = data is null ? a[v] : TmColumn(a[v].Name, data[v], 0, 0);
        }

        return TmRebuilt(a, columns, a.RowCount, a.RowNames, a.RowTimes, a.DimensionNames,
            a.VariableUnits is { } u ? [.. u.Take(count)] : null, a.VariableDescriptions is { } ds ? [.. ds.Take(count)] : null);
    }
}
