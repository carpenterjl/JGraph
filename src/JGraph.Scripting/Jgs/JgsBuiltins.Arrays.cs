namespace JGraph.Scripting.Jgs;

/// <summary>
/// The array-level statistics and rearrangements (M38): the function-application family
/// (<c>arrayfun</c>, <c>bsxfun</c>, <c>structfun</c>), the running extremes (<c>cummax</c>,
/// <c>cummin</c>), the random draws and <c>rng</c>, and the rearrangements. The set, selection and
/// sliding-window builtins registered from here live in JgsBuiltins.SetsAndWindows.cs, which is where
/// their option surfaces are.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>Registers the array and moving-statistics builtins (M38), and <c>rng</c> (M52).</summary>
    private static void RegisterArrayBuiltins(JgsEnvironment env, JgsRandomSource random, JgsRunningDialect dialect)
    {
        void Define(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body)));

        RegisterApplication(env, Define);
        RegisterRunningStatistics(Define);
        RegisterSelectionAndSets(env, dialect);
        RegisterRandomDraws(Define, random);
        RegisterRng(env, random);
        RegisterRearrangements(Define, dialect);
        RegisterMovingStatistics(env);
    }

    // --- Applying a function ----------------------------------------------------------------------

    private static readonly OptionSpec ArrayOptions = new(
        "arrayfun", Flags: [], Names: ["UniformOutput", "ErrorHandler"]);

    /// <summary>
    /// <c>arrayfun</c> over any number of arrays, producing any number of outputs — <c>cellfun</c>'s
    /// loop, over elements rather than cells.
    /// </summary>
    /// <remarks>
    /// M52 recorded that this verb read <c>'UniformOutput'</c> by scanning for the word and ignored
    /// everything else in the tail, so a misspelling was accepted in silence and
    /// <c>'ErrorHandler'</c> did nothing. Sharing the option table is what closes both at once, and
    /// asking each element for several answers is what M61's multiple-output work makes possible.
    /// </remarks>
    private static JgsValue[] ApplyOverArrays(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        // An empty function handle is R2025b's refusal (open item 388, ADR 0413, probe p12f4).
        if (JgsRunningDialect.ThreadIsMatlab && args.Count >= 2 && IsEmptyFunctionHandle(args[0]))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:arrayfun:functionHandleEmpty", "Function handle must be non-empty.");
        }

        if (args.Count < 2 || args[0].Type != JgsType.Function)
        {
            throw new JgsRuntimeException(line, col, "arrayfun(f, a) applies a function handle to each element.");
        }

        var inputs = new List<JgsValue[]>();
        int i = 1;
        while (i < args.Count && !IsArrayOptionName(args, i))
        {
            // R2025b walks no sparse matrix (probe p7b_a, ADR 0374).
            if (args[i].Type == JgsType.Sparse && JgsRunningDialect.ThreadIsMatlab)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:arrayfun:SparseInputNotSupported", "Sparse inputs are not supported by ARRAYFUN.");
            }

            // A categorical is walked one categorical element at a time, not code by code (open item 122).
            inputs.Add(args[i].IsCategorical ? JgsCategorical.Elements(args[i]) : ClassedElementsOf(args[i]));
            i++;
        }

        if (inputs.Count == 0)
        {
            throw new JgsRuntimeException(line, col,
                $"arrayfun expects an array to walk, but got a {args[1].TypeName}.");
        }

        var tail = new List<JgsValue>();
        for (int t = i; t < args.Count; t++)
        {
            tail.Add(args[t]);
        }

        ParsedArgs parsed = ArrayOptions.Parse(tail, 0, line, col);
        bool uniform = parsed.Flag("UniformOutput", true);
        JgsValue? handler = parsed.Named("ErrorHandler");
        if (handler is { Type: not JgsType.Function })
        {
            throw new JgsRuntimeException(line, col, "arrayfun: 'ErrorHandler' takes a function handle.");
        }

        int length = inputs[0].Length;
        for (int a = 1; a < inputs.Count; a++)
        {
            // size's own dimensions: a char row's are its length, not the 0-by-0 a bare string
            // value reads as (open item 253, R2025b names 'UnifromOutput' an input of size 13).
            int[] first = SizeDims(args[1]);
            int[] other = SizeDims(args[a + 1]);
            int dimension = -1;
            for (int k = 0; k < Math.Max(first.Length, other.Length) && dimension < 0; k++)
            {
                if ((k < first.Length ? first[k] : 1) != (k < other.Length ? other[k] : 1))
                {
                    dimension = k;
                }
            }

            if (inputs[a].Length != length || dimension >= 0)
            {
                // R2025b's words (MATLAB:arrayfun:UnequalSize), naming the first dimension that differs and the input's number.
                int at = dimension < 0 ? 0 : dimension;
                throw JgsRunningDialect.ThreadIsMatlab
                    ? new JgsRuntimeException(line, col, "MATLAB:arrayfun:UnequalSize",
                        $"All of the input arguments must be of the same size and shape.\nPrevious inputs had size {(at < first.Length ? first[at] : 1)} in dimension {at + 1}. Input #{a + 2} has size {(at < other.Length ? other[at] : 1)}")
                    : new JgsRuntimeException(line, col, "arrayfun needs every array to be the same length.");
            }
        }

        if (uniform && handler is null && inputs.Count == 1 && wanted <= 1
            && TryCompiledOverArray(args[0], args[1], line, col) is { } compiled)
        {
            return [compiled];
        }

        // Asked for none, each element is asked for none and the first output it hands back anyway
        // is collected (V9.1, as cellfun).
        int produced = Math.Max(wanted, 1);
        var collected = new JgsValue[produced][];
        for (int o = 0; o < produced; o++)
        {
            collected[o] = new JgsValue[length];
        }

        int gathered = wanted == 0 ? -1 : produced;
        for (int k = 0; k < length; k++)
        {
            var call = new JgsValue[inputs.Count];
            for (int c = 0; c < inputs.Count; c++)
            {
                call[c] = inputs[c][k];
            }

            JgsValue[] answers;
            try
            {
                answers = CallForOutputs(args[0].AsCallable, call, wanted, line, col);
            }
            catch (JgsRuntimeException failure) when (handler is { } catcher)
            {
                var handed = new JgsValue[call.Length + 1];
                handed[0] = FailureRecord(failure, k);
                call.CopyTo(handed, 1);
                answers = CallForOutputs(catcher.AsCallable, handed, wanted, line, col);
                if (wanted == 0)
                {
                    answers = []; // as cellfun: a handler's answer is not collected when nothing was asked
                }
            }

            if (gathered < 0)
            {
                // A verb that answers nothing (arrayfun(@delete, h)) collects nothing (open item 116).
                gathered = answers.Length > 0 && answers[0].Type != JgsType.Null ? 1 : 0;
            }

            if (answers.Length < gathered)
            {
                throw new JgsRuntimeException(line, col,
                    $"arrayfun: element {k + 1} produced {answers.Length} output(s), but {Math.Max(gathered, produced)} were asked for.");
            }

            for (int o = 0; o < gathered; o++)
            {
                if (uniform && answers[o].Type == JgsType.Sparse)
                {
                    answers[o] = UniformSparseAnswer("arrayfun", answers[o], k, line, col); // ADR 0374
                }

                if (uniform && k > 0)
                {
                    CheckUniformClass("arrayfun", collected[o][0], answers[o], k + 1, o + 1, line, col); // ADR 0379
                }

                if (uniform && !IsUniformScalar(answers[o]) && !(JgsRunningDialect.ThreadIsMatlab && IsGatheredKind(answers[o])))
                {
                    throw JgsRunningDialect.ThreadIsMatlab
                        ? new JgsRuntimeException(line, col, "MATLAB:arrayfun:NotAScalarOutput",
                            $"Non-scalar in Uniform output, at index {k + 1}, output {o + 1}.\nSet 'UniformOutput' to false.")
                        : new JgsRuntimeException(line, col,
                            "arrayfun: the function returned something that is not a number — pass 'UniformOutput', false.");
                }

                if (uniform)
                {
                    // A cell, struct, handle, time apiece is R2025b's to collect or refuse (ADR 0371).
                    CheckGatheredAnswer("arrayfun", k == 0 ? answers[o] : collected[o][0], answers[o], k + 1, o + 1, line, col);
                }

                collected[o][k] = JgsValue.Share(answers[o]); // M2, as cellfun: the slot is an entry
            }
        }

        var outputs = new JgsValue[Math.Max(gathered, 0)];
        for (int o = 0; o < outputs.Length; o++)
        {
            // The uniform result takes the first array's shape — 2-D or N-D — the way MATLAB's does.
            // Objects collected uniformly are an array of objects (open item 116).
            outputs[o] = uniform
                ? GatheredAnswers(collected[o]) is { } gatheredKind
                    ? JgsMatrix.Like(args[1], gatheredKind)
                : ObjectsAsArray("arrayfun", collected[o], 1, length, line, col) is { } objects
                    ? JgsMatrix.Like(args[1], objects)
                    : UniformComplex(collected[o], [1, length]) is { } complex
                        ? JgsMatrix.Like(args[1], complex)
                        : UniformClassOf(UniformTextOrCategorical(collected[o], args[1], line, col)
                            ?? JgsMatrix.Like(args[1], JgsMatrix.FromElements(collected[o], 1, length)), collected[o])
                : JgsMatrix.Like(args[1], JgsValue.Cell(collected[o]));
            if (args[1].Type == JgsType.String && !args[1].IsStringArray && outputs[o].Type is JgsType.Cell or JgsType.Array)
            {
                // A char row is not a shaped array to Like: its answer takes its size ('' gives a 0-by-0).
                int[] shape = SizeDims(args[1]);
                if (shape.Length == 2 && outputs[o].ArrayLength == shape[0] * shape[1])
                {
                    outputs[o].Reshape(shape[0], shape[1]);
                }
            }
        }

        return outputs;
    }

    /// <summary>
    /// The every-row plan's I2 (ADR 0325): <c>arrayfun(@(a) body, x)</c> with one real double array
    /// and a uniform answer, the body compiled once and run over the array's own doubles - no value
    /// minted per element, no workspace per call. Null when the handle does not compile or the array
    /// is not plain real doubles; and when an element's answer leaves the reals the whole call is
    /// left to the walk, which the body (no side effects can reach it) lets run again from the start.
    /// The answer is built as the walk builds it: packed and shaped like the input.
    /// </summary>
    private static JgsValue? TryCompiledOverArray(JgsValue function, JgsValue array, int line, int col)
    {
        if (function.AsCallable is not AnonymousFunction anonymous
            || array.Type != JgsType.Array || array.IsCategorical || array.IsStringArray || array.IsCharMatrix
            || array.TimeTag is not null || array.NumericClass != JgsNumericClass.Double
            || array.ArrayLength == 0)
        {
            return null;
        }

        int length = array.ArrayLength;
        double[] values;
        if (array.IsPacked)
        {
            if (array.PackedKind != JgsPackedKind.Number)
            {
                return null;
            }

            values = array.AsBuffer.AsSpan().ToArray();
        }
        else
        {
            values = new double[length];
            for (int i = 0; i < length; i++)
            {
                JgsValue element = array.ElementAt(i);
                if (element.Type != JgsType.Number || element.NumericClass != JgsNumericClass.Double)
                {
                    return null;
                }

                values[i] = element.AsNumber;
            }
        }

        if (anonymous.Interpreter.TryCompilePointBody(anonymous, 1) is not { } body)
        {
            return null;
        }

        JgsCallbackCompile.Compiled++;
        CancellationToken cancellation = anonymous.Interpreter.Cancellation;
        var answers = new double[length];
        for (int i = 0; i < length; i++)
        {
            if ((i & 1023) == 1023)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            if (!body.TryEvaluatePoint(values.AsSpan(i, 1), out answers[i]))
            {
                JgsCallbackCompile.Walked++;
                return null;
            }
        }

        JgsValue row;
        if (JgsPacking.Enabled)
        {
            JGraph.Numerics.NumericBuffer buffer = JgsPacking.Allocate(length);
            answers.CopyTo(buffer.AsSpan());
            GC.KeepAlive(buffer);
            row = JgsValue.Packed(buffer, JgsPackedKind.Number);
            row.Reshape(1, length);
        }
        else
        {
            var numbers = new JgsValue[length];
            for (int i = 0; i < length; i++)
            {
                numbers[i] = JgsValue.Number(answers[i]);
            }

            row = JgsMatrix.FromElements(numbers, 1, length);
        }

        return JgsMatrix.Like(array, row);
    }

    /// <summary>
    /// Whether a uniform <c>arrayfun</c> or <c>cellfun</c> takes this answer: a number, a logical, one
    /// object, one character or one categorical element (R2025b collects the last two into a char
    /// and a categorical; open items 122 and 123, probe_122/123).
    /// </summary>
    internal static bool IsUniformScalar(JgsValue answer) =>
        answer.Type is JgsType.Number or JgsType.Bool
        || IsComplexScalar(answer)
        || (answer.Type == JgsType.Object && !answer.IsObjectArray)
        || (JgsRunningDialect.ThreadIsMatlab && answer.Type == JgsType.Array && answer.ArrayLength == 1 && !answer.IsCategorical && !answer.IsCharMatrix
            && answer.ElementAt(0).Type is JgsType.Number or JgsType.Bool or JgsType.String)
        || (JgsRunningDialect.ThreadIsMatlab && answer.Type == JgsType.String && !answer.IsStringArray && answer.AsString.Length == 1)
        || (JgsRunningDialect.ThreadIsMatlab && answer.IsCategorical && answer.ArrayLength == 1);

    /// <summary>
    /// A complex scalar: a <see cref="JgsType.Complex"/> value, or the one-element planar array
    /// <c>complex(a, 0)</c> builds to keep its type (open item 255).
    /// </summary>
    private static bool IsComplexScalar(JgsValue answer) =>
        answer.Type == JgsType.Complex || (answer.IsPackedComplex && answer.ArrayLength == 1);

    /// <summary>
    /// The uniform answers as one complex array in the given dimensions, when at least one is a
    /// complex scalar and every other is a real number; else null. R2025b's uniform
    /// <c>arrayfun</c> and <c>cellfun</c> take a complex scalar as the scalar it is
    /// (<c>arrayfun(@sqrt, [4 -1 9])</c> is <c>[2 0+1i 3]</c>), and the whole answer is then
    /// complex, as a concatenation with one complex element is - <c>isreal</c> false even where
    /// every imaginary part is zero (open item 255). The array is planar, as the complex
    /// arithmetic keeps one.
    /// </summary>
    internal static JgsValue? UniformComplex(JgsValue[] answers, int[] dims)
    {
        bool anyComplex = false;
        bool single = false;
        foreach (JgsValue answer in answers)
        {
            if (IsComplexScalar(answer))
            {
                anyComplex = true;
            }
            else if (answer.Type != JgsType.Number || answer.NumericClass.IsInteger())
            {
                return null;
            }

            single |= answer.NumericClass == JgsNumericClass.Single;
        }

        if (!anyComplex)
        {
            return null;
        }

        if (answers.Length == 1 && answers[0].Type == JgsType.Complex && dims.All(static d => d == 1))
        {
            return answers[0]; // one complex answer is the complex scalar sqrt(-1) itself is
        }

        var values = new System.Numerics.Complex[answers.Length];
        for (int i = 0; i < answers.Length; i++)
        {
            JgsValue answer = answers[i];
            values[i] = answer.Type switch
            {
                JgsType.Complex => answer.AsComplex,
                JgsType.Number => new System.Numerics.Complex(answer.AsNumber, 0),
                _ => new System.Numerics.Complex(
                    answer.AsPackedComplex.Re.AsSpan()[0], answer.AsPackedComplex.Im.AsSpan()[0]),
            };
        }

        JgsValue result = ComplexStorage(values, dims, preserveComplex: true);
        result.SetNumericClass(single ? JgsNumericClass.Single : JgsNumericClass.Double);
        return result;
    }

    /// <summary>
    /// The uniform answers as one char array or one categorical in the shape of
    /// <paramref name="shapeOf"/>, when every one is a character or every one a categorical; else null.
    /// </summary>
    internal static JgsValue? UniformTextOrCategorical(JgsValue[] answers, JgsValue shapeOf, int line, int col)
    {
        if (answers.Length == 0)
        {
            return null;
        }

        if (answers.All(static a => a.IsStringArray && a.ArrayLength == 1))
        {
            // A string apiece is a string array in the walked array's shape (probe_122).
            return JgsValue.StringArray([.. answers.Select(static a => a.ElementAt(0))], shapeOf.Rows, shapeOf.Cols);
        }

        if (answers.Any(static a => a.Type == JgsType.Array && !a.IsStringArray && !a.IsCategorical && a.ArrayLength == 1))
        {
            // A one-element array apiece (double of a categorical element) is its number.
            var numbers = new JgsValue[answers.Length];
            for (int i = 0; i < answers.Length; i++)
            {
                numbers[i] = answers[i].Type == JgsType.Array && !answers[i].IsCategorical && answers[i].ArrayLength == 1 ? answers[i].ElementAt(0) : answers[i];
            }

            return JgsMatrix.Like(shapeOf, JgsMatrix.FromElements(numbers, 1, numbers.Length));
        }

        if (answers.All(static a => a.Type == JgsType.String && !a.IsStringArray))
        {
            var text = new System.Text.StringBuilder(answers.Length);
            foreach (JgsValue answer in answers)
            {
                text.Append(answer.AsString);
            }

            return shapeOf.Rows == 1 || answers.Length == 1 ? JgsValue.Str(text.ToString()) : CharMatrixOf(text.ToString(), shapeOf.Rows, shapeOf.Cols);
        }

        return JgsCategorical.Gather(answers, line, col) is { } gathered
            ? JgsCategorical.FromCodesLike(gathered.Codes, shapeOf, gathered.Tag)
            : null;
    }

    /// <summary>Characters laid out column-major as a <paramref name="rows"/>-by-<paramref name="cols"/> char matrix.</summary>
    private static JgsValue CharMatrixOf(string columnMajor, int rows, int cols)
    {
        var lines = new string[rows];
        for (int r = 0; r < rows; r++)
        {
            var line = new char[cols];
            for (int c = 0; c < cols; c++)
            {
                line[c] = columnMajor[r + (c * rows)];
            }

            lines[r] = new string(line);
        }

        return JgsValue.CharMatrix(lines);
    }

    /// <summary>
    /// <c>structfun</c> over a struct's fields asked for <paramref name="wanted"/> outputs (one at
    /// most: the uniform result is an array, the non-uniform one a struct with the same field
    /// names, the one place the family's shape rule differs from cellfun's). Asked for none, each
    /// field's function is asked for none and its first output, if any, is collected (V9.1).
    /// </summary>
    private static JgsValue[] ApplyOverFields(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        if (args.Count < 2 || args[0].Type != JgsType.Function || args[1].Type != JgsType.Struct)
        {
            throw new JgsRuntimeException(line, col, "structfun(f, s) applies a function handle to each field.");
        }

        bool uniform = UniformOutputWanted(args, 2);
        Dictionary<string, JgsValue> fields = args[1].AsStruct;
        var results = new List<JgsValue>();
        var names = new List<string>();
        bool gathering = wanted > 0;
        foreach ((string field, JgsValue value) in fields)
        {
            JgsValue[] answers = CallForOutputs(args[0].AsCallable, [value], Math.Min(wanted, 1), line, col);
            if (wanted == 0 && names.Count == 0)
            {
                gathering = answers.Length > 0;
            }

            if (!gathering)
            {
                names.Add(field);
                continue;
            }

            if (answers.Length == 0)
            {
                throw new JgsRuntimeException(line, col,
                    $"structfun: field '{field}' produced no output, but one was asked for.");
            }

            names.Add(field);
            results.Add(answers[0]);
        }

        if (!gathering)
        {
            return [];
        }

        if (uniform)
        {
            return [JgsRunningDialect.ThreadIsMatlab
                ? JgsMatrix.FromElements(results.ToArray(), results.Count, 1) // a column, as R2025b's structfun answers (open item 116)
                : JgsValue.Array(results.ToArray())];
        }

        var mapped = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
        for (int i = 0; i < names.Count; i++)
        {
            mapped[names[i]] = JgsValue.Share(results[i]); // M2, as cellfun: the field is an entry
        }

        return [JgsValue.Struct(mapped)];
    }

    private static void RegisterApplication(
        JgsEnvironment env, Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define)
    {
        // Declared with its several-output form rather than wrapped later: this registrar runs after
        // the MATLAB one, and that wrapper takes an already-registered name and silently does nothing
        // when there is none. The multi-output form went missing exactly that quietly (M61).
        env.Builtins.Register("arrayfun", JgsValue.Function(new BuiltinFunction(
            "arrayfun",
            (args, line, col) => ApplyOverArrays(args, 1, line, col)[0])
        {
            MultiOutput = ApplyOverArrays,
            TakesOutputCount = true, // a statement asks each element for none (V9.1)
        }));

        Define("bsxfun", (args, line, col) =>
        {
            if (args.Count != 3 || args[0].Type != JgsType.Function)
            {
                throw new JgsRuntimeException(line, col, "bsxfun(f, a, b) applies a function handle pairwise.");
            }

            // Singleton expansion is the one shape rule bsxfun exists to spell out; the same engine
            // now backs the elementwise operators, so bsxfun and '+' cannot disagree about a shape.
            IJgsCallable f = args[0].AsCallable;
            if (args[1].Type != JgsType.Array || args[2].Type != JgsType.Array)
            {
                JgsValue direct = f.Call([args[1], args[2]], line, col);
                return direct;
            }

            return JgsBroadcast.Map(args[1], args[2], "bsxfun", line, col,
                (a, b) => f.Call([a, b], line, col));
        });

        // structfun takes the count like its siblings (V9.1): a statement asks each field's
        // function for none and collects the first output it hands back anyway; a value call
        // asks for one.
        env.Builtins.Register("structfun", JgsValue.Function(new BuiltinFunction(
            "structfun",
            (args, line, col) => ApplyOverFields(args, 1, line, col)[0])
        {
            MultiOutput = ApplyOverFields,
            TakesOutputCount = true,
        }));

        Define("struct2cell", (args, line, col) =>
        {
            Arity("struct2cell", args, 1, line, col);
            if (args[0].Type != JgsType.Struct && JgsRunningDialect.ThreadIsMatlab)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:UndefinedFunction",
                    $"Undefined function 'struct2cell' for input arguments of type '{ClassOf(args[0], JgsDialect.Matlab)}'.");
            }

            if (args[0].Type != JgsType.Struct)
            {
                throw new JgsRuntimeException(line, col, $"struct2cell expects a struct, but got a {args[0].TypeName}.");
            }

            // In the MATLAB dialect the answer is fields by the struct's own size, a scalar's fields
            // a column: n-by-1 for one element, 2-by-1-by-2 for a 1-by-2 array of two fields, 1-by-0-by-0
            // for an empty one with one field (open item 301, ADR 0351, measured). The JGS dialect
            // keeps its row of the first element's values.
            if (JgsRunningDialect.ThreadIsMatlab)
            {
                return StructFieldsByElement(args[0]);
            }

            // M2: every slot is an entry over the struct's own field values, so each takes a share.
            return JgsValue.Cell([.. args[0].AsStruct.Values.Select(JgsValue.Share)]);
        });

        Define("cell2struct", (args, line, col) =>
        {
            if (JgsRunningDialect.ThreadIsMatlab)
            {
                return CellToStructAlong(args, line, col);
            }

            ArityRange("cell2struct", args, 2, 3, line, col);
            if (args[0].Type != JgsType.Cell || args[1].Type != JgsType.Cell)
            {
                throw new JgsRuntimeException(line, col, "cell2struct(values, names) takes two cell arrays.");
            }

            JgsValue[] values = args[0].AsCell;
            JgsValue[] names = args[1].AsCell;
            if (values.Length != names.Length)
            {
                throw new JgsRuntimeException(line, col,
                    $"cell2struct got {values.Length} values for {names.Length} field names.");
            }

            var fields = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i].Type != JgsType.String)
                {
                    throw new JgsRuntimeException(line, col, $"cell2struct: field name {i + 1} is a {names[i].TypeName}, not a string.");
                }

                // A name no field may have is R2025b's refusal, as struct's (open item 202, ADR 0351).
                if (JgsRunningDialect.ThreadIsMatlab && !IsValidFieldName(names[i].AsString))
                {
                    throw names[i].AsString.Length == 0
                        ? new JgsRuntimeException(line, col, "MATLAB:Cell2Struct:NonStringFieldNames", "Field names must be non-empty character vectors or string scalars.")
                        : new JgsRuntimeException(line, col, "MATLAB:Cell2Struct:InvalidFieldName", $"Invalid field name \"{names[i].AsString}\".");
                }

                // Share, not store: the new struct's field and the source cell's slot are two
                // holders of one payload, so a later `c{1}(1) = 7` detaches instead of leaking
                // into `st.f` (the sibling struct2cell and the struct(...) ctor do the same).
                fields[names[i].AsString] = JgsValue.Share(values[i]);
            }

            return JgsValue.Struct(fields);
        });
    }

    /// <summary>
    /// R2025b's <c>cell2struct(c, fields, dim)</c> (open item 317, ADR 0358, probe p317d): the cell's
    /// dimension <c>dim</c> (1 when it is not given) holds the fields, one name a slice, and the struct
    /// array is the cell's size with that dimension taken out, a column when one dimension is left. A
    /// dimension past the cell's own is a slice of one. The names are a cell of char rows, a char
    /// matrix's rows as they stand (a padded row is refused) or a string array.
    /// </summary>
    // audit: mints — both returns build the struct here from new element dictionaries (open item 324, ADR 0371)
    private static JgsValue CellToStructAlong(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count < 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");
        }

        if (args.Count > 3)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:maxrhs", "Too many input arguments.");
        }

        if (args[0].Type != JgsType.Cell)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:Cell2Struct:FirstArgNotACell", "First argument must be a cell array.");
        }

        int dim = 1;
        if (args.Count == 3)
        {
            dim = CellToStructDimension(args[2], line, col);
        }

        string?[] names = CellToStructNames(args[1], line, col);
        int[] own = SizeDims(args[0]);
        int[] dims = [.. own, .. Enumerable.Repeat(1, Math.Max(0, dim - own.Length))];
        int along = dims[dim - 1];
        if (names.Length != along)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:Cell2Struct:NumberOfNamesMismatch",
                "Number of field names must match number of fields in new structure.");
        }

        // A name past namelengthmax is cut with R2025b's warning (ADR 0375).
        for (int i = 0; i < names.Length; i++)
        {
            if (names[i] is { Length: > NameLengthMax } longName && longName != NonVectorFieldName)
            {
                names[i] = FieldNameWithinLimit(longName);
            }
        }

        // Every name is checked before any is compared with another (measured: {'b', 'b', '1a'} is
        // refused for '1a').
        foreach (string? name in names)
        {
            if (name == NonVectorFieldName)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:Cell2Struct:NonStringVector", "Field name must be a character vector or string scalar.");
            }

            if (name is null or { Length: 0 })
            {
                throw new JgsRuntimeException(line, col, "MATLAB:Cell2Struct:NonStringFieldNames", "Field names must be non-empty character vectors or string scalars.");
            }

            if (!IsValidFieldName(name))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:Cell2Struct:InvalidFieldName", $"Invalid field name \"{name}\".");
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? name in names)
        {
            if (!seen.Add(name!))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:DuplicateFieldName", $"Duplicate field name \"{name}\"");
            }
        }

        // The struct's dimensions are the cell's without `dim`; one left over is a column.
        int[] kept = [.. dims.Where((_, i) => i != dim - 1)];
        if (kept.Length == 1)
        {
            kept = [kept[0], 1];
        }

        int count = kept.Aggregate(1, static (a, b) => a * b);
        var elements = new Dictionary<string, JgsValue>[count];
        for (int e = 0; e < count; e++)
        {
            elements[e] = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
        }

        // Each slot of the cell lands in the element its other subscripts name, under the field its
        // subscript along `dim` names; a slot shares its value with the cell (M2, as struct2cell).
        JgsValue[] slots = args[0].AsCell;
        int below = 1;
        for (int i = 0; i < dim - 1; i++)
        {
            below *= dims[i];
        }

        for (int s = 0; s < slots.Length; s++)
        {
            int k = s / below % along;
            int element = (s % below) + (s / (below * along) * below);
            elements[element][names[k]!] = JgsValue.Share(slots[s]);
        }

        if (count == 1)
        {
            return JgsValue.Struct(elements[0]);
        }

        int columns = kept.Skip(1).Aggregate(1, static (a, b) => a * b);
        JgsValue result = JgsValue.StructArray(new JgsStructArray(elements, count == 0 ? [.. names.Select(static n => n!)] : null), kept[0], columns);
        if (kept.Length > 2)
        {
            result.ReshapeDims(kept);
        }

        return result;
    }

    /// <summary>A cell's slot that is a char matrix, which cell2struct refuses in words of its own.</summary>
    private const string NonVectorFieldName = "\u0002";

    /// <summary>
    /// cell2struct's <c>dim</c>, checked as R2025b checks it (probes p317d, p317e): a double, else
    /// <c>badopt</c>; one element (an empty is out of range); finite; whole; at least 1.
    /// </summary>
    private static int CellToStructDimension(JgsValue d, int line, int col)
    {
        if (d.Type is not (JgsType.Number or JgsType.Array) || d.IsStringArray || d.IsCharMatrix || d.IsTime
            || d.NumericClass != JgsNumericClass.Double)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:badopt", "Unknown command option.");
        }

        if (d.Type == JgsType.Array && d.ArrayLength > 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:NonScalarInput", "Size inputs must be scalar.");
        }

        if (d.Type == JgsType.Array && d.ArrayLength == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:Cell2Struct:DimensionNumber", "Dimension number out of range.");
        }

        double asked = d.Type == JgsType.Array ? d.ElementAt(0).AsNumber : d.AsNumber;
        if (double.IsNaN(asked) || double.IsInfinity(asked))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:nonaninf", "NaN and Inf not allowed.");
        }

        if (asked != Math.Floor(asked))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:NonIntegerInput", "Size inputs must be integers.");
        }

        return asked < 1
            ? throw new JgsRuntimeException(line, col, "MATLAB:Cell2Struct:DimensionNumber", "Dimension number out of range.")
            : (int)Math.Min(asked, int.MaxValue);
    }

    /// <summary>
    /// cell2struct's names (probes p317d, p317e): a cell's char rows (any other slot is null, a char
    /// matrix <see cref="NonVectorFieldName"/>); a char matrix's rows as they stand, padding and all; a
    /// string array as the char matrix <c>char</c> makes of it, so <c>""</c> names nothing.
    /// </summary>
    private static string?[] CellToStructNames(JgsValue given, int line, int col)
    {
        if (given.Type == JgsType.Cell)
        {
            return Array.ConvertAll(given.AsCell, static e =>
                e.Type == JgsType.String && !e.IsCharMatrix ? e.AsString
                : IsEmptyCharRow(e) ? string.Empty
                : e.IsCharMatrix ? NonVectorFieldName
                : null);
        }

        if (given.IsStringArray)
        {
            string[] texts = [.. Enumerable.Range(0, given.ArrayLength).Select(i => given.ElementAt(i).AsString)];
            if (Array.Exists(texts, IsMissingText))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:string:MissingNotSupported", "<missing> string element not supported.");
            }

            int width = texts.Length == 0 ? 0 : texts.Max(static t => t.Length);
            return texts.Length == 1 && width == 0 ? [] : [.. texts.Select(t => t.PadRight(width))];
        }

        if (given.Type == JgsType.String && !given.IsCharMatrix)
        {
            return given.AsString.Length == 0 ? [] : [given.AsString];
        }

        if (given.IsCharMatrix)
        {
            return given.CharMatrixRows();
        }

        throw new JgsRuntimeException(line, col, "MATLAB:badopt", "Unknown command option.");
    }

    /// <summary>
    /// R2025b's <c>struct2cell</c>: one row a field, in the struct's field order, and the struct's own
    /// dimensions after it, so element k's values are column k (open item 301, ADR 0351). Each slot
    /// is an entry over the struct's field value and takes a share (M2).
    /// </summary>
    private static JgsValue StructFieldsByElement(JgsValue value)
    {
        JgsStructArray payload = value.AsStructArray;
        string[] names = payload.FieldNames;
        var slots = new JgsValue[names.Length * payload.Length];
        for (int e = 0; e < payload.Length; e++)
        {
            Dictionary<string, JgsValue> element = payload.Elements[e];
            for (int f = 0; f < names.Length; f++)
            {
                slots[(e * names.Length) + f] = element.TryGetValue(names[f], out JgsValue? held)
                    ? JgsValue.Share(held)
                    : JgsEmpty.Zero();
            }
        }

        int[] shape = value.IsNd ? value.Dims : [value.Rows, value.Cols];
        JgsValue cells = JgsValue.Cell(slots);
        cells.ReshapeDims([names.Length, .. shape]);
        return cells;
    }

    /// <summary>Reads the trailing 'UniformOutput' switch the apply family shares.</summary>
    private static bool UniformOutputWanted(IReadOnlyList<JgsValue> args, int from)
    {
        for (int i = from; i + 1 < args.Count; i++)
        {
            if (args[i].Type == JgsType.String
                && string.Equals(args[i].AsString, "UniformOutput", StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1].IsTruthy;
            }
        }

        return true;
    }

    /// <summary>A value's elements as a boxed list; a scalar is a one-element list.</summary>
    /// <summary>
    /// Whether <c>args[i]</c> starts the option tail: text naming an option with a value after it. A
    /// char array otherwise is an array to walk, as R2025b walks it (arrayfun(@(c) double(c), 'ab') is
    /// [97 98]; a trailing 'uniformoutput' with no value is one more array, and 'UniformOutput' alone
    /// is walked; measured 2026-11-07).
    /// </summary>
    private static bool IsArrayOptionName(IReadOnlyList<JgsValue> args, int i) =>
        args[i].Type == JgsType.String && !args[i].IsStringArray && !args[i].IsCharMatrix && i + 1 < args.Count
        && (args[i].AsString.Equals("UniformOutput", StringComparison.OrdinalIgnoreCase)
            || args[i].AsString.Equals("ErrorHandler", StringComparison.OrdinalIgnoreCase));

    private static JgsValue[] ElementsOf(string name, JgsValue value) => value.Type switch
    {
        JgsType.Array when value.IsCategorical => Elements(value), // one-element categoricals (open item 115)
        // A char array is walked one character at a time, a char matrix column by column (R2025b, measured 2026-11-07).
        JgsType.Array when value.IsCharMatrix => [.. value.CharMatrixText().Select(static c => JgsValue.Str(c.ToString()))],
        JgsType.Array => value.BoxedElements(),
        JgsType.Cell => value.AsCell,
        JgsType.String when !value.IsStringArray => [.. value.AsString.Select(static c => JgsValue.Str(c.ToString()))],

        // A struct array walks element by element (M65), so arrayfun(@(s) s.a, stats) works — the
        // idiom for pulling one measurement out of a regionprops result.
        JgsType.Struct => StructElementValues(value),
        JgsType.Object => ObjectElementValues(value), // an array of objects, element by element (open item 116)
        _ => [value],
    };

    /// <summary>Each element of a struct array as a 1-by-1 struct value of its own.</summary>
    private static JgsValue[] StructElementValues(JgsValue value)
    {
        JgsStructArray payload = value.AsStructArray;
        var elements = new JgsValue[payload.Length];
        for (int i = 0; i < elements.Length; i++)
        {
            elements[i] = JgsValue.Struct(payload.Elements[i]);
        }

        return elements;
    }

    // --- Running statistics -----------------------------------------------------------------------

    private static void RegisterRunningStatistics(Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define)
    {
        void Running(string name, Func<double, double, double> pick) =>
            Define(name, (args, line, col) =>
            {
                Arity(name, args, 1, line, col);
                double[] values = ToDoubles(name, args[0], line, col);
                var running = new double[values.Length];
                for (int i = 0; i < values.Length; i++)
                {
                    running[i] = i == 0 ? values[0] : pick(running[i - 1], values[i]);
                }

                return Numbers(running);
            });

        Running("cummax", Math.Max);
        Running("cummin", Math.Min);
    }

    // --- Random draws -----------------------------------------------------------------------------

    /// <summary>
    /// Registers <c>rng</c> (M52). Declared against the scope rather than through the local
    /// <c>Define</c> because it needs two flags: it auto-calls on its bare name, so <c>s = rng</c> is a
    /// state rather than the builtin itself, and it prints nothing when a statement seeds the stream.
    /// </summary>
    private static void RegisterRng(JgsEnvironment env, JgsRandomSource random)
    {
        // rng(seed) — and the query/restore pair that lets a script put the stream back where it was.
        // The state is two plain numbers rather than MATLAB's 625-element vector, because that vector
        // is the Mersenne Twister's internals and this is not that generator; see JgsRandomSource.
        JgsValue Rng(IReadOnlyList<JgsValue> args, int line, int col)
        {
            ArityRange("rng", args, 0, 2, line, col);

            if (args.Count == 0)
            {
                return RngState(random);
            }

            if (args.Count == 2)
            {
                // The second argument names the generator. One is offered, and a script asking for
                // another gets told so rather than quietly getting this one.
                string generator = Str("rng", args, 1, line, col);
                if (!string.Equals(generator, "twister", StringComparison.OrdinalIgnoreCase))
                {
                    throw new JgsRuntimeException(line, col,
                        $"rng: generator '{generator}' is not available (only 'twister').");
                }
            }

            switch (args[0].Type)
            {
                case JgsType.Number:
                {
                    double seed = args[0].AsNumber;
                    if (seed != System.Math.Floor(seed) || seed < 0 || seed > uint.MaxValue)
                    {
                        throw new JgsRuntimeException(line, col,
                            "rng: a seed is a whole number from 0 to 2^32-1.");
                    }

                    random.Reset(unchecked((int)(uint)seed));
                    return JgsValue.Null;
                }

                case JgsType.String:
                {
                    string word = args[0].AsString;
                    if (string.Equals(word, "default", StringComparison.OrdinalIgnoreCase))
                    {
                        random.Reset(0);
                        return JgsValue.Null;
                    }

                    if (string.Equals(word, "shuffle", StringComparison.OrdinalIgnoreCase))
                    {
                        random.Shuffle();
                        return JgsValue.Null;
                    }

                    throw new JgsRuntimeException(line, col,
                        $"rng: unknown option '{word}' (options: 'default', 'shuffle').");
                }

                case JgsType.Struct:
                {
                    // rng(s), where s came from a previous `s = rng`.
                    IReadOnlyDictionary<string, JgsValue> fields = args[0].AsStruct;
                    if (!fields.TryGetValue("Seed", out JgsValue? seed)
                        || !fields.TryGetValue("Draws", out JgsValue? draws)
                        || seed.Type != JgsType.Number
                        || draws.Type != JgsType.Number)
                    {
                        throw new JgsRuntimeException(line, col,
                            "rng: that struct did not come from rng — it needs Seed and Draws.");
                    }

                    random.Restore((unchecked((int)(uint)seed.AsNumber), (long)draws.AsNumber));
                    return JgsValue.Null;
                }

                default:
                    throw new JgsRuntimeException(line, col,
                        $"rng takes a seed, 'default', 'shuffle', or a saved state, but got a {args[0].TypeName}.");
            }
        }

        env.Builtins.Register("rng", JgsValue.Function(
            new BuiltinFunction("rng", Rng) { AutoCallsBare = true, BindsAnsAsStatement = false }));
    }

    /// <summary>The stream's position as a script sees it: which generator, which seed, how far in.</summary>
    private static JgsValue RngState(JgsRandomSource random)
    {
        (int seed, long draws) = random.Snapshot();
        return JgsValue.Struct(new Dictionary<string, JgsValue>(StringComparer.Ordinal)
        {
            ["Type"] = JgsValue.Str(random.Kind),
            ["Seed"] = JgsValue.Number(unchecked((uint)seed)),
            ["Draws"] = JgsValue.Number(draws),
        });
    }

    private static void RegisterRandomDraws(
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define, JgsRandomSource random)
    {

        Define("randi", (args, line, col) =>
        {
            ArityRange("randi", args, 1, int.MaxValue, line, col);

            // A trailing class name says what the numbers come back as. It is peeled off first so the
            // shape arguments below never have to wonder whether their last slot is a size or a word.
            (args, JgsNumericClass? asClass, bool asLogical) = DrawnClass("randi", args, line, col);

            // randi(imax) draws from 1..imax; randi([lo hi]) from the range it names.
            int low = 1;
            int high;
            if (args[0].Type == JgsType.Array)
            {
                double[] bounds = ToDoubles("randi", args[0], line, col);
                if (bounds.Length != 2)
                {
                    throw new JgsRuntimeException(line, col, "randi: a range is [low high].");
                }

                low = (int)bounds[0];
                high = (int)bounds[1];
            }
            else
            {
                high = Count("randi", args, 0, line, col);
            }

            if (high < low)
            {
                throw new JgsRuntimeException(line, col, "randi: the range is empty.");
            }

            JgsValue Tagged(JgsValue drawn)
            {
                if (asLogical)
                {
                    return MapToBool("randi", drawn, static x => x != 0, line, col);
                }

                if (asClass is { } numericClass)
                {
                    drawn.SetNumericClass(numericClass);
                }

                return drawn;
            }

            if (args.Count == 1)
            {
                return Tagged(JgsValue.Number(random.Next(low, high + 1)));
            }

            // Everything after the range is the requested shape: (n), (r, c, …), or a size vector
            // (randi([0 1], size(A))), any number of dimensions.
            var sizeArgs = new JgsValue[args.Count - 1];
            for (int i = 1; i < args.Count; i++)
            {
                sizeArgs[i - 1] = args[i];
            }

            int[] dims = SquareDims("randi", sizeArgs, line, col);
            long total = 1;
            foreach (int dim in dims)
            {
                total *= dim;
            }

            if (Array.TrueForAll(dims, static d => d == 1))
            {
                return Tagged(JgsValue.Number(random.Next(low, high + 1)));
            }

            var flat = new double[total];
            for (int i = 0; i < flat.Length; i++)
            {
                flat[i] = random.Next(low, high + 1);
            }

            return Tagged(JgsMatrix.FromColumnMajorDims(flat, dims));
        });

        Define("randperm", (args, line, col) =>
        {
            ArityRange("randperm", args, 1, 2, line, col);
            int n = Count("randperm", args, 0, line, col);
            int wanted = args.Count == 2 ? Count("randperm", args, 1, line, col) : n;
            if (wanted < 0 || wanted > n)
            {
                throw new JgsRuntimeException(line, col, $"randperm cannot take {wanted} values out of {n}.");
            }

            var order = new double[n];
            for (int i = 0; i < n; i++)
            {
                order[i] = i + 1; // randperm is 1-based in both dialects: it permutes 1..n by definition
            }

            for (int i = n - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }

            return Numbers(order[..wanted]);
        });
    }

    // --- Rearrangement ----------------------------------------------------------------------------

    /// <summary>
    /// MATLAB's <c>accumarray(subs, vals, sz, fun, fillval)</c> (open item 7, measured in R2025b): each
    /// row of <c>subs</c> is one subscript, so a column gives a column as long as its largest
    /// subscript (a size must then be <c>[N 1]</c>), a matrix with k columns gives a k-dimensional
    /// array, and a row is one subscript of as many dimensions as it is long. <c>vals</c> is a scalar
    /// or one value a row; a function sees each bin's values as a column.
    /// </summary>
    private static JgsValue MatlabAccumArray(IReadOnlyList<JgsValue> args, int line, int col)
    {
        // A cell of subscript vectors is the matrix of their columns (open item 387, ADR 0415).
        if (args[0].Type == JgsType.Cell)
        {
            int vectors = args[0].AsCell.Length;
            args = AccumCellSubscripts(args, line, col);

            // Two or more empty vectors and no size are R2025b's 0-by-0 ({zeros(0,1), zeros(0,1)}).
            if (vectors > 1 && args[0].Type == JgsType.Array && args[0].ArrayLength == 0
                && (args.Count < 3 || (args[2].Type == JgsType.Array && args[2].ArrayLength == 0)))
            {
                JgsValue none = MatlabAccumArray(args, line, col);
                if (none.Type == JgsType.Array && none.ArrayLength == 0)
                {
                    none.Reshape(0, 0);
                }

                return none;
            }
        }

        JgsValue subs = args[0];

        // A packed column of subscripts beside one packed value a row, with nothing else asked: one
        // pass over both where they lie (I6, ADR 0327), the bins summed in arrival order as below.
        if (args.Count == 2 && JgsSetKernels.Enabled
            && JgsSetKernels.IsPlainDoubles(subs) && JgsSetKernels.IsPlainDoubles(args[1])
            && JgsMatrix.ColCount(subs) == 1 && args[1].ArrayLength == subs.ArrayLength
            && JgsSetKernels.TrySumIntoBins(subs.AsBuffer, args[1].AsBuffer) is { } summed)
        {
            GC.KeepAlive(subs);
            GC.KeepAlive(args[1]);
            JgsSetKernels.Took();
            return JgsMatrix.FromColumnMajorDims(summed, [summed.Length, 1]);
        }

        double[] flat = ToDoubles("accumarray", subs, line, col);
        int rows = subs.Type == JgsType.Array ? JgsMatrix.RowCount(subs) : 1;
        int dimsCount = subs.Type == JgsType.Array && rows > 0 ? flat.Length / rows : 1;
        if (subs.Type == JgsType.Array && JgsMatrix.ColCount(subs) == 1)
        {
            dimsCount = 1; // a column (an empty one included) is one subscript a row
        }

        int count = dimsCount == 0 ? 0 : flat.Length / dimsCount;

        // Complex values reach a function as complex bins (open item 368, ADR 0397) and are summed
        // as complex numbers without one (open item 378, ADR 0407).
        System.Numerics.Complex[]? complexValues = IsComplexDense(args[1])
            ? (args[1].Type == JgsType.Complex ? Enumerable.Repeat(args[1].AsComplex, count).ToArray() : ColumnComplex("accumarray", args[1], line, col))
            : null;
        double[] values = complexValues is not null ? Array.ConvertAll(complexValues, static z => z.Real)
            : args[1].Type is JgsType.Number or JgsType.Bool
            ? Enumerable.Repeat(args[1].AsNumber, count).ToArray()
            : args[1].Type == JgsType.String
            ? (args[1].AsString.Length == 1 ? Enumerable.Repeat((double)args[1].AsString[0], count).ToArray() : Array.ConvertAll(args[1].AsString.ToCharArray(), static c => (double)c))
            : ToDoubles("accumarray", args[1], line, col);
        if (values.Length != count)
        {
            throw new JgsRuntimeException(line, col, $"accumarray got {count} subscripts for {values.Length} values.");
        }

        var extent = new int[System.Math.Max(dimsCount, 1)];
        foreach (double subscript in flat)
        {
            if (subscript < 1 || subscript != Math.Floor(subscript))
            {
                throw new JgsRuntimeException(line, col, "accumarray subscripts are whole numbers from 1 up.");
            }
        }

        for (int r = 0; r < count; r++)
        {
            for (int d = 0; d < dimsCount; d++)
            {
                extent[d] = System.Math.Max(extent[d], (int)flat[(d * count) + r]);
            }
        }

        if (args.Count >= 3 && !(args[2].Type == JgsType.Array && args[2].ArrayLength == 0))
        {
            double[] size = ToDoubles("accumarray", args[2], line, col);
            if (dimsCount == 1 && (size.Length != 2 || size[1] != 1))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:accumarray:badSzInputVecInd",
                    "If the first input is a column vector, then the third input must be of the form [N 1].");
            }

            for (int d = 0; d < extent.Length && d < size.Length; d++)
            {
                extent[d] = System.Math.Max(extent[d], (int)size[d]);
            }
        }

        int[] dims = dimsCount == 1 ? [extent[0], 1] : extent;
        int total = 1;
        foreach (int e in dims)
        {
            total *= e;
        }

        int Linear(int r)
        {
            int at = 0;
            int stride = 1;
            for (int d = 0; d < dimsCount; d++)
            {
                at += ((int)flat[(d * count) + r] - 1) * stride;
                stride *= dims[d];
            }

            return at;
        }

        IJgsCallable? reducer = args.Count >= 4 && args[3].Type == JgsType.Function ? args[3].AsCallable : null;

        // A cell fill is one element, the fill of a function that answers cells; an empty cell is the
        // default fill, and a larger one is refused (open item 368, ADR 0397; oi368 ac_cell_fill_*).
        JgsValue? cellFill = null;
        if (args.Count >= 5 && args[4].Type == JgsType.Cell)
        {
            JgsValue[] parts = args[4].AsCell;
            if (parts.Length > 1)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:accumarray:nonscalarOrSparseFillvalInput", "Fifth input must be a full scalar.");
            }

            cellFill = parts.Length == 1 ? parts[0] : null;
        }

        bool emptyFill = args.Count >= 5 && args[4].Type == JgsType.Array && args[4].ArrayLength == 0;
        if (args.Count >= 5 && args[4].Type == JgsType.Array && args[4].ArrayLength > 1 && !args[4].IsCharMatrix && !args[4].IsStringArray)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:accumarray:nonscalarOrSparseFillvalInput", "Fifth input must be a full scalar.");
        }
        // A numeric, logical or char fill (a one-character text its code); its class must be the
        // answer's (open item 378, ADR 0407).
        JgsValue? fillGiven = args.Count >= 5 && args[4].Type != JgsType.Cell && !emptyFill ? args[4] : null;
        if (fillGiven is { Type: JgsType.String } && fillGiven.AsString.Length != 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:accumarray:nonscalarOrSparseFillvalInput", "Fifth input must be a full scalar.");
        }

        double fill = fillGiven is null ? 0 : fillGiven.Type == JgsType.String ? fillGiven.AsString[0] : Num("accumarray", args, 4, line, col);
        string? fillClass = fillGiven is null ? null : MemberClassName(fillGiven);
        if (cellFill is not null && reducer is null)
        {
            throw AccumFillClassMismatch(args, line, col);
        }

        // Single values accumulate in single, in arrival order, and answer single; a function sees
        // each bin as a single column (open item 353, ADR 0394; p9b ac_single*). Without a function
        // any other values answer double (open item 378, ADR 0407).
        bool singleValues = args[1].NumericClass == JgsNumericClass.Single && !IsLogicalValue(args[1])
            && !args[1].IsCharMatrix && args[1].Type != JgsType.String;
        string answerClass = singleValues ? "single" : "double";
        var answer = new double[total];
        double[]? answerIm = null;
        Array.Fill(answer, fill);
        if (reducer is null)
        {
            var touched = new bool[total];
            if (complexValues is not null)
            {
                answerIm = new double[total];
            }

            for (int r = 0; r < count; r++)
            {
                int bin = Linear(r);
                answer[bin] = !touched[bin] ? values[r] : singleValues ? (float)answer[bin] + (float)values[r] : answer[bin] + values[r];
                if (answerIm is not null)
                {
                    double im = complexValues![r].Imaginary;
                    answerIm[bin] = !touched[bin] ? im : singleValues ? (float)answerIm[bin] + (float)im : answerIm[bin] + im;
                }

                touched[bin] = true;
            }
        }
        else
        {
            var buckets = new List<int>?[total];
            for (int r = 0; r < count; r++)
            {
                (buckets[Linear(r)] ??= []).Add(r);
            }

            // Each bin reaches the function as a column of the values' class, in arrival order. A
            // function whose first answer is a cell makes the answer a cell array: every answer must
            // then be one cell, an empty bin holds the cell fill's element or [] (open item 368,
            // ADR 0397; oi368 ac_cell_*).
            JgsValue[]? cells = null;
            bool first = true;
            bool charValues = args[1].Type == JgsType.String || args[1].IsCharMatrix;
            for (int bin = 0; bin < total; bin++)
            {
                if (buckets[bin] is not { } rowsIn)
                {
                    continue;
                }

                JgsValue outcome = reducer.Call([AccumBinColumn(args[1], values, complexValues, rowsIn)], line, col);
                if (first && outcome.Type == JgsType.Cell)
                {
                    cells = new JgsValue[total];
                }

                if ((cells is not null) != (outcome.Type == JgsType.Cell))
                {
                    throw AccumFillClassMismatch(args, line, col);
                }

                if (cells is not null)
                {
                    JgsValue[] held = outcome.AsCell;
                    if (held.Length != 1)
                    {
                        throw new JgsRuntimeException(line, col, "MATLAB:accumarray:nonscalarFunOutput",
                            $"The function '{AccumFunctionText(args, line, col)}' returned a non-scalar value.");
                    }

                    first = false;
                    cells[bin] = held[0];
                    JgsHolders.Share(held[0]); // the answer is a second holder of the element
                    continue;
                }

                if (outcome.Type == JgsType.Struct || outcome.IsStringArray)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:accumarray:badFunOutputClass",
                        $"The function '{AccumFunctionText(args, line, col)}' returned a value that was not numeric, logical, char, or a cell.");
                }

                // Every answer is one element of the first answer's class, which is the answer's
                // class (open item 378, ADR 0407; oi378 ac_*).
                if (AccumScalarAnswer(outcome) is not { } one)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:accumarray:nonscalarFunOutput",
                        $"The function '{AccumFunctionText(args, line, col)}' returned a non-scalar value.");
                }

                // R2025b's accumarray takes a named max or min itself and keeps char values char
                // (oi378 ac_f2_char); an anonymous @(x) max(x) answers max's double.
                string outcomeClass = charValues && AccumFunctionText(args, line, col) is "max" or "min" ? "char" : MemberClassName(outcome);
                if (first)
                {
                    first = false;
                    answerClass = outcomeClass;
                }
                else if (outcomeClass != answerClass)
                {
                    throw AccumFillClassMismatch(args, line, col);
                }

                answer[bin] = one.Real;
                if (one.Imaginary != 0)
                {
                    (answerIm ??= new double[total])[bin] = one.Imaginary;
                }
            }

            // No bin called the function: sum (named or left out) answers the values' sum class, any
            // other function the fill's class, else double (open item 378, ADR 0407; oi378 ac_nb_*).
            if (first && cellFill is null)
            {
                answerClass = AccumFunctionText(args, line, col) == "sum" ? answerClass : fillClass ?? "double";
            }

            // No bin called the function: a cell fill decides the class (oi368 ac_cell_empty_subs_fill).
            if (first && cellFill is not null)
            {
                cells = new JgsValue[total];
            }

            if (cells is not null)
            {
                if (args.Count >= 5 && args[4].Type != JgsType.Cell && !emptyFill)
                {
                    throw AccumFillClassMismatch(args, line, col);
                }

                for (int bin = 0; bin < total; bin++)
                {
                    if (cells[bin] is null && cellFill is not null)
                    {
                        JgsHolders.Share(cellFill); // the fill's cell still holds it
                    }

                    cells[bin] ??= cellFill ?? JgsEmpty.Shaped(0, 0);
                }

                JgsValue binned = JgsValue.Cell(cells);
                binned.ReshapeDims(dims);
                return binned;
            }

            if (cellFill is not null)
            {
                throw AccumFillClassMismatch(args, line, col);
            }
        }

        // A fill of another class than the answer's is refused (p9b ac_single_fill; open item 378,
        // ADR 0407): accumarray([1; 3], single([1; 2]), [], [], 7), an int8 fill beside sum's double.
        if (fillClass is not null && fillClass != answerClass)
        {
            throw AccumFillClassMismatch(args, line, col);
        }

        return AccumAnswerOfClass(answer, answerIm, dims, answerClass);
    }

    /// <summary>
    /// A function's answer for one bin as one number, or null when it is not one element (an empty
    /// or longer array, a text of other than one character).
    /// </summary>
    private static System.Numerics.Complex? AccumScalarAnswer(JgsValue outcome)
    {
        JgsValue one = outcome;
        if (outcome.Type == JgsType.Array)
        {
            if (outcome.ArrayLength != 1 || outcome.IsStringArray)
            {
                return null;
            }

            one = outcome.ElementAt(0);
        }

        return one.Type switch
        {
            JgsType.Number or JgsType.Bool => new System.Numerics.Complex(one.AsNumber, 0),
            JgsType.Complex => one.AsComplex,
            JgsType.String when one.AsString.Length == 1 => new System.Numerics.Complex(one.AsString[0], 0),
            _ => null,
        };
    }

    /// <summary>
    /// accumarray's bins in the answer's class: double or single (complex where a bin is), an
    /// integer class, logical or char (open item 378, ADR 0407).
    /// </summary>
    private static JgsValue AccumAnswerOfClass(double[] answer, double[]? answerIm, int[] dims, string answerClass)
    {
        if (answerClass == "char")
        {
            return dims.Length == 2 && dims[0] == 1 && answer.Length > 0
                ? JgsValue.Str(new string(Array.ConvertAll(answer, static v => (char)v)))
                : JgsMatrix.FromColumnMajorDims(answer, dims).MarkCharMatrix();
        }

        JgsValue accumulated;
        if (answerIm is not null && Array.Exists(answerIm, static v => v != 0))
        {
            var mixed = new System.Numerics.Complex[answer.Length];
            for (int k = 0; k < mixed.Length; k++)
            {
                mixed[k] = new System.Numerics.Complex(answer[k], answerIm[k]);
            }

            accumulated = mixed.Length == 1 ? JgsValue.ComplexNum(mixed[0]) : ComplexStorage(mixed, dims, preserveComplex: true);
        }
        else
        {
            accumulated = JgsMatrix.FromColumnMajorDims(answer, dims);
        }

        return answerClass switch
        {
            "double" => accumulated,
            "logical" => AsMask(accumulated),
            "single" => JgsNumericClasses.Stamp(accumulated, JgsNumericClass.Single),
            _ => Enum.TryParse(answerClass, ignoreCase: true, out JgsNumericClass kind)
                ? JgsNumericClasses.Stamp(accumulated, kind) : accumulated,
        };
    }

    /// <summary>
    /// The function as R2025b's accumarray names it in a message: an anonymous function as written,
    /// a named one without its @, <c>sum</c> when none was given.
    /// </summary>
    private static string AccumFunctionText(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count < 4 || args[3].Type != JgsType.Function)
        {
            return "sum";
        }

        string text = SourceTextOf("accumarray", args[3], line, col, matlab: true);
        return text.StartsWith("@(", StringComparison.Ordinal) ? text : text.TrimStart('@');
    }

    private static JgsRuntimeException AccumFillClassMismatch(IReadOnlyList<JgsValue> args, int line, int col) =>
        new(line, col, "MATLAB:accumarray:inconsistentFillvalAndFunOutput",
            $"Fifth input and output from the function '{AccumFunctionText(args, line, col)}' did not have the same class.");

    /// <summary>
    /// One bin's values as the column a function sees, in the values' class: double, single, an
    /// integer class, logical, char, or complex (real where the bin's imaginary parts are all zero).
    /// </summary>
    private static JgsValue AccumBinColumn(JgsValue given, double[] values, System.Numerics.Complex[]? complexValues, List<int> rowsIn)
    {
        int n = rowsIn.Count;
        if (complexValues is not null)
        {
            var group = new System.Numerics.Complex[n];
            bool imaginary = false;
            for (int k = 0; k < n; k++)
            {
                group[k] = complexValues[rowsIn[k]];
                imaginary |= group[k].Imaginary != 0;
            }

            JgsValue mixed = imaginary
                ? ComplexStorage(group, [n, 1], preserveComplex: true)
                : JgsMatrix.FromColumnMajor(Array.ConvertAll(group, static z => z.Real), n, 1);
            return given.NumericClass == JgsNumericClass.Single ? JgsNumericClasses.Stamp(mixed, JgsNumericClass.Single) : mixed;
        }

        var picked = new double[n];
        for (int k = 0; k < n; k++)
        {
            picked[k] = values[rowsIn[k]];
        }

        if (given.IsCharMatrix || given.Type == JgsType.String)
        {
            return CharMatrixOf(new string(Array.ConvertAll(picked, static v => (char)v)), n, 1);
        }

        JgsValue column = JgsMatrix.FromColumnMajor(picked, n, 1);
        if (IsLogicalValue(given))
        {
            return AsMask(column);
        }

        JgsNumericClass kind = given.NumericClass;
        return kind == JgsNumericClass.Double ? column : JgsNumericClasses.Stamp(column, kind);
    }

    private static void RegisterRearrangements(Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define, JgsRunningDialect dialect)
    {
        // circshift(A, k), circshift(A, k, dim) and circshift(A, [k1 k2 …]): every form is the same
        // rotation applied to one dimension, so the third form is the first one repeated. The default
        // dimension is MATLAB's first non-singleton, which is what makes a vector shift along itself
        // and a matrix shift its rows without either being a special case.
        Define("circshift", (args, line, col) =>
        {
            ArityRange("circshift", args, 2, 3, line, col);
            if (args[0].Type == JgsType.Array && args[0].ArrayLength == 0)
            {
                return args[0];
            }

            // SizeDims and not JgsMatrix.DimsOf, which answers about an array and reads a bare
            // number as the 1-by-0 it is not: circshift(7, 0) came back empty, and so did every
            // shift of a scalar (M137).
            int[] dims = SizeDims(args[0]);
            double[] flat = FlattenColumnMajor("circshift", args[0], line, col);
            double[] by = NumericVector("circshift", args[1], line, col);

            if (args.Count == 3)
            {
                if (by.Length != 1)
                {
                    throw new JgsRuntimeException(line, col,
                        "circshift: naming a dimension shifts along that one, so it takes a single amount.");
                }

                flat = RotateAlong(flat, dims, Count("circshift", args, 2, line, col), (int)by[0], line, col);
            }
            else if (by.Length == 1)
            {
                flat = RotateAlong(flat, dims, JgsMatrix.DefaultDim(dims), (int)by[0], line, col);
            }
            else
            {
                for (int d = 0; d < by.Length; d++)
                {
                    flat = RotateAlong(flat, dims, d + 1, (int)by[d], line, col);
                }
            }

            return JgsMatrix.FromColumnMajorDims(flat, dims);
        });

        Define("rot90", (args, line, col) =>
        {
            ArityRange("rot90", args, 1, 2, line, col);
            double[,] a = RectOf("rot90", args[0], line, col);
            int quarters = ((args.Count == 2 ? Count("rot90", args, 1, line, col) : 1) % 4 + 4) % 4;
            for (int turn = 0; turn < quarters; turn++)
            {
                int rows = a.GetLength(0);
                int cols = a.GetLength(1);
                var turned = new double[cols, rows];
                for (int r = 0; r < rows; r++)
                {
                    for (int c = 0; c < cols; c++)
                    {
                        // One counter-clockwise quarter turn: the last column becomes the first row.
                        turned[cols - 1 - c, r] = a[r, c];
                    }
                }

                a = turned;
            }

            return FromRect(a);
        });

        Define("accumarray", (args, line, col) =>
        {
            ArityRange("accumarray", args, 2, 5, line, col);
            if (dialect.IsMatlab)
            {
                return MatlabAccumArray(args, line, col);
            }

            double[] subscripts = ToDoubles("accumarray", args[0], line, col);
            double[] values = args[1].Type is JgsType.Number or JgsType.Bool
                ? Enumerable.Repeat(args[1].AsNumber, subscripts.Length).ToArray()
                : ToDoubles("accumarray", args[1], line, col);
            if (values.Length != subscripts.Length)
            {
                throw new JgsRuntimeException(line, col,
                    $"accumarray got {subscripts.Length} subscripts for {values.Length} values.");
            }

            int size = 0;
            foreach (double subscript in subscripts)
            {
                if (subscript < 1 || subscript != Math.Floor(subscript))
                {
                    throw new JgsRuntimeException(line, col, "accumarray subscripts are whole numbers from 1 up.");
                }

                size = Math.Max(size, (int)subscript);
            }

            if (args.Count >= 3 && args[2].Type is JgsType.Number or JgsType.Bool)
            {
                size = Math.Max(size, (int)args[2].AsNumber);
            }
            else if (args.Count >= 3 && args[2].Type == JgsType.Array)
            {
                double[] shape = ToDoubles("accumarray", args[2], line, col);
                size = Math.Max(size, (int)shape[0]);
            }

            // With a function handle each bin's values are collected and handed over together;
            // without one the bins simply sum, which is what accumarray is nearly always used for.
            IJgsCallable? reducer = args.Count >= 4 && args[3].Type == JgsType.Function ? args[3].AsCallable : null;
            double fill = args.Count >= 5 ? Num("accumarray", args, 4, line, col) : 0;

            if (reducer is null)
            {
                var sums = new double[size];
                Array.Fill(sums, fill);
                var touched = new bool[size];
                for (int i = 0; i < subscripts.Length; i++)
                {
                    int bin = (int)subscripts[i] - 1;
                    sums[bin] = touched[bin] ? sums[bin] + values[i] : values[i];
                    touched[bin] = true;
                }

                return Numbers(sums);
            }

            var buckets = new List<double>[size];
            for (int i = 0; i < subscripts.Length; i++)
            {
                int bin = (int)subscripts[i] - 1;
                (buckets[bin] ??= new List<double>()).Add(values[i]);
            }

            var reduced = new double[size];
            for (int bin = 0; bin < size; bin++)
            {
                if (buckets[bin] is null)
                {
                    reduced[bin] = fill;
                    continue;
                }

                JgsValue outcome = reducer.Call([Numbers(buckets[bin]!.ToArray())], line, col);
                reduced[bin] = outcome.Type is JgsType.Number or JgsType.Bool
                    ? outcome.AsNumber
                    : throw new JgsRuntimeException(line, col, "accumarray: the function must return one number per bin.");
            }

            return Numbers(reduced);
        });
    }

    /// <summary>
    /// Peels a trailing class name off a random-draw call — <c>randi(10, 1, 5, 'int32')</c>, or
    /// <c>'like'</c> followed by a value whose class to copy — and hands back the arguments without
    /// it, so the shape arguments behind it never have to tell a size from a word.
    /// </summary>
    private static (IReadOnlyList<JgsValue> Args, JgsNumericClass? Class, bool Logical) DrawnClass(
        string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count >= 3 && args[^2].Type == JgsType.String
            && string.Equals(args[^2].AsString, "like", StringComparison.OrdinalIgnoreCase))
        {
            // 'like' copies a prototype's class rather than naming one, which is how a script keeps a
            // draw in whatever class the data it is about to join already uses.
            JgsValue prototype = args[^1];
            bool copyLogical = IsLogicalValue(prototype);
            return (args.Take(args.Count - 2).ToArray(), copyLogical ? null : prototype.NumericClass, copyLogical);
        }

        if (args.Count >= 2 && args[^1].Type == JgsType.String)
        {
            string word = args[^1].AsString;
            JgsValue[] trimmed = args.Take(args.Count - 1).ToArray();
            if (string.Equals(word, "logical", StringComparison.OrdinalIgnoreCase))
            {
                return (trimmed, null, true);
            }

            return JgsNumericClasses.Parse(word) is { } numericClass
                ? (trimmed, numericClass, false)
                : throw new JgsRuntimeException(line, col, $"{name}: JGraph has no '{word}' class.");
        }

        return (args, null, false);
    }

    /// <summary>
    /// One dimension's worth of rotation over column-major storage, wrapping around. Reading the
    /// slices through <see cref="JgsMatrix.SlicesAlong"/> rather than indexing by hand is what lets
    /// circshift take a vector of amounts: shifting several dimensions is this, several times.
    /// </summary>
    private static double[] RotateAlong(double[] flat, int[] dims, int dim, int by, int line, int col)
    {
        if (dim < 1)
        {
            throw new JgsRuntimeException(line, col,
                $"circshift: the dimension must be a positive whole number, but was {dim}.");
        }

        (double[][] slices, _) = JgsMatrix.SlicesAlong(flat, dims, dim);
        foreach (double[] slice in slices)
        {
            if (slice.Length < 2)
            {
                continue;
            }

            var moved = new double[slice.Length];
            for (int i = 0; i < slice.Length; i++)
            {
                moved[i] = slice[(((i - by) % slice.Length) + slice.Length) % slice.Length];
            }

            moved.CopyTo(slice, 0);
        }

        (double[] joined, _) = JgsMatrix.JoinAlong(slices, dims, dim);
        return joined;
    }
}
