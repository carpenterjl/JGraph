namespace JGraph.Scripting.Jgs;

/// <summary>
/// The builtins that need the running interpreter itself: <c>eval</c> and its family, the workspace
/// questions (<c>exist</c>, <c>who</c>), argument checking, and the error history. Like the operator
/// function forms, only something holding the interpreter can declare these, so the two workspace
/// owners call <see cref="RegisterEvalBuiltins"/> right after they build one.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>What <c>which</c> answers for a variable as a value (R2025b, open item 329).</summary>
    private const string WhichVariable = "variable";

    /// <summary>
    /// Every name <see cref="RegisterEvalBuiltins"/> declares that <c>CreateGlobals</c> does not, so
    /// the editor's name list can be told about them the same way it is told about <c>run</c>.
    /// (<c>warning</c> is left out: it is re-declared here, but it already exists.)
    /// </summary>
    internal static IReadOnlyList<string> EvalBuiltinNames { get; } =
    [
        "eval", "evalc", "evalin", "assignin", "str2func", "str2num",

        // Open item 122: the table verbs that convert and join through the interpreter.
        "vartype", "convertvars", "table2cell", "innerjoin", "stack",

        // Open item 356: cell2table and renamevars, which run R2025b's text through the interpreter.
        "cell2table", "renamevars",
        "exist", "who", "which", "builtin", "narginchk", "nargoutchk", "nargchk",

        // P5: edit, silent headless as R2025b's is; the Script Workspace reads it at the prompt.
        "edit",

        // M145: feval resolves the name it is handed through the interpreter, so it moved here.
        "feval",
        "nargin", "nargout",

        // K9: a name-value structure back into its pairs.
        "namedargs2cell",

        // K12: the indexing a subscript structure spells, which the C++ interface reaches properties by.
        "substruct", "subsref", "subsasgn",

        // K3b: pcode reads names where a call would find them.
        "pcode",
        "lasterr", "lasterror", "lastwarn", "refreshdata",

        // M62: the error objects — error is re-declared over its plain form, the rest are new.
        "error", "MException", "throw", "rethrow", "throwAsCaller",
        "addCorrection", // open item 365: MException's method, refused here as R2025b refuses a value that is no Correction
        "func2str", "functions", "mfilename", "inputname",

        // M62: the search path is interpreter state, so the builtins that manage it are declared here.
        "path", "addpath", "rmpath", "genpath", "pathsep", "type",

        // M58: the legacy function plotters take their function as text, which needs the interpreter
        // to turn into a handle — the same reason eval itself is declared here.
        "ezplot", "ezplot3", "ezpolar", "ezsurf", "ezmesh", "ezsurfc", "ezmeshc",
        "ezcontour", "ezcontourf",

        // M68: the class questions need the interpreter, because what classes exist is interpreter
        // state — a class is defined by loading a file, exactly as a function is.
        "addCause", "isobject", "properties", "methods", "metaclass", "ismethod", "superclasses",
        "findprop", // open item 91
        "addprop", // open item 380, ADR 0414

        // ADR 0174: the .NET names need the session's type catalog and its warning state.
        "NET", "meta", "dotnetenv", "isjava",

        // ADR 0179: jgraph.net.compile loads what it builds into the session's catalog.
        "jgraph",

        // ADR 0181: the shared-library names load into, and list, the session's native host.
        "loadlibrary", "unloadlibrary", "libisloaded", "libfunctions", "calllib", "libpointer", "libstruct", "mexext", "mex",
        "methodsview", "libfunctionsview", // ADR 0183

        // ADR 0176: import reads and adds to the running scope's imports.
        "import", "enumeration",

        // V6 (#28): isprop asks a user object's class, a built-in object or a graphics handle.
        "isprop",

        // V6 (#105): a timer's command-string callback is evaluated by the interpreter, in the base
        // workspace, so the timer verbs are declared here.
        "timer", "start", "stop", "wait",

        // V6 (#106, #108): events(name) asks the interpreter which classes exist, and the listener
        // verbs report a failing callback to the run's host.
        "addlistener", "listener", "notify", "events",

        // V10 (#29): onCleanup is a class the interpreter defines from source on first use.
        "onCleanup",

        // V6 (#112): a matfile's reads build the objects a file holds, which needs the classes.
        "matfile",

        // V6 (#121, #122): the table verbs join values by the bracket's rules, addvars reads the
        // call it was written as, and rowfun and varfun run script code.
        "table2array", "addvars", "varfun", "rowfun",

        // Device classes plan, stage 2: the serial port's objects belong to the session.
        "serialport", "serialportlist", "serialportfind", "internal",
        "serialExplorer", // Stage D13: the host's Serial Explorer pane
        "appdesigner", // Designer plan DS2: the host's App Designer window
        "visdiff", // App Designer window plan W14: the host's Comparison Tool, or a comparison object
        // App Designer window plan W11: the debugger's words over the session's breakpoints.
        "dbstop", "dbclear", "dbstatus", "dbcont", "dbstep", "dbquit", "dbstack", "dbup", "dbdown", "dbtype",
        // App Designer window plan W10: the Code Analyzer from the prompt.
        "checkcode", "mlint", "codeIssues",

        // Stage D2: the network clients and servers, their finds, the echo servers and resolvehost.
        "tcpclient", "tcpserver", "udpport", "tcpclientfind", "tcpserverfind", "udpportfind", "echotcpip", "echoudp", "resolvehost",

        // Stage D3: Bluetooth classic and Low Energy.
        "bluetooth", "bluetoothlist", "ble", "blelist",

        // Stage D4: VISA instruments.
        "visadev", "visadevlist", "visadevfind",

        // Stage D6: the joystick.
        "vrjoystick",

        // Stage D10: audio devices. sound is registered here over the base layer's host-audio sound, so it is
        // listed there; soundsc plays through it.
        "audioplayer", "audiorecorder", "audiodevinfo", "audiodevreset", "soundsc",

        // Stage D10b: MIDI.
        "mididevinfo", "mididevice", "midimsg", "midimsgtype", "midisend", "midireceive",
        "midicontrols", "midiread", "midisync", "midicallback", "midiid",

        // Stage D11: cameras.
        "webcamlist", "webcam",

        // U9: the tree makers and verbs and the styles resolve handles through the interpreter.
        "uitreenode", "expand", "collapse", "move", "scroll", "uistyle", "addStyle", "removeStyle",

        // U9b: a uihtml's event for its page.
        "sendEventToHTMLSource",

        // U11: GUIDE's runtime calls back into the app's own file, and guide answers its removal.
        // (openfig and hgload are re-declared here over their plain forms, so they are not listed.)
        "gui_mainfcn", "guide",

        // Open items 169 and 245: the session questions; inmem and the locks ask the interpreter.
        "ver", "prefdir", "userpath", "usejava", "inmem", "mlock", "munlock", "mislocked",

        // Open item 173: secretID constructs the class the interpreter supplies.
        "secretID",
    ];

    /// <summary>Declares the interpreter-backed builtins into <paramref name="env"/>.</summary>
    internal static void RegisterEvalBuiltins(
        JgsEnvironment env, Interpreter interpreter, JGraphScriptGlobals host)
    {
        // The interpreter's running dialect (V11, ADR 0172): the registrars below that read a dialect
        // read the calling code's at the call, as CreateGlobals's do.
        JgsRunningDialect dialect = interpreter.RunningDialect;
        void Define(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body)));

        void DefineBare(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body) { AutoCallsBare = true }));

        RegisterPathBuiltins(env, interpreter, host);
        RegisterPcodeBuiltins(env, interpreter, host); // pcode (stage K3b)
        RegisterEvaluation(Define, env, interpreter, host);
        RegisterWorkspaceQuestions(Define, env, interpreter, host);
        RegisterErrorHistory(Define, env, interpreter, host);

        // builtin(name, args…) is its own callable rather than a delegate: everything it does — the
        // output count, the statement form, the call site — is the target's (M145, step 7).
        env.Builtins.Register("builtin", JgsValue.Function(new JgsBuiltinForwarder(interpreter)));
        RegisterErrorObjects(Define, interpreter, env, host, dialect);
        host.WarningBacktrace = (at, linked) => WarningBacktraceText(interpreter, at, linked); // a -batch warning's backtrace (open item 357, ADR 0391), evalc's (open item 365)
        host.RunningLine = interpreter.WarningLine; // a built-in warning's backtrace (open item 365, ADR 0399)
        RegisterIntrospection(Define, DefineBare, interpreter, host);
        RegisterLegacyFunctionPlotBuiltins(env, interpreter);
        RegisterClassBuiltins(env, interpreter);
        RegisterUiTreeBuiltins(env, interpreter);
        RegisterCleanupBuiltins(env, interpreter);
        RegisterTimerBuiltins(env, interpreter, host, dialect);
        RegisterEventBuiltins(env, interpreter, host);
        RegisterMatFileBuiltins(env, interpreter, host);
        RegisterTableFormBuiltins(env, interpreter);
        RegisterNetBuiltins(env, interpreter);
        RegisterNetCompile(env, interpreter);
        RegisterSharedLibraryBuiltins(env, interpreter);
        RegisterDeviceBuiltins(env, interpreter, host);
        RegisterAppDesignerBuiltin(env, interpreter, host); // designer plan DS2
        RegisterComponentMetadataBuiltins(env, interpreter, host); // a custom UI component's library metadata (App Designer window plan W15)
        RegisterComparisonBuiltins(env, interpreter, host); // App Designer window plan W14
        RegisterDebugBuiltins(env, interpreter, host); // App Designer window plan W11
        RegisterSessionQuestions(env, interpreter, host); // open items 169 and 245
        RegisterSecretIdBuiltin(env, interpreter); // open item 173
        RegisterCodeAnalyzerBuiltins(env, interpreter, host); // App Designer window plan W10
        RegisterFigFileBuiltins(env, interpreter, host); // U11
        RegisterTableVerbs(env, interpreter); // open item 122
        RegisterTableNameVerbs(env, interpreter); // cell2table, renamevars, array2table in MATLAB code over the line above (open item 356)
        RegisterTableLeftovers(env, interpreter, host); // open item 128: over the missing-value verbs and summary
        JgsCategoricalCharts.Register(env); // open item 120: over every wrapper of the chart verbs
        RegisterBracketVerbs(env, interpreter); // open item 124: last, over every wrapper of the three
        RegisterSlicesAndModes(env); // open item 346 (ADR 0386): num2cell, mode and a complex median in MATLAB code
        RegisterR2025bRefusals(env, interpreter, host); // open item 123: over every wrapper of the verbs it guards
        RegisterReductionSubjects(env); // open item 387 (ADR 0415): a reduction's string, cell, struct, char or integer subject in MATLAB code
        RegisterTableMath(env, interpreter, host); // open item 364 (ADR 0401): last, a table argument to the math verbs, each variable to the verb as the session has it
        WrapTimeTextVerbs381(env); // open item 381 (ADR 0418): over the table math, isequal/max/min of a time beside text, bit verbs and mean beside a table, realsqrt/reallog/nextpow2 checks

        // refreshdata belongs with the handle verbs and is registered here only because it is the one
        // of them that reads a workspace, which is a thing only the interpreter knows about.
        env.Builtins.Register("refreshdata", JgsValue.Function(new BuiltinFunction(
            "refreshdata", (args, line, col) => RefreshData(args, interpreter, line, col))
        { BindsAnsAsStatement = false, AutoCallsBare = true }));
    }

    // --- Introspection ----------------------------------------------------------------------------

    /// <summary>
    /// The builtins that ask a function or a script about itself (M39). Each needs something the
    /// interpreter holds and nothing else does: the handle's own syntax tree, the running file, or
    /// the expression the current call was written as.
    /// </summary>
    private static void RegisterIntrospection(
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define,
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> DefineBare,
        Interpreter interpreter, JGraphScriptGlobals host)
    {
        Define("func2str", (args, line, col) =>
        {
            Arity("func2str", args, 1, line, col);
            return JgsValue.Str(SourceTextOf("func2str", args[0], line, col, interpreter.Dialect.IsMatlab));
        });

        Define("functions", (args, line, col) =>
        {
            Arity("functions", args, 1, line, col);
            if (interpreter.Dialect.IsMatlab && IsEmptyFunctionHandle(args[0]))
            {
                // R2025b's refusal of an empty handle, func2str's (open item 388, ADR 0413, probe p12f1).
                throw new JgsRuntimeException(line, col, "MATLAB:character:MustBeScalar", "Function_handle argument must be scalar.");
            }

            if (args[0].Type != JgsType.Function)
            {
                throw new JgsRuntimeException(line, col, "functions expects a function handle.");
            }

            // A named handle reports what it captured: the kind of target, and the file it came
            // from — a path function's own file, not the run's (M145).
            IJgsCallable callable = args[0].AsCallable;
            string file = callable is NamedHandle named
                ? named.File ?? string.Empty
                : callable is UserFunction ? host.RunScriptPath ?? string.Empty : string.Empty;
            IJgsCallable target = callable is NamedHandle captured ? captured.Captured : callable;
            return JgsValue.Struct(new Dictionary<string, JgsValue>(StringComparer.Ordinal)
            {
                // R2025b: func2str's text, the anonymous one's @ included (measured, ADR 0213).
                ["function"] = JgsValue.Str(interpreter.Dialect.IsMatlab
                    ? SourceTextOf("functions", args[0], line, col, matlab: true)
                    : SourceTextOf("functions", args[0], line, col).TrimStart('@')),
                ["type"] = JgsValue.Str(target is AnonymousFunction ? "anonymous" : target is UserFunction or IJgsUnanswered ? "simple" : "builtin"),
                ["file"] = JgsValue.Str(file),
            });
        });

        // mfilename answers when its bare name is mentioned, the way MATLAB's does; without that,
        // disp(mfilename) would hand disp the function rather than the file's name.
        DefineBare("mfilename", (args, line, col) =>
        {
            ArityRange("mfilename", args, 0, 1, line, col);

            // The file the running code was read from - a function's, a class's, an .mlapp's (U7:
            // a method used to answer with the script that called it) - or the script being run.
            string? path = interpreter.CurrentFile is { Length: > 0 } running && Path.IsPathRooted(running) && File.Exists(running)
                ? running
                : host.RunScriptPath;

            // Bare mfilename is the name without its extension; 'fullpath' asks for the whole path
            // minus the extension. Code typed at the prompt has no file, and reports nothing.
            if (string.IsNullOrEmpty(path))
            {
                return JgsValue.Str(string.Empty);
            }

            bool full = args.Count == 1 && Str("mfilename", args, 0, line, col) == "fullpath";
            string withoutExtension = Path.Combine(
                Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileNameWithoutExtension(path));

            return JgsValue.Str(full ? withoutExtension : Path.GetFileNameWithoutExtension(path));
        });

        // inputname reads the call site the frame was handed (V9.2, ADR 0170): a script has none
        // and is refused with R2025b's words; a function called with no argument syntax - a
        // callback from cellfun, arrayfun, an ErrorHandler - has none either and answers '', as does
        // an index past the arguments and an argument written as anything but a plain name; index
        // zero is refused. A dotted method call's receiver is its first argument (measured).
        Define("inputname", (args, line, col) =>
        {
            Arity("inputname", args, 1, line, col);
            int which = Count("inputname", args, 0, line, col);
            if (interpreter.InScript)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:inputname:notSupportedInScript",
                    "Calling inputname from scripts is not supported");
            }

            if (which < 1)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:inputname:argNumberNotValid", "Argument number is not valid.");
            }

            if (interpreter.CurrentCall is not { } call)
            {
                return JgsValue.Str(string.Empty);
            }

            Expr? written;
            if (interpreter.CurrentReceiver is { } receiver)
            {
                written = which == 1 ? receiver : which - 2 < call.Arguments.Count ? call.Arguments[which - 2] : null;
            }
            else
            {
                written = which - 1 < call.Arguments.Count ? call.Arguments[which - 1] : null;
            }

            return JgsValue.Str(written is VariableExpr variable ? variable.Name : string.Empty);
        });
    }

    /// <summary>
    /// The source text of a function handle, as func2str prints it. An anonymous function written in
    /// the MATLAB dialect is R2025b's text of it (<c>@(x)x+1</c>, open items 22 and 54), and with
    /// <paramref name="matlab"/> a named handle is its bare name (<c>func2str(@sin)</c> is
    /// <c>'sin'</c>); the JGS dialect keeps its own spelling of both.
    /// </summary>
    internal static string SourceTextOf(string name, JgsValue value, int line, int col, bool matlab = false)
    {
        if (name == "func2str" && IsEmptyFunctionHandle(value))
        {
            // R2025b's refusal of a 0-by-0 handle (open item 379, ADR 0406, probe p379b).
            throw new JgsRuntimeException(line, col, "MATLAB:character:MustBeScalar", "Function_handle argument must be scalar.");
        }

        if (value.Type != JgsType.Function)
        {
            throw new JgsRuntimeException(line, col, $"{name} expects a function handle.");
        }

        return value.AsCallable switch
        {
            AnonymousFunction { Declaration: { Dialect.IsMatlab: true, MatlabText: { } written } } => written,
            AnonymousFunction anonymous => AstPrinter.Print(anonymous.Declaration),
            Net.NetCallable net => net.Name, // R2025b writes a .NET method's handle without its @ (ADR 0174)
            { } callable => matlab ? callable.Name : "@" + callable.Name,
            _ => throw new JgsRuntimeException(line, col, $"{name} expects a function handle."),
        };
    }

    // --- Evaluating text --------------------------------------------------------------------------

    private static void RegisterEvaluation(
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define,
        JgsEnvironment env, Interpreter interpreter, JGraphScriptGlobals host)
    {
        // eval takes the count it was asked for (V9.1): as a statement the text's last line runs as
        // the statement it is (`eval('np();')` gives np a nargout of 0), as an expression the last
        // line's value is the answer.
        // A name nothing answers in the text itself is headed "Error using eval" (open item 350, ADR 0385).
        JgsValue Eval(IReadOnlyList<JgsValue> args, bool asStatement, int line, int col)
        {
            try
            {
                return EvalText(args, asStatement, line, col);
            }
            catch (JgsRuntimeException error) when (error.HeadsEvalText("eval"))
            {
                throw; // never reached: the filter only names the verb
            }
        }

        JgsValue EvalText(IReadOnlyList<JgsValue> args, bool asStatement, int line, int col)
        {
            ArityRange("eval", args, 1, 2, line, col);

            // eval(try, catch) runs the second string only if the first fails — MATLAB's pre-try/catch
            // way of writing a recovery, and still in plenty of code.
            if (args.Count == 2)
            {
                try
                {
                    return interpreter.EvaluateSource(Str("eval", args, 0, line, col), interpreter.CurrentFrame, line, col, asStatement, bareWordIsBuiltin: !asStatement);
                }
                catch (JgsRuntimeException error)
                {
                    interpreter.LastError = error.Message;
                    return interpreter.EvaluateSource(Str("eval", args, 1, line, col), interpreter.CurrentFrame, line, col, asStatement, bareWordIsBuiltin: !asStatement);
                }
            }

            // Asked for a value, the bare text 'true' answers the built-in past a true.m (R2025b, open item 329).
            return interpreter.EvaluateSource(Str("eval", args, 0, line, col), interpreter.CurrentFrame, line, col, asStatement, bareWordIsBuiltin: !asStatement);
        }

        env.Builtins.Register("eval", JgsValue.Function(new BuiltinFunction(
            "eval", (args, line, col) => Eval(args, asStatement: false, line, col))
        {
            MultiOutput = (args, wanted, line, col) =>
            {
                if (wanted == 0)
                {
                    Eval(args, asStatement: true, line, col);
                    return [];
                }

                return [Eval(args, asStatement: false, line, col)];
            },
            TakesOutputCount = true,
        }));

        // str2num evaluates its text inside brackets, which is exactly what separates it from
        // str2double: '[1 2 3]' is a vector, '1+1' is 2, and '1 2; 3 4' is a matrix because the
        // brackets make the spaces and the semicolon separators. Evaluated bare, as this once was,
        // '1,2' was two statements and answered the last one. A char matrix is one row of the
        // bracket per row of text. Text that does not evaluate answers the 0-by-0 empty rather than
        // failing, which is MATLAB's behaviour and the reason callers who only ever have a number
        // are steered to str2double instead; [x, ok] = str2num(...) says which happened.
        JgsValue[] EvaluateBracketed(IReadOnlyList<JgsValue> args, int line, int col)
        {
            Arity("str2num", args, 1, line, col);
            string[] rows = args[0].IsCharMatrix
                ? args[0].CharMatrixRows()
                : [Str("str2num", args, 0, line, col)];
            string source = "[" + string.Join(";", rows) + "]";

            try
            {
                JgsValue answer = interpreter.EvaluateSource(source, interpreter.CurrentFrame, line, col);
                if (answer.Type == JgsType.Null)
                {
                    answer = JgsEmpty.Zero();
                }
                else if (answer.Type == JgsType.Array && answer.ArrayLength == 1 && answer.ElementAt(0).Type == JgsType.Complex)
                {
                    answer = answer.ElementAt(0); // [3+4i] is the complex scalar, as 3+4i is
                }

                return [answer, JgsValue.Bool(true)];
            }
            catch (JgsException)
            {
                return [JgsEmpty.Zero(), JgsValue.Bool(false)];
            }
        }

        env.Builtins.Register("str2num", JgsValue.Function(new BuiltinFunction(
            "str2num", (args, line, col) => EvaluateBracketed(args, line, col)[0])
        {
            MultiOutput = (args, wanted, line, col) => EvaluateBracketed(args, line, col),
        }));

        // regexprep's ${...} replacements are MATLAB code — regexprep('hello', '^(.)', '${upper($1)}')
        // — so the builtin is declared again here with the interpreter to run them, and wrapped again
        // so that a container subject still maps element by element.
        env.Builtins.Register("regexprep", JgsValue.Function(new BuiltinFunction(
            "regexprep",
            (args, line, col) => ReplaceMatches(
                args,
                (code, l, c) => interpreter.EvaluateSource(code, interpreter.CurrentFrame, l, c),
                line, col))));
        MapTextSubject(env, new SubjectMap("regexprep", TextAnswer.Text));

        Define("evalc", (args, line, col) =>
        {
            ArityRange("evalc", args, 1, 2, line, col);
            host.BeginCapture();
            string captured;

            try
            {
                // The text runs as statements: evalc answers what they printed, never a value.
                interpreter.EvaluateSource(Str("evalc", args, 0, line, col), interpreter.CurrentFrame, line, col, asStatement: true);
            }
            catch (JgsRuntimeException error) when (error.HeadsEvalText("evalc"))
            {
                throw; // never reached: "Error using evalc" (open item 350)
            }
            finally
            {
                // The buffer is closed even when the code failed part way through: leaving it open
                // would silently swallow the rest of the session's output.
                captured = host.EndCapture();
            }

            // R2025b's evalc answers without the U+FFFF characters that lead its capture (measured,
            // open item 308: evalc of fprintf('%s', char(65535)) is empty, of fprintf('a%s',
            // char(65535)) keeps it, and of disp(char(65535)) is the newline alone).
            if (JgsRunningDialect.ThreadIsMatlab)
            {
                captured = captured.TrimStart('\uFFFF');
            }

            return JgsValue.Str(captured);
        });

        // The named workspace is installed as the current frame while the text runs, so a function
        // the text calls sees it as its caller (M145); the text's own names still resolve from the
        // file that called evalin, as MATLAB's do.
        env.Builtins.Register("evalin", JgsValue.Function(new BuiltinFunction(
            "evalin", (args, line, col) => EvalIn(args, 1, line, col)[0])
        {
            // As a statement the text runs as statements in the named workspace (V9.1).
            MultiOutput = (args, wanted, line, col) => EvalIn(args, wanted, line, col),
            TakesOutputCount = true,
        }));

        // A name nothing answers in the text itself is headed "Error using evalin" (open item 350, ADR 0385).
        JgsValue[] EvalIn(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
        {
            Arity("evalin", args, 2, line, col);
            try
            {
                if (wanted == 0)
                {
                    interpreter.ExecuteSourceIn(
                        Str("evalin", args, 1, line, col), WorkspaceNamed("evalin", args, 0, interpreter, line, col), line, col);
                    return [];
                }

                return [interpreter.EvaluateSourceIn(
                    Str("evalin", args, 1, line, col), WorkspaceNamed("evalin", args, 0, interpreter, line, col), line, col, bareWordIsBuiltin: true)];
            }
            catch (JgsRuntimeException error) when (error.HeadsEvalText("evalin"))
            {
                throw; // never reached
            }
        }

        Define("assignin", (args, line, col) =>
        {
            Arity("assignin", args, 3, line, col);
            JgsEnvironment target = WorkspaceNamed("assignin", args, 0, interpreter, line, col);
            string name = Str("assignin", args, 1, line, col);

            // An anonymous function's workspace is the snapshot its handle took: a captured name can
            // be changed, a new one cannot be added, and MATLAB refuses with these words (M145).
            if (target.IsStaticWorkspace && !target.IsBoundWithinStaticWorkspace(name))
            {
                throw new JgsRuntimeException(line, col, $"Attempt to add \"{name}\" to a static workspace.");
            }

            // So is the frame of a function with nested functions, a name its text never binds (open item
            // 350, ADR 0385, measured): R2025b's report heads it "Error using assignin".
            if (interpreter.Dialect.IsMatlab && Interpreter.AddsToStaticWorkspace(target, name))
            {
                JgsRuntimeException refused = Interpreter.StaticWorkspaceViolation(name, line, col);
                refused.UsingName = "assignin";
                throw refused;
            }

            // M2: the named workspace's binding is an entry of its own, so it takes a counted
            // share; storing the caller's wrapper would let a later write to either name reach both.
            target.Declare(name, interpreter.CopyForBinding(args[2]));
            return JgsValue.Null;
        });

        // feval takes a handle *or a name*, and answers as many outputs as it is asked for. Both
        // halves were missing until M69's form probe ran the documented syntaxes: `feval('sin', x)`
        // is the form MATLAB documents first and this refused it by type, and `[q, r] = feval(@f, x)`
        // silently produced one value because the entry carried no MultiOutput body — a wrong answer
        // rather than an error, which is the worse of the two failures. It takes the count at every
        // value (V9.1): `feval(f);` hands f a nargout of 0, and its call site minus itself (V9.2).
        env.Builtins.Register("feval", JgsValue.Function(new BuiltinFunction(
            "feval",
            (args, line, col) =>
            {
                JgsValue[] outputs = Feval(interpreter, args, 1, line, col);
                return outputs.Length > 0 ? outputs[0] : JgsValue.Null;
            })
        {
            MultiOutput = (args, wanted, line, col) => Feval(interpreter, args, wanted, line, col),
            TakesOutputCount = true,
        }));

        Define("str2func", (args, line, col) =>
        {
            Arity("str2func", args, 1, line, col);
            string text = Str("str2func", args, 0, line, col).Trim();

            // An @(…) body is a function to build; anything else is the name of one that exists.
            if (text.StartsWith('@'))
            {
                // A handle str2func builds captures nothing (appendix A #80): R2025b evaluates the
                // text outside every workspace, so a free name in the body is a function resolved
                // at the call, never the caller's variable of that name. The text is evaluated in
                // an empty static workspace over the built-in layer — nothing to capture, and the
                // handle still carries the caller's file for its local functions.
                JgsEnvironment defining = interpreter.Dialect.IsMatlab
                    ? new JgsEnvironment(interpreter.CurrentFrame.Builtins.Root) { IsStaticWorkspace = true }
                    : interpreter.CurrentFrame;
                return interpreter.EvaluateSource(text, defining, line, col);
            }

            // The same handle @name would make where the call stands (M145). A name nothing answers
            // is still a handle in R2025b, refused only when called (U11): GUIDE's main function
            // turns every first argument into one, 'Visible' included.
            if (interpreter.TryMakeHandle(text, interpreter.CurrentFrame, out JgsValue handle))
            {
                return handle;
            }

            return interpreter.Dialect.IsMatlab && IsValidVariableName(text)
                ? interpreter.UnansweredHandle(text, interpreter.CurrentFrame)
                : throw new JgsRuntimeException(line, col, $"str2func: '{text}' is not a function.");
        });

        _ = host;
    }

    /// <summary>
    /// <c>feval(f, args…)</c> asked for <paramref name="wanted"/> outputs: the target is held to
    /// its output count after feval's own arguments ran (V9.3, measured: <c>x = feval(@none_out_arg,
    /// bump())</c> runs bump), and runs under the written call minus <c>f</c> as its call site, so
    /// <c>inputname</c> in the target names the caller's variables as a written call would (V9.2,
    /// #79). A pending call that is not this feval — the handle came through another road — hands
    /// the target no site.
    /// </summary>
    internal static JgsValue[] Feval(
        Interpreter interpreter, IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        IJgsCallable target = FevalTarget(interpreter, args, line, col);
        var rest = new JgsValue[args.Count - 1];
        for (int i = 1; i < args.Count; i++)
        {
            rest[i - 1] = args[i];
        }

        CallExpr? site = interpreter.PendingCall is { Callee: VariableExpr { Name: "feval" } } written
            && written.Arguments.Count == args.Count
            ? new CallExpr(written.Arguments[0], written.Arguments.Skip(1).ToArray())
            {
                Line = written.Line,
                Column = written.Column,
            }
            : null;

        return interpreter.WithPendingCall(site, () =>
        {
            JgsOutputDemand.Refuse(target, wanted, line, col);
            return target is IJgsMultiCallable several
                ? several.CallMultiple(rest, wanted, line, col)
                : [target.Call(rest, line, col)];
        });
    }

    /// <summary>
    /// What <c>feval</c> is being asked to call: a function handle, or the name of one as text.
    /// </summary>
    /// <remarks>
    /// MATLAB documents <c>feval(name, x1, ..., xn)</c> before the handle form, and a ported script
    /// is as likely to hold the name in a variable as the handle. The name resolves the way the same
    /// name written as a call would — Invoke mode, from the frame the call is made in — so a path
    /// file answers to it as readily as a builtin (M145; it used to be refused by name).
    /// </remarks>
    private static IJgsCallable? PackagedFunction(Interpreter interpreter, string dotted)
    {
        string[] parts = dotted.Split('.');
        if (interpreter.Resolver.BuiltinOf(parts[0]) is not { Type: JgsType.Struct } value)
        {
            return null;
        }

        for (int i = 1; i < parts.Length; i++)
        {
            if (value.Type != JgsType.Struct || !value.AsStruct.TryGetValue(parts[i], out JgsValue? next))
            {
                return null;
            }

            value = next;
        }

        return value.Type == JgsType.Function ? value.AsCallable : null;
    }

    private static IJgsCallable FevalTarget(
        Interpreter interpreter, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "feval needs a function to call.");
        }

        if (args[0].Type == JgsType.Function)
        {
            return args[0].AsCallable;
        }

        // feval of an empty function handle is R2025b's refusal (open item 388, ADR 0413, probe p12f1).
        if (interpreter.Dialect.IsMatlab && IsEmptyFunctionHandle(args[0]))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:feval:argMustBeScalar", "Function_handle argument must be scalar.");
        }

        if (args[0].Type == JgsType.String)
        {
            // Both phases, as a written call: a bound handle is called, and anything else is resolved
            // with the classes of the arguments feval will pass on.
            string name = args[0].AsString;
            Resolution found = interpreter.Resolver.Invoke(name, interpreter.CurrentFrame, dynamic: true); // by text: private/ before a wildcard import (P3)
            if (found.Layer != ResolutionLayer.Bound)
            {
                found = interpreter.Resolver.Invoke(name, found, args.Skip(1).ToArray());
            }

            if (found.Found && found.Value.Type == JgsType.Function)
            {
                return found.Value.AsCallable;
            }

            // feval('System.Math.Max', 3, 4): a .NET static method named by text (ADR 0174).
            if (name.Contains('.', StringComparison.Ordinal) && interpreter.TryMakeHandle(name, interpreter.CurrentFrame, out JgsValue net))
            {
                return net.AsCallable;
            }

            // feval('NET.addAssembly', …), feval('containers.Map'): a function of a built-in package,
            // the only road JGS has to one (ADR 0176).
            if (name.Contains('.', StringComparison.Ordinal) && PackagedFunction(interpreter, name) is { } packaged)
            {
                return packaged;
            }

            // R2025b's words for a name nothing answers, as a written call of it gets them (K0,
            // feval_nopragma: the function a deployed program was not built with).
            if (interpreter.Dialect.IsMatlab && IsValidVariableName(name))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:UndefinedFunction", args.Count > 1
                    ? $"Undefined function '{name}' for input arguments of type '{ClassOf(args[1], JgsDialect.Matlab)}'."
                    : $"Unrecognized function or variable '{name}'.");
            }

            throw new JgsRuntimeException(line, col, $"feval: '{name}' is not a function.");
        }

        throw new JgsRuntimeException(
            line, col, $"feval expects a function handle or a function name, but got a {args[0].TypeName}.");
    }

    /// <summary>Resolves MATLAB's workspace words to an environment.</summary>
    private static JgsEnvironment WorkspaceNamed(
        string name, IReadOnlyList<JgsValue> args, int index, Interpreter interpreter, int line, int col) =>
        Str(name, args, index, line, col) switch
        {
            "base" => interpreter.Globals,

            // The workspace of whoever called the function that is asking. At the top level nothing
            // called it, and MATLAB's answer there is the base workspace.
            "caller" => interpreter.CallerFrame ?? interpreter.Globals,
            var other => throw new JgsRuntimeException(line, col, $"{name}: '{other}' is not 'base' or 'caller'."),
        };

    // --- Workspace questions ----------------------------------------------------------------------

    private static void RegisterWorkspaceQuestions(
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define,
        JgsEnvironment env, Interpreter interpreter, JGraphScriptGlobals host)
    {
        // nargin and nargout are two different questions wearing one name. Inside a function body
        // they are the *variables* a call declared, bound by JgsCallable when the frame opens; called
        // with an argument they ask about a function that is not running. The local binding shadows
        // this one, which is MATLAB's arrangement and not a collision to be resolved.
        Define("nargin", (args, line, col) =>
            JgsValue.Number(DeclaredArgumentCount("nargin", args, env, interpreter, line, col)));

        Define("nargout", (args, line, col) =>
            JgsValue.Number(DeclaredArgumentCount("nargout", args, env, interpreter, line, col)));

        // A name-value structure as the pairs that made it, to pass on to another function's
        // arguments block (stage K9, measured: a 1-by-2n cell, char names, the fields in order).
        Define("namedargs2cell", (args, line, col) =>
        {
            Arity("namedargs2cell", args, 1, line, col);
            if (args[0].Type != JgsType.Struct || args[0].IsStructArray)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:namedargs2cell:nonScalarStruct", "Input must be a scalar structure.");
            }

            var pairs = new List<JgsValue>();
            foreach ((string name, JgsValue value) in args[0].AsStruct)
            {
                pairs.Add(JgsValue.Str(name));
                pairs.Add(value);
            }

            return JgsValue.Cell([.. pairs]);
        });

        // substruct, subsref and subsasgn (stage K12).
        RegisterSubscriptBuiltins(env, interpreter);

        // exist and which ask Query mode (M145, step 7): every layer that holds the name as a
        // function, in the resolver's order with no argument to dispatch on — a nested or local
        // function, the running file's private/, the current folder, the addpath folders, the
        // built-in. In the JGS dialect the walk is the whole order, and a function anywhere in it
        // is the dialect's "built-in" answer, as it always was.
        bool IsBuiltinHere(string name) =>
            interpreter.Dialect.IsMatlab
                ? interpreter.Resolver.BuiltinOf(name) is { Type: JgsType.Function }
                : interpreter.Resolver.Lookup(name, interpreter.CurrentFrame).Value is { Type: JgsType.Function };

        bool AFileAnswers(string name) =>
            interpreter.Dialect.IsMatlab
            && interpreter.Resolver.Query(name, interpreter.CurrentFrame)
                .Any(found => found.Layer is not (ResolutionLayer.Builtin or ResolutionLayer.ExplicitImport or ResolutionLayer.WildcardImport)); // an imported function is no file exist knows (P3, measured 0)

        Define("exist", (args, line, col) =>
        {
            ArityRange("exist", args, 1, 2, line, col);
            string name = Str("exist", args, 0, line, col);
            string? kind = args.Count == 2 ? Str("exist", args, 1, line, col) : null;

            bool wantVariable = kind is null or "var";
            bool wantBuiltin = kind is null or "builtin";
            bool wantFile = kind is null or "file";
            bool wantFolder = kind is null or "file" or "dir";

            // MATLAB's return code is a category, not a boolean: 1 variable, 2 file, 5 builtin. A
            // global the frame linked is a variable of it while the global workspace holds one
            // (V7); after 'clear global' the link reads as cleared and answers 0.
            if (wantVariable && interpreter.VariableExists(name))
            {
                return JgsValue.Number(1);
            }

            // matlab.desktop.commandwindow.size is nothing to R2025b's exist, in any of its kinds (open item 365, ADR 0399, measured).
            if (CommandWindowSizeFile(name, interpreter.Dialect) is not null)
            {
                return JgsValue.Number(0);
            }

            // A .NET type is a class (8) and a .NET namespace a folder (7), as R2025b answers
            // (ADR 0174); a static member named in full is not a thing exist knows.
            if (name.Contains('.', StringComparison.Ordinal) && kind is null or "class" or "dir")
            {
                if (kind != "dir" && interpreter.TryNetName(name, interpreter.CurrentFrame, out _, out string? member) && member is null)
                {
                    return JgsValue.Number(8);
                }

                if (kind != "class" && interpreter.IsNetNamespace(name, interpreter.CurrentFrame))
                {
                    return JgsValue.Number(7);
                }

                // A class this build supplies for a class file to inherit from: matlab.apps.AppBase (U7).
                if (kind != "dir" && interpreter.BuiltinClass(name) is not null)
                {
                    return JgsValue.Number(8);
                }

                // The classes of the NET package JGraph answers with (probe3, ADR 0176), and
                // matlab.lang.OnOffSwitchState (open item 129).
                if (kind != "dir" && name is "NET.NetException" or "NET.Assembly" or OnOffSwitchStateValue.Name)
                {
                    return JgsValue.Number(8);
                }

                // A class in a package by its qualified name is 8 asked plainly (packages plan, P2,
                // measured: exist('pkg.C') 8, 'file' 0; a member that is no class 0); 'class' below.
                if (kind is null && PackageClassOf(name) is not null)
                {
                    return JgsValue.Number(8);
                }
            }

            // A class an import gives the short name is 8, plain and as 'class'; an imported
            // function is nothing to exist (P3, measured: exist('C') 8 and exist('f') 0 under
            // import pkg.*, exist('f') 2 only where a file f.m is in reach).
            if ((kind is null or "class") && !name.Contains('.', StringComparison.Ordinal)
                && interpreter.ImportedClass(name, interpreter.CurrentFrame) is not null)
            {
                return JgsValue.Number(8);
            }

            // A class file, asked about as a class (U7, measured: 8 for a class in an .m or an .mlapp).
            if (kind == "class")
            {
                try
                {
                    return JgsValue.Number(interpreter.ClassForLoad(name) is not null ? 8 : 0);
                }
                catch (JgsException)
                {
                    // A classdef file that does not load is still a class to exist (stage P4,
                    // measured: @Mis/Mis.m holding `classdef Wrong` is 8 as 'class' and 2 plainly).
                    return JgsValue.Number(interpreter.FunctionPath?.Find(name) is { } classFile && KindOfFile(classFile) == "class" ? 8 : 0);
                }
            }

            // Thing/extent: a class folder's method file by its slash name is a file (stage P4, measured: 2 plainly and as 'file').
            if (wantFile && JgsFunctionPath.SlashForm(name) is { } slashed
                && interpreter.FunctionPath?.ClassMethodFile(slashed.Class, slashed.Member) is not null)
            {
                return JgsValue.Number(2);
            }

            JgsClass? PackageClassOf(string dotted)
            {
                try
                {
                    return interpreter.PackageClass(dotted);
                }
                catch (JgsException)
                {
                    return null; // a member file that does not load is not a class
                }
            }

            // A built-in is 5 whether or not a file shadows it — R2025b answers 5 for exist('max')
            // beside a max.m that takes every call — and it outranks a file or a folder of the same
            // name when nothing said which kind was meant: exist('fix') beside a folder called fix
            // is 5, and only exist('fix', 'dir') reaches the folder (M109). exist('sin', 'file') is
            // 0: naming 'file' asks about the disk alone. (exist('mean') is 5 here and 2 in MATLAB,
            // whose mean is a .m file — the recorded divergence.)
            if (wantBuiltin && IsBuiltinHere(name))
            {
                return JgsValue.Number(5);
            }

            // A function the resolver would run from a file — a local function of the running file
            // included, which R2025b also reports as 2 — before a plain file of that exact name.
            // A file that is there and does not load is still there (U7, measured: 2 for an .mlapp
            // MATLAB cannot open).
            bool answers;
            try
            {
                answers = wantFile && AFileAnswers(name);
            }
            catch (JgsRuntimeException)
            {
                answers = interpreter.FunctionPath?.Find(name) is not null;
            }

            // A P-file is 6, a file that does not load included (stage K3b, measured).
            if (answers)
            {
                return JgsValue.Number(interpreter.FunctionPath?.Find(name) is { } file && JgsPcode.IsPcode(file) ? 6 : 2);
            }

            string resolved = host.Resolve(name);
            if (wantFile && (File.Exists(resolved) ? resolved : interpreter.FunctionPath?.FindFile(name)) is { } found)
            {
                return JgsValue.Number(JgsPcode.IsPcode(found) ? 6 : 2); // a code file named with its extension is looked for on the path too (U7)
            }

            if (wantFolder && Directory.Exists(resolved))
            {
                return JgsValue.Number(7);
            }

            // exist('System'): a top-level .NET namespace is a folder too. Asked last, so a name
            // anything else answers never builds the framework's type index.
            if (kind is null or "dir" && !name.Contains('.', StringComparison.Ordinal)
                && interpreter.IsNetNamespace(name, interpreter.CurrentFrame))
            {
                return JgsValue.Number(7);
            }

            return JgsValue.Number(0);
        });

        Define("who", (args, line, col) =>
        {
            ArityRange("who", args, 0, 1, line, col);
            if (args.Count == 1 && IsMatFile(args[0]))
            {
                return MatFileWho(args[0], line, col); // the file's variables (V6, #112)
            }

            var names = new List<JgsValue>();
            foreach ((string name, JgsValue value) in interpreter.CurrentFrame.Variables)
            {
                // A workspace listing is variables, not the builtins sitting behind them.
                if (value.Type != JgsType.Function)
                {
                    names.Add(JgsValue.Str(name));
                }
            }

            names.Sort(static (a, b) => string.CompareOrdinal(a.AsString, b.AsString));
            return JgsValue.Cell(names.ToArray());
        });

        // which(name) is the layer that would answer the name; which(name, '-all') is every layer
        // that holds it, files first, as a cell column — the shape R2025b hands back, and 0-by-0
        // when nothing does. A built-in keeps JGraph's phrasing: there is no file path to print.
        JgsValue WhichValue(IReadOnlyList<JgsValue> args, int line, int col)
        {
            // which f(a, b) in command form arrives as the words 'f(a,' and 'b)': one text (stage P4).
            if (args.Count >= 2 && IsTextScalar(args[0]) && TextOf(args[0]).Contains('(') && !TextOf(args[0]).Contains(')'))
            {
                args = [JgsValue.Str(string.Join(' ', args.Select(TextOf)))];
            }

            ArityRange("which", args, 1, 2, line, col);
            string first = Str("which", args, 0, line, col);
            string? second = args.Count == 2 ? Str("which", args, 1, line, col) : null;
            bool all = second is not null;
            string name = second switch
            {
                null => first,
                "-all" => first,
                _ when first == "-all" => second,
                _ => throw new JgsRuntimeException(line, col, $"which: '{second}' is not an option; only '-all' is."),
            };

            // A variable of the workspace is what which names first in MATLAB: 'variable' as a value,
            // "x is a variable." as a statement (open item 329, measured; ADR 0368).
            if (!all && interpreter.Dialect.IsMatlab && interpreter.IsWorkspaceVariable(name))
            {
                return JgsValue.Str(WhichVariable);
            }

            // matlab.desktop.commandwindow.size is size.m under the installation's root (open item 365, ADR 0399, measured).
            if (CommandWindowSizeFile(name, interpreter.Dialect) is { } sizeFile)
            {
                return all ? CellColumn([sizeFile]) : JgsValue.Str(sizeFile);
            }

            // which extent(t): the argument form names the method the call would dispatch to,
            // with the class after a comment sign (stage P4, measured: "<file>  % Thing method").
            if (!all && WhichOfCall(interpreter, name, line, col) is { } dispatched)
            {
                return JgsValue.Str(dispatched);
            }

            var where = new List<string>();
            try
            {
                foreach (Resolution found in interpreter.Resolver.Query(name, interpreter.CurrentFrame))
                {
                    where.Add(found.Layer == ResolutionLayer.Builtin
                        ? $"{name} is a built-in function."
                        : found.File is { Length: > 0 } file ? file : $"{name} is a local function.");
                    if (!all)
                    {
                        break;
                    }
                }
            }
            catch (JgsRuntimeException) when (interpreter.FunctionPath?.Find(name) is { } unloadable)
            {
                // A file that is there and does not load is still what which names (P4, measured:
                // @Mis/Mis.m holding `classdef Wrong` is which('Mis')).
                where.Add(unloadable);
            }

            // A built-in constant (pi, eps, Inf) is a built-in function in R2025b, which names it as it
            // names sin; this build held it as a value and named nothing (open item 336, ADR 0378).
            if (interpreter.Dialect.IsMatlab && (where.Count == 0 || all)
                && interpreter.Resolver.BuiltinOf(name) is { } constant && constant.Type != JgsType.Function)
            {
                where.Add($"{name} is a built-in function.");
            }

            // Thing/extent: a class folder's method file by its slash name, read off the folder
            // without loading the class (stage P4, measured: Lone/method1 answers with no Lone.m).
            if (where.Count == 0 && JgsFunctionPath.SlashForm(name) is { } slashed
                && interpreter.FunctionPath?.ClassMethodFile(slashed.Class, slashed.Member) is { } methodFile)
            {
                where.Add(methodFile);
            }

            // A package member by its dotted name (packages plan, P1): its file - one line under
            // -all as well, as R2025b lists one where two folders hold the member (measured).
            if (where.Count == 0 && name.Contains('.', StringComparison.Ordinal)
                && interpreter.Resolver.Dotted(name) is { File: { Length: > 0 } packaged })
            {
                where.Add(packaged);
            }

            // A static method named through its class (pkg.C.stat, Thing.staticOne) is the file
            // its body is in - the class's, or its own method file (P2 and P4, measured); an
            // instance method, a Constant or an enumeration member is nothing (P2, measured).
            if (where.Count == 0 && name.Contains('.', StringComparison.Ordinal) && interpreter.ClassStatic(name) is { } classStatic)
            {
                where.Add(classStatic.Method.File ?? interpreter.FileOfClass(classStatic.Class));
            }

            // A bare method name answers a class folder's file of that name, the loaded classes'
            // folders first (stage P4, measured: which extent is @Thing\extent.m, -all every one).
            if ((where.Count == 0 || all) && !name.Contains('.', StringComparison.Ordinal) && interpreter.FunctionPath is { } byMethod)
            {
                foreach (string file in byMethod.MethodFilesByBareName(name))
                {
                    if (!where.Contains(file, JgsFunctionPath.PathComparer))
                    {
                        where.Add(file);
                    }

                    if (!all)
                    {
                        break;
                    }
                }
            }

            // A .NET type: R2025b calls its constructor a built-in method (ADR 0174), and a static
            // method named in full, a NET.* function and an imported name are built-in methods too,
            // named by their last piece (probe3, ADR 0176).
            if (where.Count == 0 && name.Contains('.', StringComparison.Ordinal)
                && interpreter.TryNetName(name, interpreter.CurrentFrame, out _, out string? member))
            {
                where.Add(member is null ? $"{name} is a built-in method" : $"{member} is a built-in method");
            }

            if (where.Count == 0 && name.StartsWith("NET.", StringComparison.Ordinal)
                && interpreter.Globals.Builtins.TryGet("NET", out JgsValue netPackage) && netPackage.Type == JgsType.Struct
                && netPackage.AsStruct.ContainsKey(name[4..]))
            {
                where.Add($"{name[4..]} is a built-in method");
            }

            // Any other built-in package's function: jgraph.net.compile (ADR 0179).
            if (where.Count == 0 && name.Contains('.', StringComparison.Ordinal) && PackagedFunction(interpreter, name) is not null)
            {
                where.Add($"{name} is a built-in function.");
            }

            if (where.Count == 0 && !name.Contains('.', StringComparison.Ordinal)
                && interpreter.ImportFor(name, interpreter.CurrentFrame, head: false) is { } imported
                && interpreter.ImportedValue(imported) is not null)
            {
                where.Add($"{name} is a built-in method");
            }

            // Every file of the name, an .mlapp before the .m beside it (U7, measured).
            if (all && interpreter.FunctionPath is { } everywhere)
            {
                foreach (string file in everywhere.FindAll(name))
                {
                    if (!where.Contains(file, JgsFunctionPath.PathComparer))
                    {
                        where.Add(file);
                    }
                }
            }

            // Not a function at all: a data file the name spells out, when there is one - a code
            // file named with its extension is looked for on the path as well (U7).
            // A deployed session's which looks on its frozen path alone, so a data file in the
            // current folder, which exist and fileread still find, is not one it names (K0, path).
            if (where.Count == 0)
            {
                string resolved = host.Resolve(name);
                if (host.Deployment is null && File.Exists(resolved))
                {
                    where.Add(resolved);
                }
                else if ((interpreter.FunctionPath?.FindFile(name) ?? host.FindOnFrozenPath(name)) is { } onPath)
                {
                    where.Add(onPath);
                }
            }

            return all ? CellColumn(where) : JgsValue.Str(where.Count > 0 ? where[0] : string.Empty);
        }

        // As a statement, which prints what it found and binds no ans (R2025b: `which x` prints the
        // path alone; stage P4, measured for the argument form); asked for a value, it answers it.
        env.Builtins.Register("which", JgsValue.Function(new BuiltinFunction("which", WhichValue)
        {
            TakesOutputCount = true,
            MultiOutput = (args, wanted, line, col) =>
            {
                JgsValue found = WhichValue(args, line, col);
                if (wanted > 0)
                {
                    return [found];
                }

                if (found.Type == JgsType.Cell)
                {
                    foreach (JgsValue row in found.AsCell)
                    {
                        host.print(TextOf(row));
                    }
                }
                else if (TextOf(found) == WhichVariable && interpreter.Dialect.IsMatlab && args.Count == 1 && IsTextScalar(args[0]))
                {
                    host.print($"{TextOf(args[0])} is a variable.");
                }
                else if (args.Count == 1 && IsTextScalar(args[0]) && CommandWindowSizeFile(TextOf(args[0]), interpreter.Dialect) is { } sizeFile
                    && TextOf(found) == sizeFile)
                {
                    host.print(sizeFile + "  % static method or namespace function"); // R2025b's words (open item 365, ADR 0399)
                }
                else if (TextOf(found).Length > 0)
                {
                    host.print(TextOf(found));
                }

                return [];
            },
        }));

        // edit: a headless R2025b opens nothing and says nothing (stage P5, measured: edit('pkg.f'),
        // edit pkg.f, edit('Thing/extent'), edit('Thing'), edit('Thing.extent'), edit('@Thing/extent')
        // and edit('good.m') all silent; a non-text argument refused; a function handle reaches
        // function_handle's edit method, which opens the handle's file - dispatch sweep 39). The
        // Script Workspace reads edit at its prompt before the interpreter sees it and opens the file
        // the name resolves to. A name with no file asks R2025b's user whether to create it, even in
        // -batch, so it is not measured.
        env.Builtins.Register("edit", JgsValue.Function(new BuiltinFunction("edit", (args, line, col) =>
        {
            for (int i = 0; i < args.Count; i++)
            {
                if (!IsTextScalar(args[i]) && args[i].Type != JgsType.Function)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:validators:mustBeTextScalar", $"Invalid argument at position {i + 1}. Value must be a character vector or string scalar.");
                }
            }

            return JgsValue.Null;
        })
        {
            KeepsStringArguments = true,
            BindsAnsAsStatement = false,
        }));

        // which f(args): the call's arguments evaluated in the caller's workspace, and the user
        // method the dominant object's class answers with, named as R2025b names it (stage P4,
        // measured). Null for any other text, or a call no user class answers for, so the plain
        // reading goes ahead.
        static string? WhichOfCall(Interpreter interpreter, string text, int line, int col)
        {
            int paren = text.IndexOf('(');
            if (paren <= 0 || !text.EndsWith(')') || JgsCodeTree.DottedParts("a." + text[..paren].Trim()) is null || !interpreter.AnyClasses)
            {
                return null;
            }

            string name = text[..paren].Trim();
            JgsValue arguments;
            try
            {
                arguments = interpreter.EvaluateSource("{" + text[(paren + 1)..^1] + "}", interpreter.CurrentFrame, line, col);
            }
            catch (JgsException)
            {
                return null;
            }

            if (arguments.Type != JgsType.Cell)
            {
                return null;
            }

            foreach (JgsValue argument in arguments.AsCell)
            {
                if (argument.Type == JgsType.Object && argument.ObjectClass is { } owner && owner.TryMethod(name, out ClassMethod? method) && !method.Static)
                {
                    string file = method.File ?? interpreter.FileOfClass(method.Owner ?? owner);
                    return $"{file}  % {(method.Owner ?? owner).Name} method";
                }
            }

            return null;
        }

        // narginchk and its relatives read the nargin/nargout the current frame was called with, so
        // they only mean anything inside a function — exactly as in MATLAB.
        void ArgumentCheck(string name, string counter, bool checkLow, bool checkHigh) =>
            Define(name, (args, line, col) =>
            {
                Arity(name, args, 2, line, col);
                if (!interpreter.CurrentFrame.TryGet(counter, out JgsValue count))
                {
                    throw new JgsRuntimeException(line, col, $"{name} can only be used inside a function.");
                }

                double actual = count.AsNumber;
                if (checkLow && actual < Num(name, args, 0, line, col))
                {
                    throw new JgsRuntimeException(line, col, "Not enough input arguments.");
                }

                if (checkHigh && actual > Num(name, args, 1, line, col))
                {
                    throw new JgsRuntimeException(line, col, "Too many input arguments.");
                }

                return JgsValue.Null;
            });

        ArgumentCheck("narginchk", "nargin", checkLow: true, checkHigh: true);
        ArgumentCheck("nargoutchk", "nargout", checkLow: true, checkHigh: true);
        ArgumentCheck("nargchk", "nargin", checkLow: true, checkHigh: true); // the pre-R2011 spelling
    }

    // --- Error history ----------------------------------------------------------------------------

    private static void RegisterErrorHistory(
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define,
        JgsEnvironment env, Interpreter interpreter, JGraphScriptGlobals host)
    {
        Define("lasterr", (args, line, col) =>
        {
            ArityRange("lasterr", args, 0, 1, line, col);
            string previous = interpreter.LastError;
            if (args.Count == 1)
            {
                interpreter.LastError = Str("lasterr", args, 0, line, col);
            }

            return JgsValue.Str(previous);
        });

        // [msg, id] = lastwarn reads what warning recorded on the host, shown or suppressed; one
        // argument replaces the message and clears the identifier, two replace both (R2025b).
        JgsValue[] LastWarn(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
        {
            ArityRange("lastwarn", args, 0, 2, line, col);
            JgsWarningState state = host.Warnings;
            string message = state.LastMessage;
            string identifier = state.LastIdentifier;
            if (args.Count >= 1)
            {
                state.Record(
                    args.Count == 2 ? Str("lastwarn", args, 1, line, col) : string.Empty,
                    Str("lastwarn", args, 0, line, col));
            }

            return wanted >= 2 ? [JgsValue.Str(message), JgsValue.Str(identifier)] : [JgsValue.Str(message)];
        }

        env.Builtins.Register("lastwarn", JgsValue.Function(new BuiltinFunction("lastwarn",
            (args, line, col) => LastWarn(args, 1, line, col)[0])
        {
            MultiOutput = LastWarn,
        }));
    }

    /// <summary>
    /// <c>nargin(f)</c> and <c>nargout(f)</c>: how many inputs or outputs a function <em>declares</em>,
    /// which is a different question from how many a running call was given (M122).
    /// </summary>
    /// <remarks>
    /// <para>
    /// MATLAB's sign convention is kept: a declaration ending in <c>varargin</c> or <c>varargout</c>
    /// answers a negative number, <c>-(fixed + 1)</c>, so <c>-1</c> means "any number" and <c>-3</c>
    /// means "two, then any number". A caller that only wants the fixed count reads
    /// <c>abs(n) - 1</c> when <c>n</c> is negative, which is what MATLAB's own documentation says.
    /// </para>
    /// <para>
    /// For a function written in a script or a file the answer is read from its own header, so it is
    /// the same answer MATLAB gives for the same file. For a builtin it is read from
    /// <see cref="JgsBuiltinCatalog"/> — the signature <c>help</c> prints and the editor completes —
    /// because a builtin here has no header to read: it validates its arguments as it runs. That is a
    /// recorded divergence rather than a defect. MATLAB's number describes MATLAB's implementation of
    /// the name and this one describes JGraph's, and the two are not the same function; of the 1,641
    /// names both engines carry, 671 answer the same number.
    /// </para>
    /// <para>
    /// <c>nargout</c> of a builtin is the one place the answer is not read from the catalog, because
    /// the catalog does not describe outputs. It is read from the registration instead, where it is a
    /// fact rather than a guess: a builtin with no multiple-output form has exactly one output, and
    /// one that has such a form answers however many the caller asks for.
    /// </para>
    /// </remarks>
    private static double DeclaredArgumentCount(
        string verb, IReadOnlyList<JgsValue> args, JgsEnvironment env, Interpreter interpreter,
        int line, int col)
    {
        Arity(verb, args, 1, line, col);

        JgsValue given = args[0];
        if (IsTextScalar(given))
        {
            // Query mode: the first layer holding the name as a function, the workspace walk before
            // the files, as the resolver orders them.
            string name = TextOf(given);
            given = interpreter.Resolver.Query(name, env).FirstOrDefault(Resolution.None).Value;

            // MException's methods are no MATLAB file to R2025b (open item 375, ADR 0405).
            if (interpreter.Dialect.IsMatlab && (given.Type != JgsType.Function || given.AsCallable is BuiltinFunction)
                && ExceptionMethodCountRefusal(name, byName: true, line, col) is { } noFile)
            {
                throw noFile;
            }

            // A name an import of the running code gives (P3, measured: nargin('f') under import
            // pkg.f is the member's count) - asked of the frame, where the imports are.
            if (interpreter.AnyImports && !name.Contains('.', StringComparison.Ordinal)
                && interpreter.ImportFor(name, interpreter.CurrentFrame, head: false) is { } imported
                && interpreter.ImportedValue(imported) is { } throughImport)
            {
                given = throughImport;
            }

            if (given.Type != JgsType.Function && name.Contains('.', StringComparison.Ordinal))
            {
                given = interpreter.Resolver.Dotted(name).Value; // a package member by its dotted name (P1)
                if (given.Type != JgsType.Function && interpreter.PackageStatic(name) is { } packagedStatic)
                {
                    given = JgsValue.Function(packagedStatic.Class.Callable(packagedStatic.Method)); // pkg.C.stat (P2)
                }
            }

            // nargin('Thing/extent'): a class's method by its slash name, declared or not (stage P4, measured).
            if (given.Type != JgsType.Function && JgsFunctionPath.SlashForm(name) is { } slashed
                && interpreter.ClassFolderMethod(slashed.Class, slashed.Member) is { } folderMethod)
            {
                given = JgsValue.Function(folderMethod.Class.Callable(folderMethod.Method));
            }
        }

        // A named handle answers for what it captured, which has a header — or a catalog entry — to read.
        if (given.Type == JgsType.Function && given.AsCallable is NamedHandle named)
        {
            // @throw and @addCause name no function R2025b's nargin/nargout can see (open item 375, ADR 0405).
            if (interpreter.Dialect.IsMatlab && named.Captured is BuiltinFunction captured
                && ExceptionMethodCountRefusal(captured.Name, byName: false, line, col) is { } noFunction)
            {
                throw noFunction;
            }

            // nargin(@MException) and nargout(@MException) are -1 (open item 375, ADR 0405, measured).
            if (interpreter.Dialect.IsMatlab && named.Captured is BuiltinFunction { Name: ExceptionClass })
            {
                return -1;
            }

            given = JgsValue.Function(named.Captured);
        }

        if (given.Type != JgsType.Function)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginout:notValidMfile",
                "Not a valid MATLAB file.");
        }

        bool inputs = verb == "nargin";
        switch (given.AsCallable)
        {
            // Inputs its arguments blocks declare are counted as R2025b counts them (stage K9): the
            // name-value structures not at all, the repeating parameters as themselves.
            case UserFunction user when inputs && user.Declaration.Signature is { DeclaresInputs: true } signature:
                return signature.DeclaredCount;

            case UserFunction user:
                return Counted(inputs ? user.Declaration.Parameters : user.Declaration.Outputs, inputs);

            case AnonymousFunction anonymous:
                // A handle names no outputs: it hands back however many the body it wraps hands
                // back, which is what MATLAB's -1 says and is measured rather than assumed —
                // nargout(@(x) x) answers -1 in R2024a, not 1.
                return inputs ? Counted(anonymous.Declaration.Parameters, true) : -1;

            case BuiltinFunction constructor when interpreter.ClassOfConstructor(constructor) is { } owner:
                // A class's constructor counts its own parameters, or none when the class writes
                // no constructor, and answers one object (nargin('pkg.C') is 1, measured in P2).
                return inputs
                    ? owner.Declaration.Methods.FirstOrDefault(m => m.Function.Name == owner.Declaration.Name) is { } written
                        ? Counted(written.Function.Parameters, true)
                        : 0
                    : 1;

            case BuiltinFunction builtin when !inputs:
                // R2025b's own count for the name when the audit recorded one (V9.3); otherwise
                // one for a single-output body and open-ended for a multi-output one.
                return builtin.MatlabOutputCount ?? (builtin.MultiOutput is null ? 1 : -1);

            case JgsBuiltinForwarder:
                return 1; // what R2025b answers for both, though the forwarder takes and answers any number

            case BuiltinFunction builtin:
                // R2025b's own count for a name measured against it (open item 384, ADR 0417).
                if (interpreter.Dialect.IsMatlab && MeasuredMatlabInputCounts.TryGetValue(builtin.Name, out int measured))
                {
                    return measured;
                }

                if (JgsBuiltinCatalog.Find(builtin.Name) is { } info)
                {
                    // The catalog spells an open-ended tail by ending the last parameter's name in an
                    // ellipsis — deal(value, more...) — which is the same thing varargin says.
                    var declared = new string[info.Parameters.Count];
                    for (int i = 0; i < declared.Length; i++)
                    {
                        declared[i] = info.Parameters[i].Name.EndsWith("...", StringComparison.Ordinal)
                            ? "varargin"
                            : info.Parameters[i].Name;
                    }

                    return Counted(declared, true);
                }

                return -1;

            default:
                throw new JgsRuntimeException(line, col, "MATLAB:narginout:notValidMfile",
                    "Not a valid MATLAB file.");
        }

        static double Counted(IReadOnlyList<string> declared, bool inputs)
        {
            string open = inputs ? "varargin" : "varargout";
            return declared.Count > 0 && declared[^1] == open
                ? -declared.Count
                : declared.Count;
        }
    }
}
