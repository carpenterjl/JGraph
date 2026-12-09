using JGraph.Core.Drawing;
using JGraph.Core.Model;
using JGraph.Core.Primitives;
using JGraph.Maths.Ticks;
using JGraph.Maths.Transforms;
using JGraph.Rendering.Layout;

namespace JGraph.Rendering;

/// <summary>
/// Draws a <see cref="FigureModel"/> onto any <see cref="IRenderContext"/>. The renderer is fully
/// backend-independent: the same code produces the on-screen figure, a raster export, or a vector
/// export depending only on which context is supplied. It owns figure "chrome" (backgrounds, grid,
/// axis frame, ticks, labels, titles, legend) and delegates plot content to each plot's
/// <see cref="IDrawable"/> implementation.
/// </summary>
public sealed class FigureRenderer
{
    private const double TickLength = 5;
    private const double LabelPadding = 4;
    private const double EdgePadding = 6;

    /// <summary>Gap between a 3D floor tick and the near edge of its label, along the outward push.</summary>
    private const double TickLabelPush = 18;

    /// <summary>Gap between the vertical box edge and the right edge of a z tick label.</summary>
    private const double ZTickLabelPush = 10;

    /// <summary>Gap between a 3D floor edge and the near edge of its axis title.</summary>
    private const double AxisTitlePush = 44;

    /// <summary>Renders a figure, laying it out for the context's current size, and returns its geometry.</summary>
    public FigureRenderResult Render(FigureModel figure, IRenderContext context, ITheme? theme = null)
    {
        ArgumentNullException.ThrowIfNull(figure);
        ArgumentNullException.ThrowIfNull(context);
        theme ??= Theme.Light;

        // Ensure auto-scaled axes reflect the current data before we lay anything out.
        figure.RecomputeDataBounds();

        // Same idea for the legends: reconcile their rows with the plots. This mutates the model from
        // a render path, which is deliberate — it is the one place that knows both the plot list and
        // which plots can be legended. SyncEntries is idempotent and only invalidates when the rows
        // really changed, so adding a plot costs one rebuild and a steady-state repaint costs nothing.
        foreach (AxesModel axes in figure.Axes)
        {
            LegendRenderer.SyncEntries(axes);
        }

        context.Clear(figure.Background);

        Size2D size = context.Size;
        Rect2D content = new(0, 0, size.Width, size.Height);

        if (!string.IsNullOrEmpty(figure.Title))
        {
            Size2D titleSize = context.MeasureText(figure.Title, figure.TitleStyle);
            double stripHeight = titleSize.Height + (EdgePadding * 2);
            context.DrawText(
                figure.Title,
                new Point2D(size.Width / 2, EdgePadding),
                figure.TitleStyle,
                HorizontalAlignment.Center,
                VerticalAlignment.Top);
            content = new Rect2D(0, stripHeight, size.Width, size.Height - stripHeight);
        }

        // A tiled layout writes over the whole grid rather than over any one tile. The bands it takes
        // were reserved by the layout when it placed the tiles, so this fills exactly the room that
        // was already left for it — one arithmetic, used twice.
        if (figure.TiledLayout is { Visible: true } layout)
        {
            DrawLayoutText(layout, context, content);
            DrawNestedLayoutText(layout, context, content); // the layouts in its tiles (open item 380)
        }

        // The containers (app-building plan, U2): where each panel lies, from the figure's frame and
        // never from the components themselves, which a script may be writing as this draws.
        UiLayoutResult? containers = figure.Components.Count > 0
            ? UiLayout.Compute(figure.FrameForRender(), size)
            : null;

        // A scrollable uifigure's own axes sit in the content it scrolls, under its viewport (open item 47).
        Rect2D axesArea = content;
        bool scrolled = false;
        if (containers?.FigureScroll is { } scroll)
        {
            axesArea = new Rect2D(content.X - scroll.ScrollX, content.Y - scroll.ScrollY, scroll.Content.Width, scroll.Content.Height);
            context.PushClip(new Rect2D(content.X + scroll.Viewport.X, content.Y + scroll.Viewport.Y, scroll.Viewport.Width, scroll.Viewport.Height));
            scrolled = true;
        }

        var infos = new List<AxesRenderInfo>();
        try
        {
            foreach (AxesModel axes in figure.Axes.InDrawOrder())
            {
                // An axes placed in a panel is drawn with its panel, over the panel's background and
                // clipped to it. One whose panel the frame does not hold yet is drawn in the figure.
                if (containers?.Find(axes.Container) is not null)
                {
                    continue;
                }

                // Every axes is drawn, visible or not: MATLAB's Visible governs the axes' own furniture
                // — background, rulers, ticks, grid and the two axis labels — and never its children,
                // so `axis off` leaves the surface on the page with nothing drawn around it.
                AxesRenderInfo? info = RenderAxes(axes, context, theme, axesArea);
                if (info is not null)
                {
                    infos.Add(info);
                }
            }
        }
        finally
        {
            if (scrolled)
            {
                context.PopClip();
            }
        }

        // Panels lie over the figure's own axes, as MATLAB stacks them: components before axes.
        if (containers is not null)
        {
            foreach (UiPanelPlacement panel in containers.Panels)
            {
                DrawPanel(panel, figure, context, theme, infos);
            }
        }

        // Figure-space annotations are drawn over everything, in normalized coordinates of the whole
        // surface, so they stay put regardless of axis navigation.
        var figureRect = new Rect2D(0, 0, size.Width, size.Height);
        var figureMapper = new NormalizedCoordinateMapper(figureRect);
        DrawAnnotations(figure.Annotations, context, figureMapper, figureRect, theme);

        return new FigureRenderResult(infos, figureMapper);
    }

    /// <summary>
    /// The four pieces of text a tiled layout carries over its whole grid: a title and a subtitle at
    /// the top, and one shared label under and one beside it. Each is drawn in the middle of the band
    /// <see cref="TiledLayoutModel"/> reserved for it, so nothing here decides how much room it takes.
    /// </summary>
    private static void DrawLayoutText(TiledLayoutModel layout, IRenderContext context, Rect2D content)
    {
        Rect2D area = Place(layout.Bounds, content);

        if (layout.Title.Length > 0)
        {
            Rect2D band = Place(layout.TitleBox, content);
            context.DrawText(
                layout.Title,
                new Point2D(band.Left + (band.Width / 2), band.Top + (band.Height / 2)),
                layout.TitleStyle,
                HorizontalAlignment.Center,
                VerticalAlignment.Middle);
        }

        if (layout.Subtitle.Length > 0)
        {
            Rect2D band = Place(layout.SubtitleBox, content);
            context.DrawText(
                layout.Subtitle,
                new Point2D(band.Left + (band.Width / 2), band.Top + (band.Height / 2)),
                layout.SubtitleStyle,
                HorizontalAlignment.Center,
                VerticalAlignment.Middle);
        }

        if (layout.XLabel.Length > 0)
        {
            double band = layout.BottomBand * area.Height;
            context.DrawText(
                layout.XLabel,
                new Point2D(area.Left + (area.Width / 2), area.Bottom - (band / 2)),
                layout.XLabelStyle,
                HorizontalAlignment.Center,
                VerticalAlignment.Middle);
        }

        if (layout.YLabel.Length > 0)
        {
            double band = layout.LeftBand * area.Width;
            context.DrawText(
                layout.YLabel,
                new Point2D(area.Left + (band / 2), area.Top + (area.Height / 2)),
                layout.YLabelStyle,
                HorizontalAlignment.Center,
                VerticalAlignment.Middle,
                rotationDegrees: -90);
        }
    }

    /// <summary>
    /// The text of each layout nested in <paramref name="layout"/>'s tiles, at any depth, that is shown:
    /// in the bands its arrangement measured when it measured them, else in its own bands (open item 380).
    /// </summary>
    private static void DrawNestedLayoutText(TiledLayoutModel layout, IRenderContext context, Rect2D content)
    {
        foreach (TiledLayoutModel inner in layout.Nested)
        {
            if (!inner.Visible)
            {
                continue;
            }

            if (inner.TextBoxes is { } boxes)
            {
                DrawInBand(inner.Title, inner.TitleStyle, boxes.Title, 0);
                DrawInBand(inner.Subtitle, inner.SubtitleStyle, boxes.Subtitle, 0);
                DrawInBand(inner.XLabel, inner.XLabelStyle, boxes.XLabel, 0);
                DrawInBand(inner.YLabel, inner.YLabelStyle, boxes.YLabel, -90);
            }
            else
            {
                DrawLayoutText(inner, context, content);
            }

            DrawNestedLayoutText(inner, context, content);
        }

        void DrawInBand(string text, TextStyle style, Rect2D fraction, double rotation)
        {
            if (text.Length == 0 || fraction.Width <= 0 || fraction.Height <= 0)
            {
                return;
            }

            Rect2D band = Place(fraction, content);
            context.DrawText(
                text,
                new Point2D(band.Left + (band.Width / 2), band.Top + (band.Height / 2)),
                style,
                HorizontalAlignment.Center,
                VerticalAlignment.Middle,
                rotationDegrees: rotation);
        }
    }

    /// <summary>A rectangle in figure fractions, as pixels of the area the figure's own title left.</summary>
    private static Rect2D Place(Rect2D fraction, Rect2D content) => new(
        content.Left + (fraction.X * content.Width),
        content.Top + (fraction.Y * content.Height),
        fraction.Width * content.Width,
        fraction.Height * content.Height);

    /// <summary>
    /// One panel: its background, border and title, then the axes placed in it, then the panels
    /// inside it — each clipped to what its ancestors leave it. A panel that is not showing draws
    /// nothing, and neither does anything in it.
    /// </summary>
    private void DrawPanel(
        UiPanelPlacement placement, FigureModel figure, IRenderContext context, ITheme theme, List<AxesRenderInfo> infos)
    {
        if (!placement.Visible || placement.Clip.IsEmpty)
        {
            return;
        }

        context.PushClip(placement.Clip);
        try
        {
            DrawPanelFrame(placement, figure.IsUiFigure, context);
            Rect2D inner = UiLayout.Intersect(placement.Clip, placement.Inner);
            if (inner.IsEmpty)
            {
                return;
            }

            context.PushClip(inner);
            try
            {
                foreach (AxesModel axes in figure.Axes.InDrawOrder())
                {
                    // An axes in a grid is drawn in the cell the layout gave it at this size.
                    if (ReferenceEquals(axes.Container, placement.Panel.Source)
                        && RenderAxes(axes, context, theme, placement.Inner,
                            placement.AxesCells is { } cells && cells.TryGetValue(axes, out Rect2D cell) ? cell : null) is { } info)
                    {
                        infos.Add(info);
                    }
                }

                foreach (UiPanelPlacement child in placement.Children)
                {
                    DrawPanel(child, figure, context, theme, infos);
                }
            }
            finally
            {
                context.PopClip();
            }
        }
        finally
        {
            context.PopClip();
        }
    }

    /// <summary>
    /// A panel's own drawing. A classic panel's title sits on its border, which breaks around it; a
    /// uifigure panel's sits inside the border, at the top. Either way the title's band is the height
    /// the layout took from the inner area.
    /// </summary>
    private static void DrawPanelFrame(UiPanelPlacement placement, bool flat, IRenderContext context)
    {
        UiPanelFrame panel = placement.Panel;
        Rect2D box = placement.Box;
        if (!panel.Clear)
        {
            context.DrawRectangle(box, stroke: null, fill: panel.Background.ToColor());
        }

        // A progress indicator's filled part: so much of its width, from the left (U4).
        if (panel is { Fill: { } fraction, FillColor: { } filled } && fraction > 0)
        {
            context.DrawRectangle(
                new Rect2D(box.X, box.Y, box.Width * System.Math.Min(1, fraction), box.Height), stroke: null, fill: filled.ToColor());
        }

        bool titled = panel.Title.Length > 0;
        bool atBottom = panel.TitlePosition is UiTitlePosition.LeftBottom or UiTitlePosition.CenterBottom or UiTitlePosition.RightBottom;
        double band = titled ? System.Math.Round(panel.FontSize, MidpointRounding.AwayFromZero) : 0;
        double width = double.IsFinite(panel.BorderWidth) ? System.Math.Max(0, panel.BorderWidth) : 0;

        // The border's rectangle: the whole box, or — under a classic title — pulled in so that its
        // edge passes through the middle of the title's band.
        Rect2D frame = box;
        if (titled && !flat && band > width)
        {
            double pull = (band - width) / 2;
            frame = atBottom
                ? new Rect2D(box.X, box.Y, box.Width, System.Math.Max(0, box.Height - pull))
                : new Rect2D(box.X, box.Y + pull, box.Width, System.Math.Max(0, box.Height - pull));
        }

        if (width > 0 && panel.BorderType != UiBorderType.None)
        {
            Color? lit = panel.Highlight?.ToColor();
            Color shade = panel.Shadow.ToColor();
            switch (panel.BorderType)
            {
                case UiBorderType.Line:
                    if (panel.BorderColor is { } line)
                    {
                        StrokeInside(context, frame, line.ToColor(), width, 0);
                    }

                    break;
                case UiBorderType.EtchedIn or UiBorderType.EtchedOut:
                    bool into = panel.BorderType == UiBorderType.EtchedIn;
                    if ((into ? (Color?)shade : lit) is { } outerEdge)
                    {
                        StrokeInside(context, frame, outerEdge, width, 0);
                    }

                    if ((into ? lit : shade) is { } innerEdge)
                    {
                        StrokeInside(context, frame, innerEdge, width, width);
                    }

                    break;
                default:
                    bool sunk = panel.BorderType == UiBorderType.BeveledIn;
                    Bevel(context, frame, sunk ? shade : lit, sunk ? lit : shade, width);
                    break;
            }
        }

        if (!titled || panel.Foreground is not { } ink)
        {
            return;
        }

        var style = new TextStyle(
            ink.ToColor(), System.Math.Max(1, panel.FontSize), UiLayout.FontFamily(panel.FontName),
            panel.Bold, panel.Italic, TextInterpreter.None);
        Size2D text = context.MeasureText(panel.Title, style);
        const double Indent = 8;
        double left = panel.TitlePosition switch
        {
            UiTitlePosition.CenterTop or UiTitlePosition.CenterBottom => box.X + ((box.Width - text.Width) / 2),
            UiTitlePosition.RightTop or UiTitlePosition.RightBottom => box.Right - Indent - text.Width,
            _ => box.X + Indent,
        };
        double middle = atBottom ? box.Bottom - (band / 2) : box.Y + (band / 2);
        if (!flat)
        {
            // The gap in the border the title sits in.
            context.DrawRectangle(
                new Rect2D(left - 2, middle - (band / 2), text.Width + 4, band), stroke: null, fill: panel.Background.ToColor());
        }

        context.DrawText(panel.Title, new Point2D(left, middle), style, HorizontalAlignment.Left, VerticalAlignment.Middle);
    }

    /// <summary>Strokes a rectangle's edge wholly inside it, <paramref name="inset"/> in from it.</summary>
    private static void StrokeInside(IRenderContext context, Rect2D rect, Color color, double width, double inset)
    {
        double half = inset + (width / 2);
        var path = new Rect2D(
            rect.X + half, rect.Y + half,
            System.Math.Max(0, rect.Width - (2 * half)), System.Math.Max(0, rect.Height - (2 * half)));
        context.DrawRectangle(path, new LineStyle(color, width), fill: null);
    }

    /// <summary>A bevel: one colour along the top and left edges, another along the bottom and right.</summary>
    private static void Bevel(IRenderContext context, Rect2D rect, Color? topLeft, Color? bottomRight, double width)
    {
        double half = width / 2;
        if (topLeft is { } first)
        {
            var pen = new LineStyle(first, width);
            context.DrawLine(new Point2D(rect.X, rect.Y + half), new Point2D(rect.Right, rect.Y + half), pen);
            context.DrawLine(new Point2D(rect.X + half, rect.Y), new Point2D(rect.X + half, rect.Bottom), pen);
        }

        if (bottomRight is { } second)
        {
            var pen = new LineStyle(second, width);
            context.DrawLine(new Point2D(rect.X, rect.Bottom - half), new Point2D(rect.Right, rect.Bottom - half), pen);
            context.DrawLine(new Point2D(rect.Right - half, rect.Y), new Point2D(rect.Right - half, rect.Bottom), pen);
        }
    }

    private AxesRenderInfo? RenderAxes(AxesModel axes, IRenderContext context, ITheme theme, Rect2D content, Rect2D? gridCell = null)
    {
        // A pinned plot box is measured against itself and then inflated, because the margins are
        // what stands between the two rectangles and neither is known before the other. Measuring
        // against the inner rectangle costs a few pixels on the tick lengths a ruler states as a
        // fraction, and buys a plot box that lands exactly where it was asked for. An axes placed in
        // absolute units is converted against this area here, so it keeps its pixels on a resize.
        Rect2D outer = gridCell ?? DeviceRect(content, axes.PlacementIn(new Size2D(content.Width, content.Height)));

        AxisModel xAxis = axes.PrimaryXAxis;
        AxisModel yAxis = axes.PrimaryYAxis;

        // The ticks a ruler takes depend on its pixel length (open item 99), and the plot box depends
        // on the ticks through the margins their labels claim. The first pass works from the box the
        // last frame measured, or an estimate of it; another runs only when the laid-out box changes
        // a ruler's budget or moves an aligned limit, and a third settles the rare flip-flop.
        Rect2D askedCell = outer;
        Rect2D guess = axes.LastLayout?.PlotAreaPx
            ?? outer.Deflate(axes.MarginsWithin(AxesLayoutSnapshot.EstimateInset(axes), outer));
        TickBudget xBudget = axes.BudgetFor(xAxis, guess.Width, guess.Height);
        TickBudget yBudget = axes.BudgetFor(yAxis, guess.Width, guess.Height);
        TickSet xTicks;
        TickSet yTicks;
        IReadOnlyList<SideRuler> sideRulers;
        DecorationMetrics metrics;
        AxesLayout layout;
        Rect2D plotArea;
        for (int pass = 0; ; pass++)
        {
            outer = askedCell;
            xTicks = TickGenerators.For(xAxis).Generate(xAxis.Range, xBudget, xAxis.TickLabelFormat);
            yTicks = TickGenerators.For(yAxis).Generate(yAxis.Range, yBudget, yAxis.TickLabelFormat);

            // Rulers past the first are yyaxis' work: they stand outside the right edge, each one clear
            // of the one before it, and they are measured before the layout so the plot area makes room.
            sideRulers = MeasureSideRulers(axes, context, theme, guess.Height);

            metrics = MeasureDecorations(axes, context, xAxis, yAxis, xTicks, yTicks, sideRulers, outer);
            if (axes.InnerTarget is not null)
            {
                outer = Inflate(outer, metrics.Margins);
            }

            // A MATLAB-dialect axes keeps R2025b's default plot box inside its cell unless the
            // decorations need more room than that leaves (open item 87).
            layout = LayoutEngine.Compute(axes, outer, axes.MarginsWithin(metrics.Margins, outer));
            plotArea = layout.PlotArea;
            if (pass == 2 || plotArea.IsEmpty)
            {
                break;
            }

            // The automatic font follows the laid-out box (open item 118), and a changed font changes
            // the budgets and the margins, so it is another pass.
            bool refont = axes.ApplyAutoFont(plotArea.Width, plotArea.Height);
            bool moved = axes.RefitRulers(plotArea.Width, plotArea.Height);
            TickBudget nextX = axes.BudgetFor(xAxis, plotArea.Width, plotArea.Height);
            TickBudget nextY = axes.BudgetFor(yAxis, plotArea.Width, plotArea.Height);
            if (!refont && !moved && nextX == xBudget && nextY == yBudget)
            {
                break;
            }

            xBudget = nextX;
            yBudget = nextY;
            guess = plotArea;
        }

        // The component background a uiaxes has and a plain axes does not (M84): the whole cell, drawn
        // under the ticks and labels as well as under the plot box, which is the difference between it
        // and Background — MATLAB's Color — that fills only the box. Null for every axes that was not
        // made by uiaxes, so nothing already drawn changes.
        if (axes.BackgroundColor is { } cell)
        {
            context.DrawRectangle(outer, stroke: null, fill: cell);
        }

        // The report the layout properties read: what was asked for, what it came to, and what the
        // text between them cost. Recorded before the equal-aspect shrink, because that shrink is a
        // drawing decision inside the plot box rather than a change to the box itself.
        axes.LastLayout = new AxesLayoutSnapshot(outer, plotArea, metrics.TightInset, content);

        if (plotArea.IsEmpty)
        {
            return null;
        }

        // Equal aspect (polar/Smith/Nyquist): shrink to a centered square-per-unit rectangle so that
        // circles render round. Everything below then uses the adjusted plot area consistently. A
        // stored DataAspectRatio is the same shrink with the unit lengths in its ratio — axis equal
        // said with numbers — and wins over the flag when both are set.
        if (axes.DataAspectRatio is { } dar && dar.X > 0 && dar.Y > 0)
        {
            plotArea = SquareForEqualAspect(plotArea, xAxis, yAxis, dar.X, dar.Y);
        }
        else if (axes.EqualAspect)
        {
            plotArea = SquareForEqualAspect(plotArea, xAxis, yAxis);
        }

        var transform = AxisTransform.Create(plotArea, xAxis, yAxis);

        // Axes background, which is furniture: an invisible axes shows the figure through it.
        if (axes.Visible)
        {
            context.DrawRectangle(plotArea, stroke: null, fill: axes.Background);
        }

        // 3D axes take a separate path: an axonometric box with projected plots instead of the 2D
        // grid/frame/tick machinery. The returned info still carries the 2D transform so hit-testing
        // and wheel routing (which only need the plot rectangle) keep working.
        if (axes.Is3D)
        {
            Render3DContent(axes, context, theme, plotArea);

            DrawTitleBlock(context, axes, plotArea);

            LegendLayout? legendBox = axes.Legend.Shown
                ? LegendRenderer.Draw(context, axes, plotArea, content, theme)
                : null;

            if (axes.Colorbar.Visible)
            {
                ColorbarRenderer.Draw(context, axes, plotArea, content, theme);
            }

            if (axes.BubbleLegend.Visible)
            {
                BubbleLegendRenderer.Draw(context, axes, plotArea, content, theme);
            }

            return new AxesRenderInfo(axes, plotArea, transform, legendBox);
        }

        // A polar axes is the other mode, and takes the same shape of detour: rings and spokes instead
        // of the rectangular grid, and every plot mapped through the angular transform rather than the
        // Cartesian one. It claims the largest circle the plot area holds and draws no frame.
        if (axes.IsPolar)
        {
            RenderPolarContent(axes, context, theme, plotArea);

            DrawTitleBlock(context, axes, plotArea);

            LegendLayout? polarLegend = axes.Legend.Shown
                ? LegendRenderer.Draw(context, axes, plotArea, content, theme)
                : null;

            if (axes.Colorbar.Visible)
            {
                ColorbarRenderer.Draw(context, axes, plotArea, content, theme);
            }

            if (axes.BubbleLegend.Visible)
            {
                BubbleLegendRenderer.Draw(context, axes, plotArea, content, theme);
            }

            // The polar mapper travels with the report (M83), so the interaction layer navigates the
            // rulers this axes was actually drawn through rather than the invisible Cartesian pair its
            // θ and r happen to be stored on.
            return new AxesRenderInfo(
                axes, plotArea, transform, polarLegend, PolarTransform.Create(axes, plotArea));
        }

        // Grid under or over the data as Layer says (MATLAB 'bottom'/'top').
        if (axes.Visible && axes.Layer == AxesLayer.Bottom)
        {
            DrawGrid(context, axes.Grid, plotArea, transform, xTicks, yTicks);
        }

        // Plot content, clipped to the plot area.
        DrawPlots(axes, context, plotArea, theme);

        if (axes.Visible && axes.Layer == AxesLayer.Top)
        {
            DrawGrid(context, axes.Grid, plotArea, transform, xTicks, yTicks);
        }

        // Data-space annotations sit above the plots, clipped like them — unless the axes has been
        // told not to clip, which is how MATLAB shows content that runs past the limits.
        bool clip2D = axes.Clipping;
        if (clip2D) { context.PushClip(plotArea); }
        DrawAnnotations(axes.Annotations, context, transform, plotArea, theme, clipped: clip2D);
        if (clip2D)
        {
            // What is placed in device units stands where it was put, in or out of the plot box (U4).
            context.PopClip();
            DrawAnnotations(axes.Annotations, context, transform, plotArea, theme, clipped: false, onlyUnclipped: true);
        }

        // Axis frame, edge by edge so each ruler's color reaches its own line. The two edges the
        // rulers sit on are drawn whenever those rulers show ticks or labels — MATLAB's box off
        // keeps the ruler lines — and Box adds the far pair. Charts that put their rulers away
        // entirely (pie, Smith, imshow) still draw nothing here.
        if (axes.Visible)
        {
            var xPen = new LineStyle(xAxis.RulerColor ?? theme.AxisLine, axes.LineWidth);
            var yPen = new LineStyle(yAxis.RulerColor ?? theme.AxisLine, axes.LineWidth);
            bool xShown = xAxis.ShowMajorTicks || xAxis.ShowTickLabels;
            bool yShown = yAxis.ShowMajorTicks || yAxis.ShowTickLabels;
            bool xOnTop = xAxis.Position == AxisPosition.Top;
            bool yOnRight = yAxis.Position == AxisPosition.Right;
            double xEdge = xOnTop ? plotArea.Top : plotArea.Bottom;
            double xFarEdge = xOnTop ? plotArea.Bottom : plotArea.Top;
            double yEdge = yOnRight ? plotArea.Right : plotArea.Left;
            double yFarEdge = yOnRight ? plotArea.Left : plotArea.Right;

            if (axes.FrameVisible || xShown)
            {
                context.DrawLine(new Point2D(plotArea.Left, xEdge), new Point2D(plotArea.Right, xEdge), xPen);
            }

            if (axes.FrameVisible || yShown)
            {
                context.DrawLine(new Point2D(yEdge, plotArea.Top), new Point2D(yEdge, plotArea.Bottom), yPen);
            }

            if (axes.FrameVisible)
            {
                context.DrawLine(new Point2D(plotArea.Left, xFarEdge), new Point2D(plotArea.Right, xFarEdge), xPen);
                context.DrawLine(new Point2D(yFarEdge, plotArea.Top), new Point2D(yFarEdge, plotArea.Bottom), yPen);
            }
        }

        // Ticks and tick labels. On a two-sided axes each ruler is tinted like the data it measures,
        // which is the only thing telling a reader which curve belongs to which scale.
        Color? leftTint = TintFor(axes, theme, 0);
        if (axes.Visible)
        {
            DrawXTicks(context, axes, xAxis, plotArea, transform, xTicks, theme);
            DrawYTicks(context, axes, yAxis, plotArea, transform, yTicks, theme, leftTint);
            DrawSideRulers(context, sideRulers, xAxis, plotArea, theme);
        }

        // Axis labels and title. The title outlives `axis off` and the two axis labels do not, which
        // is MATLAB's own split and the reason the title block is drawn either way.
        DrawAxisTitles(context, axes, xAxis, yAxis, plotArea, metrics, leftTint);

        // Legend.
        LegendLayout? legendBounds = axes.Legend.Shown
            ? LegendRenderer.Draw(context, axes, plotArea, content, theme)
            : null;

        // Colorbar (its width was reserved by MeasureDecorations).
        if (axes.Colorbar.Visible)
        {
            ColorbarRenderer.Draw(context, axes, plotArea, content, theme);
        }

        // The bubble legend floats inside the plot area like the legend does, rather than reserving a
        // margin like the colorbar: it explains the data, so it belongs over it.
        if (axes.BubbleLegend.Visible)
        {
            BubbleLegendRenderer.Draw(context, axes, plotArea, content, theme);
        }

        return new AxesRenderInfo(axes, plotArea, transform, legendBounds);
    }

    /// <summary>
    /// Renders a 3D axes' content: the far faces of the coordinate box with grid lines, every plot
    /// implementing <see cref="I3DDrawable"/> projected through the shared camera, and tick/axis
    /// labels along adaptively chosen front edges. 2D-only plots are skipped.
    /// </summary>
    private static void Render3DContent(AxesModel axes, IRenderContext context, ITheme theme, Rect2D plotArea)
    {
        AxisModel xAxis = axes.PrimaryXAxis;
        AxisModel yAxis = axes.PrimaryYAxis;
        AxisModel zAxis = axes.ZAxis;
        DataRange xr = xAxis.Range, yr = yAxis.Range, zr = zAxis.Range;

        // A stored data aspect shapes the box from the spans (daspect); otherwise the box keeps
        // the aspect pbaspect chose. The two writes clear each other, so exactly one is in charge.
        Vector3D boxAspect = axes.DataAspectRatio is { X: > 0, Y: > 0, Z: > 0 } dar
            ? new Vector3D(
                (xr.Max - xr.Min) / dar.X,
                (yr.Max - yr.Min) / dar.Y,
                (zr.Max - zr.Min) / dar.Z)
            : axes.PlotBoxAspect;

        // An axes whose camera is still the angles' to decide projects through the constructor it
        // always did, so an untouched 3D figure is drawn to the same pixel it was before M74. Placing
        // the camera, or asking for perspective, moves it onto the one that takes a camera.
        Projection3D projection = axes.HasAutomaticCameraPlacement
            ? new Projection3D(
                xr, yr, zr, axes.Azimuth, axes.Elevation, plotArea, boxAspect, axes.Roll,
                axes.CameraZoomFactor)
            : new Projection3D(
                xr, yr, zr, plotArea, boxAspect, axes.Roll,
                axes.EffectiveCameraPosition(), axes.EffectiveCameraTarget(), axes.EffectiveCameraUpVector(),
                axes.CameraViewAngle, axes.Projection == ProjectionType.Perspective);

        // Each ruler is budgeted by its edge's run across or up the page (open item 99).
        TickSet xTicks = TickGenerators.For(xAxis).Generate(xr, axes.BudgetFor(xAxis, plotArea.Width, plotArea.Height), xAxis.TickLabelFormat);
        TickSet yTicks = TickGenerators.For(yAxis).Generate(yr, axes.BudgetFor(yAxis, plotArea.Width, plotArea.Height), yAxis.TickLabelFormat);
        TickSet zTicks = TickGenerators.For(zAxis).Generate(zr, axes.BudgetFor(zAxis, plotArea.Width, plotArea.Height), zAxis.TickLabelFormat);

        // The far value of each axis is the one whose face center sits deeper (painter order: the
        // three far faces carry the grid; plots draw over them; labels go on the near edges).
        double CenterDepth(double x, double y, double z) => projection.Project(x, y, z).Depth;
        double xMid = (xr.Min + xr.Max) / 2, yMid = (yr.Min + yr.Max) / 2, zMid = (zr.Min + zr.Max) / 2;
        double xFar = CenterDepth(xr.Min, yMid, zMid) <= CenterDepth(xr.Max, yMid, zMid) ? xr.Min : xr.Max;
        double yFar = CenterDepth(xMid, yr.Min, zMid) <= CenterDepth(xMid, yr.Max, zMid) ? yr.Min : yr.Max;
        double zFar = CenterDepth(xMid, yMid, zr.Min) <= CenterDepth(xMid, yMid, zr.Max) ? zr.Min : zr.Max;
        double xNear = xFar == xr.Min ? xr.Max : xr.Min;
        double yNear = yFar == yr.Min ? yr.Max : yr.Min;

        bool clip3D = axes.Clipping;
        if (clip3D) { context.PushClip(plotArea); }

        LineStyle FramePen(AxisModel ruler) =>
            new(ruler.RulerColor ?? theme.AxisLine, axes.LineWidth);

        LineStyle xFrame = FramePen(xAxis), yFrame = FramePen(yAxis), zFrame = FramePen(zAxis);
        LineStyle gridStyle = axes.Grid.MajorLineStyle;
        GridModel grid = axes.Grid;

        // The box, its grid, the tick labels and the two edge labels are the axes' own furniture, so
        // an invisible axes draws none of them and still draws every plot standing inside them.
        bool decorated = axes.Visible;
        bool gridOn = decorated && grid.Visible;

        void Line3D(double x1, double y1, double z1, double x2, double y2, double z2, LineStyle style) =>
            context.DrawLine(projection.ProjectPoint(x1, y1, z1), projection.ProjectPoint(x2, y2, z2), style);

        // Floor (z = zFar): grid at x and y ticks, each family under its own direction's switch —
        // the same XGrid/YGrid/ZGrid that gate the 2D grid, which is what finally makes `grid off`
        // mean something in 3D.
        if (gridOn && grid.ShowMajorX)
        {
            foreach (Tick t in xTicks.MajorTicks)
            {
                Line3D(t.Value, yr.Min, zFar, t.Value, yr.Max, zFar, gridStyle);
            }
        }

        if (gridOn && grid.ShowMajorY)
        {
            foreach (Tick t in yTicks.MajorTicks)
            {
                Line3D(xr.Min, t.Value, zFar, xr.Max, t.Value, zFar, gridStyle);
            }
        }

        // Back face at x = xFar (spans y and z).
        if (gridOn && grid.ShowMajorY)
        {
            foreach (Tick t in yTicks.MajorTicks)
            {
                Line3D(xFar, t.Value, zr.Min, xFar, t.Value, zr.Max, gridStyle);
            }
        }

        if (gridOn && grid.ShowMajorZ)
        {
            foreach (Tick t in zTicks.MajorTicks)
            {
                Line3D(xFar, yr.Min, t.Value, xFar, yr.Max, t.Value, gridStyle);
            }
        }

        // Back face at y = yFar (spans x and z).
        if (gridOn && grid.ShowMajorX)
        {
            foreach (Tick t in xTicks.MajorTicks)
            {
                Line3D(t.Value, yFar, zr.Min, t.Value, yFar, zr.Max, gridStyle);
            }
        }

        if (gridOn && grid.ShowMajorZ)
        {
            foreach (Tick t in zTicks.MajorTicks)
            {
                Line3D(xr.Min, yFar, t.Value, xr.Max, yFar, t.Value, gridStyle);
            }
        }

        // Outlines of the three far faces.
        if (decorated)
        {
            Line3D(xr.Min, yr.Min, zFar, xr.Max, yr.Min, zFar, xFrame);
            Line3D(xr.Min, yr.Max, zFar, xr.Max, yr.Max, zFar, xFrame);
            Line3D(xr.Min, yr.Min, zFar, xr.Min, yr.Max, zFar, yFrame);
            Line3D(xr.Max, yr.Min, zFar, xr.Max, yr.Max, zFar, yFrame);
            Line3D(xFar, yr.Min, zr.Min, xFar, yr.Min, zr.Max, zFrame);
            Line3D(xFar, yr.Max, zr.Min, xFar, yr.Max, zr.Max, zFrame);
            Line3D(xr.Min, yFar, zr.Min, xr.Min, yFar, zr.Max, zFrame);
            Line3D(xr.Max, yFar, zr.Min, xr.Max, yFar, zr.Max, zFrame);

            // BoxStyle 'full' closes the box: the near face at z = zNear and the one vertical edge the
            // far faces do not reach. 'back' — the default — is exactly the eight edges above.
            if (axes.BoxStyle == Box3DStyle.Full)
            {
                double zNear = zFar == zr.Min ? zr.Max : zr.Min;
                Line3D(xr.Min, yr.Min, zNear, xr.Max, yr.Min, zNear, xFrame);
                Line3D(xr.Min, yr.Max, zNear, xr.Max, yr.Max, zNear, xFrame);
                Line3D(xr.Min, yr.Min, zNear, xr.Min, yr.Max, zNear, yFrame);
                Line3D(xr.Max, yr.Min, zNear, xr.Max, yr.Max, zNear, yFrame);
                Line3D(xNear, yNear, zr.Min, xNear, yNear, zr.Max, zFrame);
            }
        }

        // Sort whole objects by their projected centers. This places image planes behind
        // surfaces above them while childorder preserves explicit painter ordering.
        IReadOnlyList<Color> palette = SeriesPalette.Of(axes, theme);
        IEnumerable<(PlotObject Plot, int Index)> plots = axes.Plots.InDrawOrder().Select((plot, index) => (plot, index));
        if (axes.SortMethod == SortMethodType.Depth)
        {
            plots = plots.OrderBy(item => projection.Project(
                item.Plot.GetXDataBounds().Center, item.Plot.GetYDataBounds().Center,
                item.Plot is IHasZData z ? z.GetZDataBounds().Center : 0).Item2);
        }
        GraphicsGroupIndex? groups = GraphicsGroupIndex.For(axes);
        foreach ((PlotObject plot, int colorIndex) in plots)
        {
            Color seriesColor = SeriesPalette.Resolve(palette, plot, colorIndex);
            if (plot.Visible && plot is I3DDrawable drawable && groups?.Shown(plot) != false)
            {
                var state = new RenderState(
                    new NormalizedCoordinateMapper(plotArea), plotArea, seriesColor,
                    depthSort: axes.SortMethod == SortMethodType.Depth);

                // Everything in this pass shares one clip, so a plot told not to clip lifts it for
                // its own draw and puts it back — the same meaning as the flat path's per-plot push.
                bool unclip = clip3D && !plot.Clipping;
                if (unclip) { context.PopClip(); }
                drawable.Render3D(context, groups?.MatrixFor(plot) is { } moved ? projection.WithModel(moved) : projection, state);
                if (unclip) { context.PushClip(plotArea); }
            }
        }

        // Data-space annotations sit above the plots and are projected through the same camera, which
        // is what lets a `text` label follow the point it names as the box rotates. An annotation that
        // has no 3D form is skipped rather than drawn at a meaningless 2D position.
        var annotationState = new RenderState(
            new NormalizedCoordinateMapper(plotArea), plotArea, theme.AxisLabel,
            depthSort: axes.SortMethod == SortMethodType.Depth);
        foreach (AnnotationObject annotation in axes.Annotations.InDrawOrder())
        {
            if (annotation.Visible && annotation is I3DDrawable projected && groups?.Shown(annotation) != false)
            {
                projected.Render3D(context, groups?.MatrixFor(annotation) is { } moved ? projection.WithModel(moved) : projection, annotationState);
            }
        }

        if (clip3D) { context.PopClip(); }

        // Tick labels along the front-bottom edges (drawn unclipped so they may sit in the margins).
        // A floor label is pushed away from the box along the OTHER floor axis — the screen
        // direction that axis runs as it leaves the box — rather than radially from the floor
        // centre. In the middle of an edge the two agree; at its ends they do not, and that is the
        // whole bug: the x and y rulers meet at the near corner, so a radial push put both corner
        // labels on the identical pixel, and the leftmost vertical edge the z ruler rides is the
        // foot of a floor edge, so the same radial push slid an x label under "-1.5". Splaying each
        // ruler outward along its partner separates them, which is where MATLAB puts them too.
        (double X, double Y) Outward(Point2D from, Point2D to)
        {
            double dx = to.X - from.X;
            double dy = to.Y - from.Y;
            double length = System.Math.Sqrt((dx * dx) + (dy * dy));
            return length < 1e-6 ? (0, 1) : (dx / length, dy / length);
        }

        (double X, double Y) yOut = Outward(
            projection.ProjectPoint(xMid, yFar, zFar), projection.ProjectPoint(xMid, yNear, zFar));
        (double X, double Y) xOut = Outward(
            projection.ProjectPoint(xFar, yMid, zFar), projection.ProjectPoint(xNear, yMid, zFar));

        // Anchoring by octant is what keeps the push honest: the text box then grows away from the
        // box rather than straddling the anchor, so the gap the push asks for is the gap you get.
        void EdgeLabel(string text, Point2D anchor, (double X, double Y) dir, TextStyle style, double push)
        {
            var position = new Point2D(anchor.X + (dir.X * push), anchor.Y + (dir.Y * push));
            context.DrawText(
                text,
                position,
                style,
                dir.X > 0.25 ? HorizontalAlignment.Left
                    : dir.X < -0.25 ? HorizontalAlignment.Right
                    : HorizontalAlignment.Center,
                dir.Y > 0.25 ? VerticalAlignment.Top
                    : dir.Y < -0.25 ? VerticalAlignment.Bottom
                    : VerticalAlignment.Middle);
        }

        if (decorated && xAxis.ShowTickLabels)
        {
            foreach (Tick t in xTicks.MajorTicks)
            {
                EdgeLabel(t.Label, projection.ProjectPoint(t.Value, yNear, zFar), yOut, xAxis.TickLabelStyle, TickLabelPush);
            }
        }

        if (decorated && yAxis.ShowTickLabels)
        {
            foreach (Tick t in yTicks.MajorTicks)
            {
                EdgeLabel(t.Label, projection.ProjectPoint(xNear, t.Value, zFar), xOut, yAxis.TickLabelStyle, TickLabelPush);
            }
        }

        // Z ticks on the leftmost vertical box edge. The push clears the widest floor label that can
        // reach the foot of that edge, so the ruler that shares the corner passes underneath it.
        (double zx, double zy) = LeftmostVerticalEdge(projection, xr, yr, zMid);
        if (decorated && zAxis.ShowTickLabels)
        {
            foreach (Tick t in zTicks.MajorTicks)
            {
                Point2D p = projection.ProjectPoint(zx, zy, t.Value);
                context.DrawText(
                    t.Label,
                    new Point2D(p.X - ZTickLabelPush, p.Y),
                    zAxis.TickLabelStyle,
                    HorizontalAlignment.Right,
                    VerticalAlignment.Middle);
            }
        }

        // Each ruler's power of ten, once, beyond its labels' far end: past the high end of a floor
        // ruler and above the top of the z ruler (open item 97).
        if (decorated && xAxis.ShowTickLabels && xAxis.ExponentMark(xTicks.Exponent).Length > 0)
        {
            EdgeLabel(xAxis.ExponentMark(xTicks.Exponent), projection.ProjectPoint(xr.Max, yNear, zFar), yOut, xAxis.TickLabelStyle, TickLabelPush * 3);
        }

        if (decorated && yAxis.ShowTickLabels && yAxis.ExponentMark(yTicks.Exponent).Length > 0)
        {
            EdgeLabel(yAxis.ExponentMark(yTicks.Exponent), projection.ProjectPoint(xNear, yr.Max, zFar), xOut, yAxis.TickLabelStyle, TickLabelPush * 3);
        }

        if (decorated && zAxis.ShowTickLabels && zAxis.ExponentMark(zTicks.Exponent).Length > 0)
        {
            Point2D top = projection.ProjectPoint(zx, zy, zr.Max);
            double rise = context.MeasureText("0", zAxis.TickLabelStyle).Height;
            context.DrawText(
                zAxis.ExponentMark(zTicks.Exponent),
                new Point2D(top.X - ZTickLabelPush, top.Y - rise),
                zAxis.TickLabelStyle,
                HorizontalAlignment.Right,
                VerticalAlignment.Bottom);
        }

        // Axis titles at the edge midpoints, pushed further out than the tick labels.
        if (xAxis.LabelShown(decorated) && !string.IsNullOrEmpty(xAxis.Label))
        {
            EdgeLabel(xAxis.Label, projection.ProjectPoint(xMid, yNear, zFar), yOut, xAxis.LabelStyle, AxisTitlePush);
        }

        if (yAxis.LabelShown(decorated) && !string.IsNullOrEmpty(yAxis.Label))
        {
            EdgeLabel(yAxis.Label, projection.ProjectPoint(xNear, yMid, zFar), xOut, yAxis.LabelStyle, AxisTitlePush);
        }

        if (zAxis.LabelShown(decorated) && !string.IsNullOrEmpty(zAxis.Label))
        {
            Point2D p = projection.ProjectPoint(zx, zy, zMid);
            context.DrawText(
                zAxis.Label,
                new Point2D(p.X - 34, p.Y),
                zAxis.LabelStyle,
                HorizontalAlignment.Center,
                VerticalAlignment.Bottom,
                rotationDegrees: -90);
        }
    }

    /// <summary>
    /// Renders a polar axes: the rings of the r ruler, the spokes of the θ ruler, their labels, and
    /// every plot mapped through the angular transform. Nothing here is a new kind of plot — a line
    /// drawn on a polar axes is the same <see cref="IDrawable"/> handed a different mapper, which is
    /// what makes the whole angular family cost one rendering branch between them.
    /// </summary>
    private static void RenderPolarContent(AxesModel axes, IRenderContext context, ITheme theme, Rect2D plotArea)
    {
        AxisModel rAxis = axes.RAxis;
        AxisModel thetaAxis = axes.ThetaAxis;
        var polar = PolarTransform.Create(axes, plotArea);

        const double ToRadians = System.Math.PI / 180;
        TickSet rTicks = TickGenerators.For(rAxis)
            .Generate(rAxis.Range, rAxis.TargetMajorTickCount, rAxis.TickLabelFormat);
        IReadOnlyList<double> spokes = PolarSpokes.Degrees(thetaAxis);

        DataRange turn = thetaAxis.Range;
        double startRadians = turn.Min * System.Math.PI / 180;
        double endRadians = turn.Max * System.Math.PI / 180;

        var frameStyle = new LineStyle(theme.AxisLine, 1);
        LineStyle gridStyle = axes.Grid.MajorLineStyle;

        bool clipPolar = axes.Clipping;
        if (clipPolar) { context.PushClip(plotArea); }

        // Rings at the r ticks, drawn as arcs over whatever slice of the turn the θ limits allow. The
        // outermost one is the chart's frame and is drawn in the frame ink whether the grid is on.
        // The rings answer to RGrid and the spokes to ThetaGrid: a polar axes has two rulers and two
        // switches, and neither one draws the other's lines.
        LineStyle minorStyle = axes.Grid.MinorLineStyle;
        if (axes.Grid.Visible)
        {
            if (axes.Grid.ShowMinorR)
            {
                foreach (double value in rTicks.MinorTicks)
                {
                    double radius = polar.RadiusToPixels(value);
                    if (radius > 0.5 && radius < polar.PixelRadius - 0.5)
                    {
                        DrawArc(context, polar, radius, startRadians, endRadians, minorStyle);
                    }
                }
            }

            // A minor spoke sits midway between each neighbouring pair of major ones, which is what a
            // ruler with no minor tick values of its own can honestly offer on a circle.
            if (axes.Grid.ShowMinorTheta)
            {
                for (int i = 0; i + 1 < spokes.Count; i++)
                {
                    double midway = (spokes[i] + spokes[i + 1]) / 2;
                    context.DrawLine(polar.Center, polar.Rim(midway * ToRadians, polar.PixelRadius), minorStyle);
                }
            }

            if (axes.Grid.ShowMajorR)
            {
                foreach (Tick tick in rTicks.MajorTicks)
                {
                    double radius = polar.RadiusToPixels(tick.Value);
                    if (radius > 0.5 && radius < polar.PixelRadius - 0.5)
                    {
                        DrawArc(context, polar, radius, startRadians, endRadians, gridStyle);
                    }
                }
            }

            if (axes.Grid.ShowMajorTheta)
            {
                foreach (double angle in spokes)
                {
                    context.DrawLine(polar.Center, polar.Rim(angle * ToRadians, polar.PixelRadius), gridStyle);
                }
            }
        }

        DrawArc(context, polar, polar.PixelRadius, startRadians, endRadians, frameStyle);

        // A partial turn is a wedge, so its two straight edges belong to the frame as much as the arc.
        if (System.Math.Abs(turn.Max - turn.Min) < 359.999)
        {
            context.DrawLine(polar.Center, polar.Rim(startRadians, polar.PixelRadius), frameStyle);
            context.DrawLine(polar.Center, polar.Rim(endRadians, polar.PixelRadius), frameStyle);
        }

        // Plot content, mapped through the angular transform. Every plot on the axes is drawn this way:
        // an axes is polar or it is not, and a chart cannot be half in one coordinate system.
        IReadOnlyList<Color> palette = SeriesPalette.Of(axes, theme);
        int colorIndex = 0;
        GraphicsGroupIndex? groups = GraphicsGroupIndex.For(axes);
        foreach (PlotObject plot in axes.Plots.InDrawOrder())
        {
            Color seriesColor = SeriesPalette.Resolve(palette, plot, colorIndex);
            colorIndex++;

            if (plot.Visible && plot is IDrawable drawable && groups?.Shown(plot) != false)
            {
                bool unclip = clipPolar && !plot.Clipping;
                if (unclip) { context.PopClip(); }
                drawable.Render(context, new RenderState(polar, plotArea, seriesColor));
                if (unclip) { context.PushClip(plotArea); }
            }
        }

        DrawAnnotations(axes.Annotations, context, polar, plotArea, theme);

        if (clipPolar) { context.PopClip(); }

        // Labels last and unclipped: the angle labels stand outside the rim by design.
        if (thetaAxis.ShowTickLabels)
        {
            for (int i = 0; i < spokes.Count; i++)
            {
                Point2D at = polar.Rim(spokes[i] * ToRadians, polar.PixelRadius * 1.06);
                context.DrawText(
                    PolarSpokes.Label(thetaAxis, axes.ThetaAxisUnits, spokes[i], i),
                    at,
                    thetaAxis.TickLabelStyle,
                    HorizontalAlignment.Center,
                    VerticalAlignment.Middle);
            }
        }

        // The r labels run along one spoke rather than around the rim, so they read as one scale.
        if (rAxis.ShowTickLabels)
        {
            double along = axes.RAxisLocation * System.Math.PI / 180;
            foreach (Tick tick in rTicks.MajorTicks)
            {
                double radius = polar.RadiusToPixels(tick.Value);
                if (radius <= 0.5 || radius > polar.PixelRadius + 0.5)
                {
                    continue;
                }

                Point2D at = polar.Rim(along, radius);
                context.DrawText(
                    tick.Label,
                    new Point2D(at.X, at.Y - 2),
                    rAxis.TickLabelStyle,
                    HorizontalAlignment.Center,
                    VerticalAlignment.Bottom,
                    rAxis.DrawnTickLabelAngle);
            }
        }
    }

    /// <summary>Strokes a circle, or the arc of one, as a polyline fine enough to read as round.</summary>
    private static void DrawArc(
        IRenderContext context,
        PolarTransform polar,
        double pixelRadius,
        double startRadians,
        double endRadians,
        LineStyle style)
    {
        double sweep = endRadians - startRadians;
        int steps = System.Math.Max(12, (int)System.Math.Ceiling(System.Math.Abs(sweep) / (System.Math.PI / 90)));
        var points = new Point2D[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            points[i] = polar.Rim(startRadians + (sweep * i / steps), pixelRadius);
        }

        context.DrawPolyline(points, style);
    }

    /// <summary>Picks the vertical box edge that projects leftmost on screen, for the Z scale.</summary>
    private static (double X, double Y) LeftmostVerticalEdge(Projection3D projection, DataRange xr, DataRange yr, double zMid)
    {
        (double X, double Y) best = (xr.Min, yr.Min);
        double bestPx = double.PositiveInfinity;
        foreach ((double x, double y) in new[] { (xr.Min, yr.Min), (xr.Min, yr.Max), (xr.Max, yr.Min), (xr.Max, yr.Max) })
        {
            double px = projection.ProjectPoint(x, y, zMid).X;
            if (px < bestPx)
            {
                bestPx = px;
                best = (x, y);
            }
        }

        return best;
    }

    /// <summary>
    /// Shrinks a plot rectangle to a centered sub-rectangle whose pixels-per-unit are equal on both
    /// axes, so that a data circle maps to a pixel circle. Spans are taken in scale-forward space so
    /// the result is correct for linear axes (the intended use); a degenerate span leaves it unchanged.
    /// </summary>
    private static Rect2D SquareForEqualAspect(
        Rect2D plotArea, AxisModel xAxis, AxisModel yAxis, double unitX = 1, double unitY = 1)
    {
        IScaleTransform xScale = ScaleTransforms.For(xAxis.Scale);
        IScaleTransform yScale = ScaleTransforms.For(yAxis.Scale);
        double xLen = System.Math.Abs(xScale.Forward(xAxis.Range.Max) - xScale.Forward(xAxis.Range.Min)) / unitX;
        double yLen = System.Math.Abs(yScale.Forward(yAxis.Range.Max) - yScale.Forward(yAxis.Range.Min)) / unitY;
        if (!(xLen > 0) || !(yLen > 0) || plotArea.Width <= 0 || plotArea.Height <= 0)
        {
            return plotArea;
        }

        double scale = System.Math.Min(plotArea.Width / xLen, plotArea.Height / yLen);
        double w = scale * xLen;
        double h = scale * yLen;
        double x = plotArea.X + ((plotArea.Width - w) / 2.0);
        double y = plotArea.Y + ((plotArea.Height - h) / 2.0);
        return new Rect2D(x, y, w, h);
    }

    /// <summary>
    /// A Y ruler drawn outside the right edge of the plot area (yyaxis' second side), together with
    /// what it needs from the layout: its ticks, how wide its labels are, and how far out it sits.
    /// </summary>
    private readonly record struct SideRuler(
        AxisModel Axis,
        TickSet Ticks,
        double TickWidth,
        double LabelHeight,
        double Offset,
        Color? Tint);

    /// <summary>
    /// Measures the rulers after the first, stacking them outward from the plot area's right edge.
    /// An axes with one Y ruler — every figure that has never seen yyaxis — measures nothing here and
    /// lays out exactly as it did before.
    /// </summary>
    private static IReadOnlyList<SideRuler> MeasureSideRulers(AxesModel axes, IRenderContext context, ITheme theme, double plotHeight)
    {
        if (axes.YAxes.Count < 2 || axes.Is3D || axes.IsPolar)
        {
            return Array.Empty<SideRuler>();
        }

        var rulers = new List<SideRuler>(axes.YAxes.Count - 1);
        double offset = 0;
        for (int i = 1; i < axes.YAxes.Count; i++)
        {
            AxisModel axis = axes.YAxes[i];
            TickSet ticks = TickGenerators.For(axis).Generate(axis.Range, axes.BudgetFor(axis, 0, plotHeight), axis.TickLabelFormat);

            double tickWidth = 0;
            if (axis.ShowTickLabels)
            {
                foreach (Tick tick in ticks.MajorTicks)
                {
                    Size2D size = context.MeasureText(tick.Label, axis.TickLabelStyle);
                    tickWidth = System.Math.Max(tickWidth, RotatedExtent(size, axis.DrawnTickLabelAngle, horizontal: true));
                }
            }

            double labelHeight = string.IsNullOrEmpty(axis.Label)
                ? 0
                : context.MeasureText(axis.Label, axis.LabelStyle).Height;

            rulers.Add(new SideRuler(axis, ticks, tickWidth, labelHeight, offset, TintFor(axes, theme, i)));

            offset += TickLength + LabelPadding + tickWidth;
            if (labelHeight > 0)
            {
                offset += LabelPadding + labelHeight;
            }
        }

        return rulers;
    }

    /// <summary>
    /// The colour a Y ruler takes on a two-sided axes: the series colour of the first plot bound to it,
    /// found the same way <see cref="DrawPlots"/> hands colours out so the ruler and its curve agree.
    /// Null on a one-ruler axes, where the theme's ink is right and nothing should change.
    /// </summary>
    private static Color? TintFor(AxesModel axes, ITheme theme, int yAxisIndex)
    {
        if (axes.YAxes.Count < 2)
        {
            return null;
        }

        IReadOnlyList<Color> palette = SeriesPalette.Of(axes, theme);
        if (palette.Count == 0)
        {
            return null;
        }

        int colorIndex = 0;
        foreach (PlotObject plot in axes.Plots.InDrawOrder())
        {
            if (axes.GetYAxisFor(plot) == axes.YAxes[yAxisIndex])
            {
                return SeriesPalette.Resolve(palette, plot, colorIndex);
            }

            colorIndex++;
        }

        return null;
    }

    /// <summary>Draws the rulers outside the right edge: ticks, labels, and each one's axis label.</summary>
    private static void DrawSideRulers(
        IRenderContext context,
        IReadOnlyList<SideRuler> rulers,
        AxisModel xAxis,
        Rect2D plotArea,
        ITheme theme)
    {
        foreach (SideRuler ruler in rulers)
        {
            var transform = AxisTransform.Create(plotArea, xAxis, ruler.Axis);
            double edge = plotArea.Right + ruler.Offset;
            var tickStyle = new LineStyle(ruler.Tint ?? theme.AxisLine, 1);

            foreach (Tick tick in ruler.Ticks.MajorTicks)
            {
                double py = transform.DataToPixelY(tick.Value);
                if (ruler.Axis.ShowMajorTicks)
                {
                    context.DrawLine(new Point2D(edge, py), new Point2D(edge + TickLength, py), tickStyle);
                }

                if (ruler.Axis.ShowTickLabels)
                {
                    context.DrawText(
                        tick.Label,
                        new Point2D(edge + TickLength + LabelPadding, py),
                        Tinted(ruler.Axis.TickLabelStyle, ruler.Tint),
                        HorizontalAlignment.Left,
                        VerticalAlignment.Middle,
                        ruler.Axis.DrawnTickLabelAngle);
                }
            }

            // Its labels' power of ten, above its top as on the left ruler (open item 97).
            if (ruler.Axis.ShowTickLabels && ruler.Axis.ExponentMark(ruler.Ticks.Exponent).Length > 0)
            {
                context.DrawText(
                    ruler.Axis.ExponentMark(ruler.Ticks.Exponent),
                    new Point2D(edge, plotArea.Top - LabelPadding),
                    Tinted(ruler.Axis.TickLabelStyle, ruler.Tint),
                    HorizontalAlignment.Left,
                    VerticalAlignment.Bottom);
            }

            if (!string.IsNullOrEmpty(ruler.Axis.Label))
            {
                // Turned the other way from the left-hand label, so both read from inside the figure.
                double x = edge + TickLength + LabelPadding + ruler.TickWidth + LabelPadding;
                context.DrawText(
                    ruler.Axis.Label,
                    new Point2D(x, plotArea.CenterY),
                    Tinted(ruler.Axis.LabelStyle, ruler.Tint),
                    HorizontalAlignment.Center,
                    VerticalAlignment.Bottom,
                    rotationDegrees: 90);
            }
        }
    }

    /// <summary>Maps normalized figure fractions onto a device rectangle within the content area.</summary>
    private static Rect2D DeviceRect(Rect2D content, Rect2D normalized) => new(
        content.X + (normalized.X * content.Width),
        content.Y + (normalized.Y * content.Height),
        normalized.Width * content.Width,
        normalized.Height * content.Height);

    /// <summary>Grows a rectangle by a margin on each side — the inverse of <c>Deflate</c>.</summary>
    private static Rect2D Inflate(Rect2D rect, Thickness margins) => new(
        rect.X - margins.Left,
        rect.Y - margins.Top,
        rect.Width + margins.Horizontal,
        rect.Height + margins.Vertical);

    /// <summary>The same text style in another colour, or unchanged when there is no tint.</summary>
    private static TextStyle Tinted(TextStyle style, Color? tint) =>
        tint is { } color ? style.WithColor(color) : style;

    /// <summary>Text measurements that drive both the plot-area margins and the label placement.</summary>
    private readonly record struct DecorationMetrics(
        Thickness Margins,
        double YTickWidth,
        double XTickHeight,
        double YLabelHeight,
        double XLabelHeight,
        double XTickOutward,
        double YTickOutward,
        double ExtrasRight = 0)
    {
        /// <summary>
        /// The part of the margins that text claimed, which is what MATLAB's <c>TightInset</c>
        /// reports. A colorbar and the rulers <c>yyaxis</c> stands outside the right edge also push
        /// the plot area in, but they are objects rather than the axes' own decoration, so MATLAB
        /// leaves them out and so does this.
        /// </summary>
        public Thickness TightInset => new(
            Margins.Left, Margins.Top, System.Math.Max(0, Margins.Right - ExtrasRight), Margins.Bottom);
    }

    private static DecorationMetrics MeasureDecorations(
        AxesModel axes,
        IRenderContext context,
        AxisModel xAxis,
        AxisModel yAxis,
        TickSet xTicks,
        TickSet yTicks,
        IReadOnlyList<SideRuler> sideRulers,
        Rect2D outer)
    {
        double left = EdgePadding;
        double bottom = EdgePadding;
        double top = EdgePadding;
        double right = EdgePadding + 4;

        // A polar axes has no Cartesian rulers to make room for; the circle keeps its own margin for
        // the angle labels. Reserving space here would push the chart off-centre for nothing.
        if (axes.IsPolar)
        {
            if (!string.IsNullOrEmpty(axes.Title))
            {
                top += context.MeasureText(axes.Title, axes.TitleStyle).Height + LabelPadding;
            }

            if (!string.IsNullOrEmpty(axes.Subtitle))
            {
                top += context.MeasureText(axes.Subtitle, axes.SubtitleStyle).Height + LabelPadding;
            }

            Thickness polarBar = ColorbarRenderer.MeasureReserved(axes, context);
            left += polarBar.Left;
            top += polarBar.Top;
            right += polarBar.Right;
            bottom += polarBar.Bottom;
            return new DecorationMetrics(
                new Thickness(left, top, right, bottom), 0, 0, 0, 0, 0, 0, polarBar.Right);
        }

        // The margins a ruler's ticks and text claim land on whichever edge the ruler sits on —
        // XAxisLocation 'top' moves the whole x band up, YAxisLocation 'right' moves the y band
        // over. The tick reservation is only the outward reach: inward ticks cost no margin. The
        // fraction-based tick length is resolved against the outer rectangle because the plot area
        // does not exist yet; the few pixels of overshoot are accepted.
        double xTickOutward = TickExtents(xAxis, ResolveTickLength(xAxis, outer)).Outward;
        double yTickOutward = TickExtents(yAxis, ResolveTickLength(yAxis, outer)).Outward;
        bool xOnTop = xAxis.Position == AxisPosition.Top;
        bool yOnRight = yAxis.Position == AxisPosition.Right;

        // Furniture that is not drawn claims no margin either, so `axis off` hands the plot box the
        // room the ticks and labels were holding — which is most of the point of saying it.
        bool decorated = axes.Visible;

        double yTickWidth = 0;
        if (decorated && yAxis.ShowTickLabels)
        {
            foreach (Tick tick in yTicks.MajorTicks)
            {
                Size2D size = context.MeasureText(tick.Label, yAxis.TickLabelStyle);
                yTickWidth = System.Math.Max(yTickWidth, RotatedExtent(size, yAxis.DrawnTickLabelAngle, horizontal: true));
            }

            if (yOnRight)
            {
                right += yTickWidth + yTickOutward + LabelPadding;
            }
            else
            {
                left += yTickWidth + yTickOutward + LabelPadding;
            }
        }

        double yLabelHeight = 0;
        if (yAxis.LabelShown(decorated) && !string.IsNullOrEmpty(yAxis.Label))
        {
            yLabelHeight = context.MeasureText(yAxis.Label, yAxis.LabelStyle).Height;
            if (yOnRight)
            {
                right += yLabelHeight + LabelPadding;
            }
            else
            {
                left += yLabelHeight + LabelPadding;
            }
        }

        // R2025b turns a crowded horizontal ruler's labels by itself (open item 126): the angle follows
        // the closest ticks' spacing across the plot box this layout gives, whose width the x labels
        // do not change.
        if (xAxis.TickLabelAngleAuto)
        {
            xAxis.ChosenTickLabelAngle = decorated && xAxis.ShowTickLabels && !axes.Is3D
                ? ChooseTickLabelAngle(axes, xAxis, xTicks, outer, left, right)
                : 0;
        }

        double xTickHeight = 0;
        if (decorated && xAxis.ShowTickLabels)
        {
            // Upright labels are all one line tall, so one measurement answers for the row. A rotated
            // one stands as tall as its longest text is wide, so the row has to be measured.
            if (xAxis.DrawnTickLabelAngle == 0)
            {
                xTickHeight = context.MeasureText("0", xAxis.TickLabelStyle).Height;
            }
            else
            {
                foreach (Tick tick in xTicks.MajorTicks)
                {
                    Size2D size = context.MeasureText(tick.Label, xAxis.TickLabelStyle);
                    xTickHeight = System.Math.Max(xTickHeight, RotatedExtent(size, xAxis.DrawnTickLabelAngle, horizontal: false));
                }
            }

            if (xOnTop)
            {
                top += xTickHeight + xTickOutward + LabelPadding;
            }
            else
            {
                bottom += xTickHeight + xTickOutward + LabelPadding;
            }
        }

        double xLabelHeight = 0;
        if (xAxis.LabelShown(decorated) && !string.IsNullOrEmpty(xAxis.Label))
        {
            xLabelHeight = context.MeasureText(xAxis.Label, xAxis.LabelStyle).Height;
            if (xOnTop)
            {
                top += xLabelHeight + LabelPadding;
            }
            else
            {
                bottom += xLabelHeight + LabelPadding;
            }
        }

        if (!string.IsNullOrEmpty(axes.Title))
        {
            top += context.MeasureText(axes.Title, axes.TitleStyle).Height + LabelPadding;
        }

        // The subtitle sits between the title and the plot area, so it needs its own band whether or
        // not there is a title above it — subtitle() on an untitled axes is legal and must still fit.
        if (!string.IsNullOrEmpty(axes.Subtitle))
        {
            top += context.MeasureText(axes.Subtitle, axes.SubtitleStyle).Height + LabelPadding;
        }

        // The rulers yyaxis put outside the right edge were measured already; their stacked width is
        // what the plot area has to give up so the outermost one's label still fits on the page.
        double extrasRight = 0;
        if (sideRulers.Count > 0)
        {
            SideRuler last = sideRulers[^1];
            extrasRight += last.Offset + TickLength + LabelPadding + last.TickWidth
                + (last.LabelHeight > 0 ? LabelPadding + last.LabelHeight : 0);
        }

        // A colorbar reserves its band on whichever side it stands, so the three other sides are
        // added straight to the margins and only the right one joins the stack of side rulers.
        Thickness colorbar = ColorbarRenderer.MeasureReserved(axes, context);
        left += colorbar.Left;
        top += colorbar.Top;
        bottom += colorbar.Bottom;
        extrasRight += colorbar.Right;
        right += extrasRight;

        return new DecorationMetrics(
            new Thickness(left, top, right, bottom),
            yTickWidth,
            xTickHeight,
            yLabelHeight,
            xLabelHeight,
            xTickOutward,
            yTickOutward,
            extrasRight);
    }

    /// <summary>
    /// The angle a horizontal ruler's labels turn to on their own (open item 126): the closest ticks'
    /// spacing across the plot box the margins leave, against the widest label and the line height.
    /// </summary>
    private static double ChooseTickLabelAngle(
        AxesModel axes, AxisModel xAxis, TickSet xTicks, Rect2D outer, double left, double right)
    {
        Thickness kept = axes.MarginsWithin(new Thickness(left, 0, right, 0), outer);
        double width = outer.Width - kept.Left - kept.Right;
        return TickLabelTurn.ForLabels(
            [.. xTicks.MajorTicks.Select(static t => t.Label)], xTicks.MajorTicks.Select(static t => t.Value), xAxis.Range, outer.X + kept.Left,
            width, xAxis.Scale == AxisScaleType.Logarithmic, xAxis.TickLabelStyle, !axes.FontSizeManual, xAxis.RulerCategories is not null);
    }

    /// <summary>
    /// The pixel length of one ruler's tick marks: the fixed five pixels every figure has always
    /// had when the ruler never chose one, or MATLAB's fraction of the longest side of the given
    /// reference rectangle when it did.
    /// </summary>
    private static double ResolveTickLength(AxisModel axis, Rect2D reference) =>
        axis.TickLength is { } chosen
            ? System.Math.Max(reference.Width, reference.Height) * System.Math.Max(0, chosen.X)
            : TickLength;

    /// <summary>How far a ruler's ticks reach outward and inward from its axis line (MATLAB TickDir).</summary>
    private static (double Outward, double Inward) TickExtents(AxisModel axis, double length) =>
        axis.TickDirection switch
        {
            Core.Model.TickDirection.In => (0, length),
            Core.Model.TickDirection.Both => (length, length),
            _ => (length, 0),
        };

    /// <summary>
    /// How much room a text run takes along one device direction once it is rotated — the bounding box
    /// of the turned rectangle, which is what the margin has to reserve.
    /// </summary>
    private static double RotatedExtent(Size2D size, double angleDegrees, bool horizontal)
    {
        if (angleDegrees == 0)
        {
            return horizontal ? size.Width : size.Height;
        }

        double radians = angleDegrees * System.Math.PI / 180;
        double cos = System.Math.Abs(System.Math.Cos(radians));
        double sin = System.Math.Abs(System.Math.Sin(radians));
        return horizontal
            ? (size.Width * cos) + (size.Height * sin)
            : (size.Width * sin) + (size.Height * cos);
    }

    private static void DrawGrid(
        IRenderContext context,
        GridModel grid,
        Rect2D plotArea,
        AxisTransform transform,
        TickSet xTicks,
        TickSet yTicks)
    {
        if (!grid.Visible)
        {
            return;
        }

        context.PushClip(plotArea);

        if (grid.ShowMinorX)
        {
            foreach (double v in xTicks.MinorTicks)
            {
                double px = transform.DataToPixelX(v);
                context.DrawLine(new Point2D(px, plotArea.Top), new Point2D(px, plotArea.Bottom), grid.MinorLineStyle);
            }
        }

        if (grid.ShowMinorY)
        {
            foreach (double v in yTicks.MinorTicks)
            {
                double py = transform.DataToPixelY(v);
                context.DrawLine(new Point2D(plotArea.Left, py), new Point2D(plotArea.Right, py), grid.MinorLineStyle);
            }
        }

        if (grid.ShowMajorX)
        {
            foreach (Tick tick in xTicks.MajorTicks)
            {
                double px = transform.DataToPixelX(tick.Value);
                context.DrawLine(new Point2D(px, plotArea.Top), new Point2D(px, plotArea.Bottom), grid.MajorLineStyle);
            }
        }

        if (grid.ShowMajorY)
        {
            foreach (Tick tick in yTicks.MajorTicks)
            {
                double py = transform.DataToPixelY(tick.Value);
                context.DrawLine(new Point2D(plotArea.Left, py), new Point2D(plotArea.Right, py), grid.MajorLineStyle);
            }
        }

        context.PopClip();
    }

    private static void DrawPlots(AxesModel axes, IRenderContext context, Rect2D plotArea, ITheme theme)
    {
        IReadOnlyList<Color> palette = SeriesPalette.Of(axes, theme);
        int colorIndex = 0;

        // The clip is pushed per plot rather than around the loop, because MATLAB's Clipping is a
        // property of each object: a series told not to clip draws past the plot box while its
        // neighbours stay inside it, and the draw order between them is unchanged.
        bool clipPlots = axes.Clipping;
        GraphicsGroupIndex? groups = GraphicsGroupIndex.For(axes);
        foreach (PlotObject plot in axes.Plots.InDrawOrder())
        {
            Color seriesColor = SeriesPalette.Resolve(palette, plot, colorIndex);
            colorIndex++;

            // A member of a hidden group keeps its own Visible and is not drawn (open item 296).
            if (!plot.Visible || groups?.Shown(plot) == false)
            {
                continue;
            }

            double[,]? moved = groups?.MatrixFor(plot);

            AxisModel xAxis = axes.GetXAxisFor(plot);
            AxisModel yAxis = axes.GetYAxisFor(plot);
            bool clip = clipPlots && plot.Clipping;
            if (plot is not IDrawable drawable)
            {
                // A surface in a flat axes is drawn from straight above (open item 167).
                if (plot is I3DDrawable { DrawsInFlatAxes: true } flat && FlatProjection(axes, xAxis, yAxis, plotArea) is { } above)
                {
                    if (clip) { context.PushClip(plotArea); }
                    flat.Render3D(context, moved is null ? above : above.WithModel(moved), new RenderState(new NormalizedCoordinateMapper(plotArea), plotArea, seriesColor, depthSort: false));
                    if (clip) { context.PopClip(); }
                }

                continue;
            }

            ICoordinateMapper transform = AxisTransform.Create(plotArea, xAxis, yAxis);
            if (moved is not null)
            {
                transform = new GroupMatrixMapper(transform, moved); // drawn where the matrix puts it (open item 296)
            }

            var state = new RenderState(transform, plotArea, seriesColor);

            if (clip) { context.PushClip(plotArea); }
            drawable.Render(context, state);
            if (clip) { context.PopClip(); }
        }
    }

    /// <summary>
    /// The camera a flat axes sees a 3D object through: <c>view(0, 90)</c> with a box shaped like the
    /// plot area, so x and y land where the 2D rulers put them. A log ruler is read in decades
    /// (<see cref="Projection3D.WithLogarithmicRulers"/>), which is what puts a surface beside one
    /// where that ruler's ticks are (open item 314, ADR 0361); it used to go undrawn. A log ruler
    /// whose range reaches zero has no decades, and there is no camera.
    /// </summary>
    private static Projection3D? FlatProjection(AxesModel axes, AxisModel xAxis, AxisModel yAxis, Rect2D plotArea)
    {
        bool logX = xAxis.Scale == AxisScaleType.Logarithmic;
        bool logY = yAxis.Scale == AxisScaleType.Logarithmic;
        if (plotArea.Width <= 0 || plotArea.Height <= 0
            || (logX && !(xAxis.Range.Min > 0 && xAxis.Range.Max > 0))
            || (logY && !(yAxis.Range.Min > 0 && yAxis.Range.Max > 0)))
        {
            return null;
        }

        // A reversed ruler is a range read from its far end, which the projection takes as it is.
        DataRange xr = xAxis.Inverted ? new DataRange(xAxis.Range.Max, xAxis.Range.Min) : xAxis.Range;
        DataRange yr = yAxis.Inverted ? new DataRange(yAxis.Range.Max, yAxis.Range.Min) : yAxis.Range;
        double side = System.Math.Min(plotArea.Width, plotArea.Height);
        var above = new Projection3D(
            xr, yr, axes.ZAxis.Range, 0, 90, plotArea, new Vector3D(plotArea.Width, plotArea.Height, side));
        return logX || logY ? above.WithLogarithmicRulers(logX, logY) : above;
    }

    private static void DrawAnnotations(
        GraphObjectCollection<AnnotationObject> annotations,
        IRenderContext context,
        ICoordinateMapper mapper,
        Rect2D area,
        ITheme theme,
        bool clipped = false,
        bool onlyUnclipped = false)
    {
        if (annotations.Count == 0)
        {
            return;
        }

        // Annotations without an explicit color use the theme's label ink so they read in any theme.
        var state = new RenderState(mapper, area, theme.AxisLabel);

        // A text in an axes may be a group's member: hidden with it, moved by its matrix (open item 296).
        GraphicsGroupIndex? groups = annotations[0].Parent is AxesModel owner ? GraphicsGroupIndex.For(owner) : null;
        foreach (AnnotationObject annotation in annotations.InDrawOrder())
        {
            // Under a clip, the ones that ignore it wait for the pass that follows without one.
            if ((clipped && annotation.IgnoresAxesClip) || (onlyUnclipped && !annotation.IgnoresAxesClip))
            {
                continue;
            }

            if (annotation.Visible && annotation is IDrawable drawable && groups?.Shown(annotation) != false)
            {
                drawable.Render(context, groups?.MatrixFor(annotation) is { } moved
                    ? new RenderState(new GroupMatrixMapper(mapper, moved), area, theme.AxisLabel)
                    : state);
            }
        }
    }

    private static void DrawXTicks(
        IRenderContext context,
        AxesModel axes,
        AxisModel xAxis,
        Rect2D plotArea,
        AxisTransform transform,
        TickSet xTicks,
        ITheme theme)
    {
        if (!xAxis.ShowMajorTicks && !xAxis.ShowTickLabels)
        {
            return;
        }

        bool onTop = xAxis.Position == AxisPosition.Top;
        double edge = onTop ? plotArea.Top : plotArea.Bottom;
        double sign = onTop ? -1 : 1;
        (double outward, double inward) = TickExtents(xAxis, ResolveTickLength(xAxis, plotArea));
        var tickStyle = new LineStyle(xAxis.RulerColor ?? theme.AxisLine, axes.LineWidth);
        TextStyle labelStyle = Tinted(xAxis.TickLabelStyle, xAxis.RulerColor);
        foreach (Tick tick in xTicks.MajorTicks)
        {
            double px = transform.DataToPixelX(tick.Value);
            if (xAxis.ShowMajorTicks)
            {
                context.DrawLine(
                    new Point2D(px, edge - (sign * inward)),
                    new Point2D(px, edge + (sign * outward)),
                    tickStyle);
            }

            if (xAxis.ShowTickLabels)
            {
                // A rotated label hangs off one end instead of straddling the tick, so the end nearest
                // the axis is the one pinned to it — otherwise the text swings across the plot.
                double angle = xAxis.DrawnTickLabelAngle;
                context.DrawText(
                    tick.Label,
                    new Point2D(px, edge + (sign * (outward + LabelPadding))),
                    labelStyle,
                    angle == 0 ? HorizontalAlignment.Center : angle > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    angle != 0 ? VerticalAlignment.Middle : onTop ? VerticalAlignment.Bottom : VerticalAlignment.Top,
                    angle);
            }
        }

        // Labels written over a power of ten say which once, at the ruler's far end beyond them, as
        // R2025b does (open item 97); the TeX the text is drawn through raises the power.
        if (xAxis.ShowTickLabels && xAxis.ExponentMark(xTicks.Exponent).Length > 0)
        {
            double below = outward + LabelPadding + context.MeasureText("0", labelStyle).Height;
            context.DrawText(
                xAxis.ExponentMark(xTicks.Exponent),
                new Point2D(plotArea.Right, edge + (sign * below)),
                labelStyle,
                HorizontalAlignment.Right,
                onTop ? VerticalAlignment.Bottom : VerticalAlignment.Top);
        }
    }

    private static void DrawYTicks(
        IRenderContext context,
        AxesModel axes,
        AxisModel yAxis,
        Rect2D plotArea,
        AxisTransform transform,
        TickSet yTicks,
        ITheme theme,
        Color? tint)
    {
        if (!yAxis.ShowMajorTicks && !yAxis.ShowTickLabels)
        {
            return;
        }

        // A ruler color a script chose outranks the yyaxis series tint: the script spoke last.
        Color? ink = yAxis.RulerColor ?? tint;
        bool onRight = yAxis.Position == AxisPosition.Right;
        double edge = onRight ? plotArea.Right : plotArea.Left;
        double sign = onRight ? 1 : -1;
        (double outward, double inward) = TickExtents(yAxis, ResolveTickLength(yAxis, plotArea));
        var tickStyle = new LineStyle(ink ?? theme.AxisLine, axes.LineWidth);
        foreach (Tick tick in yTicks.MajorTicks)
        {
            double py = transform.DataToPixelY(tick.Value);
            if (yAxis.ShowMajorTicks)
            {
                context.DrawLine(
                    new Point2D(edge + (sign * outward), py),
                    new Point2D(edge - (sign * inward), py),
                    tickStyle);
            }

            if (yAxis.ShowTickLabels)
            {
                context.DrawText(
                    tick.Label,
                    new Point2D(edge + (sign * (outward + LabelPadding)), py),
                    Tinted(yAxis.TickLabelStyle, ink),
                    onRight ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    VerticalAlignment.Middle,
                    yAxis.DrawnTickLabelAngle);
            }
        }

        // The ×10ⁿ of a y ruler stands above the plot box's top, over the ruler (open item 97).
        if (yAxis.ShowTickLabels && yAxis.ExponentMark(yTicks.Exponent).Length > 0)
        {
            context.DrawText(
                yAxis.ExponentMark(yTicks.Exponent),
                new Point2D(edge, plotArea.Top - LabelPadding),
                Tinted(yAxis.TickLabelStyle, ink),
                onRight ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                VerticalAlignment.Bottom);
        }
    }

    private static void DrawAxisTitles(
        IRenderContext context,
        AxesModel axes,
        AxisModel xAxis,
        AxisModel yAxis,
        Rect2D plotArea,
        DecorationMetrics metrics,
        Color? yTint)
    {
        if (xAxis.LabelShown(axes.Visible) && !string.IsNullOrEmpty(xAxis.Label))
        {
            bool onTop = xAxis.Position == AxisPosition.Top;
            double offset = metrics.XTickOutward + LabelPadding + metrics.XTickHeight + LabelPadding;
            context.DrawText(
                xAxis.Label,
                new Point2D(plotArea.CenterX, onTop ? plotArea.Top - offset : plotArea.Bottom + offset),
                Tinted(xAxis.LabelStyle, xAxis.RulerColor),
                HorizontalAlignment.Center,
                onTop ? VerticalAlignment.Bottom : VerticalAlignment.Top);
        }

        if (yAxis.LabelShown(axes.Visible) && !string.IsNullOrEmpty(yAxis.Label))
        {
            // For the rotated label, VerticalAlignment.Bottom places the glyph cell on the far side
            // of this x, clear of the tick labels between it and the plot.
            bool onRight = yAxis.Position == AxisPosition.Right;
            double offset = metrics.YTickOutward + LabelPadding + metrics.YTickWidth + LabelPadding;
            context.DrawText(
                yAxis.Label,
                new Point2D(onRight ? plotArea.Right + offset : plotArea.Left - offset, plotArea.CenterY),
                Tinted(yAxis.LabelStyle, yAxis.RulerColor ?? yTint),
                HorizontalAlignment.Center,
                VerticalAlignment.Bottom,
                rotationDegrees: yAxis.LabelRotation is { } rotation ? -rotation : onRight ? 90 : -90);
        }

        DrawTitleBlock(context, axes, plotArea);
    }

    /// <summary>
    /// The stack above the plot area: the subtitle immediately over it, the title over that. Drawing
    /// upward from the plot area means an axes with only one of the two has no gap where the other
    /// would have been, and the band <see cref="MeasureDecorations"/> reserved is the band used.
    /// </summary>
    private static void DrawTitleBlock(IRenderContext context, AxesModel axes, Rect2D plotArea)
    {
        double bottom = plotArea.Top - LabelPadding;

        // The title and subtitle stand together at whichever end TitleHorizontalAlignment says.
        (double x, HorizontalAlignment alignment) = axes.TitleHorizontalAlignment switch
        {
            Core.Model.TitleHorizontalAlignment.Left => (plotArea.Left, HorizontalAlignment.Left),
            Core.Model.TitleHorizontalAlignment.Right => (plotArea.Right, HorizontalAlignment.Right),
            _ => (plotArea.CenterX, HorizontalAlignment.Center),
        };

        if (!string.IsNullOrEmpty(axes.Subtitle))
        {
            context.DrawText(
                axes.Subtitle,
                new Point2D(x, bottom),
                axes.SubtitleStyle,
                alignment,
                VerticalAlignment.Bottom);
            bottom -= context.MeasureText(axes.Subtitle, axes.SubtitleStyle).Height + LabelPadding;
        }

        if (!string.IsNullOrEmpty(axes.Title))
        {
            context.DrawText(
                axes.Title,
                new Point2D(x, bottom),
                axes.TitleStyle,
                alignment,
                VerticalAlignment.Bottom);
        }
    }
}
