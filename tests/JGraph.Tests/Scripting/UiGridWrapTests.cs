using System.Globalization;
using System.Text.Json;
using JGraph.Core.Model;
using JGraph.Core.Primitives;
using Xunit;
using Xunit.Abstractions;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 312 (ADR 0393): what ADR 0347 left of R2025b's grid code - a grid in a tab takes the tab
/// group's border off its content box before its minimum-size test, a scrollable grid in a
/// <c>'fit'</c> track asks for its bars, and a <c>WordWrap</c> component asks for its text's height
/// wrapped in its cell, again whenever a bar narrows the cell. GridWrapOracle.json holds 488 heights
/// R2025b gave a wrapped label at widths from 6 to 306 pixels.
/// </summary>
public class UiGridWrapTests(ITestOutputHelper output)
{
    private const string Words = "The quick brown fox jumps over the lazy dog again and again until it tires";

    private static readonly UiGridItem Button = new(new UiGridCell(1, 1), new Size2D(45, 23));

    [Fact]
    public void TextWrapsAtEveryWidthAsR2025bWrapsIt()
    {
        using JsonDocument oracle = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Scripting", "GridWrapOracle.json")));
        string font = oracle.RootElement.GetProperty("fontName").GetString()!;
        var wrong = new List<string>();
        int count = 0;
        foreach (JsonElement text in oracle.RootElement.GetProperty("texts").EnumerateArray())
        {
            string[] lines = [.. text.GetProperty("lines").EnumerateArray().Select(line => line.GetString()!)];
            double size = text.GetProperty("fontSize").GetDouble();
            bool bold = text.GetProperty("bold").GetBoolean();
            foreach (JsonElement c in text.GetProperty("cases").EnumerateArray())
            {
                double width = c[0].GetDouble();
                int expected = c[2].GetInt32();
                int actual = UiFit.WrappedLines(lines, font, size, bold, italic: false, width);
                count++;
                if (actual != expected)
                {
                    wrong.Add(string.Create(CultureInfo.InvariantCulture, $"'{string.Join("|", lines)}' at {width}: R2025b {expected} lines, JGraph {actual}"));
                }
            }
        }

        foreach (string line in wrong.Take(40))
        {
            output.WriteLine(line);
        }

        Assert.Equal(488, count);
        Assert.Empty(wrong);
    }

    [Fact]
    public void AGridInATabHasTheTabGroupsBorderOffItsContentBox()
    {
        // R2025b headless (u5_grid_fit tab_fits, tab_over): a 298-by-175 grid in a tab with a
        // 500-pixel column takes no vertical bar for a minimum height of 160, and takes one for 161;
        // the same grid elsewhere takes one from 159.
        UiGridTrack[] wide = [new(UiGridTrackKind.Fixed, 500)];
        var size = new Size2D(298, 175);
        UiGridScrolled fits = UiGridMath.ArrangeScrolling([new(UiGridTrackKind.Fixed, 140)], wide, [10, 10, 10, 10], 10, 10, size, [Button], UiGridMath.TabGroupBorder);
        UiGridScrolled over = UiGridMath.ArrangeScrolling([new(UiGridTrackKind.Fixed, 141)], wide, [10, 10, 10, 10], 10, 10, size, [Button], UiGridMath.TabGroupBorder);
        UiGridScrolled elsewhere = UiGridMath.ArrangeScrolling([new(UiGridTrackKind.Fixed, 139)], wide, [10, 10, 10, 10], 10, 10, size, [Button]);
        Assert.Equal((false, true), (fits.Vertical, fits.Horizontal));
        Assert.Equal((true, true), (over.Vertical, over.Horizontal));
        Assert.Equal((true, true), (elsewhere.Vertical, elsewhere.Horizontal));
        Assert.Equal(17, new UiScrollMeasure(over.Arrangement.Content, over.Viewport, over.Vertical, over.Horizontal).MaxY);
    }

    [Fact]
    public void AScrollableGridInAFitTrackAsksForItsBars()
    {
        // R2025b headless (u5_grid_fit fit_grid_bar_below): a scrollable grid with one 800-pixel
        // column and one 40-pixel row in the 'fit' row of a 600-by-400 grid is 77 high - its 60 and
        // the bar along its bottom - and the row under it has 293.
        UiGridItem[] inner = [Button];
        UiGridTrack[] innerRows = [new(UiGridTrackKind.Fixed, 40)];
        UiGridTrack[] innerColumns = [new(UiGridTrackKind.Fixed, 800)];
        Size2D own = UiGridMath.Arrange(innerRows, innerColumns, [10, 10, 10, 10], 10, 10, null, inner).Content;
        Assert.Equal(new Size2D(820, 60), own);
        UiGridArrangement outer = UiGridMath.Arrange(
            [UiGridTrack.Fit, UiGridTrack.One], [UiGridTrack.One], [10, 10, 10, 10], 10, 10, new Size2D(600, 400),
            [
                new UiGridItem(new UiGridCell(1, 1), own, UiGridMath.GridFitIn(innerRows, innerColumns, [10, 10, 10, 10], 10, 10, inner, scrollable: true)),
                new UiGridItem(new UiGridCell(2, 1), new Size2D(45, 23)),
            ]);
        Assert.Equal(new Rect2D(11, 314, 580, 77), outer.Cells[0]);
        Assert.Equal(new Rect2D(11, 11, 580, 293), outer.Cells[1]);

        // fit_grid_bar_right: one 40-pixel column and an 800-pixel row in a 'fit' column is 77 wide.
        UiGridTrack[] tallRows = [new(UiGridTrackKind.Fixed, 800)];
        UiGridTrack[] thinColumns = [new(UiGridTrackKind.Fixed, 40)];
        Size2D thin = UiGridMath.Arrange(tallRows, thinColumns, [10, 10, 10, 10], 10, 10, null, inner).Content;
        UiGridArrangement beside = UiGridMath.Arrange(
            [UiGridTrack.One], [UiGridTrack.Fit, UiGridTrack.One], [10, 10, 10, 10], 10, 10, new Size2D(600, 400),
            [
                new UiGridItem(new UiGridCell(1, 1), thin, UiGridMath.GridFitIn(tallRows, thinColumns, [10, 10, 10, 10], 10, 10, inner, scrollable: true)),
                new UiGridItem(new UiGridCell(1, 2), new Size2D(45, 23)),
            ]);
        Assert.Equal(new Rect2D(11, 11, 77, 380), beside.Cells[0]);
        Assert.Equal(new Rect2D(98, 11, 493, 380), beside.Cells[1]);
    }

    [Fact]
    public void AWrappedLabelIsAsHighAsItsTextInItsCell_AndWrapsAgainUnderABar()
    {
        var label = new UiLabelModel { Text = UiText.Of(Words), WordWrap = true };
        Func<Size2D, Size2D> fitIn = UiFit.WrapFitIn(label)!;
        Assert.NotNull(fitIn);

        // R2025b headless (u5_grid_fit wrap_label_*): 1, 2 and 4 lines in 580, 280 and 130 pixels.
        Assert.Equal(16.765625, fitIn(new Size2D(580, 0)).Height, 9);
        Assert.Equal(31.53125, fitIn(new Size2D(280, 0)).Height, 9);
        Assert.Equal(61.0625, fitIn(new Size2D(130, 0)).Height, 9);
        Assert.Equal(UiFit.Of(label).Width, fitIn(new Size2D(130, 0)).Width);

        // wrap_bar_*: in a 220-by-150 scrollable grid it is two lines in 200 pixels, which with a
        // 100-pixel row under it overflows; under the bar it has 183 pixels and three lines.
        UiGridScrolled scrolled = UiGridMath.ArrangeScrolling(
            [UiGridTrack.Fit, new UiGridTrack(UiGridTrackKind.Fixed, 100)], [UiGridTrack.One], [10, 10, 10, 10], 10, 10,
            new Size2D(220, 150),
            [
                new UiGridItem(new UiGridCell(1, 1), UiFit.Of(label), fitIn),
                new UiGridItem(new UiGridCell(2, 1), new Size2D(45, 23)),
            ]);
        Assert.True(scrolled.Vertical);
        Assert.False(scrolled.Horizontal);
        Assert.Equal(183, scrolled.Arrangement.Cells[0].Width, 9);
        Assert.Equal(46.296875, scrolled.Arrangement.Cells[0].Height, 9);
        Assert.Equal(-15.296875, scrolled.Arrangement.Cells[1].Y, 9);
    }

    [Fact]
    public void ACheckBoxAndAButtonWrapInWhatTheirBoxAndMarginsLeave()
    {
        // R2025b headless (u5_grid_fit wrap_check, wrap_button): in a 180-pixel cell a check box
        // wraps in 166 pixels to three lines (46.30 high) and a button in 170 to three (53 high).
        var check = new UiCheckBoxModel { Text = UiText.Of(Words), WordWrap = true };
        var button = new UiButtonModel { Text = UiText.Of(Words), WordWrap = true };
        Assert.Equal(46.296875, UiFit.WrapFitIn(check)!(new Size2D(180, 0)).Height, 9);
        Assert.Equal(53, UiFit.WrapFitIn(button)!(new Size2D(180, 0)).Height, 9);

        // A component that does not wrap, or has no text, asks for nothing in its cell.
        Assert.Null(UiFit.WrapFitIn(new UiLabelModel { Text = UiText.Of(Words) }));
        Assert.Null(UiFit.WrapFitIn(new UiLabelModel { Text = UiText.Of(string.Empty), WordWrap = true }));
    }
}
