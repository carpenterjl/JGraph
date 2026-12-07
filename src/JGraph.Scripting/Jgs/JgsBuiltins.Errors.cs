namespace JGraph.Scripting.Jgs;

/// <summary>
/// MException-lite (M62): an error that knows what it is, not merely what it said. The identifier is
/// the part scripts branch on — <c>if strcmp(ME.identifier, 'MATLAB:badsubscript')</c> — and until
/// this milestone <c>error('id:sub', …)</c> parsed the identifier and then threw it away, so every
/// such branch silently took the wrong arm.
/// </summary>
/// <remarks>
/// An MException is a struct carrying a class name, not a new value type. Every field access, every
/// <c>isfield</c>, every display already works on a struct, so the milestone spends nothing on them;
/// M68 turns the same three fields into a real object without moving one of them.
/// </remarks>
internal static partial class JgsBuiltins
{
    /// <summary>The class name an MException value carries, which is what <c>class(ME)</c> answers.</summary>
    private const string ExceptionClass = "MException";

    /// <summary>Builds an MException over an identifier, a message, and the stack it unwound through.</summary>
    internal static JgsValue MakeException(string identifier, string message, JgsValue stack)
    {
        JgsValue exception = JgsValue.Struct(new Dictionary<string, JgsValue>(StringComparer.Ordinal)
        {
            ["identifier"] = JgsValue.Str(identifier),
            ["message"] = JgsValue.Str(message),
            ["cause"] = NoCauses(),
            ["stack"] = stack,
            ["Correction"] = NoCorrection(),
        });

        exception.SetClassName(ExceptionClass);
        return exception;
    }

    /// <summary>
    /// <c>ME.Correction</c>: R2025b's fifth MException property, the suggested fix. It is the 0-by-0
    /// double for every error measured - error(), MException(), a misspelled function, an undefined
    /// name, a bad index, a syntax error - since a -batch session suggests none (open item 308, ADR 0352).
    /// </summary>
    internal static JgsValue NoCorrection() => JgsEmpty.Zero();

    /// <summary>
    /// The methods an MException answers with a dot that are built-ins here (open item 357, ADR 0391, measured):
    /// <c>me.addCause(c)</c>, <c>me.getReport</c>, <c>me.throw()</c> and the rest of <c>methods(me)</c> but
    /// <c>addCorrection</c> (no corrections here) and the static <c>last</c>.
    /// </summary>
    private static readonly HashSet<string> ExceptionDotMethods = new(StringComparer.Ordinal)
    {
        "addCause", "addCorrection", "eq", "getReport", "isequal", "ne", "rethrow", "throw", "throwAsCaller",
    };

    /// <summary>
    /// The built-in a dot names on an MException when the name is one of its methods and no field of the value,
    /// or null; the caller binds it to the value as its first argument (open item 357, ADR 0391). A call through the
    /// dot that asks more of the method than its signature has is refused as R2025b's dispatch refuses it (open item
    /// 365, ADR 0399).
    /// </summary>
    internal static IJgsCallable? ExceptionDotMethod(JgsValue target, string field, JgsBuiltinLayer builtins, int line, int col)
    {
        if (target.Type != JgsType.Struct || target.ClassName != ExceptionClass || !ExceptionDotMethods.Contains(field)
            || (!target.IsStructArray && target.AsStruct.ContainsKey(field)))
        {
            return null;
        }

        return builtins.TryGet(field, out JgsValue method) && method.Type == JgsType.Function
            ? new ExceptionDotCall(field, method.AsCallable)
            : null;
    }

    /// <summary>
    /// An MException's method called through a dot (open item 365, ADR 0399, measured): <c>me.throw(1)</c>,
    /// <c>x = me.throw()</c>, <c>x = me.rethrow()</c>, <c>me.throwAsCaller(1)</c>, <c>[x, y] = me.getReport()</c> and
    /// <c>[x, y] = me.addCause(c)</c> are <c>MATLAB:class:UndefinedMethod</c>, no method with a matching signature,
    /// where the function forms answer maxrhs or maxlhs. The arguments arrive with the receiver first.
    /// </summary>
    private sealed class ExceptionDotCall(string name, IJgsCallable method) : IJgsCallable, IJgsMultiCallable, IJgsOutputRefusing
    {
        public string Name => method.Name;

        public void RefuseOutputs(int wanted, int line, int column) => Refuse(0, wanted, line, column);

        public JgsValue Call(IReadOnlyList<JgsValue> arguments, int line, int column)
        {
            Refuse(arguments.Count, wanted: 0, line, column); // the output count is not known here
            RefuseArray(arguments, line, column);
            return method.Call(arguments, line, column);
        }

        public JgsValue[] CallMultiple(IReadOnlyList<JgsValue> arguments, int wanted, int line, int column)
        {
            Refuse(arguments.Count, wanted, line, column);
            RefuseArray(arguments, line, column);
            return method is IJgsMultiCallable multi
                ? multi.CallMultiple(arguments, wanted, line, column)
                : [method.Call(arguments, line, column)];
        }

        private void Refuse(int count, int wanted, int line, int column)
        {
            (int inputs, int outputs) = name switch
            {
                "throw" or "rethrow" or "throwAsCaller" => (1, 0),
                "getReport" => (int.MaxValue, 1),
                "addCause" or "addCorrection" => (int.MaxValue, 1),
                _ => (int.MaxValue, int.MaxValue),
            };

            if (count > inputs || wanted > outputs)
            {
                throw new JgsRuntimeException(line, column, "MATLAB:class:UndefinedMethod",
                    $"No method '{name}' with matching signature found for class 'MException'.");
            }
        }

        // arr.throw(), arr.rethrow(), arr.throwAsCaller(): R2025b's argument validation wants a scalar receiver.
        private void RefuseArray(IReadOnlyList<JgsValue> arguments, int line, int column)
        {
            if (name is "throw" or "rethrow" or "throwAsCaller" && arguments.Count > 0
                && arguments[0].IsStructArray && arguments[0].AsStructArray.Length != 1)
            {
                throw new JgsRuntimeException(line, column, "MATLAB:class:RequireScalar",
                    "Invalid input for argument 1 (rhs1):\nValue must be a scalar.");
            }
        }
    }

    /// <summary>The MExceptions a catch has bound, by their payload: what R2025b's hidden hasBeenCaught says (open item 357).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> CaughtExceptions = new();

    /// <summary>
    /// Marks an exception as caught, which <c>rethrow</c> asks (open item 357, ADR 0391, measured): a catch's, and a copy of
    /// one that carries the mark with it - a variable, a cell, a field, <c>addCause</c>'s answer from a caught one.
    /// </summary>
    internal static void MarkCaught(JgsValue exception)
    {
        if (exception.Type == JgsType.Struct)
        {
            CaughtExceptions.AddOrUpdate(exception.AsStructArray, CaughtExceptions);
        }
    }

    /// <summary>
    /// Carries what a catch noted about <paramref name="from"/> to <paramref name="to"/>, a new exception made from it
    /// (<c>addCause</c>): caught, raised, the built-in that refused, and the report's frames (open item 357, ADR 0391).
    /// </summary>
    internal static void CopyExceptionMarks(JgsValue from, JgsValue to)
    {
        if (from.Type != JgsType.Struct || to.Type != JgsType.Struct)
        {
            return;
        }

        object source = from.AsStructArray;
        if (CaughtExceptions.TryGetValue(source, out _))
        {
            MarkCaught(to);
        }

        if (RaisedExceptions.TryGetValue(source, out _))
        {
            MarkRaised(to);
        }

        if (UsingNames.TryGetValue(source, out string? usingName))
        {
            MarkUsing(to, usingName);
        }

        if (Reports.TryGetValue(source, out ReportInfo? report))
        {
            NoteReport(to, report);
        }
    }

    private static bool IsCaught(JgsValue exception) =>
        exception.Type == JgsType.Struct && CaughtExceptions.TryGetValue(exception.AsStructArray, out _);

    /// <summary>
    /// R2025b's refusal of an MException array where a method takes one (open item 357, ADR 0391, measured:
    /// <c>ms.getReport()</c>, <c>ms.addCause(me)</c> on a 2-by-1).
    /// </summary>
    private static void RefuseExceptionArray(JgsValue exception, int line, int col)
    {
        if (exception.ClassName == ExceptionClass && exception.IsStructArray && exception.AsStructArray.Length != 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:class:RequireScalar", "Invalid input for argument 1 (rhs1):\nValue must be a scalar.");
        }
    }

    /// <summary>
    /// R2025b's refusals of a dot on an MException that names neither a property nor a method, and of a throwing method
    /// asked for an output (open item 357, ADR 0391, measured: <c>me.nosuch</c>, <c>x = me.throw()</c>).
    /// </summary>
    internal static JgsRuntimeException? ExceptionDotRefusal(JgsValue target, string field, int line, int col) =>
        target.Type == JgsType.Struct && target.ClassName == ExceptionClass && !target.AsStructArray.FieldNames.Contains(field, StringComparer.Ordinal)
            ? new JgsRuntimeException(line, col, "MATLAB:noSuchMethodOrField", $"Unrecognized method, property, or field '{field}' for class 'MException'.")
            : null;

    /// <summary>The class name an MException value carries, for the interpreter's brackets (open item 365, ADR 0399).</summary>
    internal const string ExceptionClassName = ExceptionClass;

    /// <summary>Whether <paramref name="value"/> is an MException or an MException array.</summary>
    internal static bool IsExceptionValue(JgsValue value) => value.Type == JgsType.Struct && value.ClassName == ExceptionClass;

    /// <summary>
    /// An <paramref name="rows"/>-by-<paramref name="cols"/> MException array with no elements: <c>MException.empty</c>
    /// and a bracket of nothing but empty ones (open item 365, ADR 0399, measured).
    /// </summary>
    internal static JgsValue EmptyExceptionArray(int rows, int cols)
    {
        JgsValue empty = JgsValue.StructArray(
            new JgsStructArray([], ["identifier", "message", "cause", "stack", "Correction"]), rows, cols);
        empty.SetClassName(ExceptionClass);
        return empty;
    }

    /// <summary>
    /// R2025b's refusal of a value joined with an MException, which it converts by calling MException's constructor
    /// (open item 365, ADR 0399, measured): text has too few arguments for it, anything else no constructor matching.
    /// </summary>
    internal static JgsRuntimeException ExceptionConversionRefusal(JgsValue piece, JgsDialect dialect, int line, int col)
    {
        string reason = IsTextScalar(piece) || piece.Type == JgsType.String || piece.IsStringArray
            ? "Not enough input arguments."
            : "No constructor 'MException' with matching signature found.";
        return new JgsRuntimeException(line, col, "MATLAB:UnableToConvert",
            $"The following error occurred converting from {ConversionClassOf(piece, dialect)} to MException:\n{reason}"); // groot's class (open item 375, ADR 0405)
    }

    /// <summary>An MException with no stack — what a script builds when it calls <c>MException</c> itself.</summary>
    internal static JgsValue MakeException(string identifier, string message) =>
        MakeException(identifier, message, StackValue([]));

    /// <summary>The causes a new exception has: none, as the 0-by-0 cell R2025b's <c>cause</c> is.</summary>
    internal static JgsValue NoCausesValue() => NoCauses();

    /// <summary>The causes a new exception has: none, as the 0-by-0 cell R2025b's <c>cause</c> is.</summary>
    private static JgsValue NoCauses()
    {
        JgsValue none = JgsValue.Cell([]);
        none.Reshape(0, 0);
        return none;
    }

    /// <summary>
    /// <c>ME.stack</c>: an n-by-1 struct array of file, name and line - 0-by-1 when there is no frame.
    /// A P-file's frame is named after the file whichever of its functions was running, as its line
    /// is 0 (stage K3b, measured in probe_k3b_pcode).
    /// </summary>
    internal static JgsValue StackValue(IReadOnlyList<(string Name, string File, int Line)> listed)
    {
        var frames = new Dictionary<string, JgsValue>[listed.Count];
        for (int i = 0; i < frames.Length; i++)
        {
            string file = listed[i].File;
            frames[i] = new Dictionary<string, JgsValue>(StringComparer.Ordinal)
            {
                ["file"] = JgsValue.Str(file),
                ["name"] = JgsValue.Str(JgsPcode.IsPcode(file) ? Path.GetFileNameWithoutExtension(file) : listed[i].Name),
                ["line"] = JgsValue.Number(listed[i].Line),
            };
        }

        return JgsValue.StructArray(new JgsStructArray(frames, ["file", "name", "line"]), frames.Length, 1);
    }

    /// <summary>
    /// The value a <c>catch</c> binds for a thrown MException (V6): the exception that was thrown -
    /// identifier, message and causes, each cause a share (M2) - with <paramref name="stack"/> in
    /// place of its own unless it keeps the one it has (<c>rethrow</c>).
    /// </summary>
    internal static JgsValue CaughtException(JgsValue thrown, JgsValue? stack)
    {
        var fields = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, JgsValue> field in thrown.AsStruct)
        {
            fields[field.Key] = JgsValue.Share(field.Value);
        }

        if (!fields.ContainsKey("cause"))
        {
            fields["cause"] = NoCauses();
        }

        if (stack is not null || !fields.ContainsKey("stack"))
        {
            fields["stack"] = stack ?? StackValue([]);
        }

        if (!fields.ContainsKey("Correction") && (thrown.ClassName ?? ExceptionClass) is ExceptionClass or Net.NetInvoke.NetExceptionClass)
        {
            fields["Correction"] = NoCorrection();
        }

        JgsValue caught = JgsValue.Struct(fields);
        caught.SetClassName(thrown.ClassName ?? ExceptionClass); // a NET.NetException stays one (ADR 0174)
        return caught;
    }

    /// <summary>
    /// Whether <paramref name="text"/> is a MATLAB error identifier rather than a message. MATLAB's own
    /// rule: at least one colon, no whitespace, and no format escape — which is why
    /// <c>error('Value: %d', n)</c> is a message and <c>error('pkg:bad', 'oops')</c> is not.
    /// </summary>
    private static bool IsErrorIdentifier(string text) =>
        text.Contains(':', StringComparison.Ordinal)
        && !text.Contains(' ', StringComparison.Ordinal)
        && !text.Contains('%', StringComparison.Ordinal)
        && !text.EndsWith(":", StringComparison.Ordinal)
        && !text.StartsWith(":", StringComparison.Ordinal);

    /// <summary>
    /// Reads the identifier and message out of an error value: an MException, or the plain struct with
    /// <c>message</c>/<c>identifier</c> fields that <c>lasterror</c> hands back and old code still
    /// builds by hand.
    /// </summary>
    private static (string Identifier, string Message) ReadErrorValue(
        string builtin, JgsValue value, int line, int col)
    {
        if (value.Type != JgsType.Struct)
        {
            throw new JgsRuntimeException(line, col,
                $"{builtin} takes an MException or an error struct, but got a {value.TypeName}.");
        }

        Dictionary<string, JgsValue> fields = value.AsStruct;
        if (!fields.TryGetValue("message", out JgsValue? message))
        {
            throw new JgsRuntimeException(line, col, $"{builtin}: the error has no message field.");
        }

        string identifier = fields.TryGetValue("identifier", out JgsValue? id) && id.Type == JgsType.String
            ? id.AsString
            : string.Empty;

        return (identifier, message.Type == JgsType.String ? message.AsString : message.Display());
    }

    /// <summary>The caught exceptions that error() or a throw verb raised (open item 13), by their payload.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> RaisedExceptions = new();

    /// <summary>Marks a caught exception as one error() or a throw verb raised.</summary>
    internal static void MarkRaised(JgsValue exception)
    {
        if (exception.Type == JgsType.Struct)
        {
            RaisedExceptions.AddOrUpdate(exception.AsStructArray, RaisedExceptions);
        }
    }

    private static bool IsRaised(JgsValue exception) =>
        exception.Type == JgsType.Struct && RaisedExceptions.TryGetValue(exception.AsStructArray, out _);

    /// <summary>The built-in a caught exception's report is headed with, by its payload (open item 306).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, string> UsingNames = new();

    /// <summary>
    /// Marks a caught exception as one the built-in <paramref name="name"/> raised with no frame of its
    /// own, a warning raised as an error among them, so <c>getReport</c> heads it "Error using name".
    /// </summary>
    internal static void MarkUsing(JgsValue exception, string name)
    {
        if (exception.Type == JgsType.Struct)
        {
            UsingNames.AddOrUpdate(exception.AsStructArray, name);
        }
    }

    /// <summary>What each caught exception's report needs beside its stack (open item 336), by its payload.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, ReportInfo> Reports = new();

    /// <summary>Keeps <paramref name="report"/> with a caught exception for its <c>getReport</c>.</summary>
    internal static void NoteReport(JgsValue exception, ReportInfo report)
    {
        if (exception.Type == JgsType.Struct)
        {
            Reports.AddOrUpdate(exception.AsStructArray, report);
        }
    }

    /// <summary>
    /// A stack frame's name as R2025b's report writes it (open items 13 and 336, measured): a local function
    /// of a file is <c>file&gt;local</c>, an anonymous body <c>file&gt;@(x)...</c>, a file's own function or a
    /// nested one (<c>f/inner</c>) its name, each after its package (<c>pk.f</c>, <c>pk.f&gt;local</c>); a class
    /// method is <paramref name="shown"/>, the name its frame was given as it unwound (<c>pk.C.stat</c>,
    /// <c>pk.C/inst</c>), or <c>pk.C.method</c> when there is none.
    /// </summary>
    private static string FrameShownName(Dictionary<string, JgsValue> frame, string? shown = null)
    {
        if (shown is not null)
        {
            return shown;
        }

        string name = frame["name"].AsString;
        string path = frame.TryGetValue("file", out JgsValue? file) && file.Type == JgsType.String ? file.AsString : string.Empty;
        string stem = Path.GetFileNameWithoutExtension(path);
        if (stem.Length == 0)
        {
            return name;
        }

        string package = PackagePrefix(path);
        if (name.StartsWith('@'))
        {
            return $"{package}{stem}>{name}"; // an anonymous frame's text may hold a '>' of its own (open item 334)
        }

        if (name == stem || name.StartsWith(stem + "/", StringComparison.Ordinal) || name.StartsWith(stem + ".", StringComparison.Ordinal))
        {
            return name == $"{stem}.{stem}" ? package + stem : package + name;
        }

        return name.Contains('>', StringComparison.Ordinal) ? name : $"{package}{stem}>{name}";
    }

    /// <summary>The package a file's folders name, dotted and ending in a dot (<c>pk.sub.</c> for <c>+pk\+sub\f.m</c>), or "".</summary>
    internal static string PackagePrefix(string path)
    {
        var parts = new List<string>();
        for (string? folder = Path.GetDirectoryName(path); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
        {
            string leaf = Path.GetFileName(folder);
            if (leaf.Length < 2 || leaf[0] != '+')
            {
                break;
            }

            parts.Insert(0, leaf[1..]);
        }

        return parts.Count == 0 ? string.Empty : string.Join('.', parts) + ".";
    }

    /// <summary>
    /// <c>getReport</c>'s text for <paramref name="exception"/> (open item 336): the header and message, and
    /// unless the form asked for is 'basic' the "Error in" blocks and the causes, in the MATLAB dialect. The
    /// JGS dialect keeps its own report: the header over the message in every form but 'basic'.
    /// </summary>
    private static string Report(JgsValue exception, IReadOnlyList<JgsValue> args, JgsRunningDialect dialect, int line, int col, int? width = null) =>
        Report(exception, args, dialect.IsMatlab, line, col, width);

    /// <summary>
    /// <c>getReport(ME)</c> in the MATLAB dialect's default form, wrapped at <paramref name="width"/>: what R2025b's
    /// <c>-batch</c> prints for an error no catch took (open item 357, ADR 0391).
    /// </summary>
    internal static string MatlabReport(JgsValue exception, int? width) => Report(exception, [exception], matlab: true, 0, 0, width);

    private static string Report(JgsValue exception, IReadOnlyList<JgsValue> args, bool matlab, int line, int col, int? width)
    {
        (_, string message) = ReadErrorValue("getReport", exception, line, col);

        // A long message wraps at the console's width, as R2025b's report does; a host with none wraps nothing (open item 350).
        if (width is { } columns && matlab)
        {
            message = JgsErrorReport.WrapToConsole(message, columns);
        }

        bool basic = args.Count > 1 && IsTextScalar(args[1])
            && string.Equals(TextOf(args[1]), "basic", StringComparison.OrdinalIgnoreCase);
        JgsValue? stack = Field(exception, "stack");
        Dictionary<string, JgsValue>[] frames = stack is { Type: JgsType.Struct } ? stack.AsStructArray.Elements : [];
        ReportInfo? info = exception.Type == JgsType.Struct && Reports.TryGetValue(exception.AsStructArray, out ReportInfo? held) ? held : null;

        // The report's view of frame k is the stack's, with what the catch kept beside it when the
        // stack still names the same frame at the same line.
        (string? Shown, ReportAnchor? Anchor) Mark(int k) =>
            info is not null && k < info.Frames.Length && k < frames.Length
                && info.Frames[k].Name == frames[k]["name"].AsString && info.Frames[k].Line == frames[k]["line"].AsNumber
                ? (info.Frames[k].Shown, info.Frames[k].Anchor)
                : (null, null);

        // A NET.NetException keeps its "Error using" line under 'basic' too (R2025b, net_exceptions;
        // ADR 0174): the .NET message is three lines of its own below it.
        bool net = exception.ClassName == Net.NetInvoke.NetExceptionClass;
        string? header = null;
        int listedFrom = 0;
        if (exception.Type == JgsType.Struct && UsingNames.TryGetValue(exception.AsStructArray, out string? usingName))
        {
            header = $"Error using {usingName}"; // a warning raised as an error (open item 306)
        }
        else if ((IsRaised(exception) || net || (!basic && !matlab)) && frames.Length > 0)
        {
            // A handle made from text is at line 0, and its header names no line (open item 334, measured).
            Dictionary<string, JgsValue> top = frames[0];
            string shownTop = FrameShownName(top, Mark(0).Shown);
            header = top["line"].AsNumber == 0 && top["name"].AsString.StartsWith('@')
                ? $"Error using {shownTop}"
                : $"Error using {shownTop} (line {top["line"].AsNumber:0})";
            listedFrom = info is { ShowsRaisingFrame: true } ? 0 : 1;
        }

        string text = header is null ? message : $"{header}\n{message}";
        if (basic || !matlab)
        {
            return text;
        }

        var listed = new List<(string Shown, string Name, string File, int Line, ReportAnchor? Anchor, string? Inner, (int Line, int Column)? Raised)>();
        for (int k = listedFrom; k < frames.Length; k++)
        {
            Dictionary<string, JgsValue> frame = frames[k];
            (string? shown, ReportAnchor? anchor) = Mark(k);
            listed.Add((FrameShownName(frame, shown), frame["name"].AsString,
                frame.TryGetValue("file", out JgsValue? file) && file.Type == JgsType.String ? file.AsString : string.Empty,
                (int)frame["line"].AsNumber, anchor, k > 0 ? frames[k - 1]["name"].AsString : null,
                k == 0 && info is { ErrorLine: > 0 } ? (info.ErrorLine, info.ErrorColumn) : null));
        }

        string blocks = JgsErrorReport.ErrorInBlocks(listed);
        if (blocks.Length > 0)
        {
            text += "\n\n" + blocks;
        }

        // The causes, each its own 'basic' report indented under "Caused by:" (measured).
        JgsValue[] causes = ExistingCauses(exception);
        if (causes.Length > 0)
        {
            var caused = new System.Text.StringBuilder(blocks.Length > 0 ? "\nCaused by:" : "\n\nCaused by:");
            foreach (JgsValue cause in causes)
            {
                string causeText = cause.Type == JgsType.Struct
                    ? Report(cause, [cause, JgsValue.Str("basic")], matlab, line, col, null)
                    : cause.Display();
                string indented = "    " + causeText.Replace("\n", "\n    ", StringComparison.Ordinal);
                caused.Append('\n').Append(width is { } wide ? JgsErrorReport.WrapToConsole(indented, wide) : indented); // the indent counts (open item 350)
            }

            text += caused.ToString();
        }

        return text;
    }

    /// <summary>Declares <c>error</c>, <c>MException</c>, and the three throwing verbs.</summary>
    private static void RegisterErrorObjects(
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define, Interpreter interpreter,
        JgsEnvironment env, JGraphScriptGlobals host, JgsRunningDialect dialect)
    {
        // error is re-declared here rather than edited where it was: the identifier-carrying form and
        // the MException form both need the shape this file defines, and one implementation of
        // "what did the caller mean by these arguments" is one fewer place for the two to disagree.
        Define("error", (args, line, col) =>
        {
            if (args.Count == 0)
            {
                throw new JgsRuntimeException(line, col, "error");
            }

            // error(errorStruct) re-raises something that already exists. An MException is not a
            // message structure, and R2025b refuses it by name (V6, measured); throw is its verb.
            if (args[0].Type == JgsType.Struct && args[0].ClassName == ExceptionClass && dialect.IsMatlab)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:error:invalidMessageType",
                    "The message must be specified as either a character vector, string scalar, or a message structure.");
            }

            if (args[0].Type == JgsType.Struct)
            {
                Arity("error", args, 1, line, col);
                (string existingId, string existingMessage) = ReadErrorValue("error", args[0], line, col);
                throw new JgsRuntimeException(line, col, existingId, existingMessage) { Raised = true };
            }

            // error('pkg:id') alone is refused, as warning's is (measured R2025b, open item 306).
            if (dialect.IsMatlab)
            {
                RefuseLoneIdentifier("error", args, line, col, messageType: false);
            }

            string first = Str("error", args, 0, line, col);
            bool hasIdentifier = args.Count > 1 && IsErrorIdentifier(first);
            throw new JgsRuntimeException(line, col,
                hasIdentifier ? first : string.Empty,
                FormatMessage(env, host, dialect, "error", args, hasIdentifier ? 1 : 0, hasIdentifier, line, col))
            {
                Raised = true,
            };
        });

        Define("MException", (args, line, col) =>
        {
            if (args.Count == 0)
            {
                throw new JgsRuntimeException(line, col, "MException needs an identifier.");
            }

            // MException insists on an identifier where error only accepts one, because an exception
            // built to be thrown later has nothing else to be recognised by.
            string identifier = Str("MException", args, 0, line, col);
            if (!IsErrorIdentifier(identifier))
            {
                throw new JgsRuntimeException(line, col,
                    $"MException: '{identifier}' is not an identifier — it must read component:mnemonic, with no spaces.");
            }

            // An identifier always came first here, so the message is a format even with no data
            // after it — MException('a:b', 'x \ y') warns and truncates in R2025b, as error does.
            return MakeException(
                identifier, FormatMessage(env, host, dialect, "MException", args, 1, identified: true, line, col));
        });

        // throw, rethrow and throwAsCaller differ in MATLAB only by which frame the report points at,
        // and JGraph reports the line the script is on either way — so the three are one behaviour
        // under three names, which ADR 0062 records rather than pretending otherwise.
        // V6 (ADR 0167): they carry the whole exception - its causes with it - and differ in the
        // stack the catch reports: throw's is where it threw from, rethrow keeps the one the
        // exception has, throwAsCaller leaves out the frame that called it.
        // x = throw(me) is R2025b's maxlhs, asked before the throw (open item 365, ADR 0399, measured).
        void DefineThrow(string name) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, ThrowBody(name))
            {
                // x = throw(me) is refused before the body runs (R2025b, measured: maxlhs), as rethrow's recorded count is.
                MatlabOutputCount = 0,
                MultiOutput = (args, wanted, line, col) => dialect.IsMatlab && wanted > 0
                    ? throw new JgsRuntimeException(line, col, "MATLAB:maxlhs", "Too many output arguments.")
                    : [ThrowBody(name)(args, line, col)],
            }));

        Func<IReadOnlyList<JgsValue>, int, int, JgsValue> ThrowBody(string name) =>
            (args, line, col) =>
            {
                // rethrow takes only an MException a catch bound (open item 357, ADR 0391, measured).
                if (dialect.IsMatlab && args.Count == 1 && args[0].ClassName == ExceptionClass)
                {
                    if (name == "rethrow" && !args[0].IsStructArray && !IsCaught(args[0]))
                    {
                        throw new JgsRuntimeException(line, col, "MATLAB:MException:rethrow:uncaughtException",
                            "RETHROW can only throw a previously caught exception.");
                    }
                }

                Arity(name, args, 1, line, col);
                (string identifier, string message) = ReadErrorValue(name, args[0], line, col);
                bool whole = args[0].ClassName is ExceptionClass or Net.NetInvoke.NetExceptionClass;
                throw new JgsRuntimeException(line, col, identifier, message)
                {
                    Carried = whole ? args[0] : null,
                    KeepsStack = whole && name == "rethrow",
                    DropsThrowingFrame = name == "throwAsCaller",
                    Raised = true,
                };
            };

        DefineThrow("throw");
        DefineThrow("rethrow");
        DefineThrow("throwAsCaller");

        // addCorrection(me, c): R2025b's refusals (open item 365, ADR 0399, measured). This build has no
        // matlab.lang.correction classes, so every correction given is refused as no scalar Correction.
        Define("addCorrection", (args, line, col) =>
        {
            if (args.Count == 0 || !IsExceptionValue(args[0]))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:UndefinedFunction", args.Count == 0
                    ? "Unrecognized function or variable 'addCorrection'."
                    : $"Undefined function 'addCorrection' for input arguments of type '{ClassOf(args[0], dialect)}'.");
            }

            if (args[0].IsStructArray && args[0].AsStructArray.Length != 1)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:MException:NonScalarMException", "MException must be scalar.");
            }

            if (args.Count < 2)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");
            }

            if (args.Count > 2)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:maxrhs", "Too many input arguments.");
            }

            throw new JgsRuntimeException(line, col, "MATLAB:MException:NonScalarCorrection",
                "Correction must be a scalar matlab.lang.correction.Correction object.");
        });

        // getReport(ME): R2025b's report (open items 13, 306 and 336, measured). 'basic' is the header and
        // the message; the default, 'extended', adds an "Error in" block for each frame the error unwound
        // through and the causes. The header names the frame error() or a throw verb raised it in, or the
        // built-in that refused (Error using warning); a refusal of the runtime's (an index past the end)
        // has none. 'hyperlinks' is taken and ignored: this build writes no links (ADR 0368).
        Define("getReport", (args, line, col) =>
        {
            ArityRange("getReport", args, 1, 8, line, col);
            if (dialect.IsMatlab)
            {
                RefuseExceptionArray(args[0], line, col); // open item 357, ADR 0391
            }

            return JgsValue.Str(Report(args[0], args, dialect, line, col, host.ConsoleWidth));
        });

        Define("lasterror", (args, line, col) =>
        {
            ArityRange("lasterror", args, 0, 1, line, col);
            JgsValue last = MakeException(interpreter.LastErrorIdentifier, interpreter.LastError);
            MarkCaught(last); // rethrow(lasterror) re-raises it, as R2025b's struct does (open item 357)
            return last;
        });
    }
}
