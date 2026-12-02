using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Core.Primitives;
using JGraph.Maths.Ticks;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using JGraph.Tests.TestDoubles;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open items 354 and 360 (ADR 0395): the parts the parity fixture <c>oi354_graphics_leftovers</c>
/// cannot reach - the JGS dialect's own answers kept (a replacing plot keeps the axes' colour and font,
/// plot3 turns the view and the grid on), the root's <c>CurrentFigure</c> written from the JGS dialect,
/// a span of a few ulps that hung the tick generator, and the tick rule's tiny-span regime itself.
/// </summary>
[Collection("JG facade")]
public sealed class GraphicsLeftovers354Tests : IDisposable
{
    public GraphicsLeftovers354Tests() => JG.Reset();

    public void Dispose()
    {
        JG.Reset();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("let ax = axes(); set(ax, 'Color', [1, 0, 0]); set(ax, 'FontSize', 20); plot(ax, 1:3); assert(isequal(get(ax, 'Color'), [1, 0, 0])); assert(get(ax, 'FontSize') == 20);")]
    [InlineData("let ax = axes(); plot3(ax, 1:3, 1:3, 1:3); assert(strcmp(get(ax, 'XGrid'), 'on'));")]
    [InlineData("let f1 = figure(); let f2 = figure(); set(groot, 'CurrentFigure', f1); assert(isequal(gcf, f1)); set(0, 'CurrentFigure', f2); assert(isequal(gcf, f2));")]
    public void TheJgsDialectKeepsItsAnswers(string code) => Run(code, JgsDialect.Jgs);

    [Theory]
    [InlineData("f1 = figure; f2 = figure; set(groot, 'CurrentFigure', f1); assert(isequal(gcf, f1)); assert(strcmp(f1.Visible, 'off'));")]
    [InlineData("f1 = figure; set(groot, 'CurrentFigure', []); assert(isempty(get(groot, 'CurrentFigure'))); f = gcf; assert(~isequal(f, f1));")]
    [InlineData("f = figure; ax = axes(f); try, set(groot, 'CurrentFigure', ax); assert(false); catch e, assert(strcmp(e.identifier, 'MATLAB:root:InvalidCurrentFigureHandle')); end")]
    [InlineData("ax = axes; ax.Color = [1 0 0]; ax.XLim = [0 10]; plot(ax, 1:3); assert(isequal(ax.Color, [1 1 1])); assert(strcmp(ax.XLimMode, 'auto'));")]
    [InlineData("ax = axes; ax.Color = [1 0 0]; cla(ax, 'reset'); assert(isequal(ax.Color, [1 1 1]));")]
    [InlineData("ax = axes; ax.Color = [1 0 0]; hold(ax, 'on'); plot(ax, 1:3); assert(isequal(ax.Color, [1 0 0]));")]
    [InlineData("ax = axes; hold(ax, 'on'); h = plot3(ax, 1:3, 1:3, 1:3); assert(isequal(ax.View, [0 90])); assert(isequal(h.Color, ax.ColorOrder(1, :))); assert(strcmp(h.ZDataMode, 'manual'));")]
    [InlineData("ax = axes; try, histogram(ax, [1 2 2 3], 'DisplayStyle', 'stairs', 'FaceColor', 'r'); assert(false); catch e, assert(strcmp(e.identifier, 'MATLAB:histogram:InvalidStairsFaceColor')); end; assert(numel(ax.Children) == 1);")]
    public void TheMatlabDialectTakesR2025bsAnswers(string code) => Run("set(groot, 'DefaultFigureVisible', 'off'); " + code, JgsDialect.Matlab);

    [Fact]
    public void ASpanOfAFewUlpsEndsItsMinorTicks()
    {
        // 5 to 5 + 1e-14: the minor step is under an ulp of 5, and adding it never moved the tick.
        TickSet ticks = LinearTickGenerator.Instance.Generate(new DataRange(5, 5 + 1e-14), TickBudget.ForRuler(434, 11, false, 6));
        Assert.NotEmpty(ticks.MajorTicks);
    }

    [Theory]
    [InlineData(5, 100)]
    [InlineData(1000, 4)]
    [InlineData(-5, 10)]
    public void ASpanTooSmallForItsSizeIsWidened(double centre, int ulps)
    {
        double eps = Math.BitIncrement(Math.Abs(centre)) - Math.Abs(centre);
        DataRange widened = TickRule.WidenTinySpan(new DataRange(centre, centre + (ulps * eps)));
        Assert.Equal(1000 * 2.220446049250313e-16 * Math.Abs(centre), widened.Length, 4 * eps);
        Assert.True(widened.Min < centre && widened.Max > centre);
    }

    [Fact]
    public void ASpanNearZeroIsLeftAlone()
    {
        var data = new DataRange(0, 1e-15);
        Assert.Equal(data, TickRule.WidenTinySpan(data));
    }

    private static void Run(string code, JgsDialect dialect)
    {
        ScriptRunResult result = JgsRunner.Run(
            code, new ScriptContext(new RecordingScriptOutput(), (_, _) => { }), default, sourceId: "", hook: null, dialect);
        Assert.True(result.Success, result.Message);
    }
}
