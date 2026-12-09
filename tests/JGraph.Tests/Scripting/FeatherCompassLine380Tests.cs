using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Objects;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open items 380 and 385 (ADR 0419): a MATLAB-dialect line is R2025b's primitive line with its seat
/// rules and 'none', compass draws through polar.m into Cartesian axes, feather takes one real
/// argument, and ind2rgb reads a char plane. The boxed lane (JGRAPH_JGS_PACKED=0) runs the class
/// as it is.
/// </summary>
[Collection("JG facade")]
public class FeatherCompassLine380Tests : IDisposable
{
    private readonly RecordingScriptOutput _output = new();

    public FeatherCompassLine380Tests() => JG.Reset();

    public void Dispose() => JG.Reset();

    private async Task<IReadOnlyList<string>> Run(string code)
    {
        int before = _output.NormalLines.Count;
        IScriptSession session = Assert.IsAssignableFrom<IScriptRepl>(new MatlabScriptEngine())
            .CreateSession(new ScriptContext(_output, (_, _) => { }));
        await using (session)
        {
            ScriptRunResult result = await session.ExecuteAsync(code, sourceId: "", CancellationToken.None);
            Assert.True(result.Success, result.Message + _output.ErrorText);
        }

        return [.. _output.NormalLines.Skip(before)];
    }

    [Fact]
    public async Task LineIsAPrimitiveLineWithoutTheChartLinesNames()
    {
        IReadOnlyList<string> lines = await Run("""
            figure('Visible', 'off');
            l = line();
            disp(isa(l, 'matlab.graphics.primitive.Line'));
            disp(isa(l, 'matlab.graphics.chart.primitive.Line'));
            disp(numel(fieldnames(l)));
            disp(isprop(l, 'XDataMode'));
            disp(isprop(l, 'SourceTable'));
            disp(l.SeriesIndex);
            disp(l.ColorMode);
            p = plot(1:3);
            disp(isa(p, 'matlab.graphics.chart.primitive.Line'));
            """);

        Assert.Equal(["true", "false", "39", "true", "false", "none", "auto", "true"], lines); // XDataMode is a hidden name there
    }

    [Fact]
    public async Task ADataLineTakesASeatAndLeavesNextPlotAlone()
    {
        IReadOnlyList<string> lines = await Run("""
            figure('Visible', 'off');
            plot(1:3);
            a = line([1 2], [3 4]);
            b = line([1 2], [3 5], 'SeriesIndex', 'none');
            m = line([1 2; 3 4], [5 6; 7 8]);
            ax = gca;
            disp(a.SeriesIndex);
            disp(b.SeriesIndex);
            disp(size(m));
            disp(ax.NextPlot);
            disp(numel(ax.Children));
            disp(size(line([], [])));
            """);

        Assert.Equal(["2", "none", "[2, 1]", "replace", "5", "[0, 1]"], lines);
    }

    [Fact]
    public async Task SeriesIndexNoneKeepsAWrittenColourAndANumberBringsTheSeatBack()
    {
        IReadOnlyList<string> lines = await Run("""
            figure('Visible', 'off');
            l = line(1:3, [2 2 2]);
            l.Color = [1 0 0];
            l.SeriesIndex = 'none';
            disp(l.Color);
            disp(l.ColorMode);
            k = line(1:3, [1 1 1]);
            k.SeriesIndex = 'none';
            disp(k.ColorMode);
            k.SeriesIndex = 1;
            disp(k.SeriesIndex);
            try
                k.SeriesIndex = 'some';
            catch e
                disp(e.identifier);
            end
            """);

        Assert.Equal(["[1, 0, 0]", "manual", "auto", "1", "MATLAB:datatypes:InvalidSeriesIndex"], lines);
    }

    [Fact]
    public async Task CompassIsPolarDotMOnPlainAxesAndFeatherTakesOneRealArgument()
    {
        IReadOnlyList<string> lines = await Run("""
            figure('Visible', 'off');
            c = compass(1:3);
            ax = gca;
            disp(isa(ax, 'matlab.graphics.axis.Axes'));
            disp(strcmp(ax.Visible, 'off'));
            disp(numel(allchild(ax)));
            disp(ax.NextPlot);
            figure('Visible', 'off');
            h = feather(1:3);
            disp(size(h));
            disp(get(h(4), 'XData'));
            """);

        Assert.Equal(["true", "true", "28", "replace", "[4, 1]", "[1, 3]"], lines);
        Assert.False(JG.Gca().IsPolar);
    }

    [Fact]
    public async Task Ind2rgbReadsACharPlaneAsItsCodesPlusOne()
    {
        IReadOnlyList<string> lines = await Run("""
            rgb = ind2rgb(char([0 1 2]), [1 0 0; 0 1 0; 0 0 1]);
            disp(size(rgb));
            disp(reshape(rgb, 3, 3));
            disp(size(ind2rgb('', gray(3))));
            disp(reshape(ind2rgb(char(5), gray(3)), 1, 3));
            """);

        Assert.Equal(
            ["[1, 3, 3]", "[1, 0, 0; 0, 1, 0; 0, 0, 1]", "[0, 0, 3]", "[1, 1, 1]"],
            lines);
    }

    [Fact]
    public async Task JgsKeepsItsOwnCompassAndChartLine()
    {
        int before = _output.NormalLines.Count;
        IScriptSession session = Assert.IsAssignableFrom<IScriptRepl>(new JgsScriptEngine())
            .CreateSession(new ScriptContext(_output, (_, _) => { }));
        await using (session)
        {
            ScriptRunResult result = await session.ExecuteAsync("""
                figure;
                let h = compass([1, 2], [1, -1]);
                let l = line([1, 2], [3, 4]);
                disp(numel(h));
                """, sourceId: "", CancellationToken.None);
            Assert.True(result.Success, result.Message + _output.ErrorText);
        }

        Assert.Equal(["1"], _output.NormalLines.Skip(before));
        Assert.Single(JG.Gca().Plots.OfType<QuiverPlot>());
        Assert.DoesNotContain(JG.Gca().Plots, static p => JgsBuiltins.IsPrimitiveLine380(p));
    }
}
