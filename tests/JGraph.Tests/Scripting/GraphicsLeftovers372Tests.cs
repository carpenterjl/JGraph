using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using JGraph.Tests.TestDoubles;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 372 (ADR 0409): the parts the parity fixture <c>oi372_graphics_leftovers</c> cannot
/// reach - the JGS dialect's own answers kept (a figure selected again takes its last axes, a log
/// scale leaves the minor ticks alone, <c>fieldnames</c> refuses a handle, a figure's
/// <c>CurrentAxes</c> is read-only), a visible added property in <c>set(h)</c> and
/// <c>fieldnames(h)</c>, and the MATLAB dialect's R2025b answers checked in a few lines each.
/// </summary>
[Collection("JG facade")]
public sealed class GraphicsLeftovers372Tests : IDisposable
{
    public GraphicsLeftovers372Tests() => JG.Reset();

    public void Dispose()
    {
        JG.Reset();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("let f1 = figure(); let a = subplot(2, 1, 1); let b = subplot(2, 1, 2); axes(a); let f2 = figure(); figure(f1); assert(isequal(gca(), b));")]
    [InlineData("let f = figure(); let ax = axes(); set(ax, 'XScale', 'log'); assert(strcmp(get(ax, 'XMinorTick'), 'off'));")]
    [InlineData("let f = figure(); loglog(1:10, 1:10); assert(strcmp(get(gca(), 'XMinorTick'), 'off'));")]
    [InlineData("let f = figure(); contour(peaks(5)); assert(strcmp(get(gca(), 'Layer'), 'bottom'));")]
    [InlineData("let f = figure(); let s = set(f); assert(!any(strcmp(s, 'CurrentAxes')));")]
    public void TheJgsDialectKeepsItsAnswers(string code) => Run(code, JgsDialect.Jgs);

    [Theory]
    [InlineData("let f = figure(); let ax = axes(); fieldnames(ax);", "struct")]
    [InlineData("let f = figure(); let ax = axes(); set(f, 'CurrentAxes', ax);", "read-only")]
    public void TheJgsDialectKeepsItsRefusals(string code, string words)
    {
        ScriptRunResult result = JgsRunner.Run(
            code, new ScriptContext(new RecordingScriptOutput(), (_, _) => { }), default, sourceId: "", hook: null, JgsDialect.Jgs);
        Assert.False(result.Success);
        Assert.Contains(words, result.Message);
    }

    [Theory]
    // subplot(ax) of a figure that is not current makes ax that figure's own current axes.
    [InlineData("f1 = figure; s = subplot(2, 1, 1); s2 = subplot(2, 1, 2); f2 = figure; subplot(s); assert(isequal(f1.CurrentAxes, s)); assert(isequal(gcf, f2)); figure(f1); assert(isequal(gca, s));")]
    // An axes added after the remembered one takes over.
    [InlineData("f1 = figure; a = axes(f1); b = axes(f1); f2 = figure; set(f1, 'CurrentAxes', a); c = axes(f1); assert(isequal(f1.CurrentAxes, c));")]
    // A deleted remembered axes falls back to the last one.
    [InlineData("f1 = figure; a = axes(f1); b = axes(f1); f2 = figure; set(f1, 'CurrentAxes', a); delete(a); assert(isequal(f1.CurrentAxes, b));")]
    // A scale write turns the minor ticks; the same scale again leaves them.
    [InlineData("f = figure; ax = axes; ax.YScale = 'log'; assert(strcmp(ax.YMinorTick, 'on')); ax.YMinorTick = 'off'; ax.YScale = 'log'; assert(strcmp(ax.YMinorTick, 'off')); ax.YScale = 'linear'; assert(strcmp(ax.YMinorTick, 'off'));")]
    // semilogy under hold keeps the axes linear; a replacing one turns the minor ticks on.
    [InlineData("f = figure; plot(1:3); hold on; semilogy(1:10); assert(strcmp(gca().YScale, 'linear')); hold off; semilogy(1:10); assert(strcmp(gca().YMinorTick, 'on'));")]
    // contour fits tightly and lays its grid on top; a replacing plot puts both back.
    [InlineData("f = figure; contour(peaks(5)); assert(strcmp(gca().Layer, 'top')); assert(strcmp(gca().YLimitMethod, 'tight')); plot(1:3); assert(strcmp(gca().Layer, 'bottom')); assert(strcmp(gca().XLimitMethod, 'tickaligned'));")]
    // fieldnames of a handle, a deleted one and an array.
    [InlineData("f = figure; ax = axes(f); assert(isequal(fieldnames(ax), properties(ax))); ln = plot(ax, 1:3); n = numel(fieldnames(ln)); delete(ln); assert(numel(fieldnames(ln)) == n);")]
    // NextSeriesIndex is read-only and set(ax) leaves it out; get(ax) still lists it.
    [InlineData("f = figure; ax = axes(f); assert(~isfield(set(ax), 'NextSeriesIndex')); assert(isfield(get(ax), 'NextSeriesIndex')); assert(isfield(set(f), 'CurrentAxes'));")]
    public void TheMatlabDialectTakesR2025bsAnswers(string code) => Run("set(groot, 'DefaultFigureVisible', 'off'); " + code, JgsDialect.Matlab);

    [Fact]
    public async Task AVisibleAddedPropertyIsListedBySetAndFieldnames()
    {
        // One session for both statements: a run of its own would reset the figures and handles.
        var session = new JgsReplSession(new ScriptContext(new RecordingScriptOutput(), (_, _) => { }), JgsDialect.Matlab, "MATLAB");
        try
        {
            ScriptRunResult made = await session.ExecuteAsync(
                "set(groot, 'DefaultFigureVisible', 'off'); f = figure; ln = plot(1:3);", "", default);
            Assert.True(made.Success, made.Message);
            GraphObject line = JG.CurrentAxesOrNull!.Plots[0];
            JgsHandleEntry entry = JgsHandleRegistry.EntryFor(line);
            entry.AddedProperties = new Dictionary<string, JgsValue>(StringComparer.Ordinal)
            {
                ["AD_CodeName"] = JgsValue.Str("ln"),
                ["IsRunningInAppDesigner"] = JgsValue.Bool(false),
            };

            ScriptRunResult read = await session.ExecuteAsync("""
                s = set(ln); n = fieldnames(s); fn = fieldnames(ln);
                assert(strcmp(n{end}, 'AD_CodeName')); assert(isequal(size(s.AD_CodeName), [0 0])); assert(iscell(s.AD_CodeName));
                assert(strcmp(fn{end}, 'AD_CodeName')); assert(~any(strcmp(fn, 'IsRunningInAppDesigner'))); assert(~isfield(s, 'IsRunningInAppDesigner'));
                """, "", default);
            Assert.True(read.Success, read.Message);
        }
        finally
        {
            await session.DisposeAsync();
        }
    }

    private static void Run(string code, JgsDialect dialect)
    {
        ScriptRunResult result = JgsRunner.Run(
            code, new ScriptContext(new RecordingScriptOutput(), (_, _) => { }), default, sourceId: "", hook: null, dialect);
        Assert.True(result.Success, result.Message);
    }
}
