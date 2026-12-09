using System.IO;
using System.Linq;
using JGraph.Api;

using JGraph.Imaging;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The shared body of a JGS run, used by <see cref="JgsScriptEngine"/> (and, later, the debug session)
/// so plain and debugged runs cannot drift: reset the facade, parse, seed the built-ins, wire the
/// <c>run()</c> include builtin, execute, and snapshot the globals the script defined.
/// </summary>
internal static class JgsRunner
{
    /// <summary>A call frame has no pristine bindings to revert a cleared name to.</summary>
    private static readonly Dictionary<string, JgsValue> NoPristine = new();

    /// <summary>Runs <paramref name="code"/> and maps every JGS failure to a diagnostic result.</summary>
    /// <param name="code">The JGS source.</param>
    /// <param name="context">The host services for the run.</param>
    /// <param name="cancellationToken">Checked cooperatively before every statement.</param>
    /// <param name="sourceId">The identity of <paramref name="code"/> (file path or ""), stamped on its
    /// statements so a debugger can map execution to the right document.</param>
    /// <param name="hook">The debug hook, or null for a plain run.</param>
    /// <param name="dialect">The language variant to run, or null for <see cref="JgsDialect.Jgs"/>.</param>
    /// <param name="searchFolders">Folders placed on the function path before the script runs, after
    /// its own folder — what a host would otherwise have to <c>addpath</c> from inside the code. The
    /// parity harness puts its fixtures' shared helper classes there, the way the recorder does for
    /// MATLAB, so a fixture and its recording resolve the same names from the same folder.</param>
    public static ScriptRunResult Run(
        string code,
        ScriptContext context,
        CancellationToken cancellationToken,
        string sourceId = "",
        IJgsDebugHook? hook = null,
        JgsDialect? dialect = null,
        IReadOnlyList<string>? searchFolders = null)
    {
        dialect ??= JgsDialect.Jgs;

        // Whether this run owns the process's graphics state, or is nested inside something that
        // already does. A live session installs a dispatcher when it is built and keeps it for its
        // whole life, so finding one here means a workspace is alive around this run — which is the
        // case for a debug run started from the editor, and never the case under -batch.
        JgsCallbackDispatcher? displaced = JgsCallbackDispatcher.Current;
        bool nested = displaced is not null;

        // JGS scripts drive the same static JG facade; a run that owns it starts from a clean state.
        // The previous completed run's packed buffers are released deterministically here (its
        // figures and variable snapshots hold copies, never the buffers); finalizers remain the
        // backstop for everything else.
        //
        // A nested run must not do any of it. The session around it still has figures open, handles
        // its console workspace names, and variables pointing at those buffers — and JgsHandleRegistry
        // .Clear() rewinds the handle counter, so the first object this run drew was handed the number
        // the session's first object already had. That is what made setting a breakpoint change what
        // a script meant: the same statement that read a surface before the debug run read whatever
        // object the debug run minted first after it.
        if (!nested)
        {
            JG.Reset();
            JgsHandleRegistry.Clear();
            DisposePreviousRunBuffers();
        }

        var globals = new JGraphScriptGlobals(context);

        // A one-shot run knows which file it came from, and mfilename has to be able to say so.
        if (sourceId.Length > 0 && Path.IsPathRooted(sourceId))
        {
            globals.BeginRun(Path.GetDirectoryName(sourceId), sourceId);
        }
        else if (context.ScriptPath is { Length: > 0 } scriptPath && Path.IsPathRooted(scriptPath))
        {
            // The launcher's -batch file.m names the file on the context and hands its code over
            // with no source id, so its diagnostics stay bare. The file's folder still has to be
            // the running script's folder: the file index scans that folder for helpers that share
            // a built-in's name, and without it an extract.m beside the script was listed by which
            // and passed over by the call, which went to the built-in (ADR 0150).
            globals.BeginRun(Path.GetDirectoryName(scriptPath), scriptPath);
        }

        // A one-shot run gets a dispatcher too — not for interface events, which have nowhere to
        // come from, but because DeleteFcn and CreateFcn fire from the script's own doings (a clf,
        // a delete(h)) and must fire under -batch exactly as they do at the prompt.
        var dispatcher = new JgsCallbackDispatcher(globals, context)
        {
            StatementToken = cancellationToken,
            StatementThreadId = Environment.CurrentManagedThreadId,
        };
        JgsCallbackDispatcher.Install(dispatcher);
        Interpreter? ran = null; // the uncaught error's -batch report reads its stack (open item 357, ADR 0391)
        JgsRunningDialect.HostScope hosted = default; // the run's dialect for its host work: the snapshot, the error report (ADR 0412)

        try
        {
            // A P-file (an mcc -j program's main, stage K3b) runs the tokens it holds, not its text;
            // the launcher names it on the context, as it names a -batch file.
            string file = sourceId.Length > 0 ? sourceId : context.ScriptPath ?? string.Empty;
            IReadOnlyList<Stmt> program = JgsPcode.IsPcode(file)
                ? JgsPcode.Load(file)
                : Parser.Parse(code, sourceId, dialect);
            JgsEnvironment environment = JgsBuiltins.CreateGlobals(globals, cancellationToken, dialect);
            // The echo goes where disp's text goes, so evalc captures it and the diary records it,
            // as MATLAB's do (ADR 0174).
            var interpreter = new Interpreter(environment, cancellationToken, hook,
                echo: line => globals.print(line), dialect);
            ran = interpreter;
            hosted = interpreter.RunningDialect.Host();

            // ME.stack names the file a frame ran in (V6). A -batch run hands its code over with no
            // source id so its diagnostics stay bare; the stack still has the run's file to name.
            interpreter.MainScriptPath = sourceId.Length > 0 ? sourceId : context.ScriptPath ?? string.Empty;
            interpreter.Host = globals;
            dispatcher.Interpreter = interpreter; // a callback written as text runs here (U1)
            DefineRunBuiltin(environment, interpreter, globals);
            JgsBuiltins.RegisterEvalBuiltins(environment, interpreter, globals);
            JgsBuiltins.RegisterSessionBuiltins(environment, globals);
            if (searchFolders is { Count: > 0 } && interpreter.FunctionPath is { } path)
            {
                foreach (string folder in searchFolders)
                {
                    path.Add(folder, atEnd: true);
                }
            }

            // Capture the pristine builtin bindings so the post-run snapshot lists only what the
            // script itself defined (or rebound). save/load must be declared before the capture, or
            // they would list themselves as the user's variables.
            Dictionary<string, JgsValue> pristine = null!;
            JgsWorkspaceIo.DefineSaveLoad(environment, globals, interpreter, () => interpreter.CurrentFrame.Variables
                .Where(p => !pristine.TryGetValue(p.Key, out JgsValue? original) || !ReferenceEquals(original, p.Value))
                .Select(static p => (p.Key, p.Value)), () => interpreter.CurrentFrame);
            DefineWorkspaceBuiltins(environment, interpreter, context.Output, () => pristine);
            JgsBuiltins.RegisterDeploymentBuiltins(environment, interpreter, globals); // last: a deployed session replaces some of the above (K1)
            environment.Builtins.Seal(); // the last registrar has run; nothing else may land in built-in storage
            hook?.RunStarting(interpreter, environment);

            // Every built-in lives in the layer under the workspace, so the workspace starts empty
            // and this snapshot with it; it stays so that a rebound name can still be told from a
            // fresh one by the same test as before.
            pristine = environment.Locals.ToDictionary(
                static p => p.Key, static p => p.Value, StringComparer.Ordinal);

            // A deployed program runs the startup it was built with, then its main with the
            // command line's arguments (K1).
            IReadOnlyList<JgsValue>? arguments = null;
            if (context.Deployment is { } deployment)
            {
                JgsDeployedMain.RunStartup(interpreter, deployment);
                interpreter.Run(program);
                arguments = JgsDeployedMain.Arguments(interpreter, deployment);
            }
            else
            {
                interpreter.Run(program);
            }

            InvokeMainIfFunctionFile(program, interpreter, arguments);

            // The run's workspace dies with the run (V10, ADR 0171): what the last statement
            // dropped is destroyed, then the base workspace's own handles, by name - as R2025b's
            // -batch exit destroys them. A debugged run keeps its workspace for the session.
            if (hook is null)
            {
                interpreter.Lifetimes.RunEnded(environment, pristine);
            }

            globals.ShowTouchedFigures(); // MATLAB expectation: created figures appear without show()
            ScriptRunResult ok = ScriptRunResult.Ok(globals.FiguresShown, SnapshotGlobals(environment, pristine));
            RegisterCompletedRun(environment, hook);
            return ok;
        }
        catch (Exception ex) when (ScriptExitException.Unwrap(ex) is { } exit)
        {
            // The script stopped itself. Its figures still count, and the code it asked for rides
            // out on the result for the host to act on.
            globals.ShowTouchedFigures();
            return ScriptRunResult.Exited(exit.ExitCode, globals.FiguresShown);
        }
        catch (JgsException ex) when (context.Deployment is not null)
        {
            // A deployed program ends on an uncaught error the way R2025b's does: its report on
            // standard error, and exit code 249 whatever the error was (K0).
            JgsDeployedMain.WriteReport(context.Output, ex);
            globals.ShowTouchedFigures();
            return ScriptRunResult.Exited(ScriptDeployment.UncaughtErrorExitCode, globals.FiguresShown);
        }
        catch (JgsException ex)
        {
            // Whatever ran before the error keeps its effect, figures included — the same rule the
            // prompt keeps. Without this a script that drew and then failed showed its figure on an
            // ordinary run and nothing at all under the debugger, which is the second way a
            // breakpoint used to change what a script did.
            ScriptDiagnostic diagnostic = ScriptDiagnostic.For(ex, sourceId);
            context.Output.WriteError(BatchReport(ex, context, ran) ?? diagnostic.ToString());
            globals.ShowTouchedFigures();
            return ScriptRunResult.Failed(ex.Message, new[] { diagnostic });
        }
        catch (OperationCanceledException)
        {
            globals.ShowTouchedFigures();
            return ScriptRunResult.Failed("Script run was cancelled.");
        }
        catch (Exception ex)
        {
            // The last resort. Everything above is a way a run is meant to end; reaching here means a
            // defect in this build rather than in the script, and before M76 it meant the process
            // simply died — an unguarded ArgumentException out of the numeric layer took `qr` of a
            // wide matrix, the whole batch, and the exit code with it. A defect is reported as one,
            // named by its type so it can be found, and the run ends as a failure like any other.
            var diagnostic = new ScriptDiagnostic(0, 0,
                $"Internal error: {ex.GetType().Name}: {ex.Message}", IsError: true);
            context.Output.WriteError(diagnostic.ToString());
            globals.ShowTouchedFigures();
            return context.Deployment is not null
                ? ScriptRunResult.Exited(ScriptDeployment.UncaughtErrorExitCode, globals.FiguresShown)
                : ScriptRunResult.Failed(diagnostic.Message, new[] { diagnostic });
        }
        finally
        {
            // Restore whatever was installed before, so a one-shot run inside a live session (a
            // debug run) hands the session its dispatcher back rather than leaving none.
            JgsCallbackDispatcher.Install(displaced);
            globals.CloseAllFiles(); // whatever fopen left open dies with the run
            globals.StopEchoServers(); // and echotcpip's and echoudp's servers
            globals.StopNativeHost(); // and the native host with every library it loaded (ADR 0180)

            // The session ends with a plain run, and the thread no longer reads its dialect (open item 328,
            // ADR 0412); a debugged run's workspace stays with its debug session.
            hosted.Dispose();
            if (hook is null)
            {
                ran?.RunningDialect.End();
            }
        }
    }

    /// <summary>
    /// What a <c>-batch</c> run prints for an error no catch took, when it left a file frame: R2025b's report,
    /// the message wrapped at the console's width over its "Error in" blocks and carets (open item 357, ADR
    /// 0391, measured); null to print the diagnostic, for an error in the JGS command itself or another host.
    /// </summary>
    internal static string? BatchReport(JgsException error, ScriptContext context, Interpreter? ran)
    {
        if (!context.BatchConsole)
        {
            return null;
        }

        // A MATLAB file the command named that does not load, or the -batch file itself: R2025b prints the load error's
        // message alone, "Error: File: ... Line: 3 Column: 3" over its words, with no frame to report (open item 365,
        // ADR 0399, measured), where the diagnostic put JGraph's path(line,col) in front of it.
        string? alone = LoadErrorAlone(error, context);
        if (error is not JgsRuntimeException runtime || ran is null)
        {
            return alone;
        }

        try
        {
            return ran.UncaughtReport(runtime, context.ConsoleWidth) ?? alone;
        }
        catch (JgsException)
        {
            return alone; // a report that cannot be made leaves the diagnostic
        }
    }

    /// <summary>
    /// The message a <c>-batch</c> run prints alone for a MATLAB file that does not load (open item 365, ADR 0399): a
    /// load error raised where the command named the file, or the -batch file's own syntax error in R2025b's
    /// "Error: File:" form; null for anything else.
    /// </summary>
    private static string? LoadErrorAlone(JgsException error, ScriptContext context)
    {
        if (error is JgsRuntimeException { Frames.Count: 0 } load && load.SourceId.Length > 0
            && load.Message.StartsWith("Error: File: ", StringComparison.Ordinal))
        {
            return Wrapped(load.Message);
        }

        if (error is JgsSyntaxException syntax && context.ScriptPath is { Length: > 0 } file
            && Path.GetExtension(file).Equals(".m", StringComparison.OrdinalIgnoreCase))
        {
            return Wrapped($"Error: File: {Path.GetFileName(file)} Line: {syntax.Line} Column: {syntax.Column}\n{syntax.Message}");
        }

        return null;

        string Wrapped(string text) => context.ConsoleWidth is { } width ? JgsErrorReport.WrapToConsole(text, width) : text;
    }

    /// <summary>
    /// MATLAB's function-file rule: a file whose first non-comment token is <c>function</c> is a
    /// function file, and running it invokes its main (first) function. The parsed shape of such a
    /// file is a program of nothing but <see cref="FnStmt"/>s — comments produce no statements, so a
    /// leading comment block still counts. Prompt input must never trigger this (defining a function
    /// at the console only defines it), which is why the check lives behind file entry points only.
    /// </summary>
    internal static bool IsFunctionFile(IReadOnlyList<Stmt> program) =>
        program.Count > 0 && program.All(static s => s is FnStmt);

    /// <summary>
    /// Invokes the main function of a function file, discarding any result — MATLAB dispatches on
    /// the file name, and the first function in the file is that function. It is called with
    /// <paramref name="arguments"/>, or with none: a deployed program's main gets its command line
    /// (K1). Arity and runtime errors surface as ordinary diagnostics from the call site of the file.
    /// </summary>
    internal static void InvokeMainIfFunctionFile(
        IReadOnlyList<Stmt> program, Interpreter interpreter, IReadOnlyList<JgsValue>? arguments = null)
    {
        arguments ??= System.Array.Empty<JgsValue>();

        // A class file run as a file is its constructor called with nothing (U7): what MATLAB's Run
        // does with a classdef, and how an App Designer app is started from its .mlapp or its .m.
        // Only a file named for its class is one; classdef text run from anywhere else defines the
        // class and constructs nothing, as it always has.
        if (program.Count > 0 && program[0] is ClassdefStmt { Dialect.IsMatlab: true } classFile
            && program.Skip(1).All(static s => s is FnStmt)
            && string.Equals(
                Path.GetFileNameWithoutExtension(classFile.SourceId.Length > 0 ? classFile.SourceId : interpreter.MainScriptPath),
                classFile.Name, StringComparison.Ordinal)
            && interpreter.Classes.TryGetValue(JgsClass.QualifiedName(classFile), out JgsClass? definition) && !definition.IsAbstract)
        {
            JgsCallbacks.Invoke(definition.ConstructorValue.AsCallable, arguments, classFile.Line, classFile.Column);
            return;
        }

        if (!IsFunctionFile(program))
        {
            return;
        }

        var main = (FnStmt)program[0];
        if (interpreter.TryGetHoisted(main.SourceId, main.Name, main.Dialect, out JgsValue value) && value.Type == JgsType.Function)
        {
            JgsCallbacks.Invoke(value.AsCallable, arguments, main.Line, main.Column); // run as a statement: nargout 0 (V9.1)
        }
    }

    /// <summary>Projects a JGS value to the UI-facing <see cref="ScriptVariable"/> shape.</summary>
    public static ScriptVariable ToScriptVariable(string name, JgsValue value) =>
        new(
            name,
            // The panel says what whos and class() say — 'double', 'char', 'logical' — because it
            // used to name JGS types ('number', 'string') instead, and a panel that disagrees with
            // class(x) reads as a defect in one of them.
            KindOf(value),
            ScriptVariable.Truncate(Brief(value)),
            ToRawValue(value));

    /// <summary>
    /// The text the Workspace pane and the data viewer's cells show for a value: its display, or for a
    /// value from outside the language its size, class and summary (ADR 0183). A .NET object's display
    /// runs every property getter and a libstruct's reads the native host, which the pane must not do
    /// after every statement.
    /// </summary>
    private static string Brief(JgsValue value) =>
        value.AsExternalOrNull() is { } external
            ? external.Summary() is { } summary ? $"1×1 {external.ClassName}: {summary}" : $"1×1 {external.ClassName}"
            : HandleBrief(value) ?? value.Display();

    /// <summary>
    /// What the pane shows for graphics handles (U12): MATLAB's pane names the class, <c>1×1 Button</c>,
    /// and the number a handle is here follows it. Only minted handles are named — they are never
    /// whole numbers — because a figure's number cannot be told from any other 1; and only an array
    /// of live handles, so a number that merely matches one is shown as the number it is.
    /// </summary>
    private static string? HandleBrief(JgsValue value)
    {
        const int Largest = 1000; // asked after every statement: a long array of numbers is not handles
        if (value.Type is not (JgsType.Number or JgsType.Array) || value.NumericClass != JgsNumericClass.Double
            || value.TimeTag is not null)
        {
            return null;
        }

        int count = value.Type == JgsType.Number ? 1 : value.ArrayLength;
        if (count is 0 or > Largest)
        {
            return null;
        }

        string? word = null;
        bool mixed = false;
        for (int i = 0; i < count; i++)
        {
            JgsValue element = value.Type == JgsType.Number ? value : value.ElementAt(i);
            double number = element.Type == JgsType.Number ? element.AsNumber : double.NaN;
            if (!double.IsFinite(number) || number == Math.Floor(number)
                || !JgsHandleRegistry.TryGet(element, out JgsHandleEntry? entry))
            {
                return null;
            }

            string kind = JgsGraphicsCallbackValues.ClassWord(entry.Target);
            mixed |= word is not null && word != kind;
            word ??= kind;
        }

        string size = value.Type == JgsType.Number ? "1×1" : $"{value.Rows}×{value.Cols}";
        return count == 1
            ? $"{size} {word} ({value.Display()})"
            : $"{size} {(mixed ? "graphics array" : word)}";
    }

    /// <summary>
    /// Defines the <c>run(path)</c> builtin: it resolves the path like the table readers do, parses the
    /// file, and executes it into the global scope (functions hoisted first) — MATLAB-style script
    /// composition; a function file's main function is then called, as MATLAB's <c>run</c> calls it. Re-entrant includes are guarded so a cycle fails with a clear error. An included
    /// file is parsed in the caller's dialect unless it is a <c>.m</c> file, which always means MATLAB,
    /// and a MATLAB file runs in its own folder the way MATLAB's <c>run</c> runs it: the working
    /// directory is the script's for the duration, so a file beside it answers a name and a relative
    /// path means the copy beside it, and the caller's folder is put back afterwards unless the
    /// script moved with <c>cd</c>. A JGS include stays where it was called from. The file may be
    /// named with or without its extension, since MATLAB names a script by its stem.
    /// </summary>
    internal static void DefineRunBuiltin(
        JgsEnvironment environment, Interpreter interpreter, JGraphScriptGlobals globals)
    {
        var including = new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);

        environment.Builtins.Register("run", JgsValue.Function(new BuiltinFunction("run", (args, line, column) =>
        {
            if (args.Count != 1 || args[0].Type != JgsType.String)
            {
                throw new JgsRuntimeException(line, column, "run(path) expects one string argument.");
            }

            string resolved = globals.Resolve(args[0].AsString);
            if (!File.Exists(resolved) && Path.GetExtension(resolved).Length == 0)
            {
                // A P-file before the .m beside it, as a call finds them (stage K3b).
                foreach (string extension in (string[])[JgsPcode.Extension, ".m"])
                {
                    string withExtension = globals.Resolve(args[0].AsString + extension);
                    if (File.Exists(withExtension))
                    {
                        resolved = withExtension;
                        break;
                    }
                }
            }

            // R2025b's refusal of a file that is not there, a dotted name included: run('pkg.s')
            // is "pkg.s not found." (measured, packages plan P1).
            if (!File.Exists(resolved))
            {
                throw new JgsRuntimeException(line, column, "MATLAB:run:FileNotFound", $"{args[0].AsString} not found.");
            }

            string fullPath;
            string? source;
            try
            {
                fullPath = Path.GetFullPath(resolved);
                source = JgsPcode.IsPcode(fullPath) ? null : JgsMlapp.ReadSource(fullPath); // an .mlapp runs the class file it holds (U7)
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException)
            {
                throw new JgsRuntimeException(line, column, $"run: cannot read '{resolved}': {ex.Message}");
            }

            if (!including.Add(fullPath))
            {
                throw new JgsRuntimeException(line, column, $"run: circular include of '{fullPath}'.");
            }

            try
            {
                // Stamp the included file's statements with its resolved path so breakpoints hit and
                // step-in lands in the right editor tab. The include runs under its own dialect, not
                // just parses in it — a .m reached from JGS must still index 1-based and auto-declare
                // - and its statements carry that dialect, so the run enters it (V11, ADR 0172). A
                // file that is not a .m is parsed in the dialect of the code that ran it.
                JgsDialect included = DialectOfFile(fullPath, interpreter.Dialect);

                // A MATLAB script runs in its own folder (R2025b: pwd inside run('other/s.m') is
                // other, and the caller is back where it was after — an error included — unless the
                // script cd'd away). The scope is what lets a max.m or a sib.m beside the script be
                // found, and a run('u.m') inside it mean the u.m beside it.
                using JGraphScriptGlobals.DirectoryScope folder =
                    included.IsMatlab && Path.GetDirectoryName(fullPath) is { Length: > 0 } scriptFolder
                        ? globals.EnterDirectory(scriptFolder)
                        : default;
                // A function file run by name runs its main function (R2025b: run('f.m') on a file
                // that opens with `function f` calls f), which is what a legacy script that wraps
                // itself in a function expects; the batch launcher and the console have always done
                // this, and run() had only hoisted the functions and returned.
                IReadOnlyList<Stmt> program = source is null
                    ? JgsPcode.Load(fullPath)
                    : Parser.Parse(source, fullPath, included);

                // R2025b's run.m is a frame of dbstack's and ME.stack's, and the script one over it
                // (open item 334, ADR 0368).
                bool framed = included.IsMatlab;
                bool script = framed && !IsFunctionFile(program) && !program.Any(static s => s is ClassdefStmt);
                if (framed)
                {
                    interpreter.EnterRunFrames(fullPath, script, line);
                }

                try
                {
                    interpreter.Run(program);
                    InvokeMainIfFunctionFile(program, interpreter);
                }
                catch (JgsRuntimeException error) when (framed)
                {
                    interpreter.UnwindRunFrames(error, script);
                    throw;
                }
                finally
                {
                    if (framed)
                    {
                        interpreter.LeaveRunFrames(script);
                    }
                }
            }
            finally
            {
                including.Remove(fullPath);
            }

            return JgsValue.Null;
        })));
    }

    /// <summary>
    /// The dialect a file is parsed in: MATLAB for a <c>.m</c> file, otherwise <paramref name="caller"/>
    /// - the including code's for <c>run</c>, the session's for the debugger's live edit. A <c>.m</c>
    /// file has to mean the same thing however it was reached.
    /// </summary>
    internal static JgsDialect DialectOfFile(string path, JgsDialect caller) =>
        Path.GetExtension(path).Equals(".m", StringComparison.OrdinalIgnoreCase) || JgsMlapp.IsMlapp(path) || JgsPcode.IsPcode(path)
            ? JgsDialect.Matlab
            : caller;

    /// <summary>
    /// Declares the workspace-management builtins — <c>clear</c>, <c>clearvars</c>, <c>whos</c> —
    /// shared by every workspace owner: one-shot runs, batch, the debugger, and the interactive
    /// session. Each reads its owner's pristine snapshot through <paramref name="pristine"/>, which
    /// the owner captures <em>after</em> all of its registrations (these included), so the closure
    /// is deliberately late-bound.
    /// </summary>
    internal static void DefineWorkspaceBuiltins(
        JgsEnvironment environment, Interpreter interpreter, IScriptOutput output,
        Func<IReadOnlyDictionary<string, JgsValue>> pristine)
    {
        foreach (string constructor in new[] { "table", "array2table", "cell2table" })
        {
            if (!environment.TryGet(constructor, out JgsValue existing)) continue;
            bool byColumn = constructor != "table"; // array2table and cell2table name a matrix's columns (cell2table: open item 356)
            bool keepsStrings = existing.AsCallable is BuiltinFunction { KeepsStringArguments: true };
            environment.Builtins.Register(constructor, JgsValue.Function(new BuiltinFunction(constructor, (args, line, col) =>
            {
                var given = args.ToList();
                if (interpreter.PendingCall is { } call
                    && !args.Any(a => a.Type == JgsType.String && a.AsString.Equals("VariableNames", byColumn ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                    && (constructor != "table" || JgsBuiltins.PreallocationSizeAt(args) is null)) // table('Size', ...) names its own (open item 128)
                {
                    int count = byColumn ? (args.Count > 0 ? JgsBuiltins.SizeDims(args[0])[1] : 0) : args.Count; // array2table(5) has a column (open item 356)
                    if (constructor == "table") for (int i = 0; i + 1 < args.Count; i++) if (args[i].Type == JgsType.String && (args[i].AsString == "RowNames" || JgsBuiltins.IsDimensionNamesOption(args[i]))) { count = i; break; }
                    var names = new JgsValue[count];
                    for (int i = 0; i < count; i++)
                    {
                        // One column takes the name itself in MATLAB code (R2025b, probe p9d2 a2, c24); a
                        // function's name (NaN, pi) names nothing there, as inputname's does (a16).
                        string inferred = byColumn
                            ? (call.Arguments.FirstOrDefault() is VariableExpr array
                                && (!JgsRunningDialect.ThreadIsMatlab
                                    || (interpreter.CurrentFrame.TryGetScope(array.Name, out JgsEnvironment? holder, out JgsValue held)
                                        && !holder.IsBuiltinLayer && (held.Type != JgsType.Function || !holder.IsFunctionBinding(array.Name))))
                                ? array.Name + (count == 1 && JgsRunningDialect.ThreadIsMatlab ? "" : (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)) : "Var" + (i + 1))
                            : i < call.Arguments.Count && call.Arguments[i] is VariableExpr variable ? variable.Name : "Var" + (i + 1);
                        names[i] = JgsValue.Str(inferred);
                    }
                    given.Add(JgsValue.Str("VariableNames")); given.Add(JgsValue.Cell(names));
                }
                return existing.AsCallable.Call(given, line, col);
            })
            { KeepsStringArguments = keepsStrings }));
        }

        IEnumerable<(string Name, JgsValue Value)> UserVariables()
        {
            IReadOnlyDictionary<string, JgsValue> baseline = pristine();
            foreach ((string name, JgsValue value) in interpreter.CurrentFrame.Variables)
            {
                if (!baseline.TryGetValue(name, out JgsValue? original) || !ReferenceEquals(original, value)
                    || (value.Type == JgsType.Function && !environment.IsFunctionBinding(name)))
                {
                    yield return (name, value);
                }
            }
        }

        // Every form of clear resolves in the active workspace (V7, ADR 0168): the frame of the
        // function that ran it and, for a nested function, its parents' frames up to the boundary -
        // the same frames an assignment can reach. Until V7 the named and plain forms forgot in the
        // workspace the builtin was registered in, so a 'clear' inside a callback deleted the base
        // workspace's variable and left the callback's (#64, #65). Only the base workspace has
        // pristine bindings to revert to; a call frame's cleared name is simply gone.
        IEnumerable<JgsEnvironment> ActiveFrames()
        {
            for (JgsEnvironment? scope = interpreter.CurrentFrame; scope is not null && !scope.IsBuiltinLayer; scope = scope.Parent)
            {
                yield return scope;
                if (scope.IsCallBoundary)
                {
                    yield break;
                }
            }
        }

        IReadOnlyDictionary<string, JgsValue> OriginalsOf(JgsEnvironment scope, IReadOnlyDictionary<string, JgsValue> baseline) =>
            ReferenceEquals(scope, environment) ? baseline : NoPristine;

        // clearvars filters the active workspace; clear also supports the older function/all forms.
        void DefineClear(string builtin)
        {
            environment.Builtins.Register(builtin, JgsValue.Function(new BuiltinFunction(builtin, (args, line, column) =>
            {
                IReadOnlyDictionary<string, JgsValue> baseline = pristine();
                var names = new List<string>();
                foreach (JgsValue argument in args)
                {
                    if (argument.Type != JgsType.String)
                    {
                        throw new JgsRuntimeException(line, column,
                            $"{builtin} takes variable names, but got a {argument.TypeName}.");
                    }

                    names.Add(argument.AsString);
                }

                // 'clear global' / 'clear global a b' takes the globals out of the global workspace
                // (V3b, #158); a frame that declared one keeps a cleared name, which reads as
                // "Reference to a cleared variable" and is created afresh by a write.
                // 'clear import' forgets the prompt's imports, and is refused anywhere else (ADR 0176).
                if (builtin == "clear" && names.Count == 1 && names[0] == "import")
                {
                    interpreter.ClearImports(line, column);
                    return JgsValue.Null;
                }

                if (builtin == "clear" && names.Count > 0 && names[0] == "global")
                {
                    interpreter.ClearGlobals(names.GetRange(1, names.Count - 1));
                    return JgsValue.Null;
                }

                if (builtin == "clearvars")
                {
                    var remove = new List<System.Text.RegularExpressions.Regex>();
                    var keep = new List<System.Text.RegularExpressions.Regex>();
                    bool except = false;
                    bool regexp = false;
                    foreach (string name in names)
                    {
                        if (name == "-except")
                        {
                            except = true;
                            regexp = false;
                            continue;
                        }

                        if (name == "-regexp")
                        {
                            regexp = true;
                            continue;
                        }

                        if (name.StartsWith('-'))
                        {
                            throw new JgsRuntimeException(line, column, $"clearvars: unsupported option '{name}'.");
                        }

                        string pattern = regexp ? name : "^" + System.Text.RegularExpressions.Regex.Escape(name).Replace("\\*", ".*") + "$";
                        (except ? keep : remove).Add(new System.Text.RegularExpressions.Regex(
                            pattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
                    }

                    foreach (JgsEnvironment scope in ActiveFrames())
                    {
                        IReadOnlyDictionary<string, JgsValue> originals = OriginalsOf(scope, baseline);
                        foreach ((string name, JgsValue value) in scope.Variables.ToList())
                        {
                            if (scope.IsFunctionBinding(name)
                                || (value.Type != JgsType.Function && originals.TryGetValue(name, out JgsValue? original)
                                    && ReferenceEquals(original, value)))
                            {
                                continue;
                            }

                            if ((remove.Count == 0 || remove.Any(pattern => pattern.IsMatch(name)))
                                && !keep.Any(pattern => pattern.IsMatch(name)))
                            {
                                // Retained aliases may share a value, so do not dispose its buffer here.
                                scope.Forget(name, originals);
                            }
                        }
                    }

                    return JgsValue.Null;
                }

                // 'clear all' and 'clear functions' forget every file the path loaded, so the next
                // call re-reads it, and every persistent — MATLAB's meaning (R2025b: a counter's
                // persistent is 1 again after 'clear all') — sparing the functions that are running
                // (V5, #72). A script's own functions live with the script and stay callable, as
                // they do in MATLAB, where the file is simply read again. 'clear all' takes the
                // globals as well (R2025b, measured at V7: a base global is gone after a callback's
                // 'clear all').
                bool everything = names.Contains("all");
                if (everything || names.Contains("functions"))
                {
                    interpreter.FunctionPath?.Unload();
                    interpreter.ForgetUnlockedPersistents(); // an mlock'd file keeps its persistents (open item 169)
                }

                if (everything)
                {
                    interpreter.ClearGlobals([]);
                }

                int regexpAt = names.IndexOf("-regexp");
                if (names.Count == 0 || everything || names.Contains("variables") || regexpAt >= 0)
                {
                    // 'clear -regexp p1 p2' keeps every name no pattern matches; the other forms
                    // take every variable of the active frames.
                    var patterns = new List<System.Text.RegularExpressions.Regex>();
                    if (regexpAt >= 0)
                    {
                        foreach (string pattern in names.Skip(regexpAt + 1))
                        {
                            patterns.Add(new System.Text.RegularExpressions.Regex(
                                pattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
                        }
                    }

                    // A plain 'clear' unbinds a persistent and a global in the frame and leaves what
                    // they name where it is; 'clear variables', 'clear all' and the regexp form take
                    // the persistent's value too (R2025b, measured at V7).
                    bool unlinkOnly = names.Count == 0;

                    // Dropping everything at once takes every user wrapper (aliases included), so
                    // their packed buffers can be released deterministically (M6 keeps what another
                    // holder can still see). MATLAB's plain clear drops variables but not the
                    // functions a JGS script defined — those need 'clear all'; a nested function
                    // hoisted into its parent's frame is never a variable.
                    var dropped = new List<JgsValue>();
                    foreach (JgsEnvironment scope in ActiveFrames())
                    {
                        IReadOnlyDictionary<string, JgsValue> originals = OriginalsOf(scope, baseline);
                        foreach ((string cleared, JgsValue value) in scope.Variables.ToList())
                        {
                            if (scope.DeclaresFunctionLocally(cleared)
                                && !(everything && interpreter.ScriptFunctionNames.Contains(cleared)))
                            {
                                continue;
                            }

                            if (value.Type != JgsType.Function && originals.TryGetValue(cleared, out JgsValue? original)
                                && ReferenceEquals(original, value))
                            {
                                continue;
                            }

                            if (patterns.Count > 0 && !patterns.Any(pattern => pattern.IsMatch(cleared)))
                            {
                                continue;
                            }

                            dropped.Add(value);
                            if (unlinkOnly && scope.DeclaresPersistentLocally(cleared))
                            {
                                scope.Unlink(cleared);
                            }
                            else
                            {
                                scope.Forget(cleared, originals);
                            }
                        }

                        foreach (string link in scope.GlobalLinks.ToList())
                        {
                            if (patterns.Count == 0 || patterns.Any(pattern => pattern.IsMatch(link)))
                            {
                                scope.Unlink(link);
                            }
                        }
                    }

                    if (patterns.Count == 0)
                    {
                        DisposeBuffers(dropped);
                    }

                    return JgsValue.Null;
                }

                foreach (string cleared in names)
                {
                    // The nearest active frame that binds the name - a local, a persistent it
                    // declared, or a global it linked - forgets it; a nested function's 'clear v'
                    // reaches its parent's v (R2025b). No buffer disposal here: in JGS another name
                    // may still alias the wrapper.
                    foreach (JgsEnvironment scope in ActiveFrames())
                    {
                        if (scope.BindsLocally(cleared) || ReferenceEquals(scope, environment))
                        {
                            scope.Forget(cleared, OriginalsOf(scope, baseline));
                            break;
                        }
                    }

                    // The name of a function file clears the function: its persistents start over
                    // and the file is read again, unless it is running (V5, #72).
                    interpreter.FunctionPath?.Unload(cleared);
                }

                return JgsValue.Null;
            })));
        }

        DefineClear("clear");
        DefineClear("clearvars");

        // The workspace R2025b's whos lists: the frame's variables without a function's nargin and
        // nargout, and the globals it declared (open item 128, probe_128c and probe_128d).
        IEnumerable<(string Name, JgsValue Value)> WhosWorkspace()
        {
            var listed = new HashSet<string>(StringComparer.Ordinal);
            foreach ((string name, JgsValue value) in UserVariables())
            {
                if (name is not ("nargin" or "nargout") && listed.Add(name))
                {
                    yield return (name, value);
                }
            }

            foreach (JgsEnvironment scope in ActiveFrames())
            {
                foreach (string name in scope.GlobalLinks.Order(StringComparer.Ordinal))
                {
                    if (listed.Add(name) && interpreter.TryReadVariable(name, out JgsValue value))
                    {
                        yield return (name, value);
                    }
                }
            }
        }

        // In the MATLAB dialect whos answers R2025b's struct when asked and prints its listing when
        // not, over the workspace or a MAT-file (open item 128); JGS keeps its own listing.
        JgsValue[] WhosOf(IReadOnlyList<JgsValue> args, int wanted, int line, int column) =>
            args.Count == 1 && JgsBuiltins.IsMatFile(args[0]) ? [JgsBuiltins.MatFileWhos(args[0], line, column)]
            : JgsRunningDialect.ThreadIsMatlab
                ? JgsBuiltins.WhosMatlab(args, wanted, WhosWorkspace(), interpreter.CurrentFrame.IsGlobal, interpreter.RunningFunctionName,
                    text => { if (interpreter.Host is { } host) host.print(text); else output.WriteLine(text); },
                    path => interpreter.Host?.Resolve(path) ?? path, line, column)
                : [WhosListing(args, line, column)];

        environment.Builtins.Register("whos", JgsValue.Function(new BuiltinFunction("whos", (args, line, column) =>
        {
            JgsValue[] answers = WhosOf(args, 1, line, column);
            return answers.Length > 0 ? answers[0] : JgsValue.Null;
        })
        {
            MultiOutput = WhosOf,
            KnowsWhenDiscarded = true,
        }));

        JgsValue WhosListing(IReadOnlyList<JgsValue> args, int line, int column)
        {
            if (args.Count == 1 && JgsBuiltins.IsMatFile(args[0]))
            {
                return JgsBuiltins.MatFileWhos(args[0], line, column); // the file's variables, a struct array (V6, #112)
            }

            var selectors = new List<System.Text.RegularExpressions.Regex>();
            bool regexp = false;
            foreach (JgsValue arg in args)
            {
                if (arg.Type != JgsType.String) throw new JgsRuntimeException(line, column, "whos expects variable names.");
                if (arg.AsString == "-regexp") { regexp = true; continue; }
                string pattern = regexp ? arg.AsString : "^" + System.Text.RegularExpressions.Regex.Escape(arg.AsString).Replace("\\*", ".*").Replace("\\?", ".") + "$";
                selectors.Add(new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));
            }

            List<(string Name, string Size, string Kind)> rows = UserVariables()
                .Where(pair => selectors.Count == 0 || selectors.Any(s => s.IsMatch(pair.Name)))
                .OrderBy(static pair => pair.Name, StringComparer.Ordinal)
                .Select(pair => (pair.Name, SizeOf(pair.Value), KindOf(pair.Value)))
                .ToList();
            if (rows.Count == 0)
            {
                return JgsValue.Null;
            }

            int nameWidth = System.Math.Max("Name".Length, rows.Max(static r => r.Name.Length));
            int sizeWidth = System.Math.Max("Size".Length, rows.Max(static r => r.Size.Length));
            output.WriteLine($"  {"Name".PadRight(nameWidth)}  {"Size".PadRight(sizeWidth)}  Class");
            foreach ((string name, string size, string kind) in rows)
            {
                output.WriteLine($"  {name.PadRight(nameWidth)}  {size.PadRight(sizeWidth)}  {kind}");
            }

            return JgsValue.Null;
        }
    }

    /// <summary>The size column of <c>whos</c> and the Workspace pane.</summary>
    internal static string SizeOf(JgsValue value) => value.Type switch
    {
        JgsType.Array => string.Join("x", JgsMatrix.DimsOf(value)),
        JgsType.String => $"1x{value.AsString.Length}",
        JgsType.Cell => $"{value.Rows}x{value.Cols}",
        JgsType.Table => $"{value.AsTable.RowCount}x{value.AsTable.ColumnCount}",
        JgsType.Image => $"{value.AsImage.Height}x{value.AsImage.Width}x{value.AsImage.Channels}",
        JgsType.Sparse => $"{value.SparseExtent.Rows}x{value.SparseExtent.Cols}",
        _ => "1x1",
    };

    /// <summary>The class column of <c>whos</c> and the Workspace pane.</summary>
    internal static string KindOf(JgsValue value) => value.Type switch
    {
        // A picture read from a file reports the class it carries — uint8, logical after a threshold —
        // which is the useful answer and matches MATLAB's own whos. A computed [0, 1] image has no
        // more specific class to give, so it stays the plain label it has always had.
        JgsType.Image => value.AsImage.Class == JGraph.Imaging.ImageClass.Double
            ? "image"
            : $"{value.AsImage.Class.MatlabName()} image",
        // Sparsity is an attribute rather than a class, and the column is where it fits.
        JgsType.Sparse => "double (sparse)",
        JgsType.Null => value.TypeName,
        // Everything else answers exactly what class() answers. The two columns drifted — a string
        // scalar and a logical mask both said 'double' here while class() said 'string' and
        // 'logical' — and the guards class() carries (string arrays, times, masks) are the fix, so
        // this reads them from the same place instead of restating them.
        _ => JgsBuiltins.ClassOf(value, JgsDialect.Matlab),
    };

    /// <summary>
    /// Projects the bindings <paramref name="environment"/> holds that are not still the pristine
    /// builtin binding recorded in <paramref name="pristine"/> — i.e. exactly what the user's code
    /// defined or rebound. Reference equality is the test, so rebinding <c>pi</c> shows up but the
    /// hundreds of untouched builtins and constants do not.
    /// </summary>
    internal static IReadOnlyList<ScriptVariable> SnapshotGlobals(
        JgsEnvironment environment, Dictionary<string, JgsValue> pristine)
    {
        var variables = new List<ScriptVariable>();
        foreach ((string name, JgsValue value) in environment.Locals)
        {
            // Skip builtins the script never touched; include anything it defined or rebound.
            if (pristine.TryGetValue(name, out JgsValue? original) && ReferenceEquals(original, value))
            {
                continue;
            }

            variables.Add(ToScriptVariable(name, value));
        }

        variables.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));
        return variables;
    }

    /// <summary>
    /// Arrays above this size have no <see cref="ScriptVariable.RawValue"/>: copying 100M doubles on
    /// every Variables refresh (and feeding them to the data-viewer grid) helps nobody.
    /// </summary>
    private const int MaxRawValueElements = 2_000_000;

    private static object? ToRawValue(JgsValue value) => (object?)OversizeOf(value) ?? value.Type switch
    {
        JgsType.Number => value.AsNumber,
        JgsType.Bool => value.AsBool,
        JgsType.String => value.AsString,
        JgsType.Table => value.AsTable,
        JgsType.Image => null, // images have no Data-Viewer raw copy; the Variables panel shows the label

        JgsType.Array when value.ArrayLength > MaxRawValueElements => null,

        // A matrix becomes formatted text the host can grid without knowing the value model. This
        // comes before the packed arms: a matrix is packed too, and a flat double[] would lose the
        // shape that makes it worth looking at.
        // A ragged array-of-rows is not a matrix but still grids usefully, so it keeps the padding
        // projection it had before shapes existed.
        JgsType.Array when JgsMatrix.IsNested(value) => CellRowsGrid(value.BoxedElements()),
        JgsType.Array when JgsMatrix.IsMatrix(value) => MatrixGrid(value),

        JgsType.Array when value.IsPackedComplex => null, // boxed complex arrays have no raw view either
        JgsType.Array when value.IsPacked =>
            value.PackedKind == JgsPackedKind.Number ? value.AsBuffer.AsSpan().ToArray() : null,
        JgsType.Array when value.AsArray.All(static e => e.Type == JgsType.Number) =>
            value.AsArray.Select(static e => e.AsNumber).ToArray(),

        // A single OnOffSwitchState is the name of its member to the host, as text it can grid; the
        // variable's type still says what it is (open item 132).
        JgsType.External when value.AsExternal is OnOffSwitchStateValue { States.Length: 1 } member => member.Summary(),
        JgsType.External => new ScriptExternalValue(value.AsExternal.ClassName, value.AsExternal.Summary(), value.AsExternal.Kind),
        JgsType.Cell => CellGrid(value.AsCell),
        JgsType.Struct => StructGrid(value.AsStruct),
        _ => null,
    };

    /// <summary>
    /// The marker for a value past what the data viewer is given (open item 19): an array past
    /// <see cref="MaxRawValueElements"/>, or a matrix, cell or struct past <see cref="ScriptValueGrid.MaxCells"/>.
    /// </summary>
    private static ScriptOversizeValue? OversizeOf(JgsValue value)
    {
        long count = value.Type switch
        {
            JgsType.Array => value.ArrayLength,
            JgsType.Cell => value.AsCell.Length,
            JgsType.Struct => value.AsStruct.Count,
            _ => 0,
        };
        long limit = value.Type == JgsType.Array && !JgsMatrix.IsNested(value) && !JgsMatrix.IsMatrix(value)
            ? MaxRawValueElements
            : ScriptValueGrid.MaxCells;
        return count > limit ? new ScriptOversizeValue(count) : null;
    }

    private static ScriptValueGrid? MatrixGrid(JgsValue matrix)
    {
        int rows = JgsMatrix.RowCount(matrix);
        int columns = JgsMatrix.ColCount(matrix);
        if (rows == 0 || columns == 0 || (long)rows * columns > ScriptValueGrid.MaxCells)
        {
            return null;
        }

        var text = new List<string[]>(rows);
        for (int r = 0; r < rows; r++)
        {
            var cells = new string[columns];
            for (int c = 0; c < columns; c++)
            {
                cells[c] = Cell(JgsMatrix.At(matrix, r, c));
            }

            text.Add(cells);
        }

        return new ScriptValueGrid("matrix", Numbered(columns), text);
    }

    /// <summary>A cell array of row cells, which has a grid shape without being a numeric matrix.</summary>
    private static ScriptValueGrid? CellRowsGrid(IReadOnlyList<JgsValue> rows)
    {
        int columns = rows.Count == 0 ? 0 : rows.Max(static r => r.ArrayLength);
        if (rows.Count == 0 || columns == 0 || (long)rows.Count * columns > ScriptValueGrid.MaxCells)
        {
            return null;
        }

        var text = new List<string[]>(rows.Count);
        foreach (JgsValue row in rows)
        {
            var cells = new string[columns];
            int length = row.ArrayLength;
            for (int c = 0; c < columns; c++)
            {
                // ElementAt, not AsArray: a numeric row is packed, and asking a packed array for
                // boxed elements throws by design. Ragged rows are legal (a cell's entries need not
                // be the same length), so a short row gets empty trailing cells rather than failing
                // the whole projection.
                cells[c] = c < length ? Cell(row.ElementAt(c)) : string.Empty;
            }

            text.Add(cells);
        }

        return new ScriptValueGrid("matrix", Numbered(columns), text);
    }

    private static ScriptValueGrid? CellGrid(IReadOnlyList<JgsValue> elements)
    {
        if (elements.Count == 0 || elements.Count > ScriptValueGrid.MaxCells)
        {
            return null;
        }

        // A cell array of rows displays as a grid; a flat one as a single row, which is what it is.
        if (elements.All(static e => e.Type == JgsType.Array))
        {
            ScriptValueGrid? matrix = CellRowsGrid(elements);
            return matrix is null ? null : matrix with { Kind = "cell" };
        }

        return new ScriptValueGrid(
            "cell", Numbered(elements.Count), new[] { elements.Select(Cell).ToArray() });
    }

    private static ScriptValueGrid? StructGrid(IReadOnlyDictionary<string, JgsValue> fields)
    {
        if (fields.Count == 0 || fields.Count > ScriptValueGrid.MaxCells)
        {
            return null;
        }

        // Field per row, MATLAB's own struct display: a wide struct is far more readable down the page.
        var rows = fields
            .OrderBy(static f => f.Key, StringComparer.Ordinal)
            .Select(static f => new[] { f.Key, f.Value.TypeName, Cell(f.Value) })
            .ToList();
        return new ScriptValueGrid("struct", new[] { "Field", "Type", "Value" }, rows);
    }

    private static string Cell(JgsValue value) => ScriptVariable.Truncate(Brief(value));

    private static string[] Numbered(int count) =>
        Enumerable.Range(0, count).Select(static i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    // --- Deterministic release of the previous run's packed buffers -----------------------------

    private static JgsEnvironment? _lastCompletedRun;

    /// <summary>The base workspace of the last plain run to complete, for tests that inspect it.</summary>
    internal static JgsEnvironment? LastCompletedRun => _lastCompletedRun;

    /// <summary>Remembers a completed plain run for disposal when the next run starts. Debugged
    /// runs are excluded: a debug session's lifetime is managed by its own window, and a paused
    /// session's buffers must never be freed underneath it.</summary>
    private static void RegisterCompletedRun(JgsEnvironment environment, IJgsDebugHook? hook)
    {
        if (hook is null)
        {
            Interlocked.Exchange(ref _lastCompletedRun, environment);
        }
    }

    private static void DisposePreviousRunBuffers()
    {
        JgsEnvironment? previous = Interlocked.Exchange(ref _lastCompletedRun, null);
        if (previous is null)
        {
            return;
        }

        DisposeBuffers(previous.Locals.Values);
    }

    /// <summary>
    /// Releases the packed buffers and image handles reachable from <paramref name="values"/>. The walk
    /// is reference-deduplicated because several bindings can share one buffer and arrays may
    /// self-reference. Callers must be certain nothing else still reads these values — an interactive
    /// session only does this from <c>clear</c> and disposal.
    /// </summary>
    internal static void DisposeBuffers(IEnumerable<JgsValue> values)
    {
        var visited = new HashSet<JgsValue>(ReferenceEqualityComparer.Instance);
        foreach (JgsValue value in values)
        {
            DisposePackedIn(value, visited);
        }
    }

    /// <remarks>
    /// M6: disposal never frees what someone else can see. A payload two entries hold is left
    /// alone, and a container two entries hold stops the walk, because its children belong to the
    /// other holder too — a <c>for</c> over a cell shares its source, so a
    /// <c>clear</c> inside the loop must not free what the loop is still reading. A payload
    /// carrying M6's exposed mark is left to the finalizer whatever its count says, since the count
    /// cannot see a reader that never took a counted share.
    /// </remarks>
    private static void DisposePackedIn(JgsValue value, HashSet<JgsValue> visited)
    {
        if (value.Type == JgsType.Image)
        {
            if (visited.Add(value) && Releasable(value, value.AsImage))
            {
                value.AsImage.Dispose(); // release the image's native/mapped backing buffer
            }

            return;
        }

        // Cells and structs can hold arrays, so the walk has to go through them too.
        if (value.Type == JgsType.Cell && visited.Add(value))
        {
            if (Releasable(value, value.AsCell))
            {
                foreach (JgsValue element in value.AsCell)
                {
                    DisposePackedIn(element, visited);
                }
            }

            return;
        }

        if (value.Type == JgsType.Struct && visited.Add(value))
        {
            if (Releasable(value, value.AsStructArray))
            {
                foreach (Dictionary<string, JgsValue> element in value.AsStructArray.Elements)
                {
                    if (!Releasable(value, element))
                    {
                        continue;
                    }

                    foreach ((_, JgsValue field) in element)
                    {
                        DisposePackedIn(field, visited);
                    }
                }
            }

            return;
        }

        if (value.Type != JgsType.Array || !visited.Add(value))
        {
            return; // scalars, and any array already seen (self-referencing arrays are legal)
        }

        if (value.IsPacked)
        {
            if (Releasable(value, value.AsBuffer))
            {
                value.AsBuffer.Dispose();
            }

            return;
        }

        if (value.IsPackedComplex)
        {
            if (Releasable(value, value.AsPackedComplex))
            {
                value.AsPackedComplex.Dispose();
            }

            return;
        }

        if (!Releasable(value, value.AsArray))
        {
            return;
        }

        foreach (JgsValue element in value.AsArray)
        {
            DisposePackedIn(element, visited);
        }
    }

    /// <summary>
    /// Whether this walk may free <paramref name="payload"/> — or, for a container, descend into
    /// it: only when nobody else holds it and nothing outside the count can still read it (M6).
    /// </summary>
    private static bool Releasable(JgsValue holder, object payload)
    {
        // The count is only read here, never moved: a dead wrapper never decrements (M3), so a
        // count that has drifted high costs a delayed free, and moving it down on a walk that
        // proves nothing about who is alive would cost a freed payload someone can still read.
        return !holder.IsExposed && !JgsHolders.IsShared(payload);
    }
}
