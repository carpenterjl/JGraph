using JGraph.Core.Primitives;

namespace JGraph.Core.Model;

/// <summary>
/// The size a thing asks for in a <c>'fit'</c> track of a grid (app-building plan, U5). R2025b
/// measures these in its browser view; the rules here were worked out from its settled answers
/// (probe <c>u5_grid</c>) and reproduce them to the 64th of a pixel it reports in, given the same
/// font: a line of text is 1.231 times its font size high, whatever the font; text is as wide as its
/// glyphs, rounded up to a 64th; and each class adds its own margins.
/// </summary>
public static class UiFit
{
    /// <summary>The width of an edit field per pixel of font size, less its 10-pixel margin.</summary>
    private const double EditWidthPerPixel = 113.265625 / 12;

    /// <summary>The width of a text area per pixel of font size, less its 10-pixel margin.</summary>
    private const double AreaWidthPerPixel = 169.90625 / 12;

    /// <summary>A length rounded up to the 64th of a pixel a browser lays text out in.</summary>
    public static double Ceil64(double length) => System.Math.Ceiling((length * 64) - 1e-9) / 64;
    /// <summary>
    /// The rectangle a component that keeps its proportions takes of a grid's cell (U9): the
    /// largest of its shape — <paramref name="ratio"/> is width over height — whose outer box, as
    /// <paramref name="outerOf"/> grows it, still fits the cell, centred in it. A knob's labels and a
    /// switch's captions are the outer box; a lamp and a round gauge have none.
    /// </summary>
    public static Rect2D ShapeInCell(Rect2D cell, double ratio, Func<Rect2D, Rect2D> outerOf)
    {
        var probe = new Rect2D(0, 0, 100, 100 / ratio);
        Rect2D outer = outerOf(probe);
        double low = probe.X - outer.X;
        double high = outer.Right - probe.Right;
        double under = probe.Y - outer.Y;
        double over = outer.Bottom - probe.Bottom;
        double room = System.Math.Max(0, cell.Width - low - high);
        double rise = System.Math.Max(0, cell.Height - under - over);
        double width = System.Math.Min(room, rise * ratio);
        double height = width / ratio;
        return new Rect2D(cell.X + low + ((room - width) / 2), cell.Y + under + ((rise - height) / 2), width, height);
    }

    /// <summary>
    /// The height of one line of text at a font size: 1.231 times the size, cut down to the 64th of a
    /// pixel a browser lays a line box out in, whatever the font (open item 367: R2025b headless,
    /// 26 sizes from 6 to 48 pixels in six fonts all give it, and so do the 3-line labels; the bounds
    /// on the factor the sweep leaves are 1.230903 to 1.231027). It was 1.23 rounded up, which is a
    /// 64th too high at 6, 10 and 14 pixels and a 64th too low at 18.
    /// </summary>
    public static double LineHeight(double fontSize) => System.Math.Floor((LineFactor * fontSize * 64) + 1e-9) / 64;

    /// <summary>A line's height over its font size (<see cref="LineHeight"/>).</summary>
    private const double LineFactor = 1.231;

    /// <summary>The width of the widest of some lines, rounded up to a 64th; an empty line is a space wide.</summary>
    public static double TextWidth(IReadOnlyList<string> lines, string fontName, double fontSize, bool bold, bool italic)
    {
        ArgumentNullException.ThrowIfNull(lines);
        double widest = 0;
        foreach (string line in lines.Count == 0 ? [string.Empty] : lines)
        {
            string shown = line.Length == 0 ? " " : line;
            widest = System.Math.Max(
                widest,
                UiFonts.Measure(shown, fontName, fontSize, bold, italic).Width + UiFonts.Kerning(shown, fontName, fontSize, bold, italic));
        }

        return Ceil64(widest);
    }

    /// <summary>
    /// How many lines some text takes when a browser wraps it in <paramref name="width"/> pixels, as
    /// R2025b measures a <c>WordWrap</c> component's text (<c>VisualComponentsUtils
    /// .getTextPositionWithWordWrap</c>: <c>white-space: pre-wrap</c>, <c>overflow-wrap:
    /// break-word</c>). Each line of the text is a paragraph; a paragraph breaks after a run of
    /// spaces, which hang past the edge, or after a hyphen before a letter; a word wider than the
    /// line on its own is broken between letters. An empty paragraph is a line (open item 312).
    /// </summary>
    public static int WrappedLines(IReadOnlyList<string> lines, string fontName, double fontSize, bool bold, bool italic, double width)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int count = 0;
        foreach (string paragraph in lines.Count == 0 ? [string.Empty] : lines)
        {
            // A line from start to end, less the spaces that hang at its end, fits when its text is
            // no wider than the room and a 64th of a pixel.
            int length = paragraph.Length;
            bool Fits(int from, int to)
            {
                while (to > from && paragraph[to - 1] == ' ')
                {
                    to--;
                }

                string text = paragraph[from..to];
                double wide = UiFonts.Measure(text, fontName, fontSize, bold, italic).Width
                    + UiFonts.Kerning(text, fontName, fontSize, bold, italic);
                return wide <= width + (1.0 / 64) + 1e-4;
            }

            int start = 0;
            do
            {
                count++;
                int end = -1;
                for (int at = NextBreak(paragraph, start); at <= length; at = NextBreak(paragraph, at))
                {
                    if (!Fits(start, at))
                    {
                        break;
                    }

                    end = at;
                    if (at == length)
                    {
                        break;
                    }
                }

                if (end < 0)
                {
                    // break-word: as much of the first word as fits, and at least a letter.
                    int word = NextBreak(paragraph, start);
                    end = start + 1;
                    while (end < word && paragraph[end] != ' ' && Fits(start, end + 1))
                    {
                        end++;
                    }

                    // The spaces that end the word hang after its last piece.
                    while (end < word && paragraph[end] == ' ')
                    {
                        end++;
                    }
                }

                start = end;
            }
            while (start < length);
        }

        return count;
    }

    /// <summary>Where the next line may begin after <paramref name="from"/>: after a run of spaces, after a hyphen that a letter follows, or the paragraph's end.</summary>
    private static int NextBreak(string text, int from)
    {
        for (int i = from + 1; i < text.Length; i++)
        {
            char before = text[i - 1];
            if ((before == ' ' && text[i] != ' ') || (before == '-' && i >= 2 && char.IsLetter(text[i - 2]) && char.IsLetter(text[i])))
            {
                return i;
            }
        }

        return text.Length;
    }

    /// <summary>
    /// What a child of a grid asks for once its cell has a size, for the children whose answer
    /// depends on it (open items 312 and 367): a <c>WordWrap</c> component's height at its cell's
    /// width, a grid's size from what its own children ask for in the cells that cell gives them (and
    /// a scrollable grid's bars), a panel holding a grid. Null for every other child, and for a grid
    /// at design time. Script thread: a grid's answer reads its model when it is asked.
    /// </summary>
    public static Func<Size2D, Size2D>? FitIn(GraphObject child) => child switch
    {
        UiComponentModel component => WrapFitIn(component),
        UiGridLayoutModel grid when grid.Figure?.IsDesignTime != true => grid.FitIn,
        UiPanelModel panel => PanelFitIn(panel),
        _ => null,
    };

    /// <summary>A panel holding a grid asks for that grid's size in what the panel's border and title leave of its cell, and them.</summary>
    private static Func<Size2D, Size2D>? PanelFitIn(UiPanelModel panel)
    {
        foreach (UiObject inside in panel.Components)
        {
            if (inside is UiGridLayoutModel grid)
            {
                if (FitIn(grid) is not { } inner)
                {
                    return null;
                }

                Thickness inset = panel.GridInsets();
                return cell =>
                {
                    Size2D asked = inner(new Size2D(
                        System.Math.Max(0, cell.Width - inset.Left - inset.Right),
                        System.Math.Max(0, cell.Height - inset.Top - inset.Bottom)));
                    return new Size2D(asked.Width + inset.Left + inset.Right, asked.Height + inset.Top + inset.Bottom);
                };
            }
        }

        return null;
    }

    /// <summary>
    /// A <c>WordWrap</c> component's fit size at a cell's width (open item 312), as R2025b recomputes
    /// it (<c>recomputeFitHeight</c>): the width it asks for stays its unwrapped text's, and the height
    /// is its text wrapped in the cell. A label and a hyperlink wrap in the whole cell and add 2 pixels
    /// (<c>PlainTextStrategy._computeFitHeight</c>, <c>HyperlinkController._getFitHeight</c>); a check
    /// box wraps in the cell less its 14-pixel box and adds 2 (<c>CheckBoxController._computeFitHeight</c>);
    /// a button wraps in the whole pixels of the cell less its 10-pixel margins, less the icon and its
    /// 4-pixel gap beside an icon on the left or the right, and adds 8, and an icon above or below adds
    /// its height (<c>AbstractButton._getFitHeight</c>). Null for a component that does not wrap, or
    /// has no text. It copies what it needs, so the window may ask it too.
    /// </summary>
    public static Func<Size2D, Size2D>? WrapFitIn(UiComponentModel component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component is not UiCaptionModel { WordWrap: true } caption || caption is UiRadioButtonModel or UiToggleButtonModel)
        {
            return null;
        }

        string[] lines = [.. caption.ShownLines];
        if (lines.Length == 0 || (lines.Length == 1 && lines[0].Length == 0))
        {
            return null;
        }

        double width = Of(caption).Width;
        string font = caption.FontName;
        double size = caption.FontSize;
        bool bold = caption.Bold;
        bool italic = caption.Italic;
        double line = LineHeight(size);
        int Wrapped(double room) => WrappedLines(lines, font, size, bold, italic, room);
        switch (caption)
        {
            case UiLabelModel or UiHyperlinkModel:
                return cell => new Size2D(width, (Wrapped(cell.Width) * line) + 2);

            case UiCheckBoxModel:
                return cell => new Size2D(width, (Wrapped(cell.Width - CheckBoxIcon) * line) + 2);

            default: // a push button and a state button
            {
                bool icon = HasIcon(caption);
                string place = caption.IconAlignment;
                bool beside = icon && place is "left" or "right" or "leftmargin" or "rightmargin";
                bool stacked = icon && place is "top" or "bottom";

                // _getFitHeight: the icon's width is a stock icon's 16, or else the whole pixels of
                // a line of "M"; its height a stock icon's 16, or else that width.
                double iconSide = IsStockIcon(caption) ? StockIconSize : System.Math.Ceiling(line - 1e-9);
                double margins = beside ? 10 + 4 + iconSide : 10;
                return cell =>
                {
                    int count = Wrapped(System.Math.Floor(cell.Width - margins));
                    double height = System.Math.Ceiling((count * line) - 1e-9) + 8;
                    if (beside)
                    {
                        height = System.Math.Max(height, iconSide);
                    }
                    else if (stacked)
                    {
                        height += iconSide;
                    }

                    return new Size2D(width, height);
                };
            }
        }
    }

    /// <summary>A check box's box, which its wrapped text stands beside (R2025b's <c>CHECK_BOX.ICON_NODE_WIDTH</c>).</summary>
    private const double CheckBoxIcon = 14;

    /// <summary>A stock icon's size, both ways (R2025b's <c>BUTTON.ENUM_ICON_SIZE</c>).</summary>
    private const double StockIconSize = 16;

    /// <summary>Whether a button shows an icon: a picture, or one of the stock words.</summary>
    private static bool HasIcon(UiCaptionModel button) => button.Icon is not null || button.IconSource.Length > 0;

    /// <summary>
    /// Whether a button's icon is one of the stock words (<c>'success'</c>, <c>'warning'</c>, ...),
    /// which R2025b sizes 16 by 16. A picture's own size is not read: R2025b's fit code reads it from
    /// the icon's <c>IconID</c>, which headless carries none, so a picture of any size stands in as
    /// the text's height (open item 367, probes of 8 to 40-pixel pictures).
    /// </summary>
    private static bool IsStockIcon(UiCaptionModel button) => button.Icon is null && button.IconSource.Length > 0;

    /// <summary>What anything a grid can hold asks for.</summary>
    public static Size2D Of(GraphObject child) => child switch
    {
        UiComponentModel component => Of(component),
        UiGridLayoutModel grid => grid.Arrange(null).Content,
        UiPanelModel panel => OfPanel(panel),
        UiObject other => new Size2D(other.Position.Width, other.Position.Height),
        AxesModel axes => axes.PixelBounds is { } pinned ? new Size2D(pinned.Width, pinned.Height) : new Size2D(400, 300),
        _ => new Size2D(0, 0),
    };

    /// <summary>
    /// A panel asks for what the grid inside it asks for, plus its border and its title; one with no
    /// grid, for the size it was given, plus the 2 and 1 pixels R2025b adds.
    /// </summary>
    private static Size2D OfPanel(UiPanelModel panel)
    {
        foreach (UiObject inside in panel.Components)
        {
            if (inside is UiGridLayoutModel grid)
            {
                Size2D content = grid.Arrange(null).Content;
                Thickness inset = panel.GridInsets();
                return new Size2D(content.Width + inset.Left + inset.Right, content.Height + inset.Top + inset.Bottom);
            }
        }

        Rect2D box = panel.Position;
        return new Size2D(box.Width + 2, box.Height + 1);
    }

    /// <summary>What a component of a <c>uifigure</c> asks for.</summary>
    public static Size2D Of(UiComponentModel component)
    {
        ArgumentNullException.ThrowIfNull(component);
        double size = component.FontSize;
        double line = LineHeight(size);
        IReadOnlyList<string> lines = component.ShownLines;
        double Text() => TextWidth(lines, component.FontName, size, component.Bold, component.Italic);
        int count = System.Math.Max(1, lines.Count);
        switch (component)
        {
            case UiLabelModel or UiHyperlinkModel:
                return new Size2D(Text() + 2, (count * line) + 2);

            case UiCheckBoxModel or UiRadioButtonModel:
                return new Size2D(Text() + 19, (count * line) + 2);

            case UiCaptionModel button: // the three buttons: whole pixels, and room for an icon
                return OfButton(button, lines, line, count, Text);

            case UiEditFieldModel:
                return new Size2D(Ceil64(EditWidthPerPixel * size) + 10, line + 8);

            case UiSpinnerModel:
                return new Size2D(Digits(component) + 32, System.Math.Max(22, line + 4));

            case UiNumericModel:
                return new Size2D(Digits(component) + 10, line + 8);

            case UiTextAreaModel:
                return new Size2D(Ceil64(AreaWidthPerPixel * size) + 10, (4 * line) + 6);

            case UiDropDownModel:
                return new Size2D(Text() + 33, line + 8);

            case UiListBoxModel list:
                return new Size2D(
                    System.Math.Ceiling(Text() - 1e-9) + 10,
                    (System.Math.Max(1, list.Items.Count) * System.Math.Round(1.5 * size)) + 2);

            case UiSliderModel slider:
                return slider.Vertical ? new Size2D(39, 164) : new Size2D(164, 39);

            // U9: a dial or a switch asks for itself and its labels (this build's placement of
            // them; R2025b's differ by a few pixels), a date picker and a tree for what R2025b's
            // fit cells measured at two font sizes (probe u9_grid).
            case UiKnobModel knob:
            {
                Rect2D outer = knob.OuterOf(knob.Position);
                return new Size2D(outer.Width, outer.Height);
            }

            case UiDiscreteKnobModel dial:
            {
                Rect2D outer = dial.OuterOf(dial.Position);
                return new Size2D(outer.Width, outer.Height);
            }

            case UiSwitchModel toggle:
            {
                Rect2D outer = toggle.OuterOf(toggle.Position);
                return new Size2D(outer.Width, outer.Height);
            }

            case UiDatePickerModel:
                return new Size2D(Ceil64(8.334 * size) + 34, line + 8);

            case UiTreeModel:
                return new Size2D(Ceil64(AreaWidthPerPixel * size) + 20, Ceil64(9.5117 * size) + 97.86);

            default:
            {
                Rect2D box = component.Position;
                return new Size2D(box.Width, box.Height);
            }
        }
    }

    /// <summary>
    /// A push or state button's fit size (<c>AbstractButton._computeFitSize</c>): its text in whole
    /// pixels and its margins, 10 across and 8 down; then an icon, 16 by 16 for a stock one and for a
    /// picture as wide and as high as the whole pixels of the text's height (open item 367): beside the
    /// text it adds itself and 4 across and makes the button at least it and 6 high; above or below,
    /// at least it and 6 wide and it and 2 higher; in the centre, at least it and 6 both ways. With no
    /// text an icon is the button, and 6 more each way: a stock one 16, a picture a line of "M".
    /// </summary>
    private static Size2D OfButton(UiCaptionModel button, IReadOnlyList<string> lines, double line, int count, Func<double> text)
    {
        double textHeight = count * line;
        double width = System.Math.Ceiling(text() - 1e-9) + 10;
        double height = System.Math.Ceiling(textHeight - 1e-9) + 8;
        if (!HasIcon(button))
        {
            return new Size2D(width, height);
        }

        bool stock = IsStockIcon(button);
        if (lines.Count == 0 || (lines.Count == 1 && lines[0].Length == 0))
        {
            double alone = stock ? StockIconSize : System.Math.Ceiling(line - 1e-9);
            return new Size2D(alone + 6, alone + 6);
        }

        double icon = stock ? StockIconSize : System.Math.Ceiling(textHeight - 1e-9);
        switch (button.IconAlignment)
        {
            case "left" or "right" or "leftmargin" or "rightmargin":
                return new Size2D(width + icon + 4, System.Math.Max(height, icon + 6));
            case "top" or "bottom":
                return new Size2D(System.Math.Max(width, icon + 6), height + icon + 2);
            case "center":
                return new Size2D(System.Math.Max(width, icon + 6), System.Math.Max(height, icon + 6));
            default:
                return new Size2D(width, height);
        }
    }

    /// <summary>The width of the ten digits in a component's font: what a numeric field is sized by.</summary>
    private static double Digits(UiComponentModel component) =>
        TextWidth(["0123456789"], component.FontName, component.FontSize, component.Bold, component.Italic);
}
