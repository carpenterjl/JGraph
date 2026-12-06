using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using JGraph.Tests.TestDoubles;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 369 (ADR 0403): the parts the parity fixture <c>oi369_graphics_leftovers</c> cannot
/// reach - the JGS dialect's own answers kept (a fresh axes' box and grid, a hidden figure that
/// <c>figure(f)</c> leaves hidden, its own tiled layout arithmetic and refusal of <c>'none'</c>),
/// and the MATLAB dialect's R2025b answers checked in a few lines each, a layout with no tiles
/// among them.
/// </summary>
[Collection("JG facade")]
public sealed class GraphicsLeftovers369Tests : IDisposable
{
    public GraphicsLeftovers369Tests() => JG.Reset();

    public void Dispose()
    {
        JG.Reset();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("let ax = axes(); assert(strcmp(get(ax, 'Box'), 'on'));")]
    [InlineData("let f = figure('Visible', 'off'); let g = figure(); figure(f); assert(strcmp(get(f, 'Visible'), 'off'));")]
    [InlineData("let t = tiledlayout(2, 2); nexttile(t); assert(isequal(get(t, 'Position'), [0, 0, 1, 1]));")]
    public void TheJgsDialectKeepsItsAnswers(string code) => Run(code, JgsDialect.Jgs);

    [Fact]
    public void TheJgsDialectRefusesNonePadding()
    {
        ScriptRunResult result = JgsRunner.Run(
            "let t = tiledlayout(1, 1); set(t, 'Padding', 'none');", new ScriptContext(new RecordingScriptOutput(), (_, _) => { }),
            default, sourceId: "", hook: null, JgsDialect.Jgs);
        Assert.False(result.Success);
        Assert.Contains("Padding is 'loose', 'compact' or 'tight'", result.Message);
    }

    [Theory]
    // A fresh axes, and the figure that selecting it shows.
    [InlineData("f = figure; ax = axes(f); assert(strcmp(ax.Box, 'off')); assert(strcmp(ax.XGrid, 'off')); assert(strcmp(ax.YGrid, 'off'));")]
    [InlineData("f1 = figure; f2 = figure; ax = axes(f1); axes(ax); assert(isequal(gcf, f1)); assert(strcmp(f1.Visible, 'on'));")]
    [InlineData("f1 = figure; f2 = figure; figure(f1); assert(strcmp(f1.Visible, 'on'));")]
    // A one-by-one layout's tile sits where R2025b's default axes does, and so does the layout's inner box.
    [InlineData("f = figure('Position', [100 100 560 420]); t = tiledlayout(f, 1, 1); ax = nexttile(t); z = [560 420 560 420]; assert(max(abs(t.Position .* z - [72.8 46.2 434 342.3])) < 1e-9); assert(max(abs(ax.Position .* z - [72.8 46.2 434 342.3])) < 1e-9); assert(isequal(t.OuterPosition, [0 0 1 1]));")]
    // Two columns at 300 by 250: 8-point tiles, the gap 0.14 of the width.
    [InlineData("f = figure('Position', [100 100 300 250]); t = tiledlayout(f, 1, 2); a = nexttile(t); b = nexttile(t); z = [300 250 300 250]; pa = a.Position .* z; pb = b.Position .* z; assert(abs(pb(1) - pa(1) - pa(3) - 42) < 1e-9); assert(abs(a.TightInset(1) * 300 - 17.1333) < 1e-3);")]
    [InlineData("f = figure; t = tiledlayout(f, 1, 1, 'Padding', 'none'); nexttile(t); assert(strcmp(t.Padding, 'none'));")]
    // The next tile after a span takes the next free cell.
    [InlineData("f = figure('Position', [100 100 560 420]); t = tiledlayout(f, 2, 2); a1 = nexttile(t, [1 2]); a2 = nexttile(t); assert(a2.Layout.Tile == 3);")]
    // A layout with no tiles keeps its whole box as its inner box.
    [InlineData("f = figure; t = tiledlayout(f, 2, 2); assert(isequal(t.Position, [0 0 1 1]));")]
    // A lone axes' tight inset follows its font (probe p10a_ti).
    [InlineData("f = figure('Position', [100 100 560 420]); ax = axes(f); ax.FontSize = 12; ti = ax.TightInset .* [560 420 560 420]; assert(max(abs(ti - [28.8667 22.8667 4.5 8.5])) < 1e-3);")]
    public void TheMatlabDialectTakesR2025bsAnswers(string code) => Run("set(groot, 'DefaultFigureVisible', 'off'); " + code, JgsDialect.Matlab);

    private static void Run(string code, JgsDialect dialect)
    {
        ScriptRunResult result = JgsRunner.Run(
            code, new ScriptContext(new RecordingScriptOutput(), (_, _) => { }), default, sourceId: "", hook: null, dialect);
        Assert.True(result.Success, result.Message);
    }
}
