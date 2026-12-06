using System.Diagnostics;
using JGraph.Core.Model;
using JGraph.Plugins;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using JGraph.Scripting.Startup;
using JGraph.Serialization.Settings;

namespace JGraph.Cli;

/// <summary>
/// <c>jgraph.exe</c> — the command-line face of JGraph.
/// </summary>
/// <remarks>
/// A WPF executable has no console, so it can neither write to standard output nor hand a shell a
/// meaningful exit code. This launcher owns both. <c>-batch</c> runs here, in a process that never
/// touches WPF, so a script can be run over a remote session or from a build step with no display at
/// all; the modes that genuinely need a window are handed to the application as a child process.
/// </remarks>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        StartupOptions options = StartupCommandLine.Parse(args);

        if (options.HasUsageError)
        {
            Console.Error.WriteLine("jgraph: " + options.UsageError);
            Console.Error.WriteLine();
            Console.Error.WriteLine(StartupHelp.UsageText);
            return StartupExitCodes.UsageError;
        }

        return options.Mode switch
        {
            StartupMode.Help => ShowHelp(),
            StartupMode.ExtractCtf => JGraph.Deploy.ExtractCtfCommand.Run(
                options.ProgramArguments, Environment.CurrentDirectory, Console.Out, Console.Error, "extractCTF"),
            StartupMode.Mcc => MccCommand.Run(options.ProgramArguments, Environment.CurrentDirectory, Console.Out, Console.Error),
            StartupMode.Batch when !options.ShowFigures => await RunHeadlessAsync(options).ConfigureAwait(false),
            StartupMode.Batch => GuiLauncher.RunAndWait(args),
            _ => StartApplication(args),
        };
    }

    /// <summary>
    /// Prints the flag reference and opens the HTML guide when it was deployed. The text is printed
    /// either way: the guide documents the *language*, and what was asked for is the *options*.
    /// </summary>
    private static int ShowHelp()
    {
        Console.WriteLine(StartupHelp.UsageText);

        if (StartupHelp.FindGuide(AppContext.BaseDirectory) is not { } guide)
        {
            return StartupExitCodes.Success;
        }

        try
        {
            using Process? _ = Process.Start(new ProcessStartInfo(guide) { UseShellExecute = true });
            Console.WriteLine();
            Console.WriteLine($"Opening the scripting guide: {guide}");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No browser, or no desktop session at all — the text above is the whole answer then.
            Console.WriteLine();
            Console.WriteLine($"The scripting guide is at: {guide}");
        }

        return StartupExitCodes.Success;
    }

    /// <summary>
    /// Runs the script in this process: no WPF, no window, no display required. Figures are not shown
    /// (<c>-showfigures</c> is the way to ask for that); scripts produce output with
    /// <c>exportfigure</c>/<c>savefigure</c>, which work perfectly well headless.
    /// </summary>
    private static async Task<int> RunHeadlessAsync(StartupOptions options)
    {
        // The same preferences the application reads, so a batch run behaves like an interactive one:
        // the user's plugin choices and their JGS language options. A deployed program reads
        // neither: it runs as it was built, on whatever machine it is run (K1).
        bool deployed = options.DeployedRoot is not null;
        UserSettingsDto settings = deployed ? new UserSettingsDto() : LoadUserSettings();

        // The C compiler chosen in the application's Options, for loadlibrary's header route (ADR 0181).
        LoadLibraryCompilers.Preferred = settings.CCompiler;

        // uihtml's DevTools as the application's Options have them (open item 70, ADR 0396); off for a deployed program.
        UiHtmlPages.DevTools = settings.UiHtmlDevTools;

        // The theme and colormap plugins the application loads (minus any the user disabled), so a
        // batch-rendered figure matches what the same script draws interactively.
        if (!deployed)
        {
            PluginLoader.LoadDefault(
                Path.Combine(AppContext.BaseDirectory, "plugins"),
                plugin => !settings.DisabledPlugins.Contains(plugin.GetType().FullName ?? plugin.GetType().Name, StringComparer.Ordinal));
        }

        IScriptOutput console = ConsoleScriptOutput.Instance;
        TeeScriptOutput? tee = options.LogFile is { Length: > 0 } log
            ? new TeeScriptOutput(console, new FileScriptOutput(log))
            : null;
        IScriptOutput output = tee ?? console;

        using CancellationTokenSource cancellation = new();
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true; // Stop the script, then exit tidily — do not kill the process outright.
            cancellation.Cancel();
        };
        Console.CancelKeyPress += onCancel;

        try
        {
            var jgsOptions = new JgsLanguageOptions(
                RequireLet: !settings.JgsOptionalLet, IndexBase: settings.JgsIndexBase);
            IScriptEngine[] engines =
            [
                new JgsScriptEngine(() => jgsOptions),
                new MatlabScriptEngine(),
                new CSharpScriptEngine(),
                new PythonScriptEngine(),
            ];

            int code = await BatchRunner.RunAsync(
                options,
                engines,
                output,
                (number, figure) =>
                {
                    // A deployed program's output is its own; the note about -showfigures is the
                    // development launcher's (K1).
                    if (!deployed)
                    {
                        SuppressFigure(output, number, figure);
                    }
                },
                new CliFigureFiles(),
                audio: null,
                cancellation.Token).ConfigureAwait(false);
            ReportBatchStats();
            return code;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
            tee?.Dispose();
        }
    }

    /// <summary>
    /// With <c>JGRAPH_BATCH_STATS=1</c>, one line on standard error after the script: the bytes this
    /// process allocated, its collection counts per generation, and its peak working set. Counters
    /// read from the runtime, not a subtraction of two wall clocks — for a benchmark probe that
    /// wants to say what a change did to allocation rather than guess it from the time.
    /// </summary>
    private static void ReportBatchStats()
    {
        if (Environment.GetEnvironmentVariable("JGRAPH_BATCH_STATS") != "1")
        {
            return;
        }

        using var self = System.Diagnostics.Process.GetCurrentProcess();
        Console.Error.WriteLine(string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"stats|allocated_bytes={GC.GetTotalAllocatedBytes(precise: true)}|gen0={GC.CollectionCount(0)}|gen1={GC.CollectionCount(1)}|gen2={GC.CollectionCount(2)}|peak_working_set={self.PeakWorkingSet64}|peak_paged={self.PeakPagedMemorySize64}|compiled_loops={JGraph.Scripting.LoopCompilerCounters.CompiledLoops}|loop_bails={JGraph.Scripting.LoopCompilerCounters.Bails}|blocks_offered={JGraph.Numerics.NativeBlockCache.Offered}|blocks_reused={JGraph.Numerics.NativeBlockCache.Reused}"));
    }

    /// <summary>
    /// Reads the user's preferences from <c>%AppData%\JGraph\settings.json</c>, or the shipped defaults
    /// when the file is missing or unreadable — a batch run must never fail over settings.
    /// </summary>
    private static UserSettingsDto LoadUserSettings()
    {
        string path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JGraph", "settings.json");
        try
        {
            if (File.Exists(path) && UserSettingsFormat.Deserialize(File.ReadAllText(path)) is { } settings)
            {
                return settings;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall through to defaults.
        }

        return new UserSettingsDto();
    }

    private static void SuppressFigure(IScriptOutput output, int number, FigureModel figure) =>
        output.WriteLine(JGraph.Api.JG.IsHiddenNumber(number)
            ? $"An app window ({figure.Components.Count} components) was not displayed — add -showfigures to see it."
            : $"Figure {number} ({figure.Axes.Count} axes) was not displayed — add -showfigures to see it.");

    private static int StartApplication(IReadOnlyList<string> args) =>
        GuiLauncher.StartDetached(args) ? StartupExitCodes.Success : StartupExitCodes.UsageError;
}
