using JGraph.Data;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>cell2table</c>, <c>renamevars</c> and <c>array2table</c> in MATLAB code, with the table name rules R2025b
/// checks them by (open item 356, ADR 0392; probes p9d2, p9d4).
/// </summary>
/// <remarks>
/// <c>cell2table</c> makes each column one variable as R2025b's tabular/container2vars.m does: a column of
/// text stays a cell, a column whose cells are each one row is concatenated down when that works, and any
/// other column stays a cell. The concatenation is the session's own, so the transcription runs as MATLAB
/// text over the argument (<see cref="CellColumnsSource"/>).
/// </remarks>
internal static partial class JgsBuiltins
{
    /// <summary>The names R2025b's tables reserve for themselves (probe p9d2 c40, r13, p9d4 q17 to q19, q34).</summary>
    private static readonly string[] ReservedTableVariableNames = ["Properties", "RowNames", "VariableNames", ":"];

    /// <summary>container2vars.m over <c>jgs356_c</c>, one variable a column into <c>jgs356_v</c>.</summary>
    private const string CellColumnsSource = """
        jgs356_n = size(jgs356_c, 2);
        jgs356_v = cell(1, jgs356_n);
        for jgs356_j = 1:jgs356_n
            jgs356_cj = jgs356_c(:, jgs356_j);
            if isempty(jgs356_cj)
                jgs356_v{jgs356_j} = zeros(size(jgs356_cj, 1), 0);
            elseif iscellstr(jgs356_cj)
                jgs356_v{jgs356_j} = jgs356_cj;
            else
                jgs356_one = true;
                for jgs356_i = 1:numel(jgs356_cj)
                    if size(jgs356_cj{jgs356_i}, 1) ~= 1
                        jgs356_one = false;
                        break;
                    end
                end
                if ~jgs356_one
                    jgs356_v{jgs356_j} = jgs356_cj;
                elseif isscalar(jgs356_cj)
                    jgs356_x = jgs356_cj{1};
                    try
                        jgs356_y = [jgs356_x; jgs356_x];
                    catch
                        jgs356_x = jgs356_cj;
                    end
                    jgs356_v{jgs356_j} = jgs356_x;
                else
                    try
                        jgs356_v{jgs356_j} = cat(1, jgs356_cj{:});
                    catch
                        jgs356_v{jgs356_j} = jgs356_cj;
                    end
                end
            end
        end
        """;

    /// <summary>Each column of <c>jgs356_c</c> into <c>jgs356_v</c>, as array2table.m takes them.</summary>
    private const string ArrayColumnsSource = """
        jgs356_n = size(jgs356_c, 2);
        jgs356_v = cell(1, jgs356_n);
        for jgs356_j = 1:jgs356_n
            jgs356_v{jgs356_j} = jgs356_c(:, jgs356_j);
        end
        """;

    /// <summary>Registers the verbs, over the <c>array2table</c> the table verbs left (open item 356, ADR 0392).</summary>
    internal static void RegisterTableNameVerbs(JgsEnvironment env, Interpreter interpreter)
    {
        if (env.Builtins.TryGet("array2table", out JgsValue arrayToTable) && arrayToTable.Type == JgsType.Function)
        {
            IJgsCallable plain = arrayToTable.AsCallable;
            env.Builtins.Register("array2table", JgsValue.Function(new BuiltinFunction("array2table", (args, line, col) =>
            {
                // A scalar, text, a cell, a logical or an integer matrix in MATLAB code (probe p9d2 a1 to a19).
                if (JgsRunningDialect.ThreadIsMatlab && args.Count > 0 && !args[0].IsCategorical && IsColumnSplittable(args[0]))
                {
                    return TableOfColumns("array2table", args, ArrayColumnsSource, env, interpreter, line, col);
                }

                return plain.Call(args, line, col);
            })
            { KeepsStringArguments = true }));
        }

        env.Builtins.Register("cell2table", JgsValue.Function(new BuiltinFunction("cell2table", (args, line, col) =>
        {
            if (args.Count == 0)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");
            }

            if (args[0].Type != JgsType.Cell || args[0].IsNd)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:cell2table:NDCell", "C must be a 2-D cell array.");
            }

            return TableOfColumns("cell2table", args, CellColumnsSource, env, interpreter, line, col);
        })
        { KeepsStringArguments = true }));

        JgsValue[] Rename(IReadOnlyList<JgsValue> args, int wanted, int line, int col) => [RenameVariables(args, wanted, line, col)];
        env.Builtins.Register("renamevars", JgsValue.Function(new BuiltinFunction("renamevars", (args, line, col) => Rename(args, 1, line, col)[0])
        {
            MultiOutput = Rename,
            TakesOutputCount = true,
            KeepsStringArguments = true,
        }));
    }

    /// <summary>Whether array2table's MATLAB road takes the value's columns: an array of a built-in kind, a cell, text or a time.</summary>
    private static bool IsColumnSplittable(JgsValue value) =>
        value.Type is JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.String or JgsType.Array or JgsType.Cell;

    /// <summary>
    /// A table of <paramref name="args"/>[0]'s columns, each made by <paramref name="source"/>, with the
    /// <c>VariableNames</c>, <c>RowNames</c> and <c>DimensionNames</c> options.
    /// </summary>
    private static JgsValue TableOfColumns(
        string verb, IReadOnlyList<JgsValue> args, string source, JgsEnvironment env, Interpreter interpreter, int line, int col)
    {
        int[] dims = SizeDims(args[0]);
        if (dims.Length > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:array2table:NDArray", "X must be a 2-D matrix.");
        }

        (string[]? names, string[]? rowNames, string[]? dimensionNames) = TableConstructorOptions(args, 1, line, col);
        int rows = dims[0], count = dims[1];
        JgsValue[] values = [];
        if (count > 0)
        {
            var scope = new JgsEnvironment(env);
            scope.Declare("jgs356_c", interpreter.CopyForBinding(args[0]));
            using (interpreter.EnterDialect(JgsDialect.Matlab))
            {
                interpreter.EvaluateSource(source, scope, line, col, asStatement: true);
            }

            scope.TryGet("jgs356_v", out JgsValue made);
            values = made.AsCell;
        }

        names ??= [.. Enumerable.Range(1, count).Select(static i => "Var" + i.ToString(System.Globalization.CultureInfo.InvariantCulture))];
        CheckTableVariableNames(names, count, line, col);
        RefuseDimensionNameClash(dimensionNames ?? ["Row", "Variables"], names, line, col);
        if (rowNames is not null && rowNames.Length != rows)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:IncorrectNumberOfRowNames",
                "The RowNames property must contain one name for each row in the table.");
        }

        if (rowNames is not null && (rowNames.Distinct(StringComparer.Ordinal).Count() != rows || rowNames.Any(string.IsNullOrEmpty)))
        {
            throw new JgsRuntimeException(line, col, $"{verb}: RowNames must contain one unique nonempty name per row.");
        }

        var columns = new TableColumn[count];
        for (int i = 0; i < count; i++)
        {
            columns[i] = HeldTableColumn(verb, names[i], values[i], line, col);
        }

        return JgsValue.Table(new Table(columns, rows) { RowNames = rowNames, DimensionNames = NondefaultDimensions(dimensionNames, null) });
    }

    /// <summary>A variable as a column, held as it is where the plain column kinds would read it otherwise: text, a complex array, an empty.</summary>
    private static TableColumn HeldTableColumn(string verb, string name, JgsValue value, int line, int col)
    {
        bool complex = value.Type == JgsType.Complex || value.IsPackedComplex
            || (value.Type == JgsType.Array && !value.IsStringArray && value.ArrayLength > 0 && value.ElementAt(0).Type == JgsType.Complex);
        return value.Type == JgsType.String || complex || (value.Type == JgsType.Array && value.ArrayLength == 0 && !value.IsTime && !value.IsStringArray)
            ? new JgsValueColumn(name, value)
            : TableColumnFrom(verb, name, value, line, col);
    }

    /// <summary>
    /// The options after a table maker's data, R2025b's parseArgs reading (probe p9d4 q38, q39, q44): pairs, any
    /// case, the last of each name given; an unknown name is <c>BadParamName</c>.
    /// </summary>
    private static (string[]? Names, string[]? RowNames, string[]? DimensionNames) TableConstructorOptions(
        IReadOnlyList<JgsValue> args, int start, int line, int col)
    {
        if ((args.Count - start) % 2 != 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:parseArgs:WrongNumberArgs", "Incorrect number of arguments.");
        }

        string[]? names = null, rowNames = null, dimensionNames = null;
        for (int i = start; i < args.Count; i += 2)
        {
            string option = VerbText(args[i])
                ?? throw new JgsRuntimeException(line, col, "MATLAB:table:parseArgs:WrongNumberArgs", "Incorrect number of arguments.");
            if (option.Equals("VariableNames", StringComparison.OrdinalIgnoreCase))
            {
                names = VariableNameList(args[i + 1], line, col);
            }
            else if (option.Equals("RowNames", StringComparison.OrdinalIgnoreCase))
            {
                rowNames = args[i + 1].Type == JgsType.Array && args[i + 1].ArrayLength == 0 && !args[i + 1].IsStringArray
                    ? null
                    : NameList(args[i + 1], "RowNames", line, col);
            }
            else if (option.Equals("DimensionNames", StringComparison.OrdinalIgnoreCase))
            {
                dimensionNames = DimensionNamesOption(args[i + 1], line, col);
            }
            else
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:parseArgs:BadParamName", $"Invalid parameter name: {option}.");
            }
        }

        return (names, rowNames, dimensionNames);
    }

    /// <summary>
    /// Variable names given as a cell or a string array; a char row is R2025b's <c>InvalidVarNames</c> and an
    /// empty name its <c>ZeroLengthVarname</c> (probe p9d2 c36, p9d4 q20, q21).
    /// </summary>
    private static string[] VariableNameList(JgsValue value, int line, int col)
    {
        JgsRuntimeException Invalid() => new(line, col, "MATLAB:table:InvalidVarNames",
            "To assign multiple variable names, specify nonempty names in a string array or a cell array of character vectors.");
        JgsValue[] elements = value.Type == JgsType.Cell ? value.AsCell
            : value.IsStringArray ? value.BoxedElements()
            : throw Invalid();
        return Array.ConvertAll(elements, element => element.Type != JgsType.String ? throw Invalid()
            : element.AsString.Length == 0 || element.AsString == MissingSentinel
                ? throw new JgsRuntimeException(line, col, "MATLAB:table:ZeroLengthVarname", "Table variable names must be nonempty text.")
                : element.AsString);
    }

    /// <summary>A table's variable names, checked as R2025b checks them: their count, their length, the reserved names, duplicates.</summary>
    private static void CheckTableVariableNames(IReadOnlyList<string> names, int count, int line, int col)
    {
        if (names.Count != count)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:IncorrectNumberOfVarNames",
                "The VariableNames property must contain one name for each variable in the table.");
        }

        RefuseLongTableNames(names, dimension: false, line, col);
        if (names.FirstOrDefault(static n => ReservedTableVariableNames.Contains(n, StringComparer.Ordinal)) is { } reserved)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:ReservedVarNameConflict", $"Table variable name conflicts with reserved name '{reserved}'.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (!seen.Add(name))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:DuplicateVarNames", $"Duplicate table variable name: '{name}'.");
            }
        }
    }

    /// <summary>
    /// <c>t = renamevars(t, vars, newnames)</c>, R2025b's tabular/renamevars.m (probe p9d2 r1 to r30, p9d4 q17 to q19).
    /// </summary>
    private static JgsValue RenameVariables(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        if (args.Count > 0 && args[0].Type != JgsType.Table)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:UndefinedFunction",
                $"Undefined function 'renamevars' for input arguments of type '{ClassOf(args[0], JgsDialect.Matlab)}'.");
        }

        if (args.Count < 3)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");
        }

        if (args.Count > 3)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
        }

        if (wanted == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:renamevars:NoLHS",
                "Using RENAMEVARS without assigning to a workspace variable does not modify the table's variable names. Use t = renamevars(t,vars,newnames).");
        }

        Table table = args[0].AsTable;
        IReadOnlyList<string> dimensions = table.DimensionNames ?? [table.RowTimes is null ? "Row" : "Time", "Variables"];
        int[] picked = RenamedPositions(table, args[1], dimensions, line, col);

        JgsValue given = args[2];
        string[] newNames = given.Type == JgsType.String
            ? (given.AsString.Length == 0
                ? throw new JgsRuntimeException(line, col, "MATLAB:table:InvalidVarNames",
                    "To assign multiple variable names, specify nonempty names in a string array or a cell array of character vectors.")
                : [given.AsString])
            : given.Type == JgsType.Cell && given.AsCell.All(static e => e.Type == JgsType.String) ? VariableNameList(given, line, col)
            : given.IsStringArray ? VariableNameList(given, line, col)
            : throw new JgsRuntimeException(line, col, "MATLAB:table:renamevars:NamesNotText", "New variable names must be text.");
        if (newNames.Length != picked.Length)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:renamevars:NumNamesMismatch",
                "The number of new variable names must match the number of variables specified.");
        }

        string[] names = [.. table.ColumnNames];
        for (int k = 0; k < picked.Length; k++)
        {
            names[picked[k]] = newNames[k];
        }

        CheckTableVariableNames(names, names.Length, line, col);
        RefuseDimensionNameClash(dimensions, names, line, col);
        var columns = new TableColumn[table.ColumnCount];
        for (int i = 0; i < columns.Length; i++)
        {
            columns[i] = names[i] == table[i].Name ? table[i] : RenamedColumn(table[i], names[i]);
        }

        return JgsValue.Table(table.WithColumns(columns));
    }

    /// <summary>The variables a renamevars selector names: a name, names, positions, a mask or ':'.</summary>
    private static int[] RenamedPositions(Table table, JgsValue spec, IReadOnlyList<string> dimensions, int line, int col)
    {
        if (VerbText(spec) is { } one)
        {
            if (one == ":")
            {
                return [.. Enumerable.Range(0, table.ColumnCount)];
            }

            if (!table.ColumnNames.Contains(one, StringComparer.Ordinal) && dimensions.Contains(one, StringComparer.Ordinal))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:renamevars:RenameDim", "Renaming dimension names is not supported using RENAMEVARS.");
            }

            return [NamedVariable(table, one, line, col)];
        }

        if (spec.Type == JgsType.Cell || spec.IsStringArray)
        {
            JgsValue[] names = spec.Type == JgsType.Cell ? spec.AsCell : spec.BoxedElements();
            return [.. names.Select(n => NamedVariable(table, n.AsString, line, col))];
        }

        double[] positions = ToDoubles("renamevars", spec, line, col);
        if (IsLogicalValue(spec))
        {
            return [.. Enumerable.Range(0, positions.Length).Where(i => positions[i] != 0)];
        }

        return [.. positions.Select(p => p >= 1 && p <= table.ColumnCount && p == System.Math.Floor(p) ? (int)p - 1
            : throw new JgsRuntimeException(line, col, "MATLAB:table:VarIndexOutOfRange", "Variable index exceeds table dimensions."))];
    }
}
