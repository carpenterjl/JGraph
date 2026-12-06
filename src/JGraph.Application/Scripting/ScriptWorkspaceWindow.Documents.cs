using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AvalonDock.Layout;
using JGraph.Application.Services;
using JGraph.Controls.Scripting;
using JGraph.Scripting;
using JGraph.Scripting.Workspace;
using Microsoft.Win32;

namespace JGraph.Application.Scripting;

/// <summary>
/// Script tabs: creating them (New Script, Open, a restored session), the one-entry-per-file
/// bookkeeping that keeps a document's dock tab, editor control and UI-free model together, and
/// saving.
/// </summary>
public partial class ScriptWorkspaceWindow
{
    /// <summary>
    /// Fills the New Script menu with one entry per registered engine, in registration order, plus a
    /// plain text file. An engine with no runtime (Python, typically) is listed but disabled with the
    /// same explanation Run gives — hiding it outright would leave the user guessing why.
    /// </summary>
    private void BuildNewScriptMenu(IReadOnlyList<IScriptEngine> engines)
    {
        foreach (IScriptEngine engine in engines)
        {
            NewScriptMenu.Items.Add(new MenuItem
            {
                Header = $"{engine.Language} script ({ScriptDocumentModel.ExtensionForLanguage(engine.Language)})",
                Command = WorkspaceCommands.NewScript,
                CommandParameter = engine.Language,
                IsEnabled = engine.IsAvailable,
                ToolTip = engine.IsAvailable ? null : PythonScriptEngine.UnavailableMessage,
            });
        }

        NewScriptMenu.Items.Add(new MenuItem
        {
            Header = "MATLAB app (.mlapp)",
            Command = WorkspaceCommands.NewScript,
            CommandParameter = NewAppLanguage,
            IsEnabled = engines.Any(static e => e.Language == "MATLAB"),
        });

        // App Designer's responsive templates (designer plan DS4b).
        foreach ((string header, string parameter) in new[]
        {
            ("MATLAB 2-panel app with auto-reflow (.mlapp)", NewTwoPanelAppLanguage),
            ("MATLAB 3-panel app with auto-reflow (.mlapp)", NewThreePanelAppLanguage),
        })
        {
            NewScriptMenu.Items.Add(new MenuItem
            {
                Header = header,
                Command = WorkspaceCommands.NewScript,
                CommandParameter = parameter,
                IsEnabled = engines.Any(static e => e.Language == "MATLAB"),
            });
        }
        NewScriptMenu.Items.Add(new Separator());
        NewScriptMenu.Items.Add(new MenuItem
        {
            Header = "Text file (.txt)",
            Command = WorkspaceCommands.NewScript,
            CommandParameter = "Text",
        });
    }

    /// <summary>The New Script entry for a blank app, which is a MATLAB class saved as an <c>.mlapp</c>.</summary>
    private const string NewAppLanguage = "App";

    /// <summary>The New Script entries for App Designer's 2- and 3-panel apps with auto-reflow.</summary>
    private const string NewTwoPanelAppLanguage = "App2";

    /// <inheritdoc cref="NewTwoPanelAppLanguage"/>
    private const string NewThreePanelAppLanguage = "App3";

    /// <summary>The language a blank New Script opens in: the user's preference when it names an
    /// available engine, otherwise MATLAB — the same default the console prompt starts on.</summary>
    private string DefaultNewScriptLanguage()
    {
        string? preferred = _settings?.Current.DefaultNewScriptLanguage;
        return preferred is not null && _engines.ContainsKey(preferred) ? preferred
            : _engines.ContainsKey(DefaultConsoleLanguage) ? DefaultConsoleLanguage
            : "JGS";
    }

    /// <summary>The folder open/save dialogs start in when no workspace is open, from the user's settings.</summary>
    private string? DefaultScriptDirectory()
    {
        string? directory = _settings?.Current.DefaultScriptDirectory;
        return string.IsNullOrWhiteSpace(directory) ? null : directory;
    }

    private void OpenNewScript(string language)
    {
        if (language is NewAppLanguage or NewTwoPanelAppLanguage or NewThreePanelAppLanguage)
        {
            // A new app is made in App Designer, unsaved, as R2025b's desktop New > App makes one
            // there (createNewApp); its responsive kinds as the Start Page's tiles make them
            // (App Designer window plan, W3). An .mlapp opened as a file still shows its class here.
            JGraph.Scripting.Designer.DesignNewKind kind = language switch
            {
                NewTwoPanelAppLanguage => JGraph.Scripting.Designer.DesignNewKind.TwoPanelApp,
                NewThreePanelAppLanguage => JGraph.Scripting.Designer.DesignNewKind.ThreePanelApp,
                _ => JGraph.Scripting.Designer.DesignNewKind.BlankApp,
            };
            AppDesignerWindow designer = EnsureAppDesigner();
            if (designer.OpenNew(kind) is { } refused)
            {
                SetStatus(refused);
            }

            return;
        }

        // A near-blank stub (M21): a comment header the user fills in, dated at creation time. Text
        // documents get nothing — there is no comment syntax to write it in.
        string? comment = language switch
        {
            "JGS" or "C#" => "//",
            "MATLAB" => "%",
            "Python" => "#",
            _ => null,
        };
        string stub = comment is null
            ? string.Empty
            : $"""
                {comment} <description>
                {comment} Created by:
                {comment} Date: {DateTime.Now:yyyy-MM-dd}

                """;
        var model = new ScriptDocumentModel(path: null, stub, language);
        AddDocument(model, activate: true);
    }

    private void PromptOpenFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open script",
            Filter = "Scripts (*.jgs;*.m;*.mlapp;*.csx;*.cs;*.py)|*.jgs;*.m;*.mlapp;*.csx;*.cs;*.py|All files (*.*)|*.*",
            InitialDirectory = _workspace?.RootPath ?? DefaultScriptDirectory(),
        };
        if (dialog.ShowDialog(this) == true)
        {
            OpenDocument(dialog.FileName);
        }
    }

    private void OpenDocument(string path)
    {
        DocumentEntry? existing = _documents.FirstOrDefault(
            d => string.Equals(d.Model.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.Document.IsActive = true;
            return;
        }

        string text;
        try
        {
            text = ScriptDocumentModel.ReadFile(path); // an .mlapp shows the class file it holds
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus($"Could not open '{path}': {ex.Message}");
            return;
        }

        AddDocument(new ScriptDocumentModel(path, text), activate: true);
    }

    private DocumentEntry AddDocument(ScriptDocumentModel model, bool activate)
    {
        var editor = new ScriptEditorControl
        {
            ScriptLanguage = model.Language,
            ScriptText = model.Text,
            ShadeGeneratedCode = model.IsAppDesignerFile || model.IsNewApp || model.IsPlainTextApp,
        };
        var document = new LayoutDocument
        {
            Title = model.FileName,
            ContentId = model.FilePath,
            Content = editor,
        };

        var entry = new DocumentEntry(document, editor, model);
        editor.TextChanged += (_, _) =>
        {
            model.SetText(editor.ScriptText);
            entry.Document.Title = model.FileName + (model.IsDirty ? " *" : string.Empty);
        };
        document.Closing += (_, e) => e.Cancel = !CanCloseDocument(entry);
        document.Closed += (_, _) =>
        {
            RememberBreakpoints(entry);
            _documents.Remove(entry);
        };

        // Restore this file's persisted breakpoints, and keep the debugger + persistence in sync
        // whenever the user toggles one.
        if (model.FilePath is not null
            && _persistedBreakpoints.TryGetValue(model.FilePath, out List<int>? persisted))
        {
            editor.SetBreakpoints(persisted);
        }

        editor.BreakpointsChanged += (_, _) =>
        {
            RememberBreakpoints(entry);
            // The session's store takes the margin's lines (W11); a one-shot debug run, when there is one, takes them too.
            OnEditorBreakpointsToggled(entry);
            _debugSession?.SetBreakpoints(SourceIdOf(entry), entry.Editor.Breakpoints);
        };

        // The file's bookmarks, kept as R2025b keeps them: zero-based lines per path, written when one is set or cleared (W9a).
        if (model.FilePath is { } bookmarked)
        {
            editor.SetBookmarks(_bookmarks.Read(bookmarked).Select(static line => line + 1));
        }

        editor.BookmarksChanged += (_, _) =>
        {
            if (entry.Model.FilePath is { } path)
            {
                _bookmarks.Write(path, entry.Editor.Bookmarks.Select(static line => line - 1));
            }
        };

        editor.SetNextStatementRequested += (_, line) => RequestSetNextStatement(entry, line);
        editor.OpenSymbolRequested += (_, name) => OpenSymbol(entry, name);
        editor.DatatipProvider = name => DatatipFor(entry, name);
        // A MATLAB or JGS file folds at its blocks (W9c); a print job carries the file's name.
        editor.DocumentTitle = model.FileName;
        if (model.Language is "MATLAB" or "JGS")
        {
            editor.FoldSource = static lines => JGraph.Scripting.Editing.CodeFoldRules.Candidates(lines);
        }
        editor.CompletionWorkspaceSymbols = () => HarvestWorkspaceSymbols(entry);
        WireAnalysis(entry); // the Code Analyzer over a MATLAB file (W10)

        // A MATLAB buffer completes .NET names and calllib's library and function names from the
        // console's session once it has one (ADR 0183), and from the .NET framework before that.
        editor.CompletionLiveNames = () =>
            _sessions.TryGetValue(entry.Model.Language, out IScriptSession? live) ? live as JGraph.Scripting.Completion.IScriptCompletionSource : null;
        editor.CompletionFilePath = () => entry.Model.FilePath; // a method file in an @Class folder completes its object (P5)
        editor.CompletionWorkspaceFiles = () => _workspace is null
            ? Array.Empty<JGraph.Scripting.Completion.WorkspaceFileEntry>()
            : JGraph.Scripting.Completion.PathCompletion.Flatten(_workspace.EnumerateAll());

        // A document opened while a debug run is active (e.g. a run()-included file the debugger just
        // paused in) is executing exactly what is on disk — that text is its live-edit baseline.
        if (_debugSession is not null)
        {
            entry.DebugBaseline = model.Text;
        }

        _documents.Add(entry);
        GetDocumentPane()?.Children.Add(document);
        if (activate)
        {
            document.IsActive = true;
            editor.FocusEditor();
        }

        return entry;
    }

    private void RememberBreakpoints(DocumentEntry entry)
    {
        if (entry.Model.FilePath is not string path)
        {
            return; // unsaved documents keep breakpoints only for the current session
        }

        if (entry.Editor.Breakpoints.Count == 0)
        {
            _persistedBreakpoints.Remove(path);
        }
        else
        {
            _persistedBreakpoints[path] = entry.Editor.Breakpoints.OrderBy(static l => l).ToList();
        }
    }

    private LayoutDocumentPane? GetDocumentPane() =>
        DockManager.Layout.Descendents().OfType<LayoutDocumentPane>().FirstOrDefault();

    /// <summary>
    /// The tab the user is looking at, which is what Run, Save, Close Tab and Toggle Breakpoint all
    /// act on. <c>IsActive</c> alone is not that tab: AvalonDock keeps one active content for the
    /// whole layout, so clicking into the console or the Files pane takes it away from every
    /// document, and a restored layout never sets it at all. Falling straight through to the first
    /// document then aimed the window's primary actions at whichever tab happened to be first —
    /// running the wrong script, and closing the wrong tab. <c>IsSelected</c> is the per-pane notion
    /// and is the tab actually on screen.
    /// </summary>
    private DocumentEntry? ActiveDocument =>
        _documents.FirstOrDefault(d => d.Document.IsActive)
        ?? _documents.FirstOrDefault(d => d.Document.IsSelected)
        ?? _documents.FirstOrDefault();

    /// <summary>
    /// The script the user is looking at, for a bug report to attach. Public because the crash
    /// guard lives in <c>App</c> and <see cref="ActiveDocument"/> deliberately does not.
    /// </summary>
    public BugReportScriptSnapshot? GetActiveScriptSnapshot() =>
        ActiveDocument is { } entry ? new(entry.Model.FileName, entry.Editor.ScriptText) : null;

    /// <summary>Set once every dirty document has been dealt with in <c>OnClosing</c>, so the
    /// per-tab Closing handlers do not re-prompt while the window tears its documents down.</summary>
    private bool _shutdownApproved;

    /// <summary>The visual designer's window, while it is open (designer plan DS2).</summary>
    private AppDesignerWindow? _appDesigner;

    /// <summary>The door <c>appdesigner</c> comes through (designer plan DS2).</summary>
    private IScriptAppDesigner? _appDesignerHost;

    private IScriptAppDesigner AppDesignerDoor => _appDesignerHost ??= new AppDesignerHost(this);

    private void SaveActive()
    {
        if (ActiveDocument is { } entry)
        {
            TrySave(entry);
        }
    }

    private void SaveAsActive()
    {
        if (ActiveDocument is { } entry)
        {
            TrySaveAs(entry);
        }
    }

    /// <summary>
    /// File > Open in App Designer: the active App Designer file on the visual designer's canvas, in
    /// the designer's own window (designer plan DS2, DD3), made when first wanted. The designer opens
    /// the file as saved; a tab here with unsaved changes keeps them, and is told so.
    /// </summary>
    private void OpenActiveInAppDesigner()
    {
        if (ActiveDocument is not { Model: { FilePath: { } path } } entry || !(entry.Model.IsAppDesignerFile || entry.Model.IsPlainTextApp))
        {
            return;
        }

        if (OpenInAppDesigner(path) is { } refused)
        {
            if (refused == AppDesignerWindow.Cancelled)
            {
                return; // the user declined to open the app without its custom components (DS7b)
            }

            SetStatus($"Could not open '{path}' in App Designer: {refused}");
            MessageBox.Show(this, refused, "App Designer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetStatus(entry.Model.IsDirty
            ? $"App Designer opened {path} as saved; this tab's unsaved changes are not in it."
            : $"Opened {path} in App Designer.");
    }

    /// <summary>
    /// Brings up the designer's window, made when first wanted, with <paramref name="path"/> open in
    /// it (or as it is, for null): what File > Open in App Designer and <c>appdesigner</c> both do.
    /// </summary>
    /// <returns>Null when it opened, else why not.</returns>
    private string? OpenInAppDesigner(string? path)
    {
        AppDesignerWindow designer = EnsureAppDesigner();
        if (path is null)
        {
            designer.ShowWindow();
            return null;
        }

        return designer.Open(path);
    }

    /// <summary>Design App: the designer's window, on its Start Page when no app is open (W3).</summary>
    private void DesignApp() => OpenInAppDesigner(null);

    /// <summary>The designer's window, made when first wanted (designer plan DS2) with App Designer's settings and the session's doors.</summary>
    private AppDesignerWindow EnsureAppDesigner()
    {
        if (_appDesigner is null)
        {
            // App Designer's settings by R2025b's names (WO7), kept in the user's settings file.
            var designSettings = new JGraph.Scripting.Designer.DesignSettings(_settings?.Current.AppDesigner);
            designSettings.Changed += (_, _) => SaveAppDesignerSettings(designSettings);
            _appDesigner = new AppDesignerWindow(designSettings)
            {
                // A custom component's class is found as the MATLAB session finds it (designer plan DS7b).
                PathFolders = () => _sessions.TryGetValue("MATLAB", out IScriptSession? matlab) ? matlab.PathFolders : [],
                // Run goes to the MATLAB session, as App Designer's Run goes to the base workspace (designer plan DS8).
                Runner = RunAppFromDesignerAsync,
                Capturer = CaptureAppFromDesignerAsync,
                // The MATLAB session's own debugger and its breakpoints, which the code views share (W11); Stop while the app's code runs.
                Debugger = (SessionFor("MATLAB") as IScriptDebuggerHost)?.Debugger,
                StopRunner = StopRun,
                // Share runs its packaging script in the MATLAB session as the compiler apps do, and asks it for the files the app needs (W12).
                ScriptRunner = RunCompilerScriptAsync,
                Analyzer = AnalyzeForDesignerAsync,
                // The tab menu's cd, addpath and rmpath run in the MATLAB session, unechoed (W2).
                SessionStatement = code => RunWorkspaceStatementAsync("MATLAB", code),
                Placement = _settings?.Current.AppDesignerPlacement,
            };
            _appDesigner.AppSaved += ReloadSavedApp;
            _appDesigner.Closed += (_, _) =>
            {
                if (_settings is { } settings && _appDesigner?.Placement is { } place && place != settings.Current.AppDesignerPlacement)
                {
                    UserSettings next = settings.Current.Clone();
                    next.AppDesignerPlacement = place;
                    settings.Save(next);
                }

                _appDesigner = null;
            };
        }

        return _appDesigner;
    }

    /// <summary>The dependency analysis a Share window asks for (W12), run by the MATLAB session as <c>requiredFilesAndProducts</c> runs it.</summary>
    private Task<JGraph.Deploy.DependencyReport> AnalyzeForDesignerAsync(IReadOnlyList<string> files, bool topOnly) =>
        SessionFor("MATLAB") is IScriptDependencyAnalysis analysis
            ? analysis.AnalyzeDependenciesAsync(files, topOnly, System.Threading.CancellationToken.None)
            : Task.FromException<JGraph.Deploy.DependencyReport>(new InvalidOperationException("There is no MATLAB session to analyse the app's files in."));

    /// <summary>Keeps App Designer's settings in the user's settings file when the designer changed one (a toggle on its toolstrip, WO7).</summary>
    private void SaveAppDesignerSettings(JGraph.Scripting.Designer.DesignSettings designSettings)
    {
        if (_settings is not { } settings || _applyingDesignSettings)
        {
            return;
        }

        // Only what differs from the factory value is written.
        Dictionary<string, string> changed = designSettings.Values
            .Where(v => JGraph.Scripting.Designer.DesignSettings.Definitions.FirstOrDefault(d => d.Name == v.Key) is not { } definition || definition.Default != v.Value)
            .ToDictionary(static v => v.Key, static v => v.Value, StringComparer.Ordinal);
        if (changed.Count == settings.Current.AppDesigner.Count && changed.All(c => settings.Current.AppDesigner.TryGetValue(c.Key, out string? v) && v == c.Value))
        {
            return;
        }

        UserSettings next = settings.Current.Clone();
        next.AppDesigner = changed;
        settings.Save(next);
    }

    /// <summary>Keeps the editor's display settings (W9c) in the user's settings file, among App Designer's, when a menu or the zoom changed one; an open designer writes them too, and the equal values save nothing twice.</summary>
    private void SaveEditorDisplay()
    {
        if (_settings is not { } settings || _applyingDesignSettings)
        {
            return;
        }

        var next = new Dictionary<string, string>(settings.Current.AppDesigner, StringComparer.Ordinal);
        foreach ((string name, string value) in new[]
                 {
                     (JGraph.Scripting.Designer.DesignSettings.EditorShowLineNumbers, EditorDisplay.ShowLineNumbers ? "true" : "false"),
                     (JGraph.Scripting.Designer.DesignSettings.EditorHighlightCurrentLine, EditorDisplay.HighlightCurrentLine ? "true" : "false"),
                     (JGraph.Scripting.Designer.DesignSettings.EditorDatatips, EditorDisplay.Datatips ? "true" : "false"),
                     (JGraph.Scripting.Designer.DesignSettings.EditorZoomFactor, EditorDisplay.ZoomFactor.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)),
                 })
        {
            // Only what differs from the factory value is written, as App Designer's settings are.
            if (JGraph.Scripting.Designer.DesignSettings.Definitions.First(d => d.Name == name).Default == value)
            {
                next.Remove(name);
            }
            else
            {
                next[name] = value;
            }
        }

        if (next.Count == settings.Current.AppDesigner.Count && next.All(c => settings.Current.AppDesigner.TryGetValue(c.Key, out string? v) && v == c.Value))
        {
            return;
        }

        UserSettings saved = settings.Current.Clone();
        saved.AppDesigner = next;
        settings.Save(saved);
    }

    /// <summary>The Options dialog saved: an open designer takes App Designer's settings from it, and every editor its display settings.</summary>
    private void AppDesignerSettingsSaved()
    {
        if (_settings is not { } settings)
        {
            return;
        }

        EditorDisplay.Load(settings.Current.AppDesigner);
        if (_appDesigner is not { } designer)
        {
            return;
        }

        // Applied one by one, each raising the designer's Changed: none is saved back half-applied.
        _applyingDesignSettings = true;
        try
        {
            foreach (JGraph.Scripting.Designer.DesignSettingDefinition definition in JGraph.Scripting.Designer.DesignSettings.Definitions)
            {
                designer.Settings.Set(definition.Name, settings.Current.AppDesigner.TryGetValue(definition.Name, out string? value) ? value : definition.Default);
            }
        }
        finally
        {
            _applyingDesignSettings = false;
        }
    }

    private bool _applyingDesignSettings;

    /// <summary>What <c>appdesigner</c> reaches from a script: the designer's window, opened on the UI thread.</summary>
    private sealed class AppDesignerHost(ScriptWorkspaceWindow window) : IScriptAppDesigner
    {
        // Waits for the window, so that a design the canvas cannot read is the script's error.
        public string? Open(string? path) => window.Dispatcher.Invoke(() => window.OpenInAppDesigner(path));

        // The "App Designer Custom UI Component Metadata" dialog (W15), modeless, over the designer's window when it is up.
        public string? ConfigureMetadata(string fullFileName) => window.Dispatcher.Invoke(() => window.ShowComponentMetadata(fullFileName));
    }

    /// <summary>
    /// Brings up the "App Designer Custom UI Component Metadata" dialog for the component class <paramref name="fullFileName"/>
    /// (App Designer window plan W15): its check of the component runs in the MATLAB session, Add to Path runs there too, and a
    /// registration refreshes the designer's library.
    /// </summary>
    private string? ShowComponentMetadata(string fullFileName)
    {
        Window owner = _appDesigner is { IsVisible: true } designer ? designer : this;
        AppDesignerDialogs.ConfigureMetadata(owner, fullFileName, CheckComponentFromDesignerAsync, code => RunWorkspaceStatementAsync("MATLAB", code),
            _ => _appDesigner?.RefreshUserComponents());
        return null;
    }

    /// <summary>
    /// The designer saved an app: a tab here showing it takes the new text when it has no unsaved
    /// changes of its own, and is told otherwise.
    /// </summary>
    private void ReloadSavedApp(string path, string text)
    {
        if (_documents.FirstOrDefault(d => string.Equals(d.Model.FilePath, path, StringComparison.OrdinalIgnoreCase)) is not { } entry)
        {
            return;
        }

        if (entry.Model.IsDirty)
        {
            SetStatus($"App Designer saved {path}; this tab has unsaved changes and does not show the designer's.");
            return;
        }

        entry.Editor.ScriptText = text;
        entry.Model.SetText(text);
        entry.Model.MarkSaved();
        entry.Document.Title = entry.Model.FileName;
    }

    /// <summary>
    /// File > Export to .m File: writes the class of the active App Designer file as an .m file
    /// named for it, as MATLAB's export does, and opens what it wrote. The .mlapp and its tab are
    /// left as they are.
    /// </summary>
    private void ExportActiveAppCode()
    {
        if (ActiveDocument is not { Model.IsAppDesignerFile: true } entry)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export to .m file",
            Filter = "MATLAB class file (*.m)|*.m",
            InitialDirectory = Path.GetDirectoryName(entry.Model.FilePath),
            FileName = Path.GetFileNameWithoutExtension(entry.Model.FileName) + "_exported.m",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            AppDesignerDocument.Export(dialog.FileName, entry.Editor.ScriptText);
            SetStatus($"Exported {dialog.FileName}. {entry.Model.FileName} is unchanged.");
            OpenDocument(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not export: {ex.Message}");
            MessageBox.Show(this, $"Could not export to '{dialog.FileName}'.\n\n{ex.Message}",
                "Export failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Saves <paramref name="entry"/> to its own path, prompting for one when it has none.
    /// False means the document is still unsaved — the dialog was cancelled or the write failed —
    /// which a pending close must treat as "do not close".</summary>
    private bool TrySave(DocumentEntry entry) =>
        entry.Model.FilePath is null
            ? TrySaveAs(entry)
            : TryWriteDocument(entry, entry.Model.FilePath) is not SaveOutcome.Failed;

    /// <summary>Save As: always prompts, writes first, and only re-homes the document (path, language,
    /// tab identity) once the write has actually succeeded.</summary>
    private bool TrySaveAs(DocumentEntry entry)
    {
        // An app is saved under a new name as an app, the way App Designer's Save As does it; its
        // class alone is saved through Export, or by picking the .m type here. A MATLAB class that
        // never was an app can be saved as a new .mlapp holding the code alone (open item 58).
        bool app = entry.Model.IsAppDesignerFile || entry.Model.IsNewApp || entry.Model.IsPlainTextApp;
        var types = new List<(string Filter, string Language)>();
        if (app || entry.Model.Language == "MATLAB")
        {
            types.Add(("App Designer file (*.mlapp)|*.mlapp", "App"));
        }

        types.Add(("JGS script (*.jgs)|*.jgs", "JGS"));
        types.Add(("MATLAB script (*.m)|*.m", "MATLAB"));
        types.Add(("C# script (*.csx)|*.csx", "C#"));
        types.Add(("Python script (*.py)|*.py", "Python"));
        types.Add(("All files (*.*)|*.*", string.Empty));
        int chosen = types.FindIndex(t => t.Language == (app && !entry.Model.IsPlainTextApp ? "App" : entry.Model.Language));
        var dialog = new SaveFileDialog
        {
            Title = "Save script",
            Filter = string.Join('|', types.Select(static t => t.Filter)),
            InitialDirectory = Path.GetDirectoryName(entry.Model.FilePath)
                ?? _workspace?.RootPath ?? DefaultScriptDirectory(),

            // The tab is already named for the language it was created as ("NewScript.py"), so the
            // dialog only has to agree with it — name and filter both follow the document.
            FileName = entry.Model.FileName,
            FilterIndex = (chosen < 0 ? types.Count : chosen + 1),
        };
        if (dialog.ShowDialog(this) != true)
        {
            return false;
        }

        // Diverted means the read-only prompt sent the user round Save As again and the document is
        // already homed at the writable copy that inner call wrote. Re-homing it here would rename the
        // tab to the read-only path nothing was written to, mark it clean, and aim the next Ctrl+S at
        // the very file the user chose not to overwrite.
        switch (TryWriteDocument(entry, dialog.FileName))
        {
            case SaveOutcome.Failed:
                return false;
            case SaveOutcome.Diverted:
                return true;
            default:
                break;
        }

        entry.Model.SetFilePath(dialog.FileName);
        entry.Editor.ScriptLanguage = entry.Model.Language;
        entry.Editor.ShadeGeneratedCode = entry.Model.IsAppDesignerFile || entry.Model.IsPlainTextApp;
        entry.Document.ContentId = dialog.FileName;
        entry.Document.Title = entry.Model.FileName;
        return true;
    }

    /// <summary>
    /// The one place document text reaches disk. A read-only target is surfaced rather than swallowed:
    /// the user can strip the attribute, divert to a writable copy, or abort. Any remaining failure
    /// gets a dialog, not just a status-bar line a close prompt would race past.
    /// </summary>
    private SaveOutcome TryWriteDocument(DocumentEntry entry, string path)
    {
        // An .mlapp is a package holding the code, not the code: text written over it would
        // destroy the app. Code goes back into the package it came out of (U7b), or into a copy of
        // that package under a new name; a class that never was an app gets a new package holding
        // the code alone, and the status line says what that means (open item 58).
        bool intoApp = JGraph.Scripting.Jgs.JgsMlapp.IsMlapp(path);
        bool newPackage = intoApp && !entry.Model.IsAppDesignerFile;

        try
        {
            if (File.Exists(path))
            {
                FileAttributes attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    MessageBoxResult choice = MessageBox.Show(this,
                        $"'{Path.GetFileName(path)}' is read-only, so it cannot be saved as it stands.\n\n"
                        + "Yes removes the read-only attribute and saves.\n"
                        + "No saves a writable copy under a different name.\n"
                        + "Cancel does not save.",
                        "Read-only file", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
                    switch (choice)
                    {
                        case MessageBoxResult.Yes:
                            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                            break;
                        case MessageBoxResult.No:
                            return TrySaveAs(entry) ? SaveOutcome.Diverted : SaveOutcome.Failed;
                        default:
                            return SaveOutcome.Failed;
                    }
                }
            }

            string text = entry.Editor.ScriptText;
            JGraph.Scripting.Jgs.MlappSaveResult? saved = null;
            JGraph.Scripting.Jgs.MlappWriteResult? created = null;
            bool plainApp = entry.Model.IsPlainTextApp
                && (intoApp || !string.Equals(Path.GetFullPath(path), entry.Model.FilePath, StringComparison.OrdinalIgnoreCase));
            if (plainApp)
            {
                // A plain-text app saved under another name is saved as an app (designer plan DS7a):
                // the class renamed for its file, its details kept, and an .mlapp written whole with
                // App Designer's model, as the designer's Save As writes them.
                using var document = JGraph.Scripting.Designer.DesignDocument.FromPlainText(text, entry.Model.FilePath);
                if (!document.CanSaveAs)
                {
                    throw new InvalidDataException(document.Code is null ? document.CodeProblem! : document.SaveRefusal);
                }

                SetStatus(document.SaveAs(path));
                text = document.Text;
            }
            else if (newPackage)
            {
                (text, created) = AppDesignerDocument.SaveNew(path, text);
            }
            else if (intoApp)
            {
                (text, saved) = AppDesignerDocument.Save(entry.Model.FilePath!, path, text);
            }
            else if (entry.Model.IsAppDesignerFile && Path.GetExtension(path).Equals(".m", StringComparison.OrdinalIgnoreCase))
            {
                // The class of an app saved as a class file takes the file's name, as an export does.
                text = AppDesignerDocument.Export(path, text);
            }
            else
            {
                File.WriteAllText(path, text);
            }

            if (!string.Equals(text, entry.Editor.ScriptText, StringComparison.Ordinal))
            {
                entry.Editor.ScriptText = text; // the class was renamed for its new file
            }

            entry.Model.SetText(text);
            entry.Model.MarkSaved();
            entry.Document.Title = entry.Model.FileName;
            if (!plainApp)
            {
                // A plain-text app written as it stands gets the designer's grammar-line note (item 304).
                SetStatus(created is not null ? $"Saved {path}.{AppDesignerDocument.NewFileNote(created)}"
                    : saved is null ? AppDesignerDocument.PlainSaveStatus(path, text) : $"Saved {path}.{AppDesignerDocument.StatusNote(saved)}");
            }
            if (saved is { HasDesignCopy: true, DesignCopyInStep: true, GeneratedCodeChanged: true } && !_generatedCodeNoticeShown)
            {
                _generatedCodeNoticeShown = true;
                MessageBox.Show(this, AppDesignerDocument.GeneratedCodeNotice,
                    "App Designer file", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            return SaveOutcome.Written;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus($"Could not save: {ex.Message}");
            MessageBox.Show(this, $"Could not save '{path}'.\n\n{ex.Message}",
                "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
            return SaveOutcome.Failed;
        }
    }

    /// <summary>What a write attempt did, which the caller needs because one of the three answers —
    /// the read-only prompt's "save a writable copy" — has already re-homed the document itself.</summary>
    private enum SaveOutcome
    {
        /// <summary>Nothing was written; the document is still unsaved.</summary>
        Failed,

        /// <summary>The text reached the requested path.</summary>
        Written,

        /// <summary>The text reached a different path, and the document is already homed there.</summary>
        Diverted,
    }

    /// <summary>The per-tab close gate: once app-wide shutdown has already settled every dirty
    /// document, the teardown of individual tabs must not ask again.</summary>
    private bool CanCloseDocument(DocumentEntry entry) => _shutdownApproved || ConfirmDiscardOrSave(entry);

    /// <summary>
    /// The gate every close path runs through: true means the document may close. A clean document
    /// passes silently; a dirty one asks — Yes saves (a failed or cancelled save keeps it open),
    /// No discards the edits, Cancel keeps it open.
    /// </summary>
    private bool ConfirmDiscardOrSave(DocumentEntry entry)
    {
        if (!entry.Model.IsDirty)
        {
            return true;
        }

        // A never-saved document is not restored next session, so discarding it loses it entirely —
        // say so, rather than letting "No" sound like it only rewinds a few edits.
        string consequence = entry.Model.FilePath is null
            ? "It has never been saved, so its whole content will be lost."
            : "Its unsaved changes will be lost.";
        MessageBoxResult choice = MessageBox.Show(this,
            $"Save changes to '{entry.Model.FileName}'?\n\n"
            + $"{consequence}\n\n"
            + "Yes saves, No closes without saving, Cancel keeps it open.",
            "Unsaved changes", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        return choice switch
        {
            MessageBoxResult.Yes => TrySave(entry),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    /// <summary>One open document: its dock tab, its editor control, and its UI-free model.</summary>
    private sealed class DocumentEntry
    {
        public DocumentEntry(LayoutDocument document, ScriptEditorControl editor, ScriptDocumentModel model)
        {
            Document = document;
            Editor = editor;
            Model = model;
        }

        public LayoutDocument Document { get; private set; }

        public ScriptEditorControl Editor { get; }

        public ScriptDocumentModel Model { get; }

        /// <summary>The document text the active debug run is executing (or that the last applied live
        /// edit installed) — the reference point for detecting pending edits while paused.</summary>
        public string? DebugBaseline { get; set; }

        /// <summary>Points the entry at the <paramref name="document"/> a layout restore created,
        /// rewiring the close handlers the original tab carried.</summary>
        public void Rebind(LayoutDocument document, Func<bool> canClose, Action onClosed, out ScriptEditorControl editor)
        {
            Document = document;
            document.Title = Model.FileName;
            document.Closing += (_, e) => e.Cancel = !canClose();
            document.Closed += (_, _) => onClosed();
            editor = Editor;
        }
    }
}
