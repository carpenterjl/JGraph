using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Core.Primitives;
using JGraph.Rendering.Layout;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using JGraph.Tests.TestDoubles;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 377 (ADR 0411): what R2025b reads headless of a uifigure's containers once its view has
/// laid them out (fixture <c>oi377_grid_leftovers</c>). A panel's, a button group's, a tab group's
/// and a table's own place in a grid cell reads with its edges in whole pixels while the layout
/// inside keeps the exact cell; a tab reads what its group leaves it, rounded; a free tab group's
/// inner rectangle is measured in the box a browser draws it in; a side strip is its widest heading
/// and 29 pixels; a titled panel's content box is a band of a line, 4 pixels and its border width;
/// and a titled scrollable panel scrolls that box in whole pixels, its location read from the exact
/// viewport.
/// </summary>
[Collection("JG facade")]
public class UiGridWholePixelsTests : IAsyncLifetime
{
    private readonly RecordingScriptOutput _output = new();
    private JgsReplSession _session = null!;

    public Task InitializeAsync()
    {
        JG.Reset();
        _session = Assert.IsType<JgsReplSession>(((IScriptRepl)new MatlabScriptEngine()).CreateSession(
            new ScriptContext(_output, (_, _) => { })));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        ScriptEventQueue.Flush();
        ScriptEventQueue.Flush();
        ScriptComponentFrames.SetSink(null);
        await _session.DisposeAsync();
        JgsHandleRegistry.Clear();
        JG.Reset();
    }

    private async Task Exec(string code)
    {
        ScriptRunResult result = await _session.ExecuteAsync(code, sourceId: "", CancellationToken.None);
        Assert.True(result.Success, result.Message + _output.ErrorText);
    }

    private static FigureModel Figure() =>
        JG.TryGetFigure(Assert.Single(JG.FigureNumbers), out FigureModel figure)
            ? figure
            : throw new InvalidOperationException("no figure");

    private static IEnumerable<UiObject> Everything(IUiContainer holder)
    {
        foreach (UiObject component in holder.Components)
        {
            yield return component;
            if (component is IUiContainer inner)
            {
                foreach (UiObject deeper in Everything(inner))
                {
                    yield return deeper;
                }
            }
        }
    }

    private static T Tagged<T>(string tag)
        where T : UiObject => Everything(Figure()).OfType<T>().First(c => c.Tag == tag);

    private void AssertPrinted(string line) => Assert.True(_output.NormalLines.Contains(line), _output.NormalText);

    [Fact]
    public void WholePixelsSnapsEachEdgeAHalfUp()
    {
        // R2025b (probe pa): a 74.29-pixel column at 95.29 reads 95 and 75, at 179.57 reads 180 and 74.
        Assert.Equal(new Rect2D(95, 141, 75, 120), UiGridMath.WholePixels(new Rect2D(95 + (2.0 / 7), 141, 520.0 / 7, 120)));
        Assert.Equal(new Rect2D(180, 141, 74, 120), UiGridMath.WholePixels(new Rect2D(179 + (4.0 / 7), 141, 520.0 / 7, 120)));

        // Halves go up (probe pg): a cell from 2.5 to 152 reads 3 and 149, one from 451 to 600.5 451 and 150.
        Assert.Equal(new Rect2D(3, 4, 149, 497), UiGridMath.WholePixels(new Rect2D(2.5, 3.5, 149.5, 497)));
        Assert.Equal(new Rect2D(451, 4, 150, 497), UiGridMath.WholePixels(new Rect2D(451, 3.5, 149.5, 497)));
    }

    [Fact]
    public async Task AContainerInAGridCellReadsWholePixels_WhileItsContentLaysOutInTheExactCell()
    {
        await Exec("""
            uf = uifigure('Visible', 'off', 'Position', [100 100 600 400]);
            g = uigridlayout(uf, [1 7], 'ColumnWidth', repmat({'1x'}, 1, 7), 'RowHeight', {'1x'});
            b1 = uibutton(g);
            p = uipanel(g, 'Tag', 'p');
            b3 = uibutton(g);
            t = uitable(g);
            pt = uipanel(g, 'Title', 'T');
            inner = uigridlayout(p, [1 1], 'Padding', [0 0 0 0]);
            fprintf('panel %s %s %s\n', mat2str(p.Position), mat2str(p.InnerPosition), mat2str(p.OuterPosition));
            fprintf('button %.4f %.4f\n', b3.Position(1), b3.Position(3));
            fprintf('table %s\n', mat2str(t.Position));
            fprintf('titled %s %s\n', mat2str(pt.Position), mat2str(pt.InnerPosition));
            fprintf('inside %.4f\n', inner.Position(3));
            fprintf('pixels %s\n', mat2str(getpixelposition(p)));
            """);
        AssertPrinted("panel [95 11 75 380] [96 12 73 378] [95 11 75 380]");
        AssertPrinted("button 179.5714 74.2857");
        AssertPrinted("table [264 11 74 380]");

        // A titled panel's inner rectangle in a grid counts from its content box: 380 less 21.77, whole.
        AssertPrinted("titled [348 11 74 380] [349 12 72 358]");

        // The grid inside the panel has the exact cell less the border.
        AssertPrinted("inside 72.2857");
        AssertPrinted("pixels [95 11 75 380]");
        Assert.Equal(95 + (2.0 / 7), Tagged<UiPanelModel>("p").PixelPosition().X, 9);
    }

    [Fact]
    public async Task ATabReadsWhatItsGroupLeavesIt_AndAFreeGroupIsMeasuredInTheBoxItIsDrawnIn()
    {
        await Exec("""
            uf = uifigure('Visible', 'off', 'Position', [100 100 600 500]);
            tg = uitabgroup(uf, 'Position', [10.4 10.4 233.4 141.4]); t = uitab(tg);
            fprintf('free %s %s\n', mat2str(tg.InnerPosition), mat2str(t.Position));
            g = uigridlayout(uf, [4 7], 'ColumnWidth', repmat({'1x'}, 1, 7), 'RowHeight', repmat({'1x'}, 1, 4));
            c = uitabgroup(g); c.Layout.Row = 1; c.Layout.Column = 2; ct = uitab(c);
            fprintf('cell %s %s %s\n', mat2str(c.Position), mat2str(c.InnerPosition), mat2str(ct.Position));
            """);

        // Drawn at [10 11 233 141] in the 500-pixel figure (probe pj).
        AssertPrinted("free [11 12 231 116] [1 1 231 116]");

        // A cell of 74.29 by 112.5 at 95.29 and 378.5: the group and its inside by their edges, the
        // tab by its exact size of 72.29 by 87.5.
        AssertPrinted("cell [95 379 75 112] [96 380 73 87] [1 1 72 88]");
    }

    [Fact]
    public async Task ASideStripIsItsWidestHeadingAnd29Pixels()
    {
        await Exec("""
            uf = uifigure('Visible', 'off', 'Position', [100 100 600 500]);
            a = uitabgroup(uf, 'Tag', 'a'); uitab(a, 'Title', 'A');
            b = uitabgroup(uf, 'Tag', 'b'); uitab(b, 'Title', 'A'); uitab(b, 'Title', 'Second tab');
            c = uitabgroup(uf, 'Tag', 'c'); uitab(c, 'Title', 'Second');
            d = uitabgroup(uf, 'Tag', 'd'); uitab(d, 'Title', 'A much longer heading here');
            """);
        Assert.Equal(66, Tagged<UiTabGroupModel>("a").SideStripWidth());
        Assert.Equal(90, Tagged<UiTabGroupModel>("b").SideStripWidth());
        Assert.Equal(70, Tagged<UiTabGroupModel>("c").SideStripWidth());
        Assert.Equal(101, Tagged<UiTabGroupModel>("d").SideStripWidth());
    }

    [Fact]
    public async Task ATitledPanelsContentBoxIsABandOfALine4PixelsAndItsBorderWidth()
    {
        await Exec("""
            uf = uifigure('Visible', 'off', 'Position', [100 100 600 500]);
            uipanel(uf, 'Tag', 'line1', 'Position', [10 10 200 100], 'Title', 'P');
            uipanel(uf, 'Tag', 'line3', 'Position', [10 10 200 100], 'Title', 'P', 'BorderWidth', 3);
            uipanel(uf, 'Tag', 'none1', 'Position', [10 10 200 100], 'Title', 'P', 'BorderType', 'none');
            uipanel(uf, 'Tag', 'none3', 'Position', [10 10 200 100], 'Title', 'P', 'BorderType', 'none', 'BorderWidth', 3);
            uipanel(uf, 'Tag', 'bottom', 'Position', [10 10 200 100], 'Title', 'P', 'BorderWidth', 3, 'TitlePosition', 'leftbottom');
            """);
        Assert.Equal(new Size2D(198, 78.234375), Tagged<UiPanelModel>("line1").GridArea());
        Assert.Equal(new Size2D(194, 72.234375), Tagged<UiPanelModel>("line3").GridArea());
        Assert.Equal(new Size2D(200, 80.234375), Tagged<UiPanelModel>("none1").GridArea());
        Assert.Equal(new Size2D(200, 78.234375), Tagged<UiPanelModel>("none3").GridArea());
        Thickness bottom = Tagged<UiPanelModel>("bottom").GridInsets();
        Assert.Equal(3, bottom.Top);
        Assert.Equal(24.765625, bottom.Bottom, 9);
    }

    [Fact]
    public async Task ATitledScrollablePanelScrollsWholePixelsOfItsContentBox()
    {
        // probe_47's panel: 61.23 pixels of 169 shown at once, both bars.
        await Exec("""
            uf = uifigure('Visible', 'off', 'Position', [100 100 400 300]);
            p = uipanel(uf, 'Tag', 'p', 'Position', [10 10 200 100], 'Scrollable', 'on', 'Title', 'P');
            uilabel(p, 'Position', [10 -50 100 20]); uilabel(p, 'Position', [300 10 100 20]); uilabel(p, 'Position', [10 150 100 20]);
            fprintf('start %s\n', mat2str(p.ScrollableViewportLocation));
            scroll(p, 'bottom'); fprintf('bottom %s\n', mat2str(p.ScrollableViewportLocation));
            scroll(p, 'right'); fprintf('right %s\n', mat2str(p.ScrollableViewportLocation));
            scroll(p, 50, 50); fprintf('pair %s\n', mat2str(p.ScrollableViewportLocation));
            scroll(p, 50.7, 50.3); fprintf('frac %s\n', mat2str(p.ScrollableViewportLocation));
            scroll(p, 1, -20); fprintf('under %s\n', mat2str(p.ScrollableViewportLocation));
            """);
        AssertPrinted("start [1 108.765625]");
        AssertPrinted("bottom [1 0.765625]");
        AssertPrinted("right [219 0.765625]");
        AssertPrinted("pair [50 50.765625]");
        AssertPrinted("frac [50 50.765625]");
        AssertPrinted("under [1 0.765625]");
        UiPanelModel panel = Tagged<UiPanelModel>("p");
        UiScrollMeasure measure = UiScrolling.MeasureContainer(panel);
        Assert.Equal(61.234375, measure.Viewport.Height, 9);
        Assert.Equal(108, UiScrolling.WholeMaxY(measure));

        // The window scrolls the same box.
        UiLayoutResult layout = UiLayout.Compute(UiFrame.Take(Figure()), new Size2D(400, 300));
        UiPanelPlacement placed = Assert.Single(layout.Panels);
        Assert.Equal(61.234375, placed.Viewport!.Value.Height, 9);
    }

    [Fact]
    public async Task AnUntitledPanelCutsAnAskedPlaceDownToAWholePixel()
    {
        await Exec("""
            uf = uifigure('Visible', 'off', 'Position', [100 100 400 300]);
            p = uipanel(uf, 'Position', [10 10 200 100], 'Scrollable', 'on');
            uilabel(p, 'Position', [300 10 100 20]); uilabel(p, 'Position', [10 150 100 20]);
            scroll(p, 50.3, 50.7); fprintf('frac %s\n', mat2str(p.ScrollableViewportLocation));
            """);
        AssertPrinted("frac [50 51]");
    }
}
