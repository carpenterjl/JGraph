using JGraph.Serialization.Settings;
using Xunit;

namespace JGraph.Tests.Serialization;

/// <summary>
/// M29.T1: the user-settings format. It round-trips every field and, most importantly, loads
/// forgivingly — a malformed, mistagged, or newer file falls back to defaults rather than failing the
/// application at startup.
/// </summary>
public class UserSettingsFormatTests
{
    [Fact]
    public void RoundTripsEveryField()
    {
        var settings = new UserSettingsDto
        {
            JgsOptionalLet = true,
            JgsIndexBase = 1,
            DefaultScriptDirectory = @"C:\work\scripts",
            DefaultFigureTheme = "Dark",
            DisabledPlugins = { "Acme.Plugins.Noisy", "Acme.Plugins.Legacy" },
            DefaultNewScriptLanguage = "MATLAB",
            AppTheme = "dark",
            LinkFigureThemeToAppTheme = true,
            BugReportReplyTo = "user@example.com",
            CCompiler = @"msvc:C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools",
        };

        UserSettingsDto? loaded = UserSettingsFormat.Deserialize(UserSettingsFormat.Serialize(settings));

        Assert.NotNull(loaded);
        Assert.True(loaded.JgsOptionalLet);
        Assert.Equal(1, loaded.JgsIndexBase);
        Assert.Equal(@"C:\work\scripts", loaded.DefaultScriptDirectory);
        Assert.Equal("Dark", loaded.DefaultFigureTheme);
        Assert.Equal(new[] { "Acme.Plugins.Noisy", "Acme.Plugins.Legacy" }, loaded.DisabledPlugins);
        Assert.Equal("MATLAB", loaded.DefaultNewScriptLanguage);
        Assert.Equal("dark", loaded.AppTheme);
        Assert.True(loaded.LinkFigureThemeToAppTheme);
        Assert.Equal("user@example.com", loaded.BugReportReplyTo);
        Assert.Equal(@"msvc:C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools", loaded.CCompiler);
    }

    [Fact]
    public void AppearanceDefaultsToLightAndAnUnlinkedFigureTheme()
    {
        // M32 added these two fields without bumping CurrentVersion — additive members take their
        // initializers, so a settings file written before M32 must still load with the app on its
        // default theme and the figure link off. Bumping instead would make new files unreadable by
        // an older build and silently reset every preference on a downgrade.
        UserSettingsDto? loaded = UserSettingsFormat.Deserialize(
            "{ \"format\": \"jgraph-settings\", \"formatVersion\": 1, \"defaultFigureTheme\": \"IEEE\" }");

        Assert.NotNull(loaded);
        Assert.Equal("IEEE", loaded.DefaultFigureTheme);
        Assert.Null(loaded.AppTheme);
        Assert.False(loaded.LinkFigureThemeToAppTheme);
    }

    [Fact]
    public void UiHtmlDevToolsAreOffUnlessTurnedOnAndRoundTrip()
    {
        // Open item 70 (ADR 0396): the Options switch for uihtml's DevTools, added the same additive
        // way. A file written before it loads with them off, as the plan's section L has it; one that
        // turned them on keeps them on.
        UserSettingsDto? old = UserSettingsFormat.Deserialize(
            "{ \"format\": \"jgraph-settings\", \"formatVersion\": 1, \"cCompiler\": \"gcc:C:\\\\x\\\\gcc.exe\" }");
        Assert.NotNull(old);
        Assert.False(old.UiHtmlDevTools);
        Assert.False(new UserSettingsDto().UiHtmlDevTools);

        string json = UserSettingsFormat.Serialize(new UserSettingsDto { UiHtmlDevTools = true });
        Assert.Contains("\"uiHtmlDevTools\": true", json, StringComparison.Ordinal);
        UserSettingsDto? loaded = UserSettingsFormat.Deserialize(json);
        Assert.NotNull(loaded);
        Assert.True(loaded.UiHtmlDevTools);
        Assert.False(UserSettingsFormat.Deserialize(UserSettingsFormat.Serialize(new UserSettingsDto()))!.UiHtmlDevTools);
    }

    [Fact]
    public void TheHostsDevToolsSwitchStartsOff()
    {
        // The switch a page reads as it opens (HiddenHtmlPageHost.DevTools forwards to it): off until
        // a host copies the Options setting in.
        Assert.False(JGraph.Scripting.UiHtmlPages.DevTools);
    }

    [Fact]
    public void AFileWithoutAReplyToLoadsNull()
    {
        // M114 added the bug-report reply-to the same additive way: a settings file written before
        // it must load with the field simply absent, not fail or invent a value.
        UserSettingsDto? loaded = UserSettingsFormat.Deserialize(
            "{ \"format\": \"jgraph-settings\", \"formatVersion\": 1 }");

        Assert.NotNull(loaded);
        Assert.Null(loaded.BugReportReplyTo);
    }

    [Fact]
    public void SerializeStampsTheTagAndVersion()
    {
        string json = UserSettingsFormat.Serialize(new UserSettingsDto());

        Assert.Contains(UserSettingsFormat.FormatTag, json, StringComparison.Ordinal);
        Assert.Contains("\"formatVersion\": 1", json, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultsAreTheShippedLanguage()
    {
        UserSettingsDto? loaded = UserSettingsFormat.Deserialize(UserSettingsFormat.Serialize(new UserSettingsDto()));

        Assert.NotNull(loaded);
        Assert.False(loaded.JgsOptionalLet);
        Assert.Equal(0, loaded.JgsIndexBase);
        Assert.Null(loaded.DefaultScriptDirectory);
        Assert.Empty(loaded.DisabledPlugins);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{ \"format\": \"something-else\", \"formatVersion\": 1 }")]
    [InlineData("{ \"format\": \"jgraph-settings\", \"formatVersion\": 999 }")]
    public void MalformedOrForeignOrNewer_LoadsAsNull(string json)
    {
        Assert.Null(UserSettingsFormat.Deserialize(json));
    }

    [Fact]
    public void AnOlderFileMissingFields_LoadsWithDefaultsForThem()
    {
        // A v1 file that only set one preference: everything else must fall back cleanly.
        UserSettingsDto? loaded = UserSettingsFormat.Deserialize(
            "{ \"format\": \"jgraph-settings\", \"formatVersion\": 1, \"jgsIndexBase\": 1 }");

        Assert.NotNull(loaded);
        Assert.Equal(1, loaded.JgsIndexBase);
        Assert.False(loaded.JgsOptionalLet);
        Assert.NotNull(loaded.DisabledPlugins); // the collection is never null
    }
}
