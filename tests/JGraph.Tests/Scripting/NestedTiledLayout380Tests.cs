using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Core.Primitives;
using JGraph.Rendering;
using JGraph.Rendering.Skia;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using JGraph.Tests.TestDoubles;
using SkiaSharp;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 380 (ADR 0416): a tiled layout nested in a tiled layout's tile. The parity fixture
/// <c>oi380_nested_layouts</c> pins what a script reads; these check what it cannot reach: that the
/// figure draws the nested layout's tiles and text where those reads say (headless, through
/// <see cref="FigureRenderer"/> and a recording context), the model's nest, deletion with a new
/// outer layout, and the JGS dialect's own nesting by the model's arithmetic.
/// </summary>
[Collection("JG facade")]
public sealed class NestedTiledLayout380Tests : IDisposable
{
    public NestedTiledLayout380Tests() => JG.Reset();

    public void Dispose()
    {
        JG.Reset();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void AMatlabNestedLayoutsTilesAreDrawnInTheBoxesTheyRead()
    {
        Run("""
            f = figure('Visible', 'off', 'Position', [100 100 560 420]);
            t = tiledlayout(f, 2, 2);
            t2 = tiledlayout(t, 1, 2);
            a = nexttile(t2); b = nexttile(t2);
            c = nexttile(t);
            """, JgsDialect.Matlab);

        FigureModel figure = JG.CurrentFigure;
        TiledLayoutModel root = Assert.IsType<TiledLayoutModel>(figure.TiledLayout);
        TiledLayoutModel nested = Assert.Single(root.Nested);
        Assert.Same(root, nested.Outer);
        Assert.Equal(2, nested.Tiles.Count);

        FigureRenderResult drawn = DrawnWithSkia(figure);

        // R2025b's plot boxes (fixture rows nl_axes, nl_axes2, nl_outer_next), Y counted down here, as
        // the renderer is handed them: each tile's cell and the share of it the plot box keeps.
        AssertBox(new Rect2D(72.8, 31.5, 69.3, 141.75), ReadBox(nested.Tiles[0]));
        AssertBox(new Rect2D(181.3, 31.5, 69.3, 141.75), ReadBox(nested.Tiles[1]));
        AssertBox(new Rect2D(329, 31.5, 177.8, 141.75), ReadBox(root.Tiles[0]));

        // Each is drawn in its own box, as a tile of the outer layout is: inside it, never in the
        // outer tile's whole cell. (The drawn box is a little smaller than the box read, for nested and
        // outer tiles alike, because JGraph's labels are measured at its 1.1 font base: ADR 0231's.)
        foreach (AxesModel tile in root.AllTiles)
        {
            AssertInside(ReadBox(tile), PlotAreaOf(drawn, tile));
        }

        Assert.True(PlotAreaOf(drawn, nested.Tiles[0]).Right < PlotAreaOf(drawn, nested.Tiles[1]).Left);

        // The nested layout's box is its OuterPosition, R2025b's [36.4 221.95 240.8 183.2167].
        AssertBox(new Rect2D(36.4 / 560, (420 - 221.95 - 183.2167) / 420, 240.8 / 560, 183.2167 / 420), nested.Bounds, 1e-4);
    }

    [Fact]
    public void AMatlabNestedLayoutsTextIsDrawnInItsBands()
    {
        Run("""
            f = figure('Visible', 'off', 'Position', [100 100 560 420]);
            t = tiledlayout(f, 2, 2);
            t2 = tiledlayout(t, 1, 2);
            a = nexttile(t2); b = nexttile(t2);
            title(t2, 'Inner'); xlabel(t2, 'Ex'); ylabel(t2, 'Why');
            """, JgsDialect.Matlab);

        FigureModel figure = JG.CurrentFigure;
        TiledLayoutModel nested = Assert.Single(figure.TiledLayout!.Nested);
        Rect2D tiles = ReadBox(nested.Tiles[0]);
        Rect2D right = ReadBox(nested.Tiles[1]);

        // Where the text is anchored does not depend on how wide a glyph is measured.
        var context = new RecordingRenderContext(new Size2D(560, 420));
        new FigureRenderer().Render(figure, context);

        Point2D title = TextAt(context, "Inner");
        Point2D x = TextAt(context, "Ex");
        Point2D y = TextAt(context, "Why");

        // Each piece once, centred across the nested layout's tiles, outside its tiles' own room.
        Assert.Equal((tiles.Left + right.Right) / 2, title.X, 3);
        Assert.InRange(title.Y, 0, tiles.Top);
        Assert.Equal((tiles.Left + right.Right) / 2, x.X, 3);
        Assert.InRange(x.Y, tiles.Bottom, 420 / 2.0);
        Assert.InRange(y.X, 0, tiles.Left);
        Assert.Equal((tiles.Top + tiles.Bottom) / 2, y.Y, 3);

        // And inside the nested layout's own box, which R2025b grows to hold them.
        Rect2D box = Scale(nested.Bounds);
        Assert.InRange(title.Y, box.Top, box.Bottom);
        Assert.InRange(y.X, box.Left, box.Right);
    }

    [Fact]
    public void AMatlabNestThreeDeepDrawsEachLevelInItsParentsTile()
    {
        Run("""
            f = figure('Visible', 'off', 'Position', [100 100 560 420]);
            t = tiledlayout(f, 2, 2);
            t2 = tiledlayout(t, 1, 2);
            t3 = tiledlayout(t2, 1, 2);
            t3.Layout.Tile = 2;
            a = nexttile(t2, 1); b = nexttile(t3); c = nexttile(t3);
            """, JgsDialect.Matlab);

        TiledLayoutModel root = JG.CurrentFigure.TiledLayout!;
        TiledLayoutModel second = Assert.Single(root.Nested);
        TiledLayoutModel third = Assert.Single(second.Nested);
        Assert.Same(root, third.Root);
        Assert.Equal(3, root.AllTiles.Count());

        FigureRenderResult drawn = DrawnWithSkia(JG.CurrentFigure);

        // fixture row nf_three: t2's tile 2 is [181.3 246.75 69.3 141.75]; t3's two tiles share it.
        Rect2D b = ReadBox(third.Tiles[0]);
        Rect2D c = ReadBox(third.Tiles[1]);
        Assert.Equal(181.3, b.Left, 1);
        Assert.Equal(181.3 + 69.3, c.Right, 1);
        Assert.True(b.Right < c.Left);
        foreach (AxesModel tile in root.AllTiles)
        {
            AssertInside(ReadBox(tile), PlotAreaOf(drawn, tile));
        }
    }

    [Fact]
    public void ANewOuterLayoutTakesTheNestedTilesWithIt()
    {
        Run("""
            f = figure('Visible', 'off', 'Position', [100 100 560 420]);
            t = tiledlayout(f, 2, 2);
            t2 = tiledlayout(t, 1, 2);
            a = nexttile(t2); b = nexttile(t2);
            t9 = tiledlayout(f, 1, 1);
            assert(~isvalid(a)); assert(~isvalid(t2));
            """, JgsDialect.Matlab);

        Assert.Empty(JG.CurrentFigure.Axes);
        Assert.Empty(JG.CurrentFigure.TiledLayout!.Nested);
    }

    [Fact]
    public void TheJgsDialectNestsByTheModelsArithmetic()
    {
        Run("""
            let f = figure();
            let t = tiledlayout(2, 2);
            let t2 = tiledlayout(t, 1, 2);
            let a = nexttile(t2);
            let b = nexttile(t2);
            let c = nexttile(t);
            assert(isequal(get(t2, 'Parent'), t));
            nexttile(t, 1);
            """, JgsDialect.Jgs);

        TiledLayoutModel root = JG.CurrentFigure.TiledLayout!;
        TiledLayoutModel nested = Assert.Single(root.Nested); // nexttile(t, 1) leaves it in the JGS dialect
        Assert.Null(nested.TextBoxes);
        Rect2D cell = root.BoundsFor(1, 1, 1);
        Assert.Equal(cell, nested.Bounds);
        foreach (AxesModel tile in nested.Tiles)
        {
            Rect2D placed = tile.NormalizedBounds;
            Assert.True(placed.Left >= cell.Left - 1e-12 && placed.Right <= cell.Right + 1e-12, $"{placed} is outside {cell}");
            Assert.True(placed.Top >= cell.Top - 1e-12 && placed.Bottom <= cell.Bottom + 1e-12, $"{placed} is outside {cell}");
        }
    }

    [Fact]
    public void ANestedLayoutsOuterPositionCannotBeWritten()
    {
        ScriptRunResult result = JgsRunner.Run(
            """
            set(groot, 'DefaultFigureVisible', 'off');
            f = figure; t = tiledlayout(f, 2, 2); t2 = tiledlayout(t, 1, 2);
            t2.OuterPosition = [0 0 0.5 0.5];
            """,
            new ScriptContext(new RecordingScriptOutput(), (_, _) => { }), default, sourceId: "", hook: null, JgsDialect.Matlab);
        Assert.False(result.Success);
        Assert.Contains("Layout.Tile", result.Message);
    }

    /// <summary>The figure drawn headless with real text measurement, as a window or an export draws it.</summary>
    private static FigureRenderResult DrawnWithSkia(FigureModel figure)
    {
        using var surface = SKSurface.Create(new SKImageInfo(560, 420));
        using var context = new SkiaRenderContext(surface.Canvas, new Size2D(560, 420));
        return new FigureRenderer().Render(figure, context);
    }

    private static Rect2D PlotAreaOf(FigureRenderResult drawn, AxesModel axes) =>
        drawn.Axes.Single(info => ReferenceEquals(info.Axes, axes)).PlotArea;

    /// <summary>The plot box an arranged tile hands the renderer: its cell less the share its margins keep.</summary>
    private static Rect2D ReadBox(AxesModel axes)
    {
        Rect2D cell = Scale(axes.NormalizedBounds);
        Thickness keep = Assert.IsType<Thickness>(axes.PlotBoxMargins);
        return new Rect2D(
            cell.X + (keep.Left * cell.Width), cell.Y + (keep.Top * cell.Height),
            cell.Width * (1 - keep.Left - keep.Right), cell.Height * (1 - keep.Top - keep.Bottom));
    }

    private static void AssertInside(Rect2D box, Rect2D drawn, double tolerance = 0.5)
    {
        Assert.True(
            drawn.Left >= box.Left - tolerance && drawn.Top >= box.Top - tolerance
            && drawn.Right <= box.Right + tolerance && drawn.Bottom <= box.Bottom + tolerance && drawn.Width > 0,
            $"drawn {drawn} outside {box}");
    }

    private static Point2D TextAt(RecordingRenderContext context, string text)
    {
        int at = context.Texts.IndexOf(text);
        Assert.True(at >= 0, $"'{text}' was not drawn.");
        Assert.Equal(1, context.Texts.Count(t => t == text));
        return context.TextPositions[at];
    }

    private static Rect2D Scale(Rect2D fraction) =>
        new(fraction.X * 560, fraction.Y * 420, fraction.Width * 560, fraction.Height * 420);

    private static void AssertBox(Rect2D expected, Rect2D actual, double tolerance = 0.5)
    {
        Assert.True(
            Math.Abs(expected.X - actual.X) <= tolerance && Math.Abs(expected.Y - actual.Y) <= tolerance
            && Math.Abs(expected.Width - actual.Width) <= tolerance && Math.Abs(expected.Height - actual.Height) <= tolerance,
            $"expected {expected}, drawn {actual}");
    }

    private static void Run(string code, JgsDialect dialect)
    {
        ScriptRunResult result = JgsRunner.Run(
            code, new ScriptContext(new RecordingScriptOutput(), (_, _) => { }), default, sourceId: "", hook: null, dialect);
        Assert.True(result.Success, result.Message);
    }
}
