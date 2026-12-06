namespace JGraph.Serialization.Settings;

/// <summary>
/// The user's persisted preferences, shared by both hosts. A plain DTO — the live settings type in the
/// application stays free of serialization concerns. Every field is optional so an older or hand-edited
/// file loads without complaint, falling back to the shipped default for anything it omits.
/// </summary>
public sealed class UserSettingsDto
{
    /// <summary>The format tag (see <see cref="UserSettingsFormat.FormatTag"/>).</summary>
    public string Format { get; set; } = string.Empty;

    /// <summary>The schema version (see <see cref="UserSettingsFormat.CurrentVersion"/>).</summary>
    public int FormatVersion { get; set; }

    /// <summary>Whether a first assignment in JGS may omit <c>let</c>. Default false (the safety net stays).</summary>
    public bool JgsOptionalLet { get; set; }

    /// <summary>The index of the first element in JGS: 0 (the default, ADR 0028) or 1.</summary>
    public int JgsIndexBase { get; set; }

    /// <summary>The folder new open/save dialogs start in when no workspace is open, or null for the shell default.</summary>
    public string? DefaultScriptDirectory { get; set; }

    /// <summary>The figure theme applied to new figure windows by name, or null for the first registered theme.</summary>
    public string? DefaultFigureTheme { get; set; }

    /// <summary>The full type names of discovered plugins the user has turned off; empty means load everything.</summary>
    public List<string> DisabledPlugins { get; set; } = [];

    /// <summary>The language a blank New Script starts in ("JGS", "MATLAB", …), or null for JGS.</summary>
    public string? DefaultNewScriptLanguage { get; set; }

    /// <summary>
    /// The application chrome theme by id ("light", "dark"), or null for the shipped default.
    /// This is the IDE's own colours — quite separate from <see cref="DefaultFigureTheme"/>, which is
    /// plot ink and ends up inside saved <c>.graph</c> files.
    /// </summary>
    public string? AppTheme { get; set; }

    /// <summary>
    /// Whether a new figure should start on the figure theme matching the application theme. Default
    /// false: silently darkening an exported plot because the IDE is dark would be a real surprise.
    /// </summary>
    public bool LinkFigureThemeToAppTheme { get; set; }

    /// <summary>The reply-to email the user last typed into the bug-report dialog, or null.</summary>
    public string? BugReportReplyTo { get; set; }

    /// <summary>
    /// The C compiler <c>loadlibrary</c> preprocesses headers with, by the id discovery gives it
    /// (<c>msvc:&lt;folder&gt;</c>, <c>mingw:&lt;folder&gt;</c>, <c>cl:&lt;file&gt;</c>, <c>gcc:&lt;file&gt;</c>),
    /// or null for automatic: the MinGW variable, then MSVC, then <c>PATH</c> (ADR 0181).
    /// </summary>
    public string? CCompiler { get; set; }

    /// <summary>
    /// App Designer's settings by R2025b's names (<c>matlab.appdesigner.designview.ShowGrid</c>), as
    /// text; null or a missing name means the factory value (App Designer window plan, WO7).
    /// </summary>
    public Dictionary<string, string>? AppDesigner { get; set; }

    /// <summary>The App Designer window's last place, "left,top,width,height[,max]" in device-independent pixels, or null.</summary>
    public string? AppDesignerPlacement { get; set; }

    /// <summary>
    /// Whether a <c>uihtml</c> page opens with WebView2's DevTools and default context menu (open
    /// item 70, ADR 0396). Default false, as the app-building plan's section L has it: a page is
    /// the app's, and the browser's tools are the user's to ask for in Options.
    /// </summary>
    public bool UiHtmlDevTools { get; set; }
}
