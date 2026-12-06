using System.Runtime.InteropServices;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The console-session commands (<c>diary</c>, <c>more</c>, <c>input</c>, <c>lookfor</c>) and the
/// questions a script asks about the installation it is running on (<c>version</c>,
/// <c>computer</c>, <c>memory</c>).
/// </summary>
/// <remarks>
/// Several of these describe a teletype MATLAB session that JGraph's console is not: paging, echoing
/// each line of a function file, rebuilding a function cache. Where the behaviour does not exist,
/// the builtin still keeps and reports the setting, so a ported script runs and reads back what it
/// set — but it says so in the documentation rather than pretending the setting did something.
/// </remarks>
internal static partial class JgsBuiltins
{
    /// <summary>Session settings that survive between statements but not between sessions.</summary>
    private sealed class SessionState
    {
        public bool Echo { get; set; }

        public bool Paging { get; set; }

        public int PageSize { get; set; } = 20;

        public bool Beep { get; set; } = true;

        public string Planner { get; set; } = "estimate";

        // R2025b's maxNumCompThreads starts at the performance-core count: 6 on a machine with 20
        // logical processors (K4, k4_ropts), which is what OpenBLAS's ceiling here counts too.
        private static readonly int PerformanceCores =
            JGraph.Numerics.LinearAlgebra.Native.ProcessorTopology.PerformanceCoreCount() ?? Environment.ProcessorCount;

        public int ComputationThreads { get; set; } = PerformanceCores;

        // A program built with -R -singleCompThread keeps one thread and refuses another count (K4).
        public bool SingleCompThread { get; init; }
    }

    /// <summary>Every name <see cref="RegisterSessionBuiltins"/> declares.</summary>
    internal static IReadOnlyList<string> SessionBuiltinNames { get; } =
    [
        "diary", "echo", "home", "more", "input", "lookfor", "what",
        "beep", "pack", "recycle", "rehash", "display",
        "version", "computer", "matlabroot", "matlabdrive", "license", "isstudent",
        "memory", "maxNumCompThreads", "fftw",
        CommandWindowSizeName, // open item 357
    ];

    /// <summary>Declares the session and installation builtins into <paramref name="env"/> (M39).</summary>
    internal static void RegisterSessionBuiltins(JgsEnvironment env, JGraphScriptGlobals host)
    {
        var state = new SessionState { SingleCompThread = host.Deployment?.RuntimeOptions.SingleCompThread == true };
        if (state.SingleCompThread)
        {
            state.ComputationThreads = 1;
        }

        void Define(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body)));

        // Commands rather than questions: a bare 'diary on' should not leave ans behind or echo.
        void Command(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body) { BindsAnsAsStatement = false }));

        // A question that takes no arguments has to answer when its bare name is mentioned, or
        // disp(computer) hands disp the function instead of the platform name. Callee position is
        // exempted by the interpreter, so computer('arch') still reaches the function.
        void Query(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body) { AutoCallsBare = true }));

        RegisterConsoleSession(Define, Command, Query, host, state);
        RegisterInstallationQueries(Query, state);

        // beep sounds, beep('on'|'off') switches it, and s = beep answers the switch without
        // sounding, 'on' or 'off', as R2025b's does (stage K1: every K0 probe starts s = beep).
        JgsValue[] Beep(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
        {
            ArityRange("beep", args, 0, 1, line, col);
            if (args.Count == 1)
            {
                state.Beep = Switched("beep", args, state.Beep, line, col);
                return [JgsValue.Null];
            }

            if (wanted > 0)
            {
                return [JgsValue.Str(state.Beep ? "on" : "off")];
            }

            if (state.Beep)
            {
                host.WriteOut("\a");
            }

            return [JgsValue.Null];
        }

        env.Builtins.Register("beep", JgsValue.Function(new BuiltinFunction("beep",
            (args, line, col) => Beep(args, 1, line, col) is [JgsValue answer, ..] ? answer : JgsValue.Null)
        {
            BindsAnsAsStatement = false,
            AutoCallsBare = true,
            KnowsWhenDiscarded = true,
            MultiOutput = Beep,
        }));

        // matlab.desktop.commandwindow.size: [columns rows] of the console, no input and one output, as R2025b's
        // size.m answers (open item 357, ADR 0391, measured: [180 45] under -batch).
        JgsValue[] SizeOfWindow(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
        {
            if (args.Count > 0)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
            }

            return wanted > 1
                ? throw new JgsRuntimeException(line, col, "MATLAB:TooManyOutputs", "Too many output arguments.")
                : [CommandWindowSize(host)];
        }

        env.Builtins.Register(CommandWindowSizeName, JgsValue.Function(new BuiltinFunction(CommandWindowSizeName,
            (args, line, col) => SizeOfWindow(args, 1, line, col)[0])
        {
            AutoCallsBare = true,
            MultiOutput = SizeOfWindow,
        }));
    }

    /// <summary>The package function R2025b answers the command window's size with.</summary>
    private const string CommandWindowSizeName = "matlab.desktop.commandwindow.size";

    /// <summary>
    /// Where <c>which</c> finds <c>matlab.desktop.commandwindow.size</c> in MATLAB code: its file under the installation's
    /// root, as R2025b names <c>toolbox\matlab\codetools\+matlab\+desktop\+commandwindow\size.m</c> (open item 365, ADR
    /// 0399, measured); <c>exist</c> answers 0 for it, as R2025b's does. Null for any other name or the JGS dialect.
    /// </summary>
    internal static string? CommandWindowSizeFile(string name, JgsDialect dialect) =>
        dialect.IsMatlab && name == CommandWindowSizeName
            ? Path.Combine(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar),
                "toolbox", "matlab", "codetools", "+matlab", "+desktop", "+commandwindow", "size.m")
            : null;

    /// <summary>
    /// The console's size as <c>[columns rows]</c> (open item 357, ADR 0391): the host's, 180 by 45 under <c>-batch</c>
    /// as R2025b reports it, or 80 by 25 for a host that reports none, the size R2025b's size.m answers when deployed.
    /// </summary>
    internal static JgsValue CommandWindowSize(JGraphScriptGlobals host) =>
        JgsMatrix.FromColumnMajorDims([host.ConsoleWidth ?? 80, host.ConsoleHeight ?? 25], [1, 2]);

    /// <summary>
    /// <c>get(0, 'CommandWindowSize')</c>, which R2025b answers for the number 0 and the whole name in any case, and
    /// for nothing else (measured: <c>get(groot, ...)</c>, a partial name, a cell of names and <c>[0 0]</c> are refused
    /// as any unknown property is); null to leave the call to <c>get</c> (open item 357, ADR 0391).
    /// </summary>
    internal static JgsValue? CommandWindowSizeGet(JGraphScriptGlobals host, IReadOnlyList<JgsValue> args) =>
        JgsRunningDialect.ThreadIsMatlab && args.Count == 2 && IsRootZero(args[0]) && IsTextScalar(args[1])
            && string.Equals(TextOf(args[1]), "CommandWindowSize", StringComparison.OrdinalIgnoreCase)
            ? CommandWindowSize(host)
            : null;

    /// <summary>R2025b's refusal of <c>set(0, 'CommandWindowSize', value)</c> (open item 357, ADR 0391, measured), or null.</summary>
    internal static JgsRuntimeException? CommandWindowSizeSet(IReadOnlyList<JgsValue> args, int line, int col) =>
        JgsRunningDialect.ThreadIsMatlab && args.Count >= 3 && IsRootZero(args[0]) && IsTextScalar(args[1])
            && string.Equals(TextOf(args[1]), "CommandWindowSize", StringComparison.OrdinalIgnoreCase)
            ? new JgsRuntimeException(line, col, "MATLAB:root:SetZeroNotAllowed", "Calling set(0,'CommandWindowSize', ...) is not allowed")
            : null;

    /// <summary>The double 0 that names the root to <c>get</c> and <c>set</c>.</summary>
    private static bool IsRootZero(JgsValue value) =>
        value.Type == JgsType.Number && value.NumericClass == JgsNumericClass.Double && value.AsNumber == 0;

    // --- The console session ----------------------------------------------------------------------

    private static void RegisterConsoleSession(
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define,
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Command,
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Query,
        JGraphScriptGlobals host, SessionState state)
    {
        Command("diary", (args, line, col) =>
        {
            ArityRange("diary", args, 0, 1, line, col);

            // Bare 'diary' toggles; a word turns it on or off; anything else is a file name.
            string word = args.Count == 1 ? Str("diary", args, 0, line, col) : string.Empty;
            switch (word)
            {
                case "off":
                    host.StopDiary();
                    return JgsValue.Null;

                case "on":
                    host.StartDiary(host.ResolveForWrite("diary"));
                    return JgsValue.Null;

                case "":
                    if (host.DiaryPath is null)
                    {
                        host.StartDiary(host.ResolveForWrite("diary"));
                    }
                    else
                    {
                        host.StopDiary();
                    }

                    return JgsValue.Null;

                default:
                    host.StartDiary(host.ResolveForWrite(word));
                    return JgsValue.Null;
            }
        });

        Command("echo", (args, line, col) =>
        {
            ArityRange("echo", args, 0, 2, line, col);
            state.Echo = Switched("echo", args, state.Echo, line, col);
            return JgsValue.Null;
        });

        Command("home", (args, line, col) =>
        {
            Arity("home", args, 0, line, col);

            // A teletype's 'home' put the cursor at the top without erasing; JGraph's console has no
            // cursor to move, so this is clc, which is the visible effect either way.
            host.ClearOutput();
            return JgsValue.Null;
        });

        Command("more", (args, line, col) =>
        {
            ArityRange("more", args, 0, 1, line, col);
            if (args.Count == 1 && args[0].Type is JgsType.Number or JgsType.Bool)
            {
                state.PageSize = Count("more", args, 0, line, col);
                state.Paging = true;
                return JgsValue.Null;
            }

            state.Paging = Switched("more", args, state.Paging, line, col);
            return JgsValue.Null;
        });

        Define("input", (args, line, col) =>
        {
            ArityRange("input", args, 1, 2, line, col);
            host.WriteOut(Str("input", args, 0, line, col));

            string? typed = Console.In.ReadLine();
            if (typed is null)
            {
                throw new JgsRuntimeException(line, col,
                    "input needs a console to read from; there is none when a script runs inside the workspace window.");
            }

            // Without 's' the text is evaluated as an expression, which is what makes input(prompt)
            // return a number for a typed number.
            if (args.Count == 2 && Str("input", args, 1, line, col) == "s")
            {
                return JgsValue.Str(typed);
            }

            return typed.Trim().Length == 0 ? JgsValue.Null : ParseTypedValue(typed, line, col);
        });

        Define("lookfor", (args, line, col) =>
        {
            Arity("lookfor", args, 1, line, col);
            string word = Str("lookfor", args, 0, line, col);
            var found = new List<JgsValue>();

            foreach (JgsBuiltinInfo entry in JgsBuiltinCatalog.All)
            {
                if (entry.Name.Contains(word, StringComparison.OrdinalIgnoreCase)
                    || entry.Summary.Contains(word, StringComparison.OrdinalIgnoreCase))
                {
                    host.WriteOut($"{entry.Name} - {entry.Summary}\n");
                    found.Add(JgsValue.Str(entry.Name));
                }
            }

            return JgsValue.Cell([.. found]);
        });

        Query("what", (args, line, col) =>
        {
            ArityRange("what", args, 0, 1, line, col);

            // what pkg, what +pkg, what pkg/sub: one struct per search folder holding the package, in
            // search order (packages plan, P1; R2025b measured, and what('pkg.sub') is empty).
            if (args.Count == 1 && host.FunctionPath is { } search
                && PackageWhat(search.Tree, Str("what", args, 0, line, col)) is { } packaged)
            {
                return packaged;
            }

            string folder = args.Count == 1 ? host.Resolve(Str("what", args, 0, line, col)) : host.CurrentDirectory;
            if (!Directory.Exists(folder))
            {
                // what Thing, what @Thing: the first @Thing folder on the path (stage P4, measured; a
                // folder of that name under the current folder wins, and @Thing/private is nothing).
                if (args.Count == 1 && host.FunctionPath is { } byClass
                    && ClassFolderWhat(byClass.Tree, Str("what", args, 0, line, col)) is { } classFolder)
                {
                    return classFolder;
                }

                // MATLAB answers a 0-by-1 struct array rather than raising, so a caller can ask about
                // a folder that may not be there and test isempty on the answer.
                return JgsValue.StructArray(new JgsStructArray([], WhatFields), 0, 1);
            }

            return JgsValue.Struct(WhatRow(folder));
        });

        Command("pack", (args, line, col) =>
        {
            ArityRange("pack", args, 0, 1, line, col);

            // MATLAB's pack defragments its workspace by saving and reloading it. The .NET heap
            // compacts itself, so asking the collector to do it now is the honest equivalent.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return JgsValue.Null;
        });

        Query("recycle", (args, line, col) =>
        {
            ArityRange("recycle", args, 0, 1, line, col);
            if (args.Count == 1 && Str("recycle", args, 0, line, col) == "on")
            {
                // Reporting 'on' while delete still removed the file outright would be worse than
                // refusing: a caller turns this on precisely so a mistake stays recoverable.
                throw new JgsRuntimeException(line, col,
                    "recycle: JGraph's delete always removes the file; there is no recycle bin behind it.");
            }

            return JgsValue.Str("off");
        });

        Command("rehash", (args, line, col) =>
        {
            ArityRange("rehash", args, 0, 1, line, col);

            // MATLAB caches which files hold which functions and needs telling when that changes.
            // Since M145 JGraph keeps such a cache too — the function path's file index — and this
            // is how a script tells it that another program has been at the folders. A function
            // file itself is still re-read whenever its timestamp has moved, with or without this.
            host.NoteFileChanging(null);
            return JgsValue.Null;
        });

        Command("display", (args, line, col) =>
        {
            Arity("display", args, 1, line, col);
            host.WriteOut(args[0].Display() + "\n");
            return JgsValue.Null;
        });
    }

    /// <summary>The file names matching a pattern, as a cell of strings, by character code (R2025b lists <c>Thing.m</c> before <c>extent.m</c>; stage P4, measured).</summary>
    private static JgsValue NamesIn(string folder, string pattern)
    {
        string[] files = Directory.GetFiles(folder, pattern);
        Array.Sort(files, static (a, b) => string.CompareOrdinal(Path.GetFileName(a), Path.GetFileName(b)));
        return ColumnOfNames(files, static f => Path.GetFileName(f));
    }

    /// <summary>
    /// <c>what</c> of a class folder named as <c>Thing</c> or <c>@Thing</c> (stage P4, measured): the
    /// first <c>@Thing</c> folder on the path as one row, or null when the text is no plain name or
    /// no search folder holds the class folder.
    /// </summary>
    private static JgsValue? ClassFolderWhat(JgsCodeTree tree, string asked)
    {
        string name = asked.StartsWith('@') ? asked[1..] : asked;
        if (name.Length == 0 || JgsCodeTree.DottedParts("a." + name) is null)
        {
            return null;
        }

        return tree.ClassFolder(name) is { } hit ? JgsValue.Struct(WhatRow(hit.Folder)) : null;
    }

    /// <summary>
    /// The sub-folders matching <paramref name="pattern"/>, with the marker character that selected
    /// them dropped: MATLAB's <c>what</c> reports the class in <c>@MyCls</c> as <c>MyCls</c>.
    /// </summary>
    private static JgsValue FoldersIn(string folder, string pattern)
    {
        string[] folders = Directory.GetDirectories(folder, pattern);
        Array.Sort(folders, StringComparer.OrdinalIgnoreCase);
        return ColumnOfNames(folders, static f => Path.GetFileName(f)[1..]);
    }

    /// <summary>The names as a column cell — the orientation MATLAB's <c>what</c> answers in.</summary>
    private static JgsValue ColumnOfNames(string[] paths, Func<string, string> name)
    {
        JgsValue cell = JgsValue.Cell([.. paths.Select(p => JgsValue.Str(name(p)))]);
        cell.Reshape(paths.Length, 1);
        return cell;
    }

    /// <summary>
    /// One folder as <c>what</c> describes it: MATLAB's field set, in MATLAB's order, so <c>w.m</c> and
    /// <c>fieldnames(w)</c> read the same here as there. The kinds JGraph has no notion of — MATLAB
    /// apps, live scripts, MEX binaries, Simulink models, p-code — are still asked for by name and
    /// answer empty, and <c>jgs</c> is appended for JGraph's own scripts (ADR 0110).
    /// </summary>
    private static Dictionary<string, JgsValue> WhatRow(string folder) => new(StringComparer.Ordinal)
    {
        ["path"] = JgsValue.Str(folder),
        ["m"] = NamesIn(folder, "*.m"),
        ["mlapp"] = NamesIn(folder, "*.mlapp"),
        ["mlx"] = NamesIn(folder, "*.mlx"),
        ["mat"] = NamesIn(folder, "*.mat"),
        ["mex"] = NamesIn(folder, "*.mex*"),
        ["mdl"] = NamesIn(folder, "*.mdl"),
        ["slx"] = NamesIn(folder, "*.slx"),
        ["sfx"] = NamesIn(folder, "*.sfx"),
        ["p"] = NamesIn(folder, "*.p"),
        ["classes"] = FoldersIn(folder, "@*"),
        ["packages"] = FoldersIn(folder, "+*"),
        ["jgs"] = NamesIn(folder, "*.jgs"),
    };

    /// <summary>
    /// <c>what</c> of a package named as <c>pkg</c>, <c>+pkg</c>, <c>pkg/sub</c> or <c>+pkg/+sub</c>:
    /// one row per search folder holding it, in search order, as a struct for one and an N-by-1
    /// struct array for several (R2025b, measured in P1). Null when the text names no package —
    /// a rooted path, a dotted name (<c>what('pkg.sub')</c> is empty there), a class folder's
    /// segment (stage P4), or a name no search folder holds — so the folder reading goes ahead.
    /// </summary>
    private static JgsValue? PackageWhat(JgsCodeTree tree, string asked)
    {
        if (asked.Length == 0 || Path.IsPathRooted(asked) || asked.Contains('.', StringComparison.Ordinal))
        {
            return null;
        }

        string[] parts = asked.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].StartsWith('+'))
            {
                parts[i] = parts[i][1..];
            }

            if (parts[i].Length == 0 || parts[i][0] == '@' || JgsCodeTree.DottedParts("a." + parts[i]) is null)
            {
                return null;
            }
        }

        var rows = new List<Dictionary<string, JgsValue>>();
        foreach (JgsCodeTree.PackageHit hit in tree.Hits(parts))
        {
            rows.Add(WhatRow(hit.Folder));
        }

        return rows.Count switch
        {
            0 => null,
            1 => JgsValue.Struct(rows[0]),
            _ => JgsValue.StructArray(new JgsStructArray(rows.ToArray(), WhatFields), rows.Count, 1),
        };
    }

    /// <summary>The fields <c>what</c> answers with, remembered for the empty answer (M109).</summary>
    private static readonly string[] WhatFields =
    [
        "path", "m", "mlapp", "mlx", "mat", "mex", "mdl", "slx", "sfx", "p", "classes", "packages", "jgs",
    ];

    /// <summary>Reads an 'on'/'off' argument, toggling when there is none.</summary>
    private static bool Switched(string name, IReadOnlyList<JgsValue> args, bool current, int line, int col)
    {
        if (args.Count == 0)
        {
            return !current;
        }

        string word = Str(name, args, args.Count - 1, line, col);
        return word switch
        {
            "on" => true,
            "off" => false,
            _ => throw new JgsRuntimeException(line, col, $"{name}: expected 'on' or 'off', not '{word}'."),
        };
    }

    /// <summary>
    /// Turns text typed at an <c>input</c> prompt into a value. A number is the overwhelmingly
    /// common case and is read directly; anything else is handed back as text, because evaluating
    /// arbitrary typed input as an expression is not something a prompt should do quietly.
    /// </summary>
    private static JgsValue ParseTypedValue(string typed, int line, int col)
    {
        _ = line;
        _ = col;
        return double.TryParse(typed.Trim(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double number)
            ? JgsValue.Number(number)
            : JgsValue.Str(typed);
    }

    // --- The installation -------------------------------------------------------------------------

    private static void RegisterInstallationQueries(
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Query, SessionState state)
    {
        string release = typeof(JGraphScriptGlobals).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

        Query("version", (args, line, col) =>
        {
            ArityRange("version", args, 0, 1, line, col);
            if (args.Count == 0)
            {
                return JgsValue.Str(release + " (JGraph)");
            }

            string option = Str("version", args, 0, line, col);
            return option switch
            {
                "-release" => JgsValue.Str(release),
                "-description" => JgsValue.Str("JGraph"),
                "-date" => JgsValue.Str(
                    File.GetLastWriteTime(typeof(JGraphScriptGlobals).Assembly.Location).ToString("MMMM d, yyyy",
                        System.Globalization.CultureInfo.InvariantCulture)),
                "-java" => JgsValue.Str("JGraph runs on .NET; there is no Java virtual machine to report."),
                "-blas" or "-lapack" => JgsValue.Str(JGraph.Numerics.LinearAlgebra.LinalgProvider.StatusReport),
                _ => throw new JgsRuntimeException(line, col, $"version does not recognize the option '{option}'."),
            };
        });

        Query("computer", (args, line, col) =>
        {
            ArityRange("computer", args, 0, 1, line, col);
            bool architecture = args.Count == 1 && Str("computer", args, 0, line, col) == "arch";

            (string name, string arch) = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? ("PCWIN64", "win64")
                : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                    ? (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "MACA64" : "MACI64",
                       RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "maca64" : "maci64")
                    : ("GLNXA64", "glnxa64");

            return JgsValue.Str(architecture ? arch : name);
        });

        Query("matlabroot", (args, line, col) =>
        {
            Arity("matlabroot", args, 0, line, col);

            // The installation folder, which for a ported script is what this name means: where the
            // running program's own files live.
            return JgsValue.Str(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        });

        Query("matlabdrive", (args, line, col) =>
        {
            Arity("matlabdrive", args, 0, line, col);

            // There is no cloud drive to point at, and an invented path would be worse than none.
            return JgsValue.Str(string.Empty);
        });

        Query("license", (args, line, col) =>
        {
            ArityRange("license", args, 0, 2, line, col);

            // Every feature is present in every copy, so a test always succeeds.
            return args.Count > 0 && Str("license", args, 0, line, col) == "test"
                ? JgsValue.Number(1)
                : JgsValue.Str("JGraph");
        });

        Query("isstudent", (args, line, col) =>
        {
            Arity("isstudent", args, 0, line, col);
            return JgsValue.Bool(false);
        });

        Query("memory", (args, line, col) =>
        {
            Arity("memory", args, 0, line, col);
            GCMemoryInfo info = GC.GetGCMemoryInfo();
            double available = info.TotalAvailableMemoryBytes;
            double used = GC.GetTotalMemory(forceFullCollection: false);

            return JgsValue.Struct(new Dictionary<string, JgsValue>(StringComparer.Ordinal)
            {
                ["MaxPossibleArrayBytes"] = JgsValue.Number(available),
                ["MemAvailableAllArrays"] = JgsValue.Number(Math.Max(available - used, 0)),
                ["MemUsedMATLAB"] = JgsValue.Number(used),
            });
        });

        Query("maxNumCompThreads", (args, line, col) =>
        {
            ArityRange("maxNumCompThreads", args, 0, 1, line, col);
            int previous = state.ComputationThreads;
            if (args.Count == 1 && state.SingleCompThread)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:Multicore:MultithreadingDisabled",
                    "MATLAB has computational multithreading disabled.\nTo enable multithreading please restart MATLAB without singleCompThread option.");
            }

            if (args.Count == 1)
            {
                state.ComputationThreads = args[0].Type == JgsType.String
                    ? Environment.ProcessorCount
                    : Count("maxNumCompThreads", args, 0, line, col);
            }

            return JgsValue.Number(previous);
        });

        Query("fftw", (args, line, col) =>
        {
            ArityRange("fftw", args, 1, 2, line, col);
            string what = Str("fftw", args, 0, line, col);
            if (what != "planner")
            {
                throw new JgsRuntimeException(line, col, $"fftw does not recognize '{what}'; it takes 'planner'.");
            }

            // JGraph's transform is a radix decomposition with a Bluestein fallback and has no plan
            // to search for, so the mode is remembered and reported but changes nothing.
            string previous = state.Planner;
            if (args.Count == 2)
            {
                state.Planner = Str("fftw", args, 1, line, col);
            }

            return JgsValue.Str(previous);
        });

    }
}
