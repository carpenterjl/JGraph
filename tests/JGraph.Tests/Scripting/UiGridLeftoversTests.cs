using JGraph.Core.Model;
using JGraph.Core.Primitives;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 367 (ADR 0398): what ADR 0393 left of R2025b's grid code, each case measured in R2025b
/// headless (fixture <c>oi367_grid_leftovers</c>): a nested grid asks for its fit size from what its
/// children ask for in the cells it really gives them, a scrollable tab's minimum-size test has its
/// group's 2 pixels of grace, a button's picture icon stands in as its text's height, and a line of
/// text is 1.231 times its font size cut down to a 64th.
/// </summary>
public class UiGridLeftoversTests
{
    private const string Words = "The quick brown fox jumps over the lazy dog again and again until it tires";

    private static readonly double[] Ten = [10, 10, 10, 10];

    private static readonly UiGridItem Button = new(new UiGridCell(1, 1), new Size2D(45, 23));

    /// <summary>
    /// An outer grid of <paramref name="side"/> pixels square with a <c>'fit'</c> row holding a grid
    /// whose one <c>'1x'</c> column holds a wrapped label, and a button in a <c>'1x'</c> row under it.
    /// </summary>
    private static UiGridArrangement NestedLabel(double side, out Size2D seed)
    {
        var label = new UiLabelModel { Text = UiText.Of(Words), WordWrap = true };
        UiGridItem[] inner = [new UiGridItem(new UiGridCell(1, 1), UiFit.Of(label), UiFit.WrapFitIn(label))];
        UiGridTrack[] rows = [UiGridTrack.Fit];
        UiGridTrack[] columns = [UiGridTrack.One];
        seed = UiGridMath.Arrange(rows, columns, Ten, 10, 10, null, inner).Content;
        return UiGridMath.Arrange(
            [UiGridTrack.Fit, UiGridTrack.One], [UiGridTrack.One], Ten, 10, 10, new Size2D(side, side),
            [
                new UiGridItem(new UiGridCell(1, 1), seed, UiGridMath.GridFitIn(rows, columns, Ten, 10, 10, inner, scrollable: false)),
                new UiGridItem(new UiGridCell(2, 1), new Size2D(45, 23)),
            ]);
    }

    [Fact]
    public void ANestedGridAsksFromItsChildrenInTheCellItReallyHas()
    {
        // R2025b headless (oi367 nest_300, nest_150): the label wraps in the nested grid's real cell,
        // 260 and 110 pixels, to 2 and 4 lines, and the nested grid asks for that and its padding.
        UiGridArrangement at300 = NestedLabel(300, out Size2D seed);
        Assert.Equal(36.765625, seed.Height, 9); // its fit layout alone: one unwrapped line
        Assert.Equal(new Rect2D(11, 239.46875, 280, 51.53125), at300.Cells[0]);
        Assert.Equal(new Rect2D(11, 11, 280, 218.46875), at300.Cells[1]);
        UiGridArrangement at150 = NestedLabel(150, out _);
        Assert.Equal(81.0625, at150.Cells[0].Height, 9);
    }

    [Fact]
    public void ANestedScrollableGridAsksFromItsChildrenInItsViewport()
    {
        // R2025b headless (oi367 nest_scroll): a scrollable grid with a 'fit' row of a wrapped label
        // and a 400-pixel row, in the 'fit' row of a 300-pixel grid, is 461.53 high: the label's two
        // lines in 260 pixels, the row, the spacing and the padding, and no bar.
        var label = new UiLabelModel { Text = UiText.Of(Words), WordWrap = true };
        UiGridItem[] inner =
        [
            new UiGridItem(new UiGridCell(1, 1), UiFit.Of(label), UiFit.WrapFitIn(label)),
            new UiGridItem(new UiGridCell(2, 1), new Size2D(45, 23)),
        ];
        UiGridTrack[] rows = [UiGridTrack.Fit, new UiGridTrack(UiGridTrackKind.Fixed, 400)];
        UiGridTrack[] columns = [UiGridTrack.One];
        Size2D seed = UiGridMath.Arrange(rows, columns, Ten, 10, 10, null, inner).Content;
        UiGridArrangement outer = UiGridMath.Arrange(
            [UiGridTrack.Fit, UiGridTrack.One], [UiGridTrack.One], Ten, 10, 10, new Size2D(300, 300),
            [
                new UiGridItem(new UiGridCell(1, 1), seed, UiGridMath.GridFitIn(rows, columns, Ten, 10, 10, inner, scrollable: true)),
                new UiGridItem(new UiGridCell(2, 1), new Size2D(45, 23)),
            ]);
        Assert.Equal(new Rect2D(11, -170.53125, 280, 461.53125), outer.Cells[0]);
    }

    [Fact]
    public void ANestedGridOfButtonsIsUnchanged()
    {
        // R2025b headless (oi367 nest_buttons): nothing in it asks again, so its fit size is its fit layout's.
        UiGridItem[] inner = [Button, Button with { Cell = new UiGridCell(1, 2) }, Button with { Cell = new UiGridCell(2, 1) }];
        UiGridTrack[] two = [UiGridTrack.One, UiGridTrack.One];
        Size2D own = UiGridMath.Arrange(two, two, Ten, 10, 10, null, inner).Content;
        Assert.Equal(own, UiGridMath.GridFitIn(two, two, Ten, 10, 10, inner, scrollable: false)(new Size2D(280, 76)));
        Assert.Equal(76, own.Height, 9);
    }

    [Theory]
    [InlineData(160, 1, false)] // a 500-pixel-wide child 160 pixels high in a 298-by-175 tab: no vertical bar
    [InlineData(161, 1, true)] // 161 pixels: a bar
    [InlineData(160.2, 1, false)] // its top snaps to 160
    [InlineData(160.6, 1, true)] // and to 161
    [InlineData(158, 0, false)] // in a borderless panel, 158 pixels fit
    [InlineData(159, 0, true)] // and 159 do not
    [InlineData(158.4, 0, false)]
    [InlineData(158.5, 0, true)] // a half snaps up
    public void AScrollableTabHasItsGroupsBorderOfGraceInItsMinimumSizeTest(double high, double border, bool vertical)
    {
        // R2025b headless (oi367 tab_wide_*, panel_wide_*; probes pb, pf, pg): scrolled right, 203
        // with no vertical bar and 220 with one; scrolled to the top, 18 with one.
        UiScrollMeasure measure = UiScrolling.Measure(new Size2D(298, 175), UiScrolling.FarEdge(1, 500), UiScrolling.FarEdge(1, high), border);
        Assert.True(measure.Horizontal);
        Assert.Equal(vertical, measure.Vertical);
        Assert.Equal(158, measure.Viewport.Height);
        Assert.Equal(vertical ? 219 : 202, measure.MaxX);
        Assert.Equal(vertical ? 17 : 0, measure.MaxY);
    }

    [Theory]
    [InlineData(281, false)]
    [InlineData(282, true)]
    public void ATallContainerTakesABarAcrossOnlyWhenItsFarEdgeAndTheBarDoNotFit(double wide, bool horizontal)
    {
        // R2025b headless (oi367 tab_tall_281, tab_tall_282): there is no grace across, in a tab or not;
        // a 400-pixel child scrolls 225 under no bar and 242 above one, and 17 across.
        foreach (double border in new[] { 1.0, 0.0 })
        {
            UiScrollMeasure measure = UiScrolling.Measure(new Size2D(298, 175), UiScrolling.FarEdge(1, wide), UiScrolling.FarEdge(1, 400), border);
            Assert.Equal(horizontal, measure.Horizontal);
            Assert.Equal(horizontal ? 242 : 225, measure.MaxY);
            Assert.Equal(horizontal ? 17 : 0, measure.MaxX);
        }
    }

    [Theory]
    [InlineData(175, 0)]
    [InlineData(175.4, 0)]
    [InlineData(175.6, 1)]
    [InlineData(300, 125)]
    [InlineData(300.5, 126)]
    public void AChildsFarEdgeIsItsLastPixelInWholePixels(double high, double scrolls)
    {
        // R2025b headless (oi367 panel_tall_*): a 100-pixel-wide child at y = 1 in a borderless
        // 298-by-175 panel.
        UiScrollMeasure measure = UiScrolling.Measure(new Size2D(298, 175), UiScrolling.FarEdge(1, 100), UiScrolling.FarEdge(1, high));
        Assert.False(measure.Horizontal);
        Assert.Equal(scrolls, measure.MaxY);
    }

    [Fact]
    public void AScrollableTabMeasuresWithTheGrace()
    {
        UiTabGroupModel group = UiTabGroupModel.ForUiFigure();
        group.Position = new Rect2D(10, 10, 300, 200);
        var tab = new UiTabModel { Scrollable = true };
        group.Components.Add(tab);
        Size2D inner = tab.InnerPixelSize;
        Assert.True(inner.Width is > 100 and < 500);
        var child = new UiButtonModel { Position = new Rect2D(1, 1, 500, inner.Height - 15) };
        tab.Components.Add(child);
        Assert.False(UiScrolling.MeasureContainer(tab).Vertical);
        child.Position = new Rect2D(1, 1, 500, inner.Height - 14);
        Assert.True(UiScrolling.MeasureContainer(tab).Vertical);
    }

    private static UiImage Picture(int width, int height) => new(width, height, new byte[width * height * 4]);

    [Theory]
    [InlineData("left", 64, 23)]
    [InlineData("right", 64, 23)]
    [InlineData("leftmargin", 64, 23)]
    [InlineData("top", 45, 40)]
    [InlineData("bottom", 45, 40)]
    [InlineData("center", 45, 23)]
    public void AButtonsPictureIconStandsInAsItsTextsHeight(string place, double width, double height)
    {
        // R2025b headless (oi367 icon_*): pictures of 8 to 40 pixels all give these, the 15 pixels
        // of a 12-pixel line, beside the text with 4 more, above or below with 2.
        foreach (UiImage picture in new[] { Picture(8, 8), Picture(40, 40), Picture(32, 20) })
        {
            var button = new UiButtonModel { Icon = picture, IconAlignment = place };
            Assert.Equal(new Size2D(width, height), UiFit.Of(button));
        }
    }

    [Fact]
    public void AButtonsIconCasesAsR2025bSizesThem()
    {
        // oi367 icon_success_*: a stock icon is 16 by 16.
        Assert.Equal(new Size2D(65, 23), UiFit.Of(new UiButtonModel { IconSource = "success" }));
        Assert.Equal(new Size2D(45, 41), UiFit.Of(new UiButtonModel { IconSource = "success", IconAlignment = "top" }));

        // icon_*_notext, icon_empty_success: with no text the icon is the button and 6 each way.
        Assert.Equal(new Size2D(21, 21), UiFit.Of(new UiButtonModel { Icon = Picture(24, 24), Text = UiText.Of(string.Empty) }));
        Assert.Equal(new Size2D(22, 22), UiFit.Of(new UiButtonModel { IconSource = "success", Text = UiText.Of(string.Empty) }));
        Assert.Equal(new Size2D(14, 23), UiFit.Of(new UiButtonModel { Text = UiText.Of(string.Empty) }));

        // icon_two_*: two lines make a picture 30 pixels (the whole pixels of 29.53).
        var two = new UiText(UiTextForm.Cell, ["One", "Two"]);
        Assert.Equal(new Size2D(67, 38), UiFit.Of(new UiButtonModel { Text = two, Icon = Picture(24, 24) }));
        Assert.Equal(new Size2D(36, 70), UiFit.Of(new UiButtonModel { Text = two, Icon = Picture(24, 24), IconAlignment = "top" }));
        Assert.Equal(new Size2D(36, 38), UiFit.Of(new UiButtonModel { Text = two, Icon = Picture(24, 24), IconAlignment = "center" }));
        Assert.Equal(new Size2D(53, 38), UiFit.Of(new UiButtonModel { Text = two, IconSource = "success" }));

        // icon_state_top: a state button the same way.
        Assert.Equal(new Size2D(77, 40), UiFit.Of(new UiStateButtonModel { Icon = Picture(24, 24), IconAlignment = "top" }));
    }

    [Fact]
    public void AWrappedButtonsIconIsALineOfMOrAStockIcon()
    {
        // R2025b headless (oi367 wrapicon_*): in a 180-pixel cell, beside a picture the text wraps in
        // 151 pixels; above it the button is 15 higher; a stock icon is 16.
        UiButtonModel Wrapped(string place, double size = 12) =>
            new() { Text = UiText.Of(Words), WordWrap = true, Icon = Picture(40, 40), IconAlignment = place, FontSize = size };
        var cell = new Size2D(180, 0);
        Assert.Equal(53, UiFit.WrapFitIn(Wrapped("left"))!(cell).Height, 9);
        Assert.Equal(68, UiFit.WrapFitIn(Wrapped("top"))!(cell).Height, 9);
        Assert.Equal(53, UiFit.WrapFitIn(Wrapped("center"))!(cell).Height, 9);
        Assert.Equal(53, UiFit.WrapFitIn(Wrapped("rightmargin"))!(cell).Height, 9);
        Assert.Equal(156, UiFit.WrapFitIn(Wrapped("left", 20))!(cell).Height, 9);
        Assert.Equal(132, UiFit.WrapFitIn(Wrapped("top", 20))!(cell).Height, 9);
        UiButtonModel stock = Wrapped("top", 20);
        stock.Icon = null;
        stock.IconSource = "success";
        Assert.Equal(123, UiFit.WrapFitIn(stock)!(cell).Height, 9);
        stock.IconAlignment = "left";
        Assert.Equal(132, UiFit.WrapFitIn(stock)!(cell).Height, 9);
    }

    [Theory]
    [InlineData(6, 7.375)]
    [InlineData(9, 11.078125)]
    [InlineData(10, 12.296875)]
    [InlineData(12, 14.765625)]
    [InlineData(13, 16)]
    [InlineData(14, 17.21875)]
    [InlineData(17, 20.921875)]
    [InlineData(18, 22.15625)]
    [InlineData(23, 28.3125)]
    [InlineData(36, 44.3125)]
    [InlineData(48, 59.078125)]
    public void ALineIs1231TimesItsFontSizeCutDownToA64th(double size, double line)
    {
        // R2025b headless (oi367 line_*): a label's fit height less its 2 pixels, in every font.
        Assert.Equal(line, UiFit.LineHeight(size), 9);
    }
}
