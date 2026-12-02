using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The option surfaces of the text, cell and formatting builtins (M52 wave D): <c>strsplit</c> and
/// <c>strjoin</c>, the option words every regular-expression builtin reads, <c>cellfun</c> in all
/// the shapes MATLAB documents, and <c>num2str</c> on something bigger than one number.
/// </summary>
/// <remarks>
/// These five had the same shortfall as the set operations wave C fixed, one layer up: each answered
/// the first sentence of its documentation and quietly ignored — or refused — the rest.
/// <c>strsplit</c> took one delimiter and no options; <c>strjoin</c> could not be given a different
/// separator per gap; <c>regexprep</c> understood exactly one option word out of twelve and let the
/// other eleven fall through unnoticed; <c>cellfun</c> took one cell, one output and no error
/// handler; <c>num2str</c> read only the first element of an array.
///
/// Three of the changes here alter an answer rather than adding one, because the old answer was
/// wrong rather than merely absent: a regular expression's dot now spans a newline (MATLAB's
/// default is <c>'dotall'</c>, .NET's is not), a zero-length match is no longer replaced (MATLAB's
/// default is <c>'noemptymatch'</c>), and splitting on whitespace now keeps the empty pieces a
/// leading or trailing delimiter produces, which is what makes <c>strsplit</c> the same function as
/// <c>regexp(…, 'split')</c>.
/// </remarks>
internal static partial class JgsBuiltins
{
    // --- Splitting and joining --------------------------------------------------------------------

    /// <summary>MATLAB's default delimiter set: every whitespace character <c>sprintf</c> can name.</summary>
    private static readonly string[] WhitespaceDelimiters = [" ", "\f", "\n", "\r", "\t", "\v"];

    private static readonly OptionSpec SplitOptions = new(
        "strsplit", Flags: [], Names: ["CollapseDelimiters", "DelimiterType"], StringPositionals: 2);

    /// <summary>
    /// <c>[C, matches] = strsplit(str, delimiter, …)</c>. The delimiter is positional but optional and
    /// is usually text, so it is claimed before parsing: a second argument counts as the delimiter
    /// unless it spells one of the option names, which is the same rule MATLAB applies.
    /// </summary>
    private static JgsValue[] SplitText(IReadOnlyList<JgsValue> args, int outputs, int line, int col)
    {
        if (args.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "strsplit needs text to split.");
        }

        string text = Str("strsplit", args, 0, line, col);
        bool given = args.Count > 1 && !NamesSplitOption(args[1]);
        string[] delimiters = given
            ? DelimitersOf(args[1], line, col)
            : WhitespaceDelimiters;

        // The options, by name or by any leading part of it — MATLAB reads 'Collapse' as
        // 'CollapseDelimiters' and 'r' as 'RegularExpression' (measured).
        bool collapse = true;
        bool simple = true;
        for (int at = given ? 2 : 1; at < args.Count; at += 2)
        {
            if (at + 1 >= args.Count)
            {
                throw new JgsRuntimeException(line, col,
                    $"strsplit: '{TextOfAnswer(args[at])}' needs a value after it.");
            }

            if (NamesOption(args[at], "CollapseDelimiters"))
            {
                if (!IsOneNumber(args[at + 1]) || OneNumber(args[at + 1]) is not (0 or 1))
                {
                    throw new JgsRuntimeException(line, col,
                        "strsplit: 'CollapseDelimiters' must be true or false.");
                }

                collapse = OneNumber(args[at + 1]) != 0;
            }
            else if (NamesOption(args[at], "DelimiterType"))
            {
                JgsValue kind = args[at + 1];
                if (NamesOption(kind, "RegularExpression"))
                {
                    simple = false;
                }
                else if (NamesOption(kind, "Simple"))
                {
                    simple = true;
                }
                else
                {
                    throw new JgsRuntimeException(line, col,
                        "strsplit: 'DelimiterType' is 'Simple' or 'RegularExpression'.");
                }
            }
            else
            {
                throw new JgsRuntimeException(line, col,
                    $"strsplit: unknown option '{TextOfAnswer(args[at])}'. The options are 'CollapseDelimiters' and 'DelimiterType'.");
            }
        }

        // An empty delimiter splits on nothing and is dropped: strsplit('a', '') is {'a'} (measured).
        var alternatives = new List<string>();
        foreach (string delimiter in delimiters)
        {
            if (delimiter.Length == 0)
            {
                continue;
            }

            // A simple delimiter is literal text, but sprintf's escapes still name the characters a
            // script cannot type: '\t' is a tab here, exactly as it is in MATLAB. The delimiters are
            // tried in the order given: strsplit('a--b-c', {'-', '--'}, 'CollapseDelimiters', false)
            // cuts on the single dash first (measured).
            alternatives.Add(simple ? Regex.Escape(TranslateEscapes(delimiter)) : delimiter);
        }

        var pieces = new List<JgsValue>();
        var matched = new List<JgsValue>();
        int from = 0;
        if (alternatives.Count > 0)
        {
            string pattern = "(?:" + string.Join("|", alternatives) + ")" + (collapse ? "+" : string.Empty);
            foreach (Match match in Compile("strsplit", pattern, RegexOptions.None, line, col).Matches(text))
            {
                if (match.Length == 0)
                {
                    continue; // a delimiter that matches nothing would split between every character
                }

                pieces.Add(JgsValue.Str(text[from..match.Index]));
                matched.Add(JgsValue.Str(match.Value));
                from = match.Index + match.Length;
            }
        }

        pieces.Add(JgsValue.Str(text[from..]));
        JgsValue cuts = JgsValue.Cell(matched.ToArray());
        if (matched.Count == 0)
        {
            cuts.Reshape(0, 0); // nothing cut on is the 0-by-0 cell (measured)
        }

        return Outputs(outputs, JgsValue.Cell(pieces.ToArray()), cuts);
    }

    private static bool NamesSplitOption(JgsValue value) =>
        NamesOption(value, "CollapseDelimiters") || NamesOption(value, "DelimiterType");

    /// <summary>One delimiter or a cell of them — MATLAB accepts either wherever a delimiter goes.</summary>
    private static string[] DelimitersOf(JgsValue value, int line, int col)
    {
        if (value.Type == JgsType.String)
        {
            return [value.AsString];
        }

        if (value.Type != JgsType.Cell)
        {
            throw new JgsRuntimeException(line, col,
                $"strsplit: the delimiter is text or a cell of text, but got a {value.TypeName}.");
        }

        JgsValue[] elements = value.AsCell;
        var delimiters = new string[elements.Length];
        for (int i = 0; i < elements.Length; i++)
        {
            delimiters[i] = TextIn("strsplit", elements[i], line, col);
        }

        return delimiters;
    }

    /// <summary>
    /// <c>strjoin(C, delimiter)</c>, where the delimiter is one separator or a cell holding a different
    /// one for every gap — the form that writes <c>'a, b and c'</c> in a single call.
    /// </summary>
    private static JgsValue JoinText(IReadOnlyList<JgsValue> args, int line, int col)
    {
        ArityRange("strjoin", args, 1, 2, line, col);
        var parts = new List<string>();
        bool missing = false;
        foreach (JgsValue element in Elements("strjoin", args[0], line, col))
        {
            // Every piece is text: strjoin({'a', 1}) is refused, as MATLAB refuses it (measured).
            string text = element.Type == JgsType.String
                ? element.AsString
                : IsStringScalar(element) || IsEmptyCharRow(element)
                    ? TextOf(element)
                    : throw new JgsRuntimeException(line, col, "MATLAB:strjoin:InvalidCstrType",
                        "First input must be a cell array of character vectors or a string array.");
            missing |= args[0].IsStringArray && IsMissingText(text);
            parts.Add(text);
        }

        if (args.Count == 2 && args[1].Type == JgsType.String && IsMissingText(args[1].AsString))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:strjoin:InvalidDelimiterType",
                "The delimiter must be a character vector, a string, or a cell array of character vectors.");
        }

        // A missing string among the pieces makes the whole answer missing (measured).
        if (missing)
        {
            return JgsValue.Str(MissingSentinel);
        }

        if (args.Count == 1)
        {
            return JgsValue.Str(string.Join(" ", parts));
        }

        if (args[1].Type != JgsType.Cell)
        {
            return JgsValue.Str(string.Join(TranslateEscapes(Str("strjoin", args, 1, line, col)), parts));
        }

        // One delimiter for every gap, or one for all of them: strjoin(C, {'-'}) is strjoin(C, '-').
        JgsValue[] gaps = args[1].AsCell;
        int wanted = Math.Max(parts.Count - 1, 0);
        if (gaps.Length != wanted && gaps.Length != 1)
        {
            throw new JgsRuntimeException(line, col,
                $"strjoin: joining {parts.Count} piece(s) takes {wanted} delimiter(s), but got {gaps.Length}.");
        }

        var joined = new StringBuilder();
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                joined.Append(TranslateEscapes(TextIn("strjoin", gaps[gaps.Length == 1 ? 0 : i - 1], line, col)));
            }

            joined.Append(parts[i]);
        }

        return JgsValue.Str(joined.ToString());
    }

    /// <summary>An element that has to be text, named in the diagnostic when it is not.</summary>
    private static string TextIn(string name, JgsValue value, int line, int col) =>
        value.Type == JgsType.String
            ? value.AsString
            : throw new JgsRuntimeException(line, col, $"{name} expects text, but got a {value.TypeName}.");

    /// <summary>
    /// The escape sequences MATLAB reads inside a simple delimiter. A backslash before any other
    /// character is dropped, as MATLAB's own reading drops it: strjoin({'a','b'}, '\\x') is 'axb'
    /// and strsplit('a.b', '\\.') cuts on the dot (measured). A trailing backslash stays.
    /// </summary>
    private static string TranslateEscapes(string text)
    {
        if (!text.Contains('\\', StringComparison.Ordinal))
        {
            return text;
        }

        var built = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 >= text.Length)
            {
                built.Append(text[i]);
                continue;
            }

            char escape = text[i + 1];
            char? plain = escape switch
            {
                '\\' => '\\',
                '0' => '\0',
                'a' => '\a',
                'b' => '\b',
                'f' => '\f',
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                'v' => '\v',
                _ => null,
            };

            if (plain is { } character)
            {
                built.Append(character);
            }
            else
            {
                built.Append(escape);
            }

            i++;
        }

        return built.ToString();
    }

    // --- cellfun ----------------------------------------------------------------------------------

    private static readonly OptionSpec CellOptions = new(
        "cellfun", Flags: [], Names: ["UniformOutput", "ErrorHandler"]);

    /// <summary>
    /// The questions <c>cellfun</c> answers when its first argument is a name rather than a handle.
    /// They predate function handles and survive in scripts because they are faster than a closure;
    /// each one maps onto a builtin JGraph already has.
    /// </summary>
    private static readonly Dictionary<string, string> CellQuestions = new(StringComparer.Ordinal)
    {
        ["isempty"] = "isempty",
        ["islogical"] = "islogical",
        ["isreal"] = "isreal",
        ["length"] = "length",
        ["ndims"] = "ndims",
        ["prodofsize"] = "numel",
        ["size"] = "size",
        ["isclass"] = "class",
    };

    /// <summary>
    /// <c>cellfun</c> over any number of cells, producing any number of outputs. The cells are taken
    /// from the front until something that is not a cell appears, which is what lets the option tail,
    /// the legacy <c>'size'</c> dimension and the <c>'isclass'</c> class name all share one slot rule.
    /// </summary>
    private static JgsValue[] ApplyOverCells(
        JgsEnvironment env, IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        if (args.Count < 2)
        {
            throw new JgsRuntimeException(line, col,
                "cellfun(f, c) applies a function handle — or the name of a question — to each cell.");
        }

        string? question = null;
        if (args[0].Type == JgsType.String)
        {
            if (!CellQuestions.ContainsKey(args[0].AsString))
            {
                throw new JgsRuntimeException(line, col,
                    $"cellfun: '{args[0].AsString}' is not one of the names cellfun answers " +
                    $"(names: {string.Join(", ", CellQuestions.Keys.Select(static k => $"'{k}'"))}). " +
                    "Pass a function handle to call something else.");
            }

            question = args[0].AsString;
        }
        else if (args[0].Type != JgsType.Function)
        {
            throw new JgsRuntimeException(line, col,
                $"cellfun expects a function handle or a name, but got a {args[0].TypeName}.");
        }

        var cells = new List<JgsValue>();
        int i = 1;
        while (i < args.Count && args[i].Type == JgsType.Cell)
        {
            cells.Add(args[i]);
            i++;
        }

        if (cells.Count == 0)
        {
            throw new JgsRuntimeException(line, col,
                $"cellfun expects a cell array, but got a {args[1].TypeName}.");
        }

        JgsValue? detail = null;
        if (question is "size" or "isclass")
        {
            if (i >= args.Count)
            {
                throw new JgsRuntimeException(line, col, question == "size"
                    ? "cellfun('size', c, dim) needs the dimension to measure."
                    : "cellfun('isclass', c, 'name') needs the class name to test.");
            }

            detail = args[i];
            i++;
        }

        var tail = new List<JgsValue>();
        for (int t = i; t < args.Count; t++)
        {
            tail.Add(args[t]);
        }

        ParsedArgs parsed = CellOptions.Parse(tail, 0, line, col);
        bool uniform = parsed.Flag("UniformOutput", true);
        JgsValue? handler = parsed.Named("ErrorHandler");
        if (handler is { Type: not JgsType.Function })
        {
            throw new JgsRuntimeException(line, col, "cellfun: 'ErrorHandler' takes a function handle.");
        }

        int count = cells[0].AsCell.Length;
        foreach (JgsValue cell in cells)
        {
            if (cell.AsCell.Length != count)
            {
                throw new JgsRuntimeException(line, col,
                    "cellfun: every cell must hold the same number of elements.");
            }
        }

        // Asked for none (a statement, V9.1), each element's function is asked for none too and
        // cellfun collects the first output it handed back anyway - so `cellfun(@np, {1});` gives
        // np a nargout of 0 and still binds ans to what np answered (measured), and a function
        // with nothing to hand back leaves nothing to bind.
        int produced = Math.Max(wanted, 1);
        var collected = new JgsValue[produced][];
        for (int o = 0; o < produced; o++)
        {
            collected[o] = new JgsValue[count];
        }

        int gathered = wanted == 0 ? -1 : produced;
        for (int k = 0; k < count; k++)
        {
            var inputs = new JgsValue[cells.Count];
            for (int c = 0; c < cells.Count; c++)
            {
                inputs[c] = cells[c].AsCell[k];
            }

            JgsValue[] answers;
            if (question is not null)
            {
                answers = [AskOfCell(env, question, inputs[0], detail, line, col)];
            }
            else
            {
                try
                {
                    answers = CallForOutputs(args[0].AsCallable, inputs, wanted, line, col);
                }
                catch (JgsRuntimeException failure) when (handler is { } catcher)
                {
                    // MATLAB hands the handler a record of what went wrong followed by the same
                    // inputs, so a handler can answer for the element rather than only report it.
                    // Asked for nothing, what the handler answers is not collected (measured: a
                    // handler answering a struct under the uniform default raises nothing).
                    var handed = new JgsValue[inputs.Length + 1];
                    handed[0] = FailureRecord(failure, k);
                    inputs.CopyTo(handed, 1);
                    answers = CallForOutputs(catcher.AsCallable, handed, wanted, line, col);
                    if (wanted == 0)
                    {
                        answers = [];
                    }
                }
            }

            if (gathered < 0)
            {
                // Whether the first element handed anything back when nothing was asked decides
                // whether ans is bound; what it handed back is held to the uniform rule as ever.
                gathered = Math.Min(answers.Length, 1);
            }

            if (answers.Length < gathered)
            {
                throw new JgsRuntimeException(line, col,
                    $"cellfun: element {k + 1} produced {answers.Length} output(s), but {Math.Max(gathered, produced)} were asked for.");
            }

            for (int o = 0; o < gathered; o++)
            {
                // M2: a collected answer may be a wrapper the function handed back rather than
                // minted — `@(x) x` answers its own parameter — and the slot it lands in is an
                // entry, so it takes a share. For a minted answer that only over-counts.
                if (uniform && answers[o].Type == JgsType.Sparse)
                {
                    answers[o] = UniformSparseAnswer("cellfun", answers[o], k, line, col); // ADR 0374
                }

                collected[o][k] = JgsValue.Share(answers[o]);
                if (uniform && k > 0)
                {
                    CheckUniformClass("cellfun", collected[o][0], collected[o][k], k + 1, o + 1, line, col); // ADR 0379
                }

                if (uniform)
                {
                    // A cell, struct, handle, time apiece is R2025b's to collect or refuse (ADR 0371).
                    CheckGatheredAnswer("cellfun", collected[o][0], collected[o][k], k + 1, o + 1, line, col);
                }
            }
        }

        int rows = JgsMatrix.RowCount(cells[0]);
        int columns = JgsMatrix.ColCount(cells[0]);
        var outputs = new JgsValue[Math.Max(gathered, 0)];
        for (int o = 0; o < outputs.Length; o++)
        {
            outputs[o] = CollectResults("cellfun", collected[o], uniform, rows, columns, line, col);
        }

        return outputs;
    }

    /// <summary>
    /// Calls something asked for <paramref name="wanted"/> outputs - zero included - after holding
    /// it to its output count (V9.3): <c>r = cellfun(@none_out, …)</c> is refused as R2025b refuses
    /// it, and an anonymous <c>@(x) error(…)</c> asked for one is refused on its body's own road as
    /// <c>MATLAB:maxlhs</c> before the error it names is raised (#54).
    /// </summary>
    private static JgsValue[] CallForOutputs(
        IJgsCallable callable, IReadOnlyList<JgsValue> inputs, int wanted, int line, int col)
    {
        JgsOutputDemand.Refuse(callable, wanted, line, col);
        return callable is IJgsMultiCallable many
            ? many.CallMultiple(inputs, wanted, line, col)
            : [callable.Call(inputs, line, col)];
    }

    /// <summary>
    /// The struct MATLAB hands an <c>'ErrorHandler'</c> (V6, ADR 0167, #54): the failure's
    /// identifier, its message under R2025b's "Error using &lt;function&gt; (line N)" header when it
    /// came out of a function with a name, and the index of the element that failed. The header
    /// names a function in a file of its own by its name, and a local function as
    /// <c>file&gt;name</c>. An error the runtime raised itself has no identifier (ADR 0062).
    /// </summary>
    private static JgsValue FailureRecord(JgsRuntimeException failure, int index)
    {
        string message = failure.Message;
        // The header names the first function the error left: an anonymous body's frame (ADR 0368) is
        // not one, and R2025b heads an error raised in the handle itself by the refused built-in
        // ("Error using error") or by nothing (errorhandler_records h_message_*).
        int named = -1;
        for (int i = 0; i < failure.Frames.Count && named < 0; i++)
        {
            if (!failure.Frames[i].Name.StartsWith('@'))
            {
                named = i;
            }
        }

        if (named >= 0 && !message.StartsWith("Error using ", StringComparison.Ordinal))
        {
            (string name, string file, int at) = failure.Frames[named];
            string stem = Path.GetFileNameWithoutExtension(file);
            string shown = stem.Length == 0 || string.Equals(stem, name, StringComparison.Ordinal) ? name : $"{stem}>{name}";
            message = $"Error using {shown} (line {at})\n{message}";
        }
        else if (failure.UsingName is { } refused && !message.StartsWith("Error using ", StringComparison.Ordinal))
        {
            // A built-in refused before it ran (V9.3) has no frame and no line; R2025b heads the
            // record with its name alone.
            message = $"Error using {refused}\n{message}";
        }

        return JgsValue.Struct(new Dictionary<string, JgsValue>(StringComparer.Ordinal)
        {
            ["identifier"] = JgsValue.Str(failure.Identifier),
            ["message"] = JgsValue.Str(message),
            ["index"] = JgsValue.Number(index + 1),
        });
    }

    /// <summary>One legacy <c>cellfun</c> question, answered by the builtin that already answers it.</summary>
    private static JgsValue AskOfCell(
        JgsEnvironment env, string question, JgsValue item, JgsValue? detail, int line, int col)
    {
        string builtin = CellQuestions[question];

        // The named questions are the built-in ones and call no class's own: a containers.Map, whose
        // size is its Count by 1, is the one object it is to them (open item 200, ADR 0351, measured).
        if (question is "isempty" or "length" or "size" or "ndims" or "prodofsize" && IsMatlabMapShape(item, out _))
        {
            return question switch
            {
                "isempty" => JgsValue.Bool(false),
                "ndims" => JgsValue.Number(2),
                _ => JgsValue.Number(1),
            };
        }

        if (question == "isclass")
        {
            string wanted = TextIn("cellfun", detail!, line, col);
            JgsValue actual = CallBuiltin(env, "cellfun", builtin, [item], line, col);
            return JgsValue.Bool(string.Equals(actual.AsString, wanted, StringComparison.Ordinal));
        }

        return question == "size"
            ? CallBuiltin(env, "cellfun", builtin, [item, detail!], line, col)
            : CallBuiltin(env, "cellfun", builtin, [item], line, col);
    }

    /// <summary>Calls a registered builtin by name, so a question is answered in exactly one place.</summary>
    private static JgsValue CallBuiltin(
        JgsEnvironment env, string caller, string name, JgsValue[] args, int line, int col)
    {
        if (!env.TryGet(name, out JgsValue found) || found.Type != JgsType.Function)
        {
            throw new JgsRuntimeException(line, col, $"{caller}: '{name}' is not available here.");
        }

        return found.AsCallable.Call(args, line, col);
    }

    /// <summary>
    /// Per-element results gathered back into one value, keeping the shape they were drawn from.
    /// A uniform result has to be scalar, except that single characters join into a char row —
    /// <c>cellfun(@(s) s(1), names)</c> is asking for a word, not for an error.
    /// </summary>
    private static JgsValue CollectResults(
        string name, JgsValue[] values, bool uniform, int rows, int columns, int line, int col)
    {
        if (!uniform)
        {
            JgsValue cell = JgsValue.Cell(values);
            if (rows > 1 || values.Length == 0)
            {
                cell.Reshape(rows, columns);
            }

            return cell;
        }

        // Nothing applied to nothing still keeps the shape it was drawn from (M96b), so cellfun over
        // {} is the 0-by-0 empty rather than a bare 1-by-0 row.
        if (values.Length == 0)
        {
            return JgsEmpty.Shaped(rows, columns);
        }

        if (GatheredAnswers(values) is { } gatheredKind)
        {
            gatheredKind.Reshape(rows, columns); // a cell, struct or time apiece (ADR 0371)
            return gatheredKind;
        }

        bool characters = true;
        foreach (JgsValue value in values)
        {
            characters &= value.Type == JgsType.String && value.AsString.Length == 1;
        }

        if (characters)
        {
            var word = new StringBuilder(values.Length);
            foreach (JgsValue value in values)
            {
                word.Append(value.AsString);
            }

            return JgsValue.Str(word.ToString());
        }

        if (ObjectsAsArray(name, values, rows, columns, line, col) is { } objects)
        {
            return objects; // objects collected uniformly are an array of objects (open item 116)
        }

        // One categorical element apiece collects into a categorical (open item 122, probe_122).
        if (JgsRunningDialect.ThreadIsMatlab && values.All(static v => v.IsCategorical && v.ArrayLength == 1)
            && JgsCategorical.Gather(values, line, col) is { } gathered)
        {
            return JgsCategorical.FromCodes(gathered.Codes, rows, columns, gathered.Tag);
        }

        // One string scalar apiece collects into a string array, as R2025b's arrayfun over a device
        // array's Ports answers (open item 36, probe_dev_arrays: cellfun row).
        if (JgsRunningDialect.ThreadIsMatlab && values.All(static v => v.IsStringArray && v.ArrayLength == 1))
        {
            JgsValue strings = JgsValue.StringArray([.. values.Select(static v => v.ElementAt(0))]);
            strings.Reshape(rows, columns);
            return strings;
        }

        // A complex scalar is a scalar: one apiece makes the whole answer complex (open item 255).
        if (UniformComplex(values, [rows, columns]) is { } complex)
        {
            return complex;
        }

        for (int i = 0; i < values.Length; i++)
        {
            if (values[i].Type is not (JgsType.Number or JgsType.Bool))
            {
                // R2025b's refusal, with its identifier, as arrayfun's (p3_imports: a handle to a
                // private function answering a char row under the uniform default).
                throw JgsRunningDialect.ThreadIsMatlab
                    ? new JgsRuntimeException(line, col, $"MATLAB:{name}:NotAScalarOutput",
                        $"Non-scalar in Uniform output, at index {i + 1}, output 1.\nSet 'UniformOutput' to false.")
                    : new JgsRuntimeException(line, col,
                        $"{name}: element {i + 1} produced a {values[i].TypeName}. " +
                        "Add 'UniformOutput', false to collect a cell.");
            }
        }

        return UniformClassOf(JgsMatrix.FromElements(values, rows, columns), values); // an int8 apiece is int8 (ADR 0379)
    }

    // --- num2str ----------------------------------------------------------------------------------

    /// <summary>
    /// <c>num2str</c> over a whole array. MATLAB lays the elements out in right-aligned columns and
    /// answers a char matrix, one row per row of the input; JGraph has no char matrix, so one row is a
    /// string and several are a cell of strings — the same rule <c>dec2bin</c> already follows.
    /// </summary>
    internal static JgsValue NumberText(IReadOnlyList<JgsValue> args, int line, int col)
    {
        ArityRange("num2str", args, 1, 2, line, col);
        JgsValue subject = args[0];
        if (subject.Type == JgsType.External)
        {
            throw new JgsRuntimeException(line, col,
                $"num2str takes numeric, logical or char input, not a {subject.AsExternal.ClassName}."); // ADR 0174
        }

        // A datetime or duration is not a number to R2025b (open item 134, probe_b22a).
        if (subject.IsTime && JgsRunningDialect.ThreadIsMatlab)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:num2str:nonNumericInput", "Input to num2str must be numeric.");
        }

        if (subject.Type == JgsType.String)
        {
            return subject; // MATLAB hands char straight back rather than describing it
        }

        // Nothing to describe, so the description is the empty char row — never a cell, which is
        // what a 0-by-0 subject fell into once the row list below came back with no rows in it
        // (M96b). MATLAB answers 0-by-0 char for every empty, whatever shape it wore.
        if (JgsEmpty.IsEmptyArray(subject))
        {
            return JgsValue.Str(string.Empty);
        }

        // A complex array is num2str.m's own two-part column layout (open item 316, ADR 0359).
        if (subject.Type == JgsType.Complex || HasComplexElements(subject))
        {
            return Num2StrComplex(subject, args, line, col);
        }

        double[][] rows = subject.Type is JgsType.Number or JgsType.Bool
            ? [[subject.AsNumber]]
            : JgsMatrix.ToRows("num2str", subject, line, col);

        DropNegativeZero(rows);

        // A format must hold a conversion, and a second argument must be text or a number
        // (num2str.m's two refusals; open item 316, ADR 0359).
        if (args.Count == 2 && args[1].Type == JgsType.String && !args[1].AsString.Contains('%', StringComparison.Ordinal))
        {
            throw Num2StrFormatInvalid(args[1].AsString, line, col);
        }

        if (args.Count == 2 && args[1].Type is not (JgsType.String or JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.Array))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:num2str:invalidSecondArgument",
                "Second argument to num2str must be a character vector, string scalar, or numeric.");
        }

        // An integer class ignores a digit count: num2str(int8([1 -2 3]), 17) is int2str's
        // '1 -2  3' (num2str.m; open item 316, ADR 0359).
        bool countIgnored = args.Count == 2 && args[1].Type != JgsType.String
            && subject.NumericClass.IsInteger() && !IsLogicalValue(subject);
        string[] text = args.Count == 2 && args[1].Type == JgsType.String
            ? Num2StrFormatted(
                JgsRunningDialect.ThreadIsMatlab ? JgsFormatEscapes.Decode(args[1].AsString, out _) : args[1].AsString, // sprintfc reads escapes (ADR 0371)
                rows, line, col)
            : AlignedRows(rows, args.Count == 2 && !countIgnored ? Count("num2str", args, 1, line, col) : null);

        // Several rows are a char matrix, which is what MATLAB answers and what the aligned columns
        // above were computed for (M105). It used to be a cell, so num2str([1; 22]) came back 1-by-2
        // cell where MATLAB says 2-by-2 char — and a cell is the one container none of the char rules
        // apply to.
        return text.Length == 1
            ? JgsValue.Str(text[0])
            : JgsValue.CharMatrix(text);
    }

    /// <summary>
    /// Turns every negative zero into a positive one, in place, before <c>num2str</c> writes a word
    /// for it. MATLAB keeps the sign in the value and never shows it here: <c>num2str(-0)</c> is
    /// <c>'0'</c>, and so are <c>num2str(-0, '%g')</c> and <c>num2str(-0, 8)</c>, even though
    /// <c>sprintf('%g', -0)</c> in the same session is <c>'-0'</c>. So it is the one builtin that
    /// normalises rather than the formatter underneath it, and it does so for every form at once.
    /// </summary>
    /// <remarks>
    /// Done on the value and not on the finished text, because the width of a column is measured from
    /// the strings: leaving the sign in and stripping it afterwards would have made
    /// <c>num2str([-0 1])</c> a character wider than <c>num2str([0 1])</c>, where MATLAB writes the
    /// two identically.
    /// </remarks>
    private static void DropNegativeZero(double[][] rows)
    {
        foreach (double[] row in rows)
        {
            for (int c = 0; c < row.Length; c++)
            {
                if (row[c] == 0 && double.IsNegative(row[c]))
                {
                    row[c] = 0.0;
                }
            }
        }
    }

    /// <summary><c>num2str(A, '%8.3f')</c>: the format is applied a row at a time, cycling over it.</summary>
    private static string[] FormattedRows(string format, double[][] rows, int line, int col)
    {
        var text = new string[rows.Length];

        // I7 (ADR 0326): one number per row under a format with one numeric conversion is that
        // format parsed once and applied to each row, a block of rows per thread — the text
        // FormatMatlab writes for the format and that one value.
        if (JgsTextKernels.Enabled && Array.TrueForAll(rows, static r => r.Length == 1)
            && JgsSprintf.SingleNumeric.TryParse(format) is { } single)
        {
            JgsTextKernels.For(rows.Length, [MethodImpl(MethodImplOptions.AggressiveOptimization)] (start, length) =>
            {
                for (int r = start; r < start + length; r++)
                {
                    text[r] = single.Format(rows[r][0]);
                }
            });

            return text;
        }

        for (int r = 0; r < rows.Length; r++)
        {
            var values = new JgsValue[rows[r].Length];
            for (int c = 0; c < values.Length; c++)
            {
                values[c] = JgsValue.Number(rows[r][c]);
            }

            try
            {
                text[r] = JgsSprintf.FormatMatlab(format, values);
            }
            catch (FormatException ex)
            {
                throw new JgsRuntimeException(line, col, ex.Message);
            }
        }

        return text;
    }

    /// <summary>
    /// MATLAB's own column layout: every element is printed into a field of one fixed width, and the
    /// blanks every row shares at the front are then removed. The width comes from the magnitude of
    /// the largest element, which is what makes <c>num2str([1 2 3])</c> read <c>'1  2  3'</c> and
    /// <c>num2str([1 20; 300 4])</c> keep its columns lined up.
    /// </summary>
    /// <remarks>
    /// The rule is num2str.m's. Whole numbers take <c>%g</c> at as many digits as the largest has,
    /// in a field two wider — a minus sign uses the slack and does not widen the column, so
    /// <c>num2str([1 -2 3])</c> is <c>'1 -2  3'</c>. Anything else takes <c>%g</c> at four digits
    /// past the largest element's leading digit (five at least, sixteen at most) in a field seven
    /// wider than that: <c>num2str([pi exp(1)])</c> is <c>'3.1416      2.7183'</c>, six blanks
    /// between. The widths used to be computed from the digit count instead of the precision, which
    /// put two blanks there rather than six and added one for a minus sign.
    /// </remarks>
    private static string[] AlignedRows(double[][] rows, int? digits)
    {
        double biggest = 0;
        bool whole = true;
        foreach (double[] row in rows)
        {
            foreach (double value in row)
            {
                if (!double.IsFinite(value))
                {
                    continue; // NaN and Inf have a spelling, not a magnitude
                }

                biggest = Math.Max(biggest, Math.Abs(value));
                whole &= value == Math.Floor(value);
            }
        }

        int exponent = biggest > 0 ? (int)Math.Floor(Math.Log10(biggest)) : 0;

        int width;
        int precision;
        if (digits is { } asked)
        {
            width = asked + 7;
            precision = asked;
        }
        else if (whole)
        {
            precision = Math.Min(16, Math.Max(1, exponent + 1));
            width = precision + 2;
        }
        else
        {
            precision = Math.Min(16, Math.Max(5, exponent + 5));
            width = precision + 7;
        }

        var cells = new string[rows.Length][];
        int longest = 0;
        for (int r = 0; r < rows.Length; r++)
        {
            cells[r] = new string[rows[r].Length];
            for (int c = 0; c < rows[r].Length; c++)
            {
                cells[r][c] = OneNumber(rows[r][c], precision);
                if (!double.IsFinite(rows[r][c]))
                {
                    longest = Math.Max(longest, cells[r][c].Length);
                }
            }
        }

        // NaN and Inf are spelled, not sized, so a column of small numbers holding one of them would
        // otherwise be narrower than the word in it and run the elements together. Only the words
        // count: a minus sign fits in the two blanks the field already has.
        width = Math.Max(width, longest + 2);

        var text = new string[rows.Length];
        int shared = int.MaxValue;
        for (int r = 0; r < rows.Length; r++)
        {
            var built = new StringBuilder();
            foreach (string cell in cells[r])
            {
                built.Append(cell.PadLeft(width));
            }

            text[r] = built.ToString();
            int blanks = 0;
            while (blanks < text[r].Length && text[r][blanks] == ' ')
            {
                blanks++;
            }

            shared = Math.Min(shared, blanks);
        }

        for (int r = 0; r < text.Length; r++)
        {
            text[r] = text[r][Math.Min(shared, text[r].Length)..];
        }

        return text;
    }

    /// <summary>One element as text: <c>%g</c> at <paramref name="precision"/> significant digits.</summary>
    /// <remarks>
    /// Whole numbers used to go through .NET's <c>"0"</c> custom format, which rounds to fifteen
    /// significant digits: <c>num2str(2^53)</c> ended in 990 instead of 992, and <c>1e100</c> was
    /// written out as a hundred digits of rounding noise. <c>%g</c> is exact to the precision asked.
    /// </remarks>
    private static string OneNumber(double value, int precision)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "Inf" : "-Inf";
        }

        // A negative zero is written as the zero it reads back as (V6, #163): mat2str([0 -0 1]) is
        // R2025b's [0 0 1], where %g keeps the sign.
        if (value == 0)
        {
            value = 0;
        }

        return JgsSprintf.FormatMatlab(
            "%." + Math.Max(1, precision).ToString(CultureInfo.InvariantCulture) + "g", [JgsValue.Number(value)]);
    }

    // --- mat2str, int2str and deal (M52 wave E) ---------------------------------------------------

    /// <summary>
    /// <c>mat2str(A)</c>, <c>mat2str(A, n)</c>: the value written the way the language would read it
    /// back — brackets, spaces between columns, semicolons between rows.
    /// </summary>
    /// <remarks>
    /// This is <c>num2str</c>'s opposite number: <c>num2str</c> lays a matrix out for a person, so it
    /// pads columns and hands back one string per row, while <c>mat2str</c> writes one string that
    /// <c>eval</c> would turn back into the same value. Fifteen significant digits is MATLAB's
    /// default, which is what makes the round trip exact for a double.
    /// </remarks>
    internal static JgsValue MatrixText(IReadOnlyList<JgsValue> args, int line, int col)
    {
        ArityRange("mat2str", args, 1, 3, line, col);
        JgsValue subject = ImageNumbers(args[0]);

        // mat2str(A, n), mat2str(A, 'class') and mat2str(A, n, 'class'): the digit count and the
        // word can come in either order after the value.
        int precision = 15;
        bool namesClass = false;
        bool precisionGiven = false;
        for (int i = 1; i < args.Count; i++)
        {
            if (IsTextScalar(args[i]) && TextOf(args[i]).Equals("class", StringComparison.OrdinalIgnoreCase))
            {
                namesClass = true;
            }
            else
            {
                precision = Count("mat2str", args, i, line, col);
                precisionGiven = true;
            }
        }

        if (precision < 1)
        {
            throw new JgsRuntimeException(line, col, "mat2str: the precision is a count of digits, so it is at least 1.");
        }

        // Text reads back as the same kind of text, which means the quotes are part of the answer —
        // and which kind of quote is the whole of the difference (M122). This used to write a double
        // quote round a char row, so mat2str('auto') answered text eval would read back as a string:
        // the one function whose contract is "eval reads this back as what it was" got the type wrong
        // for every char row it was ever given.
        // An empty char that is not '' is written as the call that makes an empty of its shape, as
        // R2025b writes mat2str(blanks(0)): 'zeros(1,0)' (open item 31, measured).
        if (subject.IsCharMatrix && subject.ArrayLength == 0)
        {
            return JgsValue.Str("zeros(" + subject.Rows.ToString(CultureInfo.InvariantCulture) + ","
                + subject.Cols.ToString(CultureInfo.InvariantCulture) + ")");
        }

        if (TryReadText(subject, out TextBundle text))
        {
            return JgsValue.Str(TextMatrixText(text));
        }

        if (subject.Type is not (JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.Array))
        {
            throw new JgsRuntimeException(line, col,
                $"mat2str writes a numeric, char, string or logical array, not a {subject.TypeName}.");
        }

        if (subject.Type == JgsType.Array && SizeDims(subject).Length > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:mat2str:TwoDInput", "Input matrix must be 2-D.");
        }

        // Only 'class' asks for the constructor round the value: mat2str(int8([1 2])) is '[1 2]' and
        // mat2str(int8([1 2]), 'class') is 'int8([1 2])' (measured). A logical is never wrapped,
        // because true and false already say what they are.
        bool logical = IsLogicalValue(subject);
        string className = subject.NumericClass.MatlabName();
        bool wrapped = !logical && namesClass;
        string Wrapped(string body) => wrapped ? className + "(" + body + ")" : body;

        // An empty has no literal that keeps its shape, so it is written as the call that makes it —
        // except the 0-by-0, whose literal is [].
        if (JgsEmpty.IsEmptyArray(subject))
        {
            return JgsValue.Str(Wrapped(subject.Rows == 0 && subject.Cols == 0
                ? "[]"
                : "zeros(" + subject.Rows.ToString(CultureInfo.InvariantCulture) + ","
                    + subject.Cols.ToString(CultureInfo.InvariantCulture) + ")"));
        }

        // int64 and uint64 are written in whole digits, as mat2str.m writes them (open item 358, ADR 0390).
        if (!logical && subject.NumericClass is JgsNumericClass.Int64 or JgsNumericClass.UInt64
            && subject.Type is JgsType.Number or JgsType.Array && !HasComplexElements(subject))
        {
            return JgsValue.Str(MatStrWideIntegers(subject, precision, precisionGiven, namesClass, line, col));
        }

        // A complex value has to be written as one (M81). Before this, mat2str reached JgsMatrix.ToRows,
        // which reads only reals: a complex scalar came back as the bare text '[]' and a complex array
        // threw — so the one function whose whole contract is "text eval reads back as this value"
        // silently failed to hold it.
        if (subject.Type == JgsType.Complex || HasComplexElements(subject))
        {
            return JgsValue.Str(Wrapped(ComplexMatrixText(subject, precision, line, col)));
        }

        double[][] rows = subject.Type is JgsType.Number or JgsType.Bool
            ? [[subject.AsNumber]]
            : JgsMatrix.ToRows("mat2str", subject, line, col);

        string One(double value) => logical
            ? value != 0 ? "true" : "false"
            : OneNumber(value, precision);

        if (rows.Length == 1 && rows[0].Length == 1)
        {
            return JgsValue.Str(Wrapped(One(rows[0][0])));
        }

        var written = new List<string>(rows.Length);
        foreach (double[] row in rows)
        {
            written.Add(string.Join(" ", row.Select(One)));
        }

        return JgsValue.Str(Wrapped("[" + string.Join(";", written) + "]"));
    }

    /// <summary>
    /// <c>mat2str</c> of text: the pieces in the quotes their container takes, laid out in its shape.
    /// </summary>
    /// <remarks>
    /// A char row and a char matrix are written in single quotes with an internal quote doubled,
    /// which is how a MATLAB literal escapes one; a string array is written in double quotes and does
    /// not need the doubling, because these are the only two containers here and neither writes the
    /// other's quote. A cell of text has no literal form <c>eval</c> reads back and never reaches
    /// this — MATLAB refuses <c>mat2str</c> of a cell, and so does the reader below it.
    /// </remarks>
    private static string TextMatrixText(TextBundle text)
    {
        bool doubled = text.Kind == TextKind.String;

        // An empty string array is written as the call that makes it, as an empty numeric is.
        if (doubled && text.Texts.Length == 0)
        {
            return "strings(" + text.Rows.ToString(CultureInfo.InvariantCulture) + ","
                + text.Cols.ToString(CultureInfo.InvariantCulture) + ")";
        }

        var rows = new List<string>(text.Rows);
        bool nul = false;
        bool escapes = doubled && JgsRunningDialect.ThreadIsMatlab
            && System.Array.Exists(text.Texts, static t => t != MissingSentinel && t.AsSpan().IndexOfAny(MatStrSpecialCharacters) >= 0);
        for (int r = 0; r < System.Math.Max(text.Rows, 1); r++)
        {
            var pieces = new List<string>(System.Math.Max(text.Cols, 1));
            for (int c = 0; c < System.Math.Max(text.Cols, 1); c++)
            {
                int at = r + (c * text.Rows);
                string piece = at < text.Texts.Length ? text.Texts[at] : string.Empty;
                // Characters 0 and 10 to 13 cannot sit inside quotes: R2025b writes each as a call between
                // two pieces, mat2str(char(0)) being ['' char(0) ''] (k9_argument_messages, measured) and a
                // newline ['a' char(10) 'b'] (mat2str.m's dangerousPattern; open item 342, ADR 0375). A string
                // holding one is written as compose of its escapes, below.
                nul |= !doubled && (piece.Contains(' ', StringComparison.Ordinal)
                    || (JgsRunningDialect.ThreadIsMatlab && piece.AsSpan().IndexOfAny(MatStrSpecialCharacters) >= 0));
                pieces.Add(doubled
                    ? (piece == MissingSentinel ? "string(missing)" : "\"" + MatStrStringPiece(piece, escapes) + "\"")
                    : "'" + MatStrCharPiece(piece) + "'");
            }

            rows.Add(string.Join(" ", pieces));
        }

        // One piece stands on its own; several are a literal with the brackets that build it.
        string written = text.Texts.Length == 1 && text.Rows <= 1 && !nul
            ? rows[0]
            : "[" + string.Join(";", rows) + "]";
        return escapes ? "compose(" + written + ")" : written;
    }

    /// <summary>The characters mat2str.m cannot leave inside quotes: 0 and 10 to 13 (ADR 0375).</summary>
    private static readonly System.Buffers.SearchValues<char> MatStrSpecialCharacters =
        System.Buffers.SearchValues.Create("\0\n\v\f\r");

    /// <summary>
    /// One char row inside single quotes: a quote doubled, and in the MATLAB dialect each of
    /// characters 0 and 10 to 13 written as a call between two pieces, <c>' char(10) '</c>, as
    /// mat2str.m's regexprep writes it (open item 342, ADR 0375). JGS writes only character 0 so.
    /// </summary>
    private static string MatStrCharPiece(string piece)
    {
        string quoted = piece.Replace("'", "''", StringComparison.Ordinal);
        if (quoted.AsSpan().IndexOfAny(MatStrSpecialCharacters) < 0)
        {
            return quoted;
        }

        bool matlab = JgsRunningDialect.ThreadIsMatlab;
        var built = new System.Text.StringBuilder(quoted.Length + 16);
        foreach (char c in quoted)
        {
            if (c == '\0' || (matlab && c is >= '\n' and <= '\r'))
            {
                built.Append("' char(").Append((int)c).Append(") '");
            }
            else
            {
                built.Append(c);
            }
        }

        return built.ToString();
    }

    /// <summary>
    /// One string inside double quotes, as mat2str.m writes it in the MATLAB dialect: a double quote
    /// doubled, and when any element of the array holds character 0 or 10 to 13, those and the
    /// backslash written as compose's escapes (the whole literal is then wrapped in <c>compose</c>;
    /// open item 342, ADR 0375). JGS writes the text as it stands.
    /// </summary>
    private static string MatStrStringPiece(string piece, bool escapes)
    {
        if (!JgsRunningDialect.ThreadIsMatlab)
        {
            return piece;
        }

        if (!escapes)
        {
            return piece.Replace("\"", "\"\"", StringComparison.Ordinal);
        }

        var built = new System.Text.StringBuilder(piece.Length + 8);
        foreach (char c in piece)
        {
            built.Append(c switch
            {
                '\0' => "\\0",
                '\n' => "\\n",
                '\v' => "\\v",
                '\f' => "\\f",
                '\r' => "\\r",
                '\\' => "\\\\",
                '"' => "\"\"",
                _ => c.ToString(),
            });
        }

        return built.ToString();
    }

    /// <summary>
    /// <c>mat2str</c> of a value with an imaginary part anywhere in it.
    /// </summary>
    /// <remarks>
    /// An element of a complex array with no imaginary part is written as the real it is —
    /// <c>x = [1 2 3]; x(2) = 1i; mat2str(x)</c> is R2025b's <c>[1 0+1i 3]</c>, not
    /// <c>[1+0i 0+1i 3+0i]</c> (value-ownership plan, #61); the array still reads back complex by
    /// its other elements. A complex scalar keeps both halves.
    /// </remarks>
    private static string ComplexMatrixText(JgsValue subject, int precision, int line, int col)
    {
        string One(System.Numerics.Complex z, bool elementOfArray)
        {
            string real = OneNumber(z.Real, precision);
            if (elementOfArray && z.Imaginary == 0)
            {
                return real;
            }

            string imaginary = OneNumber(Math.Abs(z.Imaginary), precision);

            // An infinite or NaN imaginary part is written as a product, which reads back: R2025b's
            // mat2str(complex(Inf, NaN)) is Inf+1i*NaN, where InfNaNi is no number (open item 333, ADR 0370).
            return double.IsFinite(z.Imaginary)
                ? real + (z.Imaginary < 0 ? "-" : "+") + imaginary + "i"
                : real + (z.Imaginary < 0 ? "-" : "+") + "1i*" + imaginary;
        }

        if (subject.Type is JgsType.Complex or JgsType.Number or JgsType.Bool)
        {
            return One(subject.AsComplex, elementOfArray: false);
        }

        int rows = JgsMatrix.RowCount(subject);
        int cols = JgsMatrix.ColCount(subject);
        var written = new List<string>(rows);
        for (int r = 0; r < rows; r++)
        {
            var cells = new List<string>(cols);
            for (int c = 0; c < cols; c++)
            {
                JgsValue element = JgsMatrix.IsNested(subject)
                    ? subject.ElementAt(r).ElementAt(c)
                    : subject.ElementAt((c * rows) + r);
                if (element.Type is not (JgsType.Number or JgsType.Bool or JgsType.Complex))
                {
                    throw new JgsRuntimeException(line, col,
                        $"mat2str needs numbers, but element ({r}, {c}) was a {element.TypeName}.");
                }

                cells.Add(One(element.AsComplex, elementOfArray: rows * cols > 1));
            }

            written.Add(string.Join(" ", cells));
        }

        return rows == 1 && cols == 1 ? written[0] : "[" + string.Join(";", written) + "]";
    }

    /// <summary>
    /// <c>int2str(x)</c>: the value rounded to whole numbers and written out. Everything about the
    /// layout is <c>num2str</c>'s, because it is the same question asked of numbers that happen to
    /// have no fractional part.
    /// </summary>
    private static JgsValue WholeNumberText(IReadOnlyList<JgsValue> args, int line, int col)
    {
        Arity("int2str", args, 1, line, col);

        // Text is its character codes, which is MATLAB's reading: int2str('a') is '97'.
        JgsValue input = args[0].Type == JgsType.String
            ? Numbers(Array.ConvertAll(args[0].AsString.ToCharArray(), static c => (double)c))
            : args[0];
        JgsValue rounded = MapNumeric(
            "int2str", input, static x => double.IsFinite(x) ? Math.Round(x, MidpointRounding.AwayFromZero) : x,
            line, col);
        return NumberText([rounded], line, col);
    }

    /// <summary>
    /// <c>[a, b, …] = deal(…)</c>: one value handed to every output, or one value each. It exists
    /// because a function's outputs are the only place several values can be assigned at once, and
    /// sometimes the several values are already in hand.
    /// </summary>
    private static JgsValue[] Dealt(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        if (args.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "deal needs a value to hand out.");
        }

        int outputs = Math.Max(wanted, 1);
        if (args.Count == 1)
        {
            var copies = new JgsValue[outputs];
            Array.Fill(copies, args[0]);
            return copies;
        }

        if (args.Count != outputs)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:deal:narginNargoutMismatch", "The number of outputs should match the number of inputs.");
        }

        return [.. args];
    }
}
