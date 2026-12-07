using JGraph.Core.Drawing;
using JGraph.Core.Model;
using JGraph.Core.Primitives;
using JGraph.Data;
using JGraph.Data.Import;
using JGraph.Objects;
using JGraph.Objects.Annotations;
using JGraph.Objects.Engineering;
using JGraph.Rendering;

namespace JGraph.Api;

/// <summary>
/// The MATLAB-like functional API. Static calls operate on an implicit "current figure" and "current
/// axes", mirroring MATLAB's <c>plot</c>/<c>title</c>/<c>grid</c> workflow. Every call manipulates the
/// same <see cref="FigureModel"/> object model the object-oriented API uses, so the two styles are
/// fully interchangeable. This type is intended for single-threaded (UI-thread) use.
/// </summary>
public static class JG
{
    // The registry is the one part of this type two threads reach: a script runs on the engine's
    // thread while the UI thread retires a figure whose window the user just closed. Everything
    // else here stays single-threaded (UI-thread) by design.
    private static readonly object Registry = new();
    private static readonly Dictionary<int, FigureModel> Figures = new();
    private static readonly Dictionary<int, long> TouchStamps = new();
    private static FigureModel? _currentFigure;
    private static int _currentNumber;
    private static AxesModel? s_currentAxes;
    private static long _touchCounter;

    /// <summary>
    /// The current axes. Each one made current is also remembered as its figure's own (open item
    /// 372, ADR 0409), which is what a figure selected again goes back to when
    /// <see cref="FiguresKeepCurrentAxes"/> says so.
    /// </summary>
    private static AxesModel? _currentAxes
    {
        get => s_currentAxes;
        set
        {
            s_currentAxes = value;
            if (value?.Parent is FigureModel home)
            {
                RememberAxes(value, home);
            }
        }
    }

    /// <summary>
    /// Each figure's own current axes: the axes last made current in it, and the figure's last axes
    /// at that moment, so an axes added since (which becomes current in MATLAB) takes over.
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FigureModel, RememberedAxes> FigureAxes = new();

    private sealed record RememberedAxes(AxesModel Axes, AxesModel Last);

    /// <summary>
    /// Whether selecting a figure goes back to that figure's own current axes rather than its last
    /// one: R2025b's figure keeps a <c>CurrentAxes</c> of its own (open item 372, ADR 0409). The
    /// script layer answers for its dialect; with nothing installed the last axes is taken, as ever.
    /// </summary>
    public static Func<bool>? FiguresKeepCurrentAxes { get; set; }

    /// <summary>
    /// Records <paramref name="axes"/> as its figure's own current axes without making it, or its
    /// figure, current: R2025b's <c>subplot(ax)</c> and <c>set(f, 'CurrentAxes', ax)</c> for a figure
    /// that is not current (open item 372, ADR 0409).
    /// </summary>
    public static void RememberAxes(AxesModel axes)
    {
        ArgumentNullException.ThrowIfNull(axes);
        if (axes.Parent is FigureModel home)
        {
            RememberAxes(axes, home);
        }
    }

    private static void RememberAxes(AxesModel axes, FigureModel home)
    {
        if (home.Axes.Count > 0)
        {
            FigureAxes.AddOrUpdate(home, new RememberedAxes(axes, home.Axes[^1]));
        }
    }

    /// <summary>
    /// A figure's own current axes: the one last made current in it while no axes has been added to
    /// it since, otherwise its last axes; null when it has none (open item 372, ADR 0409).
    /// </summary>
    public static AxesModel? FigureCurrentAxes(FigureModel figure)
    {
        ArgumentNullException.ThrowIfNull(figure);
        if (figure.Axes.Count == 0)
        {
            return null;
        }

        return FigureAxes.TryGetValue(figure, out RememberedAxes? held)
            && ReferenceEquals(figure.Axes[^1], held.Last) && figure.Axes.Contains(held.Axes)
            ? held.Axes
            : figure.Axes[^1];
    }

    /// <summary>The axes selecting <paramref name="figure"/> makes current: its own, or its last.</summary>
    private static AxesModel? SelectedAxesOf(FigureModel figure) =>
        FiguresKeepCurrentAxes?.Invoke() == true
            ? FigureCurrentAxes(figure)
            : figure.Axes.Count > 0 ? figure.Axes[^1] : null;

    /// <summary>Raised when <see cref="Show"/> is called, so a host can open a window for the figure.</summary>
    public static event EventHandler<FigureModel>? FigureShown;

    /// <summary>
    /// Whether new plots accumulate (hold on) or replace existing content (hold off, default).
    /// Hold lives on the current axes, as in MATLAB, so it ends when those axes do.
    /// </summary>
    public static bool IsHolding => CurrentAxesOrNull?.Hold ?? false;

    /// <summary>
    /// The current figure, creating one if none is current: figure 1 at the start of a run, and the
    /// next unused number when figures exist that cannot be current (their handles are hidden, U2)
    /// — a new figure, as MATLAB's <c>gcf</c> makes, rather than one of those.
    /// </summary>
    public static FigureModel CurrentFigure => _currentFigure ?? Figure();

    /// <summary>The current figure's number (1-based, MATLAB-style), creating figure 1 if none exists.</summary>
    public static int CurrentFigureNumber
    {
        get
        {
            _ = CurrentFigure;
            return _currentNumber;
        }
    }

    /// <summary>The current figure, or null when none is current; it never creates one.</summary>
    public static FigureModel? CurrentFigureOrNull => _currentFigure;

    /// <summary>The current figure's number, or 0 when no figure is current; it never creates one.</summary>
    public static int CurrentFigureNumberOrZero => _currentFigure is null ? 0 : _currentNumber;

    /// <summary>
    /// Leaves no figure current, so that the next figure verb selects or opens figure 1 as it does at
    /// the start of a run. A figure a verb opened for its own use (a camera's preview) calls this when
    /// no figure was current before it, so that a script's next plot does not land in that figure.
    /// </summary>
    public static void ClearCurrentFigure()
    {
        lock (Registry)
        {
            _currentFigure = null;
            _currentNumber = 0;
            _currentAxes = null;
        }
    }

    /// <summary>Creates a new figure under the next unused number, makes it current, and returns it.</summary>
    public static FigureModel Figure()
    {
        int number = 1;
        lock (Registry)
        {
            while (Figures.ContainsKey(number))
            {
                number++;
            }
        }

        return Figure(number);
    }

    /// <summary>
    /// Selects figure <paramref name="number"/> (creating it if needed, MATLAB <c>figure(n)</c>),
    /// makes it current, and returns it. Numbers are 1-based.
    /// </summary>
    public static FigureModel Figure(int number)
    {
        if (number < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(number), "Figure numbers are 1-based.");
        }

        bool made = false;
        FigureModel? figure;
        lock (Registry)
        {
            if (!Figures.TryGetValue(number, out figure))
            {
                figure = CreateFigure();
                Figures[number] = figure;
                made = true;
            }

            _currentFigure = figure;
            _currentNumber = number;
            _currentAxes = SelectedAxesOf(figure);
            Touch(number);
        }

        if (made)
        {
            FigureMade?.Invoke(figure);
        }

        return figure;
    }

    /// <summary>
    /// The first number of the range a figure with no number of its own is registered under (U2). A
    /// <c>uifigure</c> has no figure number in MATLAB, takes none from the ones <see cref="Figure()"/>
    /// hands out, and is never current; it still needs a key here, because the windows, the flushes
    /// and the touch stamps are all kept by number.
    /// </summary>
    public const int FirstHiddenNumber = 1_000_000_000;

    /// <summary>Whether <paramref name="number"/> is a key of the hidden range rather than a figure number.</summary>
    public static bool IsHiddenNumber(int number) => number >= FirstHiddenNumber;

    /// <summary>
    /// Whether a figure may be the current one. The script layer answers from the figure's
    /// <c>HandleVisibility</c>; with nothing installed every figure may.
    /// </summary>
    public static Func<FigureModel, bool>? CanBeCurrent { get; set; }

    /// <summary>
    /// Told of each figure made under a number, once it is registered and current — however it was
    /// made (<c>figure</c>, or a plot, <c>gcf</c> or <c>gca</c> that needed one). The script layer gives
    /// it the root's figure defaults.
    /// </summary>
    public static Action<FigureModel>? FigureMade { get; set; }

    /// <summary>
    /// Told of an axes a replacing plot is about to empty, before anything leaves it. The script
    /// layer deletes the axes' groups (<c>hggroup</c>, <c>hgtransform</c>), which this layer has no
    /// notion of, as R2025b's replacing plot does (open item 166).
    /// </summary>
    public static Action<AxesModel>? AxesEmptying { get; set; }

    /// <summary>
    /// Registers a figure that has no number (a <c>uifigure</c>) under a key of the hidden range,
    /// marks it touched so the run shows it, and leaves the current figure alone.
    /// </summary>
    public static int RegisterHiddenFigure(FigureModel figure)
    {
        ArgumentNullException.ThrowIfNull(figure);
        lock (Registry)
        {
            int number = GetFigureNumber(figure);
            if (number == 0)
            {
                number = FirstHiddenNumber;
                while (Figures.ContainsKey(number))
                {
                    number++;
                }

                Figures[number] = figure;
            }

            Touch(number);
            return number;
        }
    }

    /// <summary>
    /// Makes sure the current figure is one that may be current: if it no longer may (its handle was
    /// hidden), the most recently touched figure that may takes its place, or none does.
    /// </summary>
    public static void ReselectCurrent()
    {
        lock (Registry)
        {
            if (_currentFigure is null || CanBeCurrent is not { } allowed || allowed(_currentFigure))
            {
                return;
            }

            _currentFigure = null;
            _currentNumber = 0;
            _currentAxes = null;
            int successor = MostRecentlyTouched();
            if (successor != 0)
            {
                long stamp = TouchStamps[successor];
                Figure(successor);
                TouchStamps[successor] = stamp; // choosing a successor is not touching it
                _touchCounter--;
            }
        }
    }

    /// <summary>The most recently touched figure that may be current, or 0. Call under the lock.</summary>
    private static int MostRecentlyTouched()
    {
        int successor = 0;
        long best = long.MinValue;
        foreach ((int candidate, long touched) in TouchStamps)
        {
            if (touched > best && Figures.TryGetValue(candidate, out FigureModel? figure)
                && (CanBeCurrent?.Invoke(figure) ?? true))
            {
                successor = candidate;
                best = touched;
            }
        }

        return successor;
    }

    /// <summary>Gets the figure registered under <paramref name="number"/>, if any.</summary>
    public static bool TryGetFigure(int number, out FigureModel figure)
    {
        lock (Registry)
        {
            if (Figures.TryGetValue(number, out FigureModel? found))
            {
                figure = found;
                return true;
            }
        }

        figure = null!;
        return false;
    }

    /// <summary>
    /// Registers an externally created figure (e.g. one loaded from a <c>.graph</c> file) under the
    /// next unused number, makes it current, and returns that number.
    /// </summary>
    public static int RegisterFigure(FigureModel figure)
    {
        ArgumentNullException.ThrowIfNull(figure);
        lock (Registry)
        {
            int number = GetFigureNumber(figure);
            if (number == 0)
            {
                number = 1;
                while (Figures.ContainsKey(number))
                {
                    number++;
                }

                Figures[number] = figure;
            }

            _currentFigure = figure;
            _currentNumber = number;
            _currentAxes = SelectedAxesOf(figure);
            Touch(number);
            return number;
        }
    }

    /// <summary>
    /// A marker for "now" in the figure-touch sequence. Pair it with <see cref="FiguresTouchedSince"/>
    /// to learn which figures a stretch of script work selected, created, or drew into.
    /// </summary>
    public static long TouchStamp => _touchCounter;

    /// <summary>
    /// The registered figures touched after <paramref name="stamp"/>, ascending by number. A script run
    /// uses this to display exactly the figures it worked on, leaving figures opened elsewhere alone.
    /// </summary>
    public static IReadOnlyList<int> FiguresTouchedSince(long stamp)
    {
        var numbers = new List<int>();
        lock (Registry)
        {
            foreach ((int number, long touched) in TouchStamps)
            {
                if (touched > stamp && Figures.ContainsKey(number))
                {
                    numbers.Add(number);
                }
            }
        }

        numbers.Sort();
        return numbers;
    }

    /// <summary>
    /// Records that <paramref name="figure"/> was changed by something that is not a drawing verb —
    /// a component added to it (app-building plan, U1) — so the run shows it when it finishes.
    /// </summary>
    public static void TouchFigure(FigureModel figure)
    {
        ArgumentNullException.ThrowIfNull(figure);
        lock (Registry)
        {
            Touch(GetFigureNumber(figure));
        }
    }

    /// <summary>Records that figure <paramref name="number"/> was selected, created, or drawn into.</summary>
    private static void Touch(int number)
    {
        if (number >= 1)
        {
            TouchStamps[number] = ++_touchCounter;
        }
    }

    /// <summary>The numbers of every registered figure, ascending.</summary>
    public static IReadOnlyList<int> FigureNumbers
    {
        get
        {
            List<int> numbers;
            lock (Registry)
            {
                numbers = new List<int>(Figures.Keys);
            }

            numbers.Sort();
            return numbers;
        }
    }

    /// <summary>The number a figure is registered under, or 0 when it is not registered.</summary>
    public static int GetFigureNumber(FigureModel figure)
    {
        lock (Registry)
        {
            foreach ((int number, FigureModel candidate) in Figures)
            {
                if (ReferenceEquals(candidate, figure))
                {
                    return number;
                }
            }
        }

        return 0;
    }

    /// <summary>Returns the current figure (MATLAB <c>gcf</c>).</summary>
    public static FigureModel Gcf() => CurrentFigure;

    /// <summary>The current axes, or null when no figure has been drawn into yet.</summary>
    public static AxesModel? CurrentAxesOrNull => _currentAxes?.Parent is FigureModel ? _currentAxes : null;

    /// <summary>
    /// Makes <paramref name="axes"/> current, along with the figure that owns it. This is how a verb
    /// aimed at a named axes (<c>plot(ax, …)</c>) reaches it without the caller having to select it
    /// first — and, since the caller puts the previous axes back, without moving <c>gca</c>.
    /// </summary>
    public static void MakeCurrent(AxesModel axes)
    {
        ArgumentNullException.ThrowIfNull(axes);
        if (axes.Parent is FigureModel figure)
        {
            _currentFigure = figure;
            _currentNumber = GetFigureNumber(figure);
        }

        _currentAxes = axes;
        Touch(_currentNumber);
    }

    /// <summary>Returns the current axes, creating a figure and axes if necessary (MATLAB <c>gca</c>).</summary>
    public static AxesModel Gca()
    {
        if (_currentAxes is not null && _currentAxes.Parent is not FigureModel) _currentAxes = null;
        AxesModel axes = _currentAxes ??= CurrentFigure.Axes.Count > 0
            ? CurrentFigure.Axes[^1]
            : CurrentFigure.AddAxes();

        // Every drawing verb funnels through here, so this is where a figure earns its "touched
        // this run" stamp — the run then knows which windows to display when it finishes.
        Touch(_currentNumber);
        return axes;
    }

    /// <summary>Plots a line, applying an optional MATLAB line-spec such as <c>"r--o"</c>.</summary>
    public static LinePlot Plot(double[] xs, double[] ys, string? lineSpec = null)
    {
        AxesModel axes = PrepareAxes();
        var plot = axes.AddLine(xs, ys);
        ApplyLineSpec(plot, LineSpec.Parse(lineSpec));
        return plot;
    }

    /// <summary>Plots a line for Y values against implicit X indices.</summary>
    public static LinePlot Plot(double[] ys, string? lineSpec = null)
    {
        AxesModel axes = PrepareAxes();
        var plot = axes.AddLine(ys);
        ApplyLineSpec(plot, LineSpec.Parse(lineSpec));
        return plot;
    }

    /// <summary>Plots a scatter series.</summary>
    public static ScatterPlot Scatter(double[] xs, double[] ys)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddScatter(xs, ys);
    }

    /// <summary>
    /// Plots bubbles whose sizes come from a third variable (MATLAB <c>bubblechart</c>). The sizes are
    /// data values read against the axes' bubble scale, not marker areas — see <c>BubbleScale</c>.
    /// </summary>
    public static ScatterPlot BubbleChart(double[] xs, double[] ys, double[] sizes)
    {
        ArgumentNullException.ThrowIfNull(sizes);

        AxesModel axes = PrepareAxes();
        return axes.AddBubbleChart(xs, ys, sizes);
    }

    /// <summary>Shows (default) or hides the current axes' bubble legend (MATLAB <c>bubblelegend</c>).</summary>
    public static BubbleLegendModel BubbleLegend(bool on = true)
    {
        BubbleLegendModel legend = Gca().BubbleLegend;
        legend.Visible = on;
        return legend;
    }

    /// <summary>Plots a filled area band (MATLAB <c>area</c>).</summary>
    public static AreaPlot Area(double[] xs, double[] ys)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddArea(xs, ys);
    }

    /// <summary>Plots one area band per column, each stacked on the ones before it.</summary>
    public static IReadOnlyList<AreaPlot> Area(double[] xs, IReadOnlyList<double[]> columns)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddStackedArea(xs, columns);
    }

    /// <summary>Plots a pie chart on a round, frameless axes (MATLAB <c>pie</c>).</summary>
    public static PiePlot Pie(double[] values)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddPie(values);
    }

    /// <summary>
    /// Plots a heatmap on category rulers naming its columns and rows (MATLAB <c>heatmap</c>).
    /// </summary>
    public static HeatmapPlot Heatmap(double[,] colorData, string[]? xLabels = null, string[]? yLabels = null)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddHeatmap(colorData, xLabels, yLabels);
    }

    /// <summary>
    /// Plots the readings as a grid of bins coloured by how many fell in each (MATLAB
    /// <c>binscatter</c>).
    /// </summary>
    public static BinScatterPlot BinScatter(double[] x, double[] y)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddBinScatter(x, y);
    }

    /// <summary>
    /// Plots the readings as a grid of bins with a box standing on each (MATLAB <c>histogram2</c>).
    /// </summary>
    public static Histogram2Plot Histogram2(double[] x, double[] y)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddHistogram2(x, y);
    }

    /// <summary>
    /// Plots a grid of counts that were worked out elsewhere as a bivariate histogram.
    /// </summary>
    public static Histogram2Plot Histogram2(double[] xEdges, double[] yEdges, double[,] counts)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddHistogram2(xEdges, yEdges, counts);
    }

    /// <summary>
    /// Plots a box and whiskers per group of observations (MATLAB <c>boxchart</c>).
    /// </summary>
    public static BoxChartPlot BoxChart(double[]? xData, double[] yData)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddBoxChart(xData, yData);
    }

    /// <summary>Plots a bar series.</summary>
    public static BarPlot Bar(double[] positions, double[] values)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddBar(positions, values);
    }

    /// <summary>Plots one bar series per column, grouped side by side or stacked.</summary>
    public static IReadOnlyList<BarPlot> Bar(
        double[] positions, IReadOnlyList<double[]> columns, bool stacked)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddBar(positions, columns, stacked);
    }

    /// <summary>Plots a stairstep line (MATLAB <c>stairs</c>).</summary>
    public static LinePlot Stairs(double[] xs, double[] ys)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddStairs(xs, ys);
    }

    /// <summary>Plots a bar series with a category X axis.</summary>
    public static BarPlot Bar(string[] categories, double[] values)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddBar(categories, values);
    }

    /// <summary>Plots a stem series (MATLAB <c>stem</c>).</summary>
    public static StemPlot Stem(double[] xs, double[] ys)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddStem(xs, ys);
    }

    /// <summary>Plots a stem series for Y values against implicit X indices.</summary>
    public static StemPlot Stem(double[] ys)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddStem(ys);
    }

    /// <summary>Plots a histogram over raw sample values (MATLAB <c>histogram</c>).</summary>
    public static HistogramPlot Histogram(double[] values, int binCount = 10)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddHistogram(values, binCount);
    }

    /// <summary>
    /// Puts a histogram that has already been built onto the current axes. The bins are settled
    /// before it arrives — by edges, by counts, or by names — so there is nothing left here to
    /// decide, which is why this takes the object rather than the numbers.
    /// </summary>
    public static HistogramPlot Histogram(HistogramPlot plot)
    {
        ArgumentNullException.ThrowIfNull(plot);
        AxesModel axes = PrepareAxes();
        axes.Plots.Add(plot);
        return plot;
    }

    /// <summary>Plots samples with symmetric vertical error bars (MATLAB <c>errorbar</c>).</summary>
    public static ErrorBarPlot ErrorBar(double[] xs, double[] ys, double[] error)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddErrorBar(xs, ys, error);
    }

    /// <summary>
    /// Plots samples whose error reaches a different distance below and above each one — MATLAB's
    /// <c>errorbar(x, y, neg, pos)</c>. The model has carried the two arrays separately since M6;
    /// until M70 no verb handed it two.
    /// </summary>
    public static ErrorBarPlot ErrorBar(double[] xs, double[] ys, double[] errorNeg, double[] errorPos)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddErrorBar(xs, ys, errorNeg, errorPos);
    }

    /// <summary>Displays a scalar field as a colormapped image/heatmap (MATLAB <c>imagesc</c>).</summary>
    public static ImagePlot Image(double[,] values)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddImage(values);
    }

    /// <summary>Displays a true-colour image from row-major 0xAARRGGBB pixels (MATLAB <c>imshow</c> of RGB).</summary>
    public static RgbImagePlot RgbImage(uint[] pixelsArgb, int width, int height)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddRgbImage(pixelsArgb, width, height);
    }

    /// <summary>Displays a scalar field as a colormapped image over explicit X/Y extents (MATLAB <c>pcolor</c>).</summary>
    public static ImagePlot Pcolor(double[] x, double[] y, double[,] values)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);
        ArgumentNullException.ThrowIfNull(values);
        AxesModel axes = PrepareAxes();
        ImagePlot image = axes.AddImage(
            values,
            VectorExtent(x, values.GetLength(1)),
            VectorExtent(y, values.GetLength(0)));
        image.RowZeroAtTop = false; // row 0 is y[0] (the low end), math convention
        return image;
    }

    /// <summary>Plots a colormap-filled 3D surface (MATLAB <c>surf</c>) and switches the axes to 3D.</summary>
    public static SurfacePlot Surf(double[] x, double[] y, double[,] z)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddSurface(x, y, z, SurfaceStyle.FilledWithWireframe);
    }

    /// <summary>Plots a surface of <c>z[row, col]</c> with unit-spaced X/Y (MATLAB <c>surf(Z)</c>).</summary>
    public static SurfacePlot Surf(double[,] z) =>
        Counted(Surf(Ramp(z.GetLength(1)), Ramp(z.GetLength(0)), z));

    /// <summary>
    /// Marks a surface whose positions were counted out of the grid rather than given, which is what
    /// <c>XDataMode</c> and <c>YDataMode</c> report as 'auto'. Every one-argument form goes through
    /// here, because every one of them counted.
    /// </summary>
    private static SurfacePlot Counted(SurfacePlot surface)
    {
        surface.XImplied = true;
        surface.YImplied = true;
        return surface;
    }

    /// <summary>
    /// Plots a parametric surface, with a position per vertex rather than per row and column — the
    /// form <c>sphere</c>, <c>cylinder</c> and <c>ellipsoid</c> produce.
    /// </summary>
    public static SurfacePlot Surf(double[,] x, double[,] y, double[,] z)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddSurface(x, y, z, SurfaceStyle.FilledWithWireframe);
    }

    /// <summary>
    /// A mesh's faces are painted the axes' own background, which is what makes it hide what is
    /// behind it — MATLAB's <c>mesh</c> sets <c>FaceColor</c> to the background colour and leaves
    /// <c>hidden</c> on, and <c>hidden off</c> is the call that takes the faces away again.
    /// </summary>
    private static SurfacePlot Opaque(AxesModel axes, SurfacePlot surface)
    {
        surface.FaceColor = axes.Background;

        // The lines are the plot: MATLAB colours a mesh's wires by height and hides the far side
        // behind faces the colour of the axes, and a wireframe over dark lines was neither.
        surface.ColormapEdges = true;
        return surface;
    }

    /// <summary>Plots a wireframe 3D surface (MATLAB <c>mesh</c>) and switches the axes to 3D.</summary>
    public static SurfacePlot Mesh(double[] x, double[] y, double[,] z)
    {
        AxesModel axes = PrepareAxes();
        return Opaque(axes, axes.AddSurface(x, y, z, SurfaceStyle.FilledWithWireframe));
    }

    /// <summary>Plots a parametric wireframe surface (MATLAB <c>mesh</c> with full X/Y matrices).</summary>
    public static SurfacePlot Mesh(double[,] x, double[,] y, double[,] z)
    {
        AxesModel axes = PrepareAxes();
        return Opaque(axes, axes.AddSurface(x, y, z, SurfaceStyle.FilledWithWireframe));
    }

    /// <summary>Plots a wireframe surface with unit-spaced X/Y (MATLAB <c>mesh(Z)</c>).</summary>
    public static SurfacePlot Mesh(double[,] z) => Counted(Mesh(Ramp(z.GetLength(1)), Ramp(z.GetLength(0)), z));

    /// <summary>Plots a wireframe surface with contour lines on the floor (MATLAB <c>meshc</c>).</summary>
    public static SurfacePlot MeshC(double[] x, double[] y, double[,] z)
    {
        SurfacePlot surface = Mesh(x, y, z);
        surface.ShowContourBelow = true;
        return surface;
    }

    /// <summary>
    /// The parametric form of <see cref="MeshC(double[], double[], double[,])"/>. The floor contours
    /// are recorded but not drawn: tracing them needs a height field over a rectilinear grid, which
    /// a parametric surface is not.
    /// </summary>
    public static SurfacePlot MeshC(double[,] x, double[,] y, double[,] z)
    {
        SurfacePlot surface = Mesh(x, y, z);
        surface.ShowContourBelow = true;
        return surface;
    }

    /// <summary>Plots a polyline through points in space (MATLAB <c>plot3</c>) and switches to 3D.</summary>
    public static Line3DPlot Plot3(double[] x, double[] y, double[] z, string? lineSpec = null)
    {
        AxesModel axes = PrepareAxes();
        Line3DPlot plot = axes.AddLine3D(x, y, z);
        ApplyLineSpec(plot, LineSpec.Parse(lineSpec));
        return plot;
    }

    /// <summary>Plots markers at points in space (MATLAB <c>scatter3</c>) and switches to 3D.</summary>
    public static Scatter3DPlot Scatter3(double[] x, double[] y, double[] z)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddScatter3D(x, y, z);
    }

    /// <summary>Plots a stem per sample in space (MATLAB <c>stem3</c>) and switches to 3D.</summary>
    public static Stem3DPlot Stem3(double[] x, double[] y, double[] z)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddStem3D(x, y, z);
    }

    /// <summary>Plots a matrix as a field of bars on the floor (MATLAB <c>bar3</c>).</summary>
    public static Bar3DPlot Bar3(double[,] z, double[]? rowPositions = null)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddBar3D(z, rowPositions);
    }

    /// <summary>Plots a raised pie chart on round, frameless axes (MATLAB <c>pie3</c>).</summary>
    public static Pie3DPlot Pie3(double[] values)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddPie3D(values);
    }

    /// <summary>
    /// Fills one polygon in the current 2D axes (MATLAB <c>fill</c>). The polygon closes itself, so the
    /// caller need not repeat the first point.
    /// </summary>
    public static PatchPlot Fill(double[] x, double[] y, Core.Drawing.Color color)
    {
        ArgumentNullException.ThrowIfNull(x);
        AxesModel axes = PrepareAxes();
        PatchPlot patch = axes.AddPatch(x, y, new double[x.Length]);
        patch.FaceColor = color;
        patch.IsFlat = true;
        return patch;
    }

    /// <summary>Fills one polygon in space (MATLAB <c>fill3</c>) and switches the axes to 3D.</summary>
    public static PatchPlot Fill3(double[] x, double[] y, double[] z, Core.Drawing.Color color)
    {
        AxesModel axes = PrepareAxes();
        PatchPlot patch = axes.AddPatch(x, y, z);
        patch.FaceColor = color;
        axes.Is3D = true;
        return patch;
    }

    /// <summary>
    /// Adds a patch over an explicit vertex list and face table (MATLAB
    /// <c>patch('Faces', F, 'Vertices', V)</c>). The axes mode is left alone; set
    /// <see cref="AxesModel.Is3D"/> for a 3D patch.
    /// </summary>
    public static PatchPlot Patch(double[] x, double[] y, double[] z, int[][] faces)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddPatch(x, y, z, faces);
    }

    /// <summary>Plots a filled surface with floor contours over unit-spaced X/Y (MATLAB <c>surfc(Z)</c>).</summary>
    public static SurfacePlot SurfC(double[,] z) => SurfC(Ramp(z.GetLength(1)), Ramp(z.GetLength(0)), z);

    /// <summary>Plots a curtained wireframe over unit-spaced X/Y (MATLAB <c>meshz(Z)</c>).</summary>
    public static SurfacePlot MeshZ(double[,] z) => MeshZ(Ramp(z.GetLength(1)), Ramp(z.GetLength(0)), z);

    /// <summary>Plots waterfall curves over unit-spaced X/Y (MATLAB <c>waterfall(Z)</c>).</summary>
    public static PatchPlot Waterfall(double[,] z) => Waterfall(Ramp(z.GetLength(1)), Ramp(z.GetLength(0)), z);

    /// <summary>Plots a filled surface with contour lines on the floor (MATLAB <c>surfc</c>).</summary>
    public static SurfacePlot SurfC(double[] x, double[] y, double[,] z)
    {
        SurfacePlot surface = Surf(x, y, z);
        surface.ShowContourBelow = true;
        return surface;
    }

    /// <summary>
    /// The parametric form of <see cref="SurfC(double[], double[], double[,])"/>. As with
    /// <c>meshc</c>, the floor contours are recorded but not drawn — tracing them needs a height
    /// field over a rectilinear grid.
    /// </summary>
    public static SurfacePlot SurfC(double[,] x, double[,] y, double[,] z)
    {
        SurfacePlot surface = Surf(x, y, z);
        surface.ShowContourBelow = true;
        return surface;
    }

    /// <summary>
    /// Plots a wireframe surface with a curtain dropped from its perimeter to the floor (MATLAB
    /// <c>meshz</c>).
    /// </summary>
    /// <remarks>
    /// The curtain is not a second object: the grid is padded with one ring of vertices that repeat
    /// the border positions at the base height, so the extra cells are vertical walls in the same
    /// mesh. That is how MATLAB builds it too, and it means the curtain rotates, colors, and paints
    /// in order with everything else for free.
    /// </remarks>
    public static SurfacePlot MeshZ(double[] x, double[] y, double[,] z)
    {
        (double[] px, double[] py, double[,] pz) = WithCurtain(x, y, z);
        return Mesh(px, py, pz);
    }

    /// <summary>The parametric form of <see cref="MeshZ(double[], double[], double[,])"/>.</summary>
    public static SurfacePlot MeshZ(double[,] x, double[,] y, double[,] z)
    {
        double baseHeight = BaseHeightOf(z);
        return Mesh(
            RingedWith(x, (r, c) => x[r, c]),
            RingedWith(y, (r, c) => y[r, c]),
            RingedWith(z, (_, _) => baseHeight));
    }

    /// <summary>
    /// Plots each row of <paramref name="z"/> as a curve in space with the area beneath it filled
    /// down to a common base (MATLAB <c>waterfall</c>). The fill is what hides the rows behind.
    /// </summary>
    /// <remarks>
    /// A row containing a non-finite height is dropped whole rather than broken in two: a patch face
    /// is one polygon, and the closed area under a broken curve is not well defined.
    /// </remarks>
    public static PatchPlot Waterfall(double[] x, double[] y, double[,] z)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);
        ArgumentNullException.ThrowIfNull(z);
        int rows = z.GetLength(0);
        int cols = z.GetLength(1);
        if (rows < 1 || cols < 2)
        {
            throw new ArgumentException("A waterfall needs at least one row of at least two heights.", nameof(z));
        }

        double baseHeight = BaseHeightOf(z);

        // Each row becomes one closed polygon: down to the base at the left, along the curve, and
        // back down to the base at the right.
        int perRow = cols + 2;
        var vx = new double[rows * perRow];
        var vy = new double[rows * perRow];
        var vz = new double[rows * perRow];
        var faces = new int[rows][];
        var levels = new double[rows];
        for (int r = 0; r < rows; r++)
        {
            int at = r * perRow;
            var face = new int[perRow];
            double sum = 0;
            int finite = 0;
            for (int i = 0; i < perRow; i++)
            {
                int c = System.Math.Clamp(i - 1, 0, cols - 1);
                vx[at + i] = x[c];
                vy[at + i] = y[r];
                vz[at + i] = i == 0 || i == perRow - 1 ? baseHeight : z[r, c];
                face[i] = at + i;
                if (i > 0 && i < perRow - 1 && double.IsFinite(z[r, c]))
                {
                    sum += z[r, c];
                    finite++;
                }
            }

            faces[r] = face;
            levels[r] = finite > 0 ? sum / finite : baseHeight;
        }

        AxesModel axes = PrepareAxes();
        PatchPlot patch = axes.AddPatch(vx, vy, vz, faces);
        patch.ColorData = levels;
        patch.Name = "Waterfall";
        axes.Is3D = true;
        return patch;
    }

    /// <summary>
    /// Plots each column of <paramref name="z"/> as a flat strip standing in space (MATLAB
    /// <c>ribbon</c>): strip <c>j</c> is centred at <c>x = j + 1</c> and <paramref name="width"/>
    /// wide, runs along <paramref name="y"/>, and rises to that column's values.
    /// </summary>
    /// <remarks>
    /// Every strip is its own surface, as it is in MATLAB, but they share one color range so that a
    /// height means the same thing across the whole plot rather than being rescaled per strip.
    /// </remarks>
    public static IReadOnlyList<SurfacePlot> Ribbon(double[] y, double[,] z, double width = 0.75)
    {
        ArgumentNullException.ThrowIfNull(y);
        ArgumentNullException.ThrowIfNull(z);
        int rows = z.GetLength(0);
        int cols = z.GetLength(1);
        if (y.Length != rows)
        {
            throw new ArgumentException(
                $"ribbon needs one y value per row of z, but got {y.Length} for {rows} rows.", nameof(y));
        }

        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        foreach (double v in z)
        {
            if (double.IsFinite(v))
            {
                min = System.Math.Min(min, v);
                max = System.Math.Max(max, v);
            }
        }

        AxesModel axes = PrepareAxes();
        var strips = new SurfacePlot[cols];
        for (int c = 0; c < cols; c++)
        {
            var gx = new double[rows, 2];
            var gy = new double[rows, 2];
            var gz = new double[rows, 2];
            for (int r = 0; r < rows; r++)
            {
                gx[r, 0] = c + 1 - (width / 2);
                gx[r, 1] = c + 1 + (width / 2);
                gy[r, 0] = gy[r, 1] = y[r];
                gz[r, 0] = gz[r, 1] = z[r, c];
            }

            SurfacePlot strip = axes.AddSurface(gx, gy, gz);
            strip.Name = $"Ribbon {c + 1}";
            if (min < max)
            {
                strip.AutoScaleColor = false;
                strip.ColorMin = min;
                strip.ColorMax = max;
            }

            strips[c] = strip;
        }

        axes.Is3D = true;
        return strips;
    }

    /// <summary>
    /// Plots iso-lines of a scalar field at the height of their own level (MATLAB <c>contour3</c>)
    /// and switches the axes to 3D.
    /// </summary>
    public static ContourPlot Contour3(double[] x, double[] y, double[,] z, double[]? levels = null)
    {
        AxesModel axes = PrepareAxes();
        ContourPlot contour = axes.AddContour(x, y, z, levels);
        axes.Is3D = true;
        return contour;
    }

    /// <summary>
    /// Plots a triangulated surface over a vertex list (MATLAB <c>trisurf</c>) and switches to 3D.
    /// Faces are zero-based here; the script layer converts MATLAB's one-based table.
    /// </summary>
    public static PatchPlot TriSurf(int[][] faces, double[] x, double[] y, double[] z, double[]? c = null)
    {
        AxesModel axes = PrepareAxes();
        PatchPlot patch = axes.AddPatch(x, y, z, faces);
        patch.ColorData = c ?? z;
        patch.Name = "Trisurf";
        axes.Is3D = true;
        return patch;
    }

    /// <summary>
    /// The same triangulation drawn as edges only, each triangle outlined in the color its face
    /// would have had (MATLAB <c>trimesh</c>).
    /// </summary>
    public static PatchPlot TriMesh(int[][] faces, double[] x, double[] y, double[] z, double[]? c = null)
    {
        PatchPlot patch = TriSurf(faces, x, y, z, c);
        patch.FaceVisible = false;
        patch.Name = "Trimesh";
        return patch;
    }

    /// <summary>Plots a field of arrows in the plane (MATLAB <c>quiver</c>).</summary>
    public static QuiverPlot Quiver(double[] x, double[] y, double[] u, double[] v)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddQuiver(x, y, u, v);
    }

    /// <summary>Plots a field of arrows in space (MATLAB <c>quiver3</c>) and switches to 3D.</summary>
    public static QuiverPlot Quiver3(double[] x, double[] y, double[] z, double[] u, double[] v, double[] w)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddQuiver3(x, y, z, u, v, w);
    }

    /// <summary>
    /// A grid ringed by one extra row and column that repeat the border positions at the lowest
    /// height, which is exactly the curtain <c>meshz</c> draws.
    /// </summary>
    private static (double[] X, double[] Y, double[,] Z) WithCurtain(double[] x, double[] y, double[,] z)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(y);
        ArgumentNullException.ThrowIfNull(z);
        int rows = z.GetLength(0);
        int cols = z.GetLength(1);
        if (rows != y.Length || cols != x.Length)
        {
            throw new ArgumentException(
                $"z must be [{y.Length} rows x {x.Length} cols] to match y and x, but was [{rows} x {cols}].",
                nameof(z));
        }

        double baseHeight = BaseHeightOf(z);
        var px = new double[cols + 2];
        var py = new double[rows + 2];
        for (int c = 0; c < cols + 2; c++)
        {
            px[c] = x[System.Math.Clamp(c - 1, 0, cols - 1)];
        }

        for (int r = 0; r < rows + 2; r++)
        {
            py[r] = y[System.Math.Clamp(r - 1, 0, rows - 1)];
        }

        var pz = new double[rows + 2, cols + 2];
        for (int r = 0; r < rows + 2; r++)
        {
            for (int c = 0; c < cols + 2; c++)
            {
                pz[r, c] = r == 0 || r == rows + 1 || c == 0 || c == cols + 1
                    ? baseHeight
                    : z[r - 1, c - 1];
            }
        }

        return (px, py, pz);
    }

    /// <summary>
    /// A matrix ringed by one extra row and column, the border values repeated outward except where
    /// <paramref name="onRing"/> supplies something else — which is how the height matrix gets its
    /// base while the two coordinate matrices keep their edge positions.
    /// </summary>
    private static double[,] RingedWith(double[,] values, Func<int, int, double> onRing)
    {
        int rows = values.GetLength(0);
        int cols = values.GetLength(1);
        var ringed = new double[rows + 2, cols + 2];
        for (int r = 0; r < rows + 2; r++)
        {
            int sr = System.Math.Clamp(r - 1, 0, rows - 1);
            for (int c = 0; c < cols + 2; c++)
            {
                int sc = System.Math.Clamp(c - 1, 0, cols - 1);
                ringed[r, c] = r == 0 || r == rows + 1 || c == 0 || c == cols + 1
                    ? onRing(sr, sc)
                    : values[sr, sc];
            }
        }

        return ringed;
    }

    /// <summary>The lowest finite height in a grid, or zero when there is none.</summary>
    private static double BaseHeightOf(double[,] z)
    {
        double lowest = double.PositiveInfinity;
        foreach (double v in z)
        {
            if (double.IsFinite(v) && v < lowest)
            {
                lowest = v;
            }
        }

        return double.IsFinite(lowest) ? lowest : 0;
    }

    /// <summary>Plots iso-line contours of a scalar field (MATLAB <c>contour</c>).</summary>
    public static ContourPlot Contour(double[] x, double[] y, double[,] z, double[]? levels = null)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddContour(x, y, z, levels);
    }

    /// <summary>Plots filled contour bands of a scalar field (MATLAB <c>contourf</c>).</summary>
    public static ContourPlot ContourF(double[] x, double[] y, double[,] z, double[]? levels = null)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddContour(x, y, z, levels, filled: true);
    }

    /// <summary>Sets the current Z axis label.</summary>
    public static void ZLabel(string text) => Gca().ZAxis.Label = text;

    /// <summary>Sets the current Z axis limits and disables auto-scaling on it.</summary>
    public static void ZLim(double min, double max)
    {
        AxisModel axis = Gca().ZAxis;
        axis.AutoScale = false;
        axis.Range = new DataRange(min, max);
    }

    /// <summary>
    /// Sets the current axes' 3D camera angles in degrees (MATLAB <c>view(az, el)</c>). Naming angles
    /// hands the camera back to them: any position, target, up vector or view angle set by hand is
    /// released, which is what MATLAB's own view does.
    /// </summary>
    public static void View(double azimuth, double elevation) => Gca().SetViewAngles(azimuth, elevation);

    /// <summary>
    /// Applies a built-in colormap ("parula", "viridis", "turbo", "jet", "hot", "cool", "gray",
    /// "hsv", "bone", "copper", "pink", "spring", "summer", "autumn", "winter", "lines", "flag", "prism",
    /// "white", "colorcube", "sky", "abyss", "nebula") to every
    /// color-mapped plot in the current axes (MATLAB <c>colormap</c>).
    /// </summary>
    public static void Colormap(string name)
    {
        if (!Core.Drawing.Colormap.TryGetByName(name, out Core.Drawing.Colormap map))
        {
            throw new ArgumentException(
                $"Unknown colormap '{name}'. Known colormaps: {string.Join(", ", Core.Drawing.Colormap.KnownNames)}.");
        }

        Colormap(map);
    }

    /// <summary>
    /// Applies a colormap object to every color-mapped plot in the current axes — the form
    /// <c>colormap(map)</c> with an N-by-3 table takes, once the table has been turned into a map.
    /// </summary>
    public static void Colormap(Core.Drawing.Colormap map)
    {
        ArgumentNullException.ThrowIfNull(map);

        // The axes remembers the choice and every color-mapped plot re-adopts it — the same seam a
        // newly added plot is seeded through, which is what makes `colormap jet; surf(...)` mean
        // the same as the other order.
        AxesModel axes = Gca();
        axes.Colormap = map;
        foreach (PlotObject plot in axes.Plots)
        {
            plot.AdoptAxesDefaults(axes);
        }
    }

    /// <summary>
    /// The colormap in force: the axes' own choice when one was made, else its figure's, else the
    /// first color-mapped plot's, else parula.
    /// </summary>
    public static Core.Drawing.Colormap CurrentColormap()
    {
        AxesModel axes = Gca();
        if (axes.ResolveColormap() is { } chosen) // its own, else its figure's (ADR 0361)
        {
            return chosen;
        }

        foreach (PlotObject plot in axes.Plots)
        {
            if (plot is IColorMapped mapped)
            {
                return mapped.Colormap;
            }
        }

        return Core.Drawing.Colormap.Parula;
    }

    /// <summary>
    /// Pins the color limits of every color-mapped plot in the current axes (MATLAB <c>caxis</c> /
    /// <c>clim</c>), which is what makes several plots share one colorbar scale.
    /// </summary>
    public static void CLim(double min, double max)
    {
        if (!double.IsFinite(min) || !double.IsFinite(max) || min >= max)
        {
            throw new ArgumentException($"Color limits must be finite and increasing, but were [{min}, {max}].");
        }

        AxesModel axes = Gca();
        axes.ColorLimits = new Core.Primitives.DataRange(min, max);
        foreach (PlotObject plot in axes.Plots)
        {
            plot.AdoptAxesDefaults(axes);
        }
    }

    /// <summary>Returns the color limits to each plot's own data range (MATLAB <c>caxis auto</c>).</summary>
    public static void CLimAuto()
    {
        AxesModel axes = Gca();
        axes.ColorLimits = null;
        foreach (PlotObject plot in axes.Plots)
        {
            switch (plot)
            {
                case ImagePlot image:
                    image.AutoScaleColor = true;
                    break;
                case SurfacePlot surface:
                    surface.AutoScaleColor = true;
                    break;
                case ContourPlot contour:
                    contour.AutoScaleColor = true;
                    break;
                case PatchPlot patch:
                    patch.AutoScaleColor = true;
                    break;
                case ScatterPlot scatter:
                    scatter.AutoScaleColor = true;
                    break;
                case Scatter3DPlot scatter3D:
                    scatter3D.AutoScaleColor = true;
                    break;
            }
        }
    }

    /// <summary>
    /// The color limits currently in force: the axes' own when pinned, else the first color-mapped
    /// plot's — the one the colorbar is drawn from — else <c>[0, 1]</c>.
    /// </summary>
    public static (double Min, double Max) GetCLim()
    {
        AxesModel axes = Gca();
        if (axes.ColorLimits is { } pinned)
        {
            return (pinned.Min, pinned.Max);
        }

        foreach (PlotObject plot in axes.Plots)
        {
            if (plot is IColorMapped mapped)
            {
                return mapped.ColorRange;
            }
        }

        return (0, 1);
    }

    /// <summary>
    /// Brightens (<paramref name="beta"/> &gt; 0) or darkens (&lt; 0) the current colormap by MATLAB's
    /// gamma rule, and applies the result (MATLAB <c>brighten</c>).
    /// </summary>
    public static void Brighten(double beta) => Colormap(CurrentColormap().Brighten(beta));

    /// <summary>
    /// Sets the colors plots in the current axes cycle through (MATLAB <c>colororder</c>). An empty
    /// list hands the axes back to the theme.
    /// </summary>
    public static void ColorOrder(IReadOnlyList<Core.Drawing.Color> colors)
    {
        ArgumentNullException.ThrowIfNull(colors);
        Gca().ColorOrder = colors.Count > 0 ? colors.ToArray() : null;
    }

    /// <summary>The colors the current axes cycles through, or null when the theme decides.</summary>
    public static IReadOnlyList<Core.Drawing.Color>? GetColorOrder() => Gca().ColorOrder;

    /// <summary>Shows or hides the current axes' colorbar (MATLAB <c>colorbar</c>).</summary>
    public static void Colorbar(bool on = true) => Gca().Colorbar.Visible = on;

    /// <summary>Reads a table from a file (MATLAB <c>readtable</c>); <c>.xlsx</c> uses the workbook reader.</summary>
    public static Table ReadTable(string path, ImportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
            ? Table.ReadXlsx(path, options)
            : Table.ReadCsv(path, options);
    }

    /// <summary>Reads a table from a delimited-text (CSV/TSV) file.</summary>
    public static Table ReadCsv(string path, ImportOptions? options = null) => Table.ReadCsv(path, options);

    /// <summary>Plots a table column against another, applying an optional MATLAB line-spec.</summary>
    public static LinePlot Plot(Table table, string xColumn, string yColumn, string? lineSpec = null)
    {
        AxesModel axes = PrepareAxes();
        LinePlot plot = axes.AddLine(table, xColumn, yColumn);
        ApplyLineSpec(plot, LineSpec.Parse(lineSpec));
        return plot;
    }

    /// <summary>Plots one table column as a scatter series against another.</summary>
    public static ScatterPlot Scatter(Table table, string xColumn, string yColumn)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddScatter(table, xColumn, yColumn);
    }

    /// <summary>Plots a table value column as bars labeled by a category column.</summary>
    public static BarPlot Bar(Table table, string categoryColumn, string valueColumn)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddBar(table, categoryColumn, valueColumn);
    }

    /// <summary>Plots a histogram over the values of a table column.</summary>
    public static HistogramPlot Histogram(Table table, string valueColumn, int binCount = 10)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddHistogram(table, valueColumn, binCount);
    }

    /// <summary>Plots a table column with symmetric vertical error bars from an error column.</summary>
    public static ErrorBarPlot ErrorBar(Table table, string xColumn, string yColumn, string errorColumn)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddErrorBar(table, xColumn, yColumn, errorColumn);
    }

    /// <summary>
    /// Clears the current axes and makes it a polar one (MATLAB <c>polaraxes</c>), returning it. Like
    /// every other verb that draws afresh it obeys <c>hold</c>, so holding a polar axes and asking for
    /// one again keeps what is already drawn.
    /// </summary>
    public static AxesModel PolarAxes()
    {
        AxesModel axes = PrepareAxes();
        axes.MakePolar();
        return axes;
    }

    /// <summary>
    /// Plots a histogram of angles in radians on a polar axes (MATLAB <c>polarhistogram</c>). The bin
    /// edges are given rather than chosen: picking them is the caller's business, because the rule
    /// that picks them is the one <c>histcounts</c> uses.
    /// </summary>
    public static PolarHistogramPlot PolarHistogram(double[] thetaRadians, double[] binEdges)
    {
        AxesModel axes = PrepareAxes();
        axes.MakePolar();
        return axes.AddPolarHistogram(thetaRadians, binEdges);
    }

    /// <summary>Plots a histogram of angles from counts already taken (MATLAB's <c>'BinCounts'</c> form).</summary>
    public static PolarHistogramPlot PolarHistogramOfCounts(double[] binEdges, double[] binCounts)
    {
        AxesModel axes = PrepareAxes();
        axes.MakePolar();
        return axes.AddPolarHistogramOfCounts(binEdges, binCounts);
    }

    /// <summary>Plots angle/radius data on a polar chart (MATLAB <c>polarplot</c>); θ is in radians.</summary>
    public static LinePlot Polar(double[] thetaRadians, double[] r)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddPolar(thetaRadians, r);
    }

    /// <summary>Plots a normalized-impedance locus on a Smith chart (z = real + j·imag).</summary>
    public static LinePlot Smith(double[] impedanceReal, double[] impedanceImag)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddSmith(impedanceReal, impedanceImag);
    }

    /// <summary>Plots a reflection-coefficient locus on a Smith chart, given Γ directly (Γ = real + j·imag).</summary>
    public static LinePlot SmithGamma(double[] gammaReal, double[] gammaImag)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddSmithReflection(gammaReal, gammaImag);
    }

    /// <summary>Plots an eye diagram of a signal sampled at <paramref name="samplesPerSymbol"/> samples per symbol.</summary>
    public static EyeDiagramPlot EyeDiagram(double[] signal, int samplesPerSymbol, int symbolsPerTrace = 2)
    {
        AxesModel axes = PrepareAxes();
        return axes.AddEyeDiagram(signal, samplesPerSymbol, symbolsPerTrace);
    }

    /// <summary>Displays the spectrogram (STFT magnitude, dB) of a real signal (MATLAB <c>spectrogram</c>).</summary>
    public static ImagePlot Spectrogram(double[] signal, double sampleRate, int windowSize = 256, int overlap = 128)
    {
        AxesModel axes = PrepareAxes();
        ImagePlot image = axes.AddSpectrogram(signal, sampleRate, windowSize, overlap);
        axes.PrimaryXAxis.Label = "Time (s)";
        axes.PrimaryYAxis.Label = "Frequency (Hz)";
        return image;
    }

    /// <summary>
    /// Plots the Nyquist diagram of a transfer function num(s)/den(s) (descending powers of s), with
    /// the critical (−1, 0) point marked (MATLAB <c>nyquist</c>).
    /// </summary>
    public static LinePlot Nyquist(double[] numerator, double[] denominator, double omegaMin = 0.01, double omegaMax = 100, int points = 400)
    {
        AxesModel axes = PrepareAxes();
        LinePlot locus = axes.AddNyquist(numerator, denominator, omegaMin, omegaMax, points);
        axes.Title = "Nyquist";
        axes.PrimaryXAxis.Label = "Real";
        axes.PrimaryYAxis.Label = "Imaginary";
        axes.Grid.ShowMajor = true;
        return locus;
    }

    /// <summary>
    /// Plots the Bode diagram (magnitude and phase versus log frequency) of a transfer function
    /// num(s)/den(s) on the current figure, returning both panels (MATLAB <c>bode</c>).
    /// </summary>
    public static BodeChart Bode(double[] numerator, double[] denominator, double omegaMin = 0.1, double omegaMax = 1000, int points = 300)
    {
        FigureModel figure = CurrentFigure;
        figure.Axes.Clear();
        _currentAxes = null;
        BodeChart chart = figure.AddBode(numerator, denominator, omegaMin, omegaMax, points);
        _currentAxes = chart.Magnitude;
        Touch(_currentNumber);
        return chart;
    }

    /// <summary>
    /// Selects (creating if needed) the axes at cell <paramref name="index"/> of a
    /// <paramref name="rows"/> × <paramref name="cols"/> grid and makes it current (MATLAB <c>subplot</c>).
    /// </summary>
    public static AxesModel Subplot(int rows, int cols, int index)
    {
        FigureModel figure = CurrentFigure;
        Rect2D bounds = FigureModel.SubplotBounds(rows, cols, index, index);
        foreach (AxesModel existing in figure.Axes)
        {
            if (BoundsClose(existing.NormalizedBounds, bounds))
            {
                _currentAxes = existing;
                Touch(_currentNumber);
                return existing;
            }
        }

        AxesModel axes = figure.AddSubplot(rows, cols, index);
        _currentAxes = axes;
        Touch(_currentNumber);
        return axes;
    }

    /// <summary>
    /// Selects (creating if needed) the axes spanning cells <paramref name="firstIndex"/>..
    /// <paramref name="lastIndex"/> of a <paramref name="rows"/> × <paramref name="cols"/> grid and
    /// makes it current (MATLAB <c>subplot(m, n, [p1 p2])</c>). The cells must form a rectangle.
    /// </summary>
    public static AxesModel Subplot(int rows, int cols, int firstIndex, int lastIndex)
    {
        FigureModel figure = CurrentFigure;
        Rect2D bounds = FigureModel.SubplotBounds(rows, cols, firstIndex, lastIndex);
        foreach (AxesModel existing in figure.Axes)
        {
            if (BoundsClose(existing.NormalizedBounds, bounds))
            {
                _currentAxes = existing;
                Touch(_currentNumber);
                return existing;
            }
        }

        AxesModel axes = figure.AddSubplot(rows, cols, firstIndex, lastIndex);
        _currentAxes = axes;
        Touch(_currentNumber);
        return axes;
    }

    /// <summary>
    /// Adds a fresh axes to the current figure and makes it current, without placing it anywhere.
    /// A tiled layout decides where its tiles sit, so unlike <see cref="Subplot(int, int, int)"/>
    /// this neither computes bounds nor looks for an axes that already occupies them.
    /// </summary>
    public static AxesModel NewAxes()
    {
        AxesModel axes = CurrentFigure.AddAxes();
        _currentAxes = axes;
        Touch(_currentNumber);
        return axes;
    }

    /// <summary>Links the ranges of several axes so they pan/zoom together (MATLAB <c>linkaxes</c>).</summary>
    public static AxisLinkGroup LinkAxes(AxisLinkMode mode, params AxesModel[] axes) =>
        AxisLinkGroup.Link(mode, axes);

    /// <summary>Links both the X and Y ranges of several axes so they pan/zoom together.</summary>
    public static AxisLinkGroup LinkAxes(params AxesModel[] axes) =>
        AxisLinkGroup.Link(AxisLinkMode.Both, axes);

    /// <summary>Plots a line with a logarithmic Y axis.</summary>
    public static LinePlot SemilogY(double[] xs, double[] ys, string? lineSpec = null)
    {
        LinePlot plot = Plot(xs, ys, lineSpec);
        Gca().PrimaryYAxis.Scale = AxisScaleType.Logarithmic;
        return plot;
    }

    /// <summary>Plots a line with a logarithmic X axis.</summary>
    public static LinePlot SemilogX(double[] xs, double[] ys, string? lineSpec = null)
    {
        LinePlot plot = Plot(xs, ys, lineSpec);
        Gca().PrimaryXAxis.Scale = AxisScaleType.Logarithmic;
        return plot;
    }

    /// <summary>Plots a line with logarithmic X and Y axes.</summary>
    public static LinePlot LogLog(double[] xs, double[] ys, string? lineSpec = null)
    {
        LinePlot plot = Plot(xs, ys, lineSpec);
        Gca().PrimaryXAxis.Scale = AxisScaleType.Logarithmic;
        Gca().PrimaryYAxis.Scale = AxisScaleType.Logarithmic;
        return plot;
    }

    /// <summary>Sets the current axes title.</summary>
    public static void Title(string text) => Gca().Title = text;

    /// <summary>Sets the second line under the current axes' title (MATLAB <c>subtitle</c>).</summary>
    public static void Subtitle(string text) => Gca().Subtitle = text;

    /// <summary>Sets the title over the whole current figure (MATLAB <c>sgtitle</c>).</summary>
    public static void SgTitle(string text) => CurrentFigure.Title = text;

    /// <summary>Shows or hides the rectangular frame around the current axes (MATLAB <c>box</c>).</summary>
    public static void Box(bool on = true) => Gca().FrameVisible = on;

    /// <summary>Adds a reference line down the current axes at one X (MATLAB <c>xline</c>).</summary>
    public static ConstantLinePlot XLine(double x) => Gca().AddXLine(x);

    /// <summary>Adds a reference line across the current axes at one Y (MATLAB <c>yline</c>).</summary>
    public static ConstantLinePlot YLine(double y) => Gca().AddYLine(y);

    /// <summary>Shades the current axes between two X values (MATLAB <c>xregion</c>).</summary>
    public static ConstantRegionPlot XRegion(double x1, double x2) => Gca().AddXRegion(x1, x2);

    /// <summary>Shades the current axes between two Y values (MATLAB <c>yregion</c>).</summary>
    public static ConstantRegionPlot YRegion(double y1, double y2) => Gca().AddYRegion(y1, y2);

    /// <summary>Sets the current X axis label.</summary>
    public static void XLabel(string text) => Gca().PrimaryXAxis.Label = text;

    /// <summary>Sets the label of the Y ruler <c>yyaxis</c> has made active (the left one by default).</summary>
    public static void YLabel(string text) => Gca().ActiveYAxis.Label = text;

    /// <summary>
    /// Makes one side's Y ruler the active one (MATLAB <c>yyaxis left</c> / <c>yyaxis right</c>),
    /// creating the right-hand ruler on first use. Everything y-facing — the label, the limits, the
    /// ticks, and the plots drawn next — follows the active side.
    /// </summary>
    public static AxisModel YyAxis(bool right)
    {
        AxesModel axes = Gca();
        if (axes.YAxes.Count == 1)
        {
            // R2025b's yyaxis makes both sides at once, whichever it names (open item 106): each
            // ruler is inked in the colour order's entry for its side — the left one only when the
            // axes holds nothing yet, since plots already there keep the colours they were drawn in —
            // and the line-style order becomes the one each side steps through a plot at a time.
            // Each side gets a colour order of its own, one colour long (open item 111): the left the
            // colour it was inked in, or its ruler's colour when plots were there; the right the next
            // colour in the cycle. Both inks are the axes' own, so a ruler's ColorMode stays 'auto'.
            IReadOnlyList<Color> palette = axes.ColorOrder is { Count: > 0 } chosen ? chosen : Colors.DefaultSeriesOrder;
            bool empty = axes.Plots.Count == 0;
            AxisModel left = axes.PrimaryYAxis;
            if (empty && left.RulerColor is null)
            {
                left.Ink(palette[0], automatic: true);
            }

            Color next = palette[(empty ? 1 : axes.NextSeriesIndex) % palette.Count];
            axes.AddYAxis().Ink(next, automatic: true);
            axes.SetSideColorOrder(0, [left.RulerColor ?? left.TickLabelStyle.Color]);
            axes.SetSideColorOrder(1, [next]);
            if (axes.LineStyleOrder is null)
            {
                axes.SetLineStyleOrder(YyLineStyleOrder, YyLineStyleWords, asList: false);
            }
        }

        return axes.UseYAxis(right ? 1 : 0);
    }

    /// <summary>The yyaxis line-style order as R2025b writes it, the markers first.</summary>
    private static readonly string[] YyLineStyleWords = ["-", "--", ":", "-.", "o-", "^-", "*-"];

    /// <summary>R2025b's line-style order under yyaxis: <c>- -- : -. o- ^- *-</c>.</summary>
    private static readonly SeriesLineStyle[] YyLineStyleOrder =
    [
        new(DashStyle.Solid, MarkerType.None),
        new(DashStyle.Dash, MarkerType.None),
        new(DashStyle.Dot, MarkerType.None),
        new(DashStyle.DashDot, MarkerType.None),
        new(DashStyle.Solid, MarkerType.Circle),
        new(DashStyle.Solid, MarkerType.TriangleUp),
        new(DashStyle.Solid, MarkerType.Star),
    ];

    /// <summary>Turns the current axes grid on or off.</summary>
    public static void Grid(bool on = true)
    {
        Gca().Grid.ShowMajor = on;
        Gca().Grid.Visible = true;
    }

    /// <summary>
    /// Enables the legend, optionally assigning display names to the plots in order. Only plots that
    /// can appear in a legend are counted: a backdrop image (imshow) or another non-legend plot must
    /// not swallow the first name and push every series' label one place along.
    /// </summary>
    public static void Legend(params string[] names)
    {
        AxesModel axes = Gca();
        int next = 0;
        foreach (PlotObject plot in axes.Plots)
        {
            if (next >= names.Length)
            {
                break;
            }

            if (plot is ILegendItem)
            {
                plot.DisplayName = names[next++];
            }
        }

        ShowLegend(axes.Legend);
    }

    /// <summary>Puts a legend on its axes, a deleted one coming back as a live object.</summary>
    private static void ShowLegend(LegendModel legend)
    {
        GraphObjectLifecycle.Revive(legend);
        legend.Hidden = false;
        legend.Visible = true;
    }

    /// <summary>
    /// Enables <paramref name="axes"/>' legend showing exactly <paramref name="plots"/>, in that
    /// order. Every other series on the axes keeps its row but is left out of the drawing, which is
    /// what MATLAB's <c>legend(ax, h)</c> means: name these, hide the rest.
    /// </summary>
    public static LegendModel Legend(AxesModel axes, IReadOnlyList<PlotObject> plots)
    {
        ArgumentNullException.ThrowIfNull(axes);
        ArgumentNullException.ThrowIfNull(plots);

        LegendModel legend = axes.Legend;
        legend.SyncEntries(axes.Plots
            .OfType<ILegendItem>().Cast<PlotObject>().Where(static p => p.ShowsInLegend).ToList());

        foreach (LegendEntryModel entry in legend.Entries)
        {
            entry.Visible = entry.Plot is not null && plots.Any(p => ReferenceEquals(p, entry.Plot));
        }

        // Rows are drawn in list order, so the requested order has to become the list order.
        for (int wanted = 0; wanted < plots.Count; wanted++)
        {
            for (int at = wanted; at < legend.Entries.Count; at++)
            {
                if (ReferenceEquals(legend.Entries[at].Plot, plots[wanted]))
                {
                    if (at != wanted)
                    {
                        legend.Entries.Move(at, wanted);
                    }

                    break;
                }
            }
        }

        ShowLegend(legend);
        Touch(GetFigureNumber(axes.Parent as FigureModel ?? CurrentFigure));
        return legend;
    }

    /// <summary>Adds a text label at the given data point on the current axes (MATLAB <c>text</c>).</summary>
    public static TextAnnotation Text(double x, double y, string text) => Gca().AddText(x, y, text);

    /// <summary>
    /// Adds a text label at a point in space (MATLAB <c>text(x, y, z, str)</c>). The height is only
    /// read in a 3D axes, so this is safe to call before the axes has been switched into 3D.
    /// </summary>
    public static TextAnnotation Text(double x, double y, double z, string text)
    {
        TextAnnotation annotation = Gca().AddText(x, y, text);
        annotation.Z = z;
        return annotation;
    }

    /// <summary>Adds an arrow between two data points on the current axes (MATLAB <c>annotation('arrow')</c>).</summary>
    public static ArrowAnnotation Arrow(double x1, double y1, double x2, double y2) =>
        Gca().AddArrow(x1, y1, x2, y2);

    /// <summary>Adds a plain line annotation between two data points on the current axes.</summary>
    public static ArrowAnnotation Line(double x1, double y1, double x2, double y2) =>
        Gca().AddLineAnnotation(x1, y1, x2, y2);

    /// <summary>Sets whether subsequent plots accumulate (MATLAB <c>hold on/off</c>).</summary>
    public static void Hold(bool on = true) => Gca().Hold = on;

    /// <summary>Sets the current X axis limits and disables auto-scaling on it.</summary>
    public static void XLim(double min, double max)
    {
        AxisModel axis = Gca().PrimaryXAxis;
        axis.AutoScale = false;
        axis.Range = new DataRange(min, max);
    }

    /// <summary>Sets the active Y ruler's limits and disables auto-scaling on it.</summary>
    public static void YLim(double min, double max)
    {
        AxisModel axis = Gca().ActiveYAxis;
        axis.AutoScale = false;
        axis.Range = new DataRange(min, max);
    }

    /// <summary>Clears the current figure's axes and annotations (MATLAB <c>clf</c>).</summary>
    public static void Clf()
    {
        _currentFigure?.Axes.Clear();
        _currentFigure?.Annotations.Clear();
        _currentAxes = null;
        Touch(_currentNumber);
    }

    /// <summary>Clears figure <paramref name="number"/>, making it current first (MATLAB <c>clf(n)</c>).</summary>
    public static void Clf(int number)
    {
        Figure(number);
        Clf();
    }

    /// <summary>
    /// Removes figure <paramref name="number"/> from the registry (MATLAB <c>close</c>), returning
    /// whether it was there. The most recently touched surviving figure becomes current, so a later
    /// <c>gcf</c> or bare <c>plot</c> lands somewhere sensible; with none left, the next figure verb
    /// starts again at figure 1.
    /// </summary>
    public static bool CloseFigure(int number)
    {
        // Announced before the removal, while the figure and everything in it still stand — a
        // figure's DeleteFcn runs against a figure that still exists, as MATLAB's does. Outside the
        // registry lock, because the announcement may run script code that comes straight back here.
        if (TryGetFigure(number, out FigureModel closing))
        {
            GraphObjectLifecycle.NotifyDeleting(closing);
        }

        lock (Registry)
        {
            if (!Figures.Remove(number))
            {
                return false;
            }

            TouchStamps.Remove(number);
            if (_currentNumber != number)
            {
                return true;
            }

            _currentFigure = null;
            _currentNumber = 0;
            _currentAxes = null;

            int successor = MostRecentlyTouched();
            if (successor != 0)
            {
                Figure(successor);
            }

            return true;
        }
    }

    /// <summary>Signals a host to display the current figure.</summary>
    public static void Show() => FigureShown?.Invoke(null, CurrentFigure);

    /// <summary>Resets the figure registry and the current-figure/current-axes/hold state (run start, tests).</summary>
    public static void Reset()
    {
        lock (Registry)
        {
            Figures.Clear();
            TouchStamps.Clear();
        }

        _currentFigure = null;
        _currentNumber = 0;
        _currentAxes = null; // hold lives on the axes, so dropping them drops it
    }

    /// <summary>
    /// Moves the figure registry out and leaves it as <see cref="Reset"/> does. A deployed component's
    /// figures are its own (R2025b, <c>k4_client</c>: a second component counts none of the first's),
    /// so the runtime moves one component's figures out before another component's call and puts
    /// them back with <see cref="PutState"/> (compiler and SDK plan, stage K4).
    /// </summary>
    internal static object TakeState()
    {
        RegistryState state;
        lock (Registry)
        {
            state = new RegistryState(
                new Dictionary<int, FigureModel>(Figures), new Dictionary<int, long>(TouchStamps),
                _currentFigure, _currentNumber, _currentAxes);
        }

        Reset();
        return state;
    }

    /// <summary>Replaces the figure registry with one <see cref="TakeState"/> moved out.</summary>
    internal static void PutState(object state)
    {
        var held = (RegistryState)state;
        lock (Registry)
        {
            Figures.Clear();
            TouchStamps.Clear();
            foreach ((int number, FigureModel figure) in held.Figures)
            {
                Figures[number] = figure;
            }

            foreach ((int number, long stamp) in held.TouchStamps)
            {
                TouchStamps[number] = stamp;
            }
        }

        _currentFigure = held.Current;
        _currentNumber = held.Number;
        _currentAxes = held.Axes;
    }

    private sealed record RegistryState(
        Dictionary<int, FigureModel> Figures, Dictionary<int, long> TouchStamps, FigureModel? Current, int Number, AxesModel? Axes);

    private static FigureModel CreateFigure()
    {
        var figure = new FigureModel();
        _currentAxes = null;
        return figure;
    }

    /// <summary>The data extent of a grid vector (falls back to 0..count for empty/degenerate input).</summary>
    private static DataRange VectorExtent(double[] values, int count)
    {
        if (values.Length == 0)
        {
            return new DataRange(0, System.Math.Max(count, 1));
        }

        double min = values[0];
        double max = values[0];
        foreach (double v in values)
        {
            min = System.Math.Min(min, v);
            max = System.Math.Max(max, v);
        }

        return max > min ? new DataRange(min, max) : new DataRange(min, min + 1);
    }

    private static double[] Ramp(int count)
    {
        var values = new double[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = i;
        }

        return values;
    }

    /// <summary>Whether two normalized-bounds rectangles refer to the same subplot cell.</summary>
    private static bool BoundsClose(Rect2D a, Rect2D b)
    {
        const double tol = 1e-6;
        return System.Math.Abs(a.X - b.X) < tol
            && System.Math.Abs(a.Y - b.Y) < tol
            && System.Math.Abs(a.Width - b.Width) < tol
            && System.Math.Abs(a.Height - b.Height) < tol;
    }

    [ThreadStatic]
    private static int _addingWithoutReplace;

    /// <summary>
    /// For as long as the scope is held, a drawing call adds to the current axes as MATLAB's low-level
    /// <c>patch</c>, <c>surface</c> and <c>rectangle</c> do: they never call newplot, so neither the
    /// axes nor the figure is replaced, whatever hold says (open item 110).
    /// </summary>
    public static IDisposable AddingWithoutReplace()
    {
        _addingWithoutReplace++;
        return new WithoutReplaceScope();
    }

    private sealed class WithoutReplaceScope : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                _addingWithoutReplace--;
            }
        }
    }

    /// <summary>Returns the current axes, resetting it first when not holding.</summary>
    private static AxesModel PrepareAxes()
    {
        if (_addingWithoutReplace > 0)
        {
            return Gca();
        }

        ApplyFigureNextPlot();
        AxesModel axes = Gca();
        if (!IsHolding)
        {
            ResetAxesForReplace(axes);
        }

        return axes;
    }

    /// <summary>
    /// Does what the current figure's <c>NextPlot</c> says before a plot goes into it: nothing at all
    /// while it is <c>'add'</c>, which is what every figure starts as and so what nothing here has
    /// ever done differently.
    /// </summary>
    /// <remarks>
    /// Holding wins over the figure's word. MATLAB reaches the same place by having <c>hold on</c>
    /// set the figure's NextPlot to <c>'add'</c> as well — but its <c>hold off</c> then sets the
    /// figure to <c>'replace'</c>, which here would turn the commonest line in any script into an
    /// instruction to wipe the figure. Reading hold as the override it plainly is gets the behaviour
    /// without the trap; it is a recorded divergence.
    /// </remarks>
    private static void ApplyFigureNextPlot()
    {
        if (IsHolding || _currentFigure is not { } figure)
        {
            return;
        }

        switch (figure.NextPlot)
        {
            case FigureNextPlot.New:
                Figure();
                break;

            case FigureNextPlot.Replace:
                Clf();

                // 'replace' takes the figure's own properties with it, which is the whole of what
                // separates it from 'replacechildren'.
                figure.Background = Core.Drawing.Colors.White;
                figure.Title = string.Empty;
                figure.Colormap = null;
                figure.Alphamap = null;

                // Obeyed once: R2025b's newplot sets the figure back to 'add' after acting on it
                // (observeFigureNextPlot.m; open item 142, oi142_imshow B26), so the next plot
                // into the figure does not clear it again.
                figure.NextPlot = FigureNextPlot.Add;
                break;

            case FigureNextPlot.ReplaceChildren:
                Clf();
                figure.NextPlot = FigureNextPlot.Add;
                break;

            default:
                break;
        }
    }

    /// <summary>
    /// Returns axes to the state a fresh plot expects — MATLAB's <c>NextPlot = 'replace'</c>. Plotting
    /// over an old plot must not inherit its title, labels, frozen limits, colorbar, or 3D view, or a
    /// script run a second time draws its new data inside the first run's decoration.
    /// The subplot cell (<see cref="AxesModel.NormalizedBounds"/>), the background, the title's font,
    /// and hold are kept: those describe the axes, not the plot that was in it.
    /// </summary>
    private static void ResetAxesForReplace(AxesModel axes)
    {
        // An axes with two Y rulers belongs to yyaxis, and there each side is replaced on its own:
        // plotting against the right ruler must not wipe the left series, or the second half of every
        // two-sided script would erase the first. The shared decoration is left alone for the same
        // reason — the other side is still using the x ruler, the title, and the legend.
        if (axes.YAxes.Count > 1)
        {
            int active = axes.ActiveYAxisIndex;
            for (int i = axes.Plots.Count - 1; i >= 0; i--)
            {
                if (axes.Plots[i].YAxisIndex == active)
                {
                    axes.Plots.RemoveAt(i);
                }
            }

            ResetAxis(axes.ActiveYAxis);
            axes.RestartSideSeries(active);
            return;
        }

        // 'replacechildren' — a uiaxes — takes away what was drawn and nothing else (U5): the
        // limits follow the new data, and the title, labels, grid and view stay.
        AxesEmptying?.Invoke(axes);

        if (axes.ReplaceChildrenOnly)
        {
            axes.Plots.Clear();
            axes.Annotations.Clear();
            axes.Lights.Clear();
            axes.PrimaryXAxis.AutoScale = true;
            axes.PrimaryYAxis.AutoScale = true;
            axes.ZAxis.AutoScale = true;
            return;
        }

        axes.Plots.Clear();
        axes.Annotations.Clear();
        axes.Lights.Clear();
        axes.Title = string.Empty;

        while (axes.XAxes.Count > 1)
        {
            axes.XAxes.RemoveAt(axes.XAxes.Count - 1);
        }

        while (axes.YAxes.Count > 1)
        {
            axes.YAxes.RemoveAt(axes.YAxes.Count - 1);
        }

        axes.ClearSideColorOrders();
        ResetAxis(axes.PrimaryXAxis);
        ResetAxis(axes.PrimaryYAxis);
        ResetAxis(axes.ZAxis);
        ResetAxis(axes.RAxis);
        ResetAxis(axes.ThetaAxis);
        axes.ThetaAxis.AutoScale = false;
        axes.ThetaAxis.Range = new DataRange(0, 360);

        axes.Grid.ShowMajor = false;
        axes.Grid.ShowMinor = false;

        // Replacing deletes the legend, as R2025b's newplot does: a handle to it dies (open item 110).
        if (axes.Legend.Visible)
        {
            GraphObjectLifecycle.NotifyDeleting(axes.Legend);
        }

        axes.Legend.Visible = false;
        axes.Legend.Hidden = false;
        axes.Legend.NamesUnnamed = false;
        axes.Colorbar.Visible = false;
        axes.EqualAspect = false;
        axes.FrameVisible = true;

        // An axes imshow hid, gave a data aspect and drew over comes back as a fresh one does in
        // R2025b's replacing newplot (open item 142); its colormap and colour limits are kept, as
        // this build's colormap(map) writes the axes' own.
        axes.Visible = true;
        axes.DataAspectRatio = null;
        axes.Layer = AxesLayer.Bottom;
        axes.Is3D = false;
        axes.Azimuth = -37.5;
        axes.Elevation = 30;

        // Polar is a mode like 3-D, so replacing what is drawn puts the axes back on square paper.
        // A script that means to keep the circle says polaraxes, or draws with an angular verb.
        axes.IsPolar = false;
        axes.ThetaZeroLocation = ThetaZeroLocation.Right;
        axes.ThetaDirection = ThetaDirection.CounterClockwise;
        axes.ThetaAxisUnits = AngleUnits.Degrees;

        // Back to the default angle and back to not having been chosen: a reset axes has made no
        // choices, and RAxisLocationMode is what says so.
        axes.RAxisLocation = 80;
        axes.RAxisLocationManual = false;
        AxesReplaced?.Invoke(axes);
    }

    /// <summary>
    /// Called once a replacing plot has reset an axes, before the new plot is drawn into it: where the
    /// script layer puts back what R2025b's reset reads from the defaults held above the axes (open
    /// item 369).
    /// </summary>
    public static Action<AxesModel>? AxesReplaced { get; set; }

    private static void ResetAxis(AxisModel axis)
    {
        axis.Label = string.Empty;
        axis.AutoScale = true;
        axis.Scale = AxisScaleType.Linear;

        // What R2025b's replacing newplot resets and image, imagesc and imshow set: the direction,
        // the ticks' side and a label's own visibility (open item 142).
        axis.Inverted = false;
        axis.TickDirection = null;
        axis.LabelVisible = null;
        axis.RulerCategories = null; // a plot that replaces another starts a numeric ruler (open item 120)
    }

    private static void ApplyLineSpec(LinePlot plot, LineSpec spec)
    {
        (Core.Drawing.Color? color, Core.Drawing.DashStyle? dash, Core.Drawing.MarkerType? marker) = ResolveLineSpec(spec);
        if (color is { } c)
        {
            plot.Color = c;
        }

        if (dash is { } d)
        {
            plot.DashStyle = d;
        }

        if (marker is { } m)
        {
            plot.Marker = m;
        }
    }

    /// <summary>The 3D twin of the line-spec applier; the two plot types share no base that carries these.</summary>
    private static void ApplyLineSpec(Line3DPlot plot, LineSpec spec)
    {
        (Core.Drawing.Color? color, Core.Drawing.DashStyle? dash, Core.Drawing.MarkerType? marker) = ResolveLineSpec(spec);
        if (color is { } c)
        {
            plot.Color = c;
        }

        if (dash is { } d)
        {
            plot.DashStyle = d;
        }

        if (marker is { } m)
        {
            plot.Marker = m;
        }
    }

    /// <summary>
    /// What a parsed line-spec actually changes, with null meaning "leave the plot's own value". A
    /// marker with no line character means markers only, which is MATLAB's reading of a bare "o".
    /// </summary>
    private static (Core.Drawing.Color? Color, Core.Drawing.DashStyle? Dash, Core.Drawing.MarkerType? Marker) ResolveLineSpec(LineSpec spec)
    {
        Core.Drawing.DashStyle? dash = null;
        if (spec.LineSpecified && spec.Dash is { } explicitDash)
        {
            dash = explicitDash;
        }
        else if (spec.MarkerSpecified && !spec.LineSpecified)
        {
            dash = Core.Drawing.DashStyle.None;
        }

        return (spec.Color, dash, spec.Marker);
    }
}
