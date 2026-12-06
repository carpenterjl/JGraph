using System.ComponentModel;
using JGraph.Core.Drawing;
using JGraph.Core.Primitives;

namespace JGraph.Core.Model;

/// <summary>
/// A coordinate system within a <see cref="FigureModel"/>: one or more X and Y axes, the plotted
/// content, a grid, and a legend. An axes occupies a rectangular fraction of the figure
/// (<see cref="NormalizedBounds"/>) so that multiple axes can be tiled into subplots.
/// </summary>
public sealed class AxesModel : GraphObject
{
    private string _title = string.Empty;
    private TextStyle _titleStyle = new(Colors.Black, 15, bold: true);
    private string _subtitle = string.Empty;
    private TextStyle _subtitleStyle = new(Colors.Black, 12);
    private Color _background = Colors.White;
    private Color? _backgroundColor;
    private Rect2D _normalizedBounds = new(0, 0, 1, 1);
    private double _autoScalePadding = 0.07;
    private bool _equalAspect;
    private bool _frameVisible = true;
    private bool _is3D;
    private bool _isPolar;
    private ThetaZeroLocation _thetaZeroLocation = ThetaZeroLocation.Right;
    private double _thetaZeroOffset;
    private ThetaDirection _thetaDirection = ThetaDirection.CounterClockwise;
    private AngleUnits _thetaAxisUnits = AngleUnits.Degrees;
    private double _rAxisLocation = 80;
    private double _azimuth = -37.5;
    private double _elevation = 30;
    private double _roll;
    private IReadOnlyList<Color>? _colorOrder;
    private Vector3D _plotBoxAspect = new(1, 1, 1);
    private int _activeYAxisIndex;
    private DataRange _bubbleSizeRange = BubbleScale.DefaultSizeRange;
    private DataRange? _bubbleSizeLimits;
    private AxesLayer _layer = AxesLayer.Bottom;
    private double _lineWidth = 1.0;
    private Box3DStyle _boxStyle = Box3DStyle.Back;
    private Color _ambientLightColor = Colors.White;
    private double _titleFontSizeMultiplier = 1.1;
    private double _labelFontSizeMultiplier = 1.1;
    private TitleHorizontalAlignment _titleHorizontalAlignment = TitleHorizontalAlignment.Center;
    private ColorScaleType _colorScale = ColorScaleType.Linear;
    private Colormap? _colormap;
    private DataRange? _colorLimits;
    private Vector3D? _dataAspectRatio;
    private IReadOnlyList<SeriesLineStyle>? _lineStyleOrder;
    private int _nextSeriesIndex;
    private readonly List<int> _sideSeries = [];
    private Vector3D? _cameraPosition;
    private Vector3D? _cameraTarget;
    private Vector3D? _cameraUpVector;
    private double? _cameraViewAngle;
    private ProjectionType _projection = ProjectionType.Orthographic;
    private SortMethodType _sortMethod = SortMethodType.Depth;
    private bool _clipping = true;
    private DataRange? _alphaLimits;
    private IReadOnlyList<double>? _alphamap;
    private ColorScaleType _alphaScale = ColorScaleType.Linear;
    private Vector3D _currentPointFront;
    private Vector3D _currentPointBack;
    private Rect2D? _innerTarget;
    private Thickness? _plotBoxMargins;
    private PositionConstraintType _positionConstraint = PositionConstraintType.OuterPosition;
    private int? _layoutTile;
    private int _layoutRowSpan = 1;
    private int _layoutColumnSpan = 1;
    private TiledLayoutOptionsModel? _layoutOptions;
    private List<InteractionModel>? _interactions;
    private bool _interactionsDisabled;
    private AxesToolbarModel? _toolbar;

    public AxesModel()
    {
        Name = "Axes";
        XAxes = new GraphObjectCollection<AxisModel>(this);
        YAxes = new GraphObjectCollection<AxisModel>(this);
        Plots = new GraphObjectCollection<PlotObject>(this);
        Annotations = new GraphObjectCollection<AnnotationObject>(this);
        Lights = new GraphObjectCollection<LightModel>(this);

        Grid = new GridModel();
        Grid.SetParent(this);
        Legend = new LegendModel();
        Legend.SetParent(this);
        Colorbar = new ColorbarModel();
        Colorbar.SetParent(this);
        BubbleLegend = new BubbleLegendModel();
        BubbleLegend.SetParent(this);
        foreach (GraphObject furniture in (GraphObject[])[Legend, Colorbar, BubbleLegend])
        {
            GraphObject shown = furniture;
            shown.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(Visible) && shown.Visible)
                {
                    _shownAt[shown] = NextOrder(); // on the creation clock, so a tiled layout can list furniture among tiles (ADR 0376)
                }
            };
        }

        ZAxis = new AxisModel(AxisOrientation.Vertical, AxisPosition.Left) { Name = "ZAxis" };
        ZAxis.SetParent(this);

        // The angular rulers are built for every axes, as the Z ruler is, so that a script can set
        // their ticks or limits before anything is drawn and a saved figure keeps them. A full turn is
        // not something to be fitted to the data — the circle is the whole point — so the theta ruler
        // starts pinned, while r fits like an ordinary scale.
        RAxis = new AxisModel(AxisOrientation.Vertical, AxisPosition.Left) { Name = "RAxis" };
        RAxis.SetParent(this);
        ThetaAxis = new AxisModel(AxisOrientation.Horizontal, AxisPosition.Bottom)
        {
            Name = "ThetaAxis",
            AutoScale = false,
            Range = new DataRange(0, 360),
        };
        ThetaAxis.SetParent(this);

        XAxes.Add(new AxisModel(AxisOrientation.Horizontal, AxisPosition.Bottom));
        YAxes.Add(new AxisModel(AxisOrientation.Vertical, AxisPosition.Left));

        // Which side new plots land on is a property of the axes, not of each plotting verb: MATLAB's
        // yyaxis says "from here on, draw against this ruler" and every verb obeys without being told.
        // Binding here is what makes that true for all sixty of them at once.
        Plots.CollectionChanged += (_, e) =>
        {
            // An emptied axes starts its color cycle over, which is what makes cla, hold off, and a
            // replacing plot verb all behave like MATLAB's newplot without any of them knowing a
            // counter exists. Removing one plot leaves the counter alone: survivors keep their colors.
            if (Plots.Count == 0)
            {
                _nextSeriesIndex = 0;

                // A yyaxis side counts on through a delete, as R2025b's does; replacing and cla
                // restart it themselves (RestartSideSeries).
                if (YAxes.Count < 2)
                {
                    _sideSeries.Clear();
                }
            }

            if (e.NewItems is not null)
            {
                foreach (PlotObject plot in e.NewItems.OfType<PlotObject>())
                {
                    plot.AdoptAxesDefaults(this);
                }
            }

            if (_activeYAxisIndex == 0 || e.NewItems is null)
            {
                return;
            }

            foreach (PlotObject plot in e.NewItems.OfType<PlotObject>())
            {
                // A plot that already names a ruler keeps it, so loading a file or copying an object
                // reproduces what was saved rather than what the axes happens to be pointing at.
                if (plot.YAxisIndex == 0)
                {
                    plot.YAxisIndex = _activeYAxisIndex;
                }
            }
        };
    }

    /// <summary>The X axes. The first entry is the primary (bottom) axis.</summary>
    public GraphObjectCollection<AxisModel> XAxes { get; }

    /// <summary>The Y axes. The first entry is the primary (left) axis.</summary>
    public GraphObjectCollection<AxisModel> YAxes { get; }

    /// <summary>The plotted content drawn in this coordinate system.</summary>
    public GraphObjectCollection<PlotObject> Plots { get; }

    /// <summary>
    /// Annotations drawn over the plots, clipped to the plot area. Their anchors are data coordinates
    /// (unless an annotation's <see cref="AnnotationObject.Space"/> says otherwise), so they follow
    /// zoom and pan. Annotations never influence auto-scaling.
    /// </summary>
    public GraphObjectCollection<AnnotationObject> Annotations { get; }

    /// <summary>
    /// The lights illuminating this axes' 3D content. Empty by default, which is what makes a
    /// <c>surf</c> flat colormap color until a script says otherwise, exactly as in MATLAB. Lights
    /// sum, and 2D content ignores them entirely.
    /// </summary>
    public GraphObjectCollection<LightModel> Lights { get; }

    private readonly Dictionary<GraphObject, long> _shownAt = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// When the legend, the colour bar or the bubble legend was last shown, as a number that grows
    /// with every showing: R2025b lists them among their figure's children newest first (open item
    /// 297, probe p297b). Zero for one never shown. The number is read off the clock
    /// <see cref="GraphObject.CreationOrder"/> is, so it orders a showing among objects made
    /// (a tiled layout's children, ADR 0376).
    /// </summary>
    public long ShownOrder(GraphObject furniture) =>
        _shownAt.TryGetValue(furniture, out long at) ? at : 0;

    private GraphicsGroupModel[] _groups = [];

    /// <summary>
    /// The groups and transforms made in this axes, nested ones included, oldest first (open item
    /// 296). They draw nothing themselves; their members stay in <see cref="Plots"/>,
    /// <see cref="Annotations"/> and <see cref="Lights"/>, and a group's visibility and matrix reach
    /// them when they are drawn and fitted (<see cref="GraphicsGroupIndex"/>). A snapshot: adding or
    /// removing a group replaces the list.
    /// </summary>
    [Browsable(false)]
    public IReadOnlyList<GraphicsGroupModel> Groups => _groups;

    /// <summary>Records a group made in this axes or in one of its groups.</summary>
    public void AddGroup(GraphicsGroupModel group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (Array.IndexOf(_groups, group) >= 0)
        {
            return;
        }

        group.SetParent(this);
        _groups = [.. _groups, group];
        Invalidate(InvalidationKind.Render);
    }

    /// <summary>Forgets the groups <paramref name="gone"/> names, as a deletion does.</summary>
    public void RemoveGroups(IEnumerable<GraphicsGroupModel> gone)
    {
        var doomed = new HashSet<GraphicsGroupModel>(gone, ReferenceEqualityComparer.Instance);
        if (!_groups.Any(doomed.Contains))
        {
            return;
        }

        foreach (GraphicsGroupModel group in _groups.Where(doomed.Contains))
        {
            group.SetParent(null);
        }

        _groups = [.. _groups.Where(group => !doomed.Contains(group))];
        Invalidate(InvalidationKind.Render);
    }

    /// <summary>
    /// The colors plots cycle through, overriding the theme's series palette for this axes only
    /// (MATLAB <c>colororder</c>). Null — the default — leaves the theme in charge, which is what
    /// keeps a figure following a theme switch.
    /// </summary>
    [Browsable(false)]
    public IReadOnlyList<Color>? ColorOrder
    {
        get => _colorOrder;
        set => SetProperty(ref _colorOrder, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The dash-and-marker cycle auto-styled series step through after the color order wraps
    /// (MATLAB <c>LineStyleOrder</c>), or null for the default single solid entry.
    /// </summary>
    [Browsable(false)]
    public IReadOnlyList<SeriesLineStyle>? LineStyleOrder
    {
        get => _lineStyleOrder;
        set
        {
            LineStyleOrderWords = null;
            LineStyleOrderIsList = false;
            SetProperty(ref _lineStyleOrder, value, InvalidationKind.Render);
        }
    }

    /// <summary>
    /// The <see cref="LineStyleOrder"/> as it was written — R2025b reads it back so, <c>o-</c> as
    /// <c>o-</c> — and whether it was written as a list rather than as text (open item 111); null when
    /// the styles say it all.
    /// </summary>
    [Browsable(false)]
    public IReadOnlyList<string>? LineStyleOrderWords { get; private set; }

    /// <summary>Whether <see cref="LineStyleOrderWords"/> were written as a list (a cell or string array).</summary>
    [Browsable(false)]
    public bool LineStyleOrderIsList { get; private set; }

    /// <summary>Sets the line-style order with the words it was written in.</summary>
    public void SetLineStyleOrder(IReadOnlyList<SeriesLineStyle>? styles, IReadOnlyList<string>? words, bool asList)
    {
        LineStyleOrder = styles;
        LineStyleOrderWords = styles is null ? null : words;
        LineStyleOrderIsList = styles is not null && asList;
    }

    private readonly List<IReadOnlyList<Color>?> _sideColorOrders = [];

    /// <summary>
    /// The colour order one side of a yyaxis axes cycles through, or null when it has none of its own
    /// (open item 111): R2025b gives each side its own, one colour long when yyaxis makes it, and
    /// <c>ax.ColorOrder</c> and <c>colororder</c> read and write the active side's.
    /// </summary>
    public IReadOnlyList<Color>? SideColorOrder(int yAxisIndex) =>
        yAxisIndex >= 0 && yAxisIndex < _sideColorOrders.Count ? _sideColorOrders[yAxisIndex] : null;

    /// <summary>Gives one yyaxis side its colour order; its auto-coloured plots follow it.</summary>
    public void SetSideColorOrder(int yAxisIndex, IReadOnlyList<Color>? order)
    {
        while (_sideColorOrders.Count <= yAxisIndex)
        {
            _sideColorOrders.Add(null);
        }

        _sideColorOrders[yAxisIndex] = order is { Count: > 0 } ? order : null;
        Invalidate(InvalidationKind.Render);
    }

    /// <summary>Forgets the sides' colour orders, as an axes made one-sided again does.</summary>
    public void ClearSideColorOrders() => _sideColorOrders.Clear();

    /// <summary>
    /// How many series slots this axes has handed out since it was last empty — the 0-based seat of
    /// the next auto-styled plot in the color cycle (MATLAB's <c>ColorOrderIndex</c> and
    /// <c>NextSeriesIndex</c> are this number spoken 1-based). Writable so a script can rewind or
    /// skip the cycle.
    /// </summary>
    [Browsable(false)]
    public int NextSeriesIndex
    {
        get => _nextSeriesIndex;
        set => _nextSeriesIndex = System.Math.Max(0, value);
    }

    /// <summary>
    /// Hands out the next series slot: which palette seat the plot occupies and which line-style
    /// entry goes with it. Colors advance first and the line style steps once per full lap of the
    /// palette, which is MATLAB's law for the two cycles.
    /// </summary>
    public SeriesSlot TakeSeriesSlot()
    {
        int index = _nextSeriesIndex++;
        IReadOnlyList<Color> palette = _colorOrder is { Count: > 0 } chosen ? chosen : Colors.DefaultSeriesOrder;
        SeriesLineStyle style = _lineStyleOrder is { Count: > 0 } order
            ? order[index / palette.Count % order.Count]
            : SeriesLineStyle.Solid;
        return new SeriesSlot(index, palette[index % palette.Count], style);
    }

    /// <summary>
    /// Hands out the next slot on one side of a yyaxis axes (two or more Y rulers): every plot on a
    /// side takes the colour order's entry for that side, and the line-style order steps one entry a
    /// plot — R2025b's rule (open item 106). Each side counts on its own, from the first plot drawn on
    /// it since it was last emptied, and the shared count (ColorOrderIndex) does not move. An axes
    /// with one Y ruler hands out the shared slot.
    /// </summary>
    public SeriesSlot TakeSeriesSlot(int yAxisIndex)
    {
        if (YAxes.Count < 2)
        {
            return TakeSeriesSlot();
        }

        int side = System.Math.Clamp(yAxisIndex, 0, YAxes.Count - 1);
        while (_sideSeries.Count <= side)
        {
            _sideSeries.Add(0);
        }

        int index = _sideSeries[side]++;

        // A side with its own colour order cycles it as any axes cycles its colours, the style
        // stepping each time the colours come round (open item 111); one colour long, as yyaxis
        // makes it, that is a style a plot.
        if (SideColorOrder(side) is { } own)
        {
            SeriesLineStyle stepped = _lineStyleOrder is { Count: > 0 } styles
                ? styles[index / own.Count % styles.Count]
                : SeriesLineStyle.Solid;
            return new SeriesSlot(index, own[index % own.Count], stepped);
        }

        IReadOnlyList<Color> palette = _colorOrder is { Count: > 0 } chosen ? chosen : Colors.DefaultSeriesOrder;
        SeriesLineStyle style = _lineStyleOrder is { Count: > 0 } order ? order[index % order.Count] : SeriesLineStyle.Solid;
        return new SeriesSlot(index, palette[side % palette.Count], style);
    }

    /// <summary>How many slots one yyaxis side has handed out since it last started over.</summary>
    public int SideSeriesCount(int yAxisIndex) =>
        yAxisIndex >= 0 && yAxisIndex < _sideSeries.Count ? _sideSeries[yAxisIndex] : 0;

    /// <summary>
    /// Starts one side's count again, as a replacing plot or <c>cla</c> on that side does; the other
    /// side's plots keep their seats.
    /// </summary>
    public void RestartSideSeries(int yAxisIndex)
    {
        if (yAxisIndex >= 0 && yAxisIndex < _sideSeries.Count)
        {
            _sideSeries[yAxisIndex] = 0;
        }
    }

    /// <summary>
    /// The palette color a plot's slot resolves to today, without advancing anything. A plot that
    /// never took a slot (built through the API rather than a script) answers by its position, which
    /// is how those plots have always been colored; one seated on a yyaxis side answers that side's.
    /// </summary>
    public Color PeekSeriesColor(PlotObject plot)
    {
        IReadOnlyList<Color> palette = _colorOrder is { Count: > 0 } chosen ? chosen : Colors.DefaultSeriesOrder;
        if (plot.SeriesSide >= 0)
        {
            return SideColorOrder(plot.SeriesSide) is { } own
                ? own[System.Math.Max(0, plot.SeriesIndex) % own.Count]
                : palette[plot.SeriesSide % palette.Count];
        }

        int index = plot.SeriesIndex;
        if (index < 0)
        {
            index = 0;
            foreach (PlotObject candidate in Plots.InDrawOrder())
            {
                if (ReferenceEquals(candidate, plot))
                {
                    break;
                }

                index++;
            }
        }

        return palette[index % palette.Count];
    }

    /// <summary>The grid lines.</summary>
    public GridModel Grid { get; }

    /// <summary>Whether the grid and ticks are drawn under or over the data (MATLAB <c>Layer</c>).</summary>
    [Category("Appearance")]
    public AxesLayer Layer
    {
        get => _layer;
        set => SetProperty(ref _layer, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The width in pixels of the axis lines, box, and tick marks (MATLAB <c>LineWidth</c> — which
    /// there defaults to half a point; the JGraph default of 1 is what every figure was drawn with,
    /// recorded as a divergence).
    /// </summary>
    [Category("Appearance"), DisplayName("Line width")]
    public double LineWidth
    {
        get => _lineWidth;
        set => SetProperty(ref _lineWidth, System.Math.Max(0.1, value), InvalidationKind.Render);
    }

    /// <summary>How much of the 3D coordinate box is outlined (MATLAB <c>BoxStyle</c>).</summary>
    [Category("3D View"), DisplayName("Box style")]
    public Box3DStyle BoxStyle
    {
        get => _boxStyle;
        set => SetProperty(ref _boxStyle, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The color of the one ambient light every lit object here sees (MATLAB
    /// <c>AmbientLightColor</c>). White — the default — multiplies nothing away, and like MATLAB it
    /// only shows while a light object exists.
    /// </summary>
    [Category("3D View"), DisplayName("Ambient light color")]
    public Color AmbientLightColor
    {
        get => _ambientLightColor;
        set => SetProperty(ref _ambientLightColor, value, InvalidationKind.Render);
    }

    /// <summary>How much larger than the axes font the title is drawn (MATLAB <c>TitleFontSizeMultiplier</c>).</summary>
    [Category("General"), DisplayName("Title size multiplier")]
    public double TitleFontSizeMultiplier
    {
        get => _titleFontSizeMultiplier;
        set => SetProperty(ref _titleFontSizeMultiplier, System.Math.Max(0.1, value), InvalidationKind.Layout);
    }

    /// <summary>How much larger than the axes font the axis labels are drawn (MATLAB <c>LabelFontSizeMultiplier</c>).</summary>
    [Category("General"), DisplayName("Label size multiplier")]
    public double LabelFontSizeMultiplier
    {
        get => _labelFontSizeMultiplier;
        set => SetProperty(ref _labelFontSizeMultiplier, System.Math.Max(0.1, value), InvalidationKind.Layout);
    }

    /// <summary>Where the title sits over the plot area (MATLAB <c>TitleHorizontalAlignment</c>).</summary>
    [Category("General"), DisplayName("Title alignment")]
    public TitleHorizontalAlignment TitleHorizontalAlignment
    {
        get => _titleHorizontalAlignment;
        set => SetProperty(ref _titleHorizontalAlignment, value, InvalidationKind.Layout);
    }

    /// <summary>
    /// True once a script has chosen the axes font size (MATLAB <c>FontSizeMode</c> 'manual').
    /// Setting the mode back to automatic restores the built-in sizes. Either way the sizes are
    /// fresh when this is written, so the automatic scaling starts over (open item 118).
    /// </summary>
    [Browsable(false)]
    public bool FontSizeManual
    {
        get => _fontSizeManual;
        set
        {
            _fontSizeManual = value;
            _autoFontScale = 1;
        }
    }

    private bool _fontSizeManual;
    private double _autoFontScale = 1;

    /// <summary>
    /// How far the automatic font sizes are scaled for the plot box's size (open item 118): 1 at full
    /// size, 0.8 at the smallest. The styles hold the scaled sizes, so a script reads the size that is
    /// drawn; this remembers the factor so a new box can scale them again from where they are.
    /// </summary>
    [Browsable(false)]
    public double AutoFontScale => _autoFontScale;

    /// <summary>
    /// Scales the automatic font sizes to a plot box as R2025b does (open item 118, <see cref="AxesFontRule"/>)
    /// and says whether any size changed. A size a script chose, a <c>uiaxes</c> and an axes in a
    /// <c>uifigure</c> keep theirs; a title or subtitle style a script chose keeps its size too.
    /// </summary>
    public bool ApplyAutoFont(double plotWidthPx, double plotHeightPx)
    {
        if (AutoFontBox is { } box)
        {
            (plotWidthPx, plotHeightPx) = (box.Width, box.Height);
        }

        bool fixedSize = _fontSizeManual || IsUiAxes || (Parent as FigureModel)?.IsUiFigure == true
            || !(plotWidthPx > 0) || !(plotHeightPx > 0);
        double target = fixedSize ? 1 : AxesFontRule.AutoScale(plotWidthPx, plotHeightPx);
        if (System.Math.Abs(target - _autoFontScale) < 1e-9)
        {
            SyncFurnitureFonts();
            return false;
        }

        double ratio = target / _autoFontScale;
        static double Scaled(double size, double by) => System.Math.Round(size * by, 6);
        foreach (AxisModel ruler in RulersForFont())
        {
            ruler.TickLabelStyle = ruler.TickLabelStyle.WithSize(Scaled(ruler.TickLabelStyle.FontSize, ratio));
            ruler.LabelStyle = ruler.LabelStyle.WithSize(Scaled(ruler.LabelStyle.FontSize, ratio));
        }

        if (!TitleStyleManual)
        {
            TitleStyle = TitleStyle.WithSize(Scaled(TitleStyle.FontSize, ratio));
            SubtitleStyle = SubtitleStyle.WithSize(Scaled(SubtitleStyle.FontSize, ratio));
        }

        _autoFontScale = target;
        SyncFurnitureFonts();
        return true;
    }

    /// <summary>
    /// The box, in pixels, the automatic font is read at in place of the plot box, or null for the plot
    /// box. A MATLAB-dialect tile of a tiled layout reads its font at the box R2025b reads it at, which
    /// is not its own plot box (open item 369).
    /// </summary>
    [Browsable(false)]
    public Size2D? AutoFontBox { get; set; }

    /// <summary>
    /// Forgets the automatic scaling: for sizes that have just been set afresh by a theme, so the next
    /// frame scales them from their built-in values again.
    /// </summary>
    public void ResetAutoFont() => _autoFontScale = 1;

    /// <summary>
    /// Puts the automatic scaling back so the sizes are the built-in ones again: what a document
    /// saves, so a figure loaded into a frame of its own is not shrunk twice (open item 118).
    /// </summary>
    public void UndoAutoFont()
    {
        if (System.Math.Abs(_autoFontScale - 1) < 1e-9)
        {
            return;
        }

        double ratio = 1 / _autoFontScale;
        static double Scaled(double size, double by) => System.Math.Round(size * by, 6);
        foreach (AxisModel ruler in RulersForFont())
        {
            ruler.TickLabelStyle = ruler.TickLabelStyle.WithSize(Scaled(ruler.TickLabelStyle.FontSize, ratio));
            ruler.LabelStyle = ruler.LabelStyle.WithSize(Scaled(ruler.LabelStyle.FontSize, ratio));
        }

        if (!TitleStyleManual)
        {
            TitleStyle = TitleStyle.WithSize(Scaled(TitleStyle.FontSize, ratio));
            SubtitleStyle = SubtitleStyle.WithSize(Scaled(SubtitleStyle.FontSize, ratio));
        }

        _autoFontScale = 1;
        SyncFurnitureFonts();
    }

    /// <summary>
    /// How large the legend's and the colorbar's text is against the axes font while a script has not
    /// chosen their size: 1 for this library's look, 0.9 for the MATLAB dialect, where R2025b draws
    /// both at nine tenths of the axes font and shrinks them with it (open item 118).
    /// </summary>
    [Browsable(false)]
    public double FurnitureFontFactor { get; set; } = 1;

    /// <summary>
    /// Gives the legend and the colorbar the axes font times <see cref="FurnitureFontFactor"/>, unless
    /// a script wrote their <c>FontSize</c>. Called whenever the axes font settles: after the
    /// automatic scaling and after a written <c>FontSize</c>.
    /// </summary>
    public void SyncFurnitureFonts()
    {
        double size = System.Math.Round(PrimaryXAxis.TickLabelStyle.FontSize * FurnitureFontFactor, 6);
        if (!Legend.FontSizeManual && Legend.TextStyle.FontSize != size)
        {
            Legend.TextStyle = Legend.TextStyle.WithSize(size);
        }

        if (!Colorbar.FontSizeManual && Colorbar.TickLabelStyle.FontSize != size)
        {
            Colorbar.TickLabelStyle = Colorbar.TickLabelStyle.WithSize(size);
        }
    }

    /// <summary>
    /// <see cref="ApplyAutoFont(double, double)"/> for the plot box the renderer last laid out or,
    /// before any frame, an estimate of it: what a script reading the font before a draw sees.
    /// </summary>
    public bool ApplyAutoFont()
    {
        Rect2D plot = (LastLayout ?? AxesLayoutSnapshot.Estimate(this, ReferenceSize())).PlotAreaPx;
        return ApplyAutoFont(plot.Width, plot.Height);
    }

    private IEnumerable<AxisModel> RulersForFont()
    {
        foreach (AxisModel ruler in XAxes)
        {
            yield return ruler;
        }

        foreach (AxisModel ruler in YAxes)
        {
            yield return ruler;
        }

        yield return ZAxis;
        if (RAxis is { } r)
        {
            yield return r;
        }

        if (ThetaAxis is { } theta)
        {
            yield return theta;
        }
    }

    /// <summary>
    /// True once a script has chosen the plot box aspect (MATLAB <c>PlotBoxAspectRatioMode</c>
    /// 'manual'); automatic is the default cube.
    /// </summary>
    [Browsable(false)]
    public bool PlotBoxAspectManual { get; set; }

    /// <summary>How values are spread over the color limits (MATLAB <c>ColorScale</c>).</summary>
    [Category("Appearance"), DisplayName("Color scale")]
    public ColorScaleType ColorScale
    {
        get => _colorScale;
        set => SetProperty(ref _colorScale, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The colormap this axes hands to its color-mapped plots (MATLAB <c>Colormap</c>), or null for
    /// the automatic one. The color-mapped plots keep their own copies — this is what new plots are
    /// seeded from and what a script reads back, so <c>colormap</c> works whichever side of the
    /// plotting verb it is called on.
    /// </summary>
    [Browsable(false)]
    public Colormap? Colormap
    {
        get => _colormap;
        set => SetProperty(ref _colormap, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The color limits this axes pins its color-mapped plots to (MATLAB <c>CLim</c>), or null when
    /// each plot scales to its own data. Like <see cref="Colormap"/>, plots carry their own working
    /// values seeded from this.
    /// </summary>
    [Browsable(false)]
    public DataRange? ColorLimits
    {
        get => _colorLimits;
        set => SetProperty(ref _colorLimits, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The relative lengths one data unit takes along x, y, and z (MATLAB <c>daspect</c>), or null
    /// to fit the data freely. (1, 1, 1) is <c>axis equal</c> said with numbers.
    /// </summary>
    [Browsable(false)]
    public Vector3D? DataAspectRatio
    {
        get => _dataAspectRatio;
        set => SetProperty(ref _dataAspectRatio, value, InvalidationKind.Layout);
    }

    /// <summary>The legend (hidden until enabled).</summary>
    public LegendModel Legend { get; }

    /// <summary>The colorbar (hidden until enabled). Legends the first color-mapped plot's colormap.</summary>
    public ColorbarModel Colorbar { get; }

    /// <summary>The bubble legend (hidden until enabled). Legends <see cref="BubbleScale"/>.</summary>
    public BubbleLegendModel BubbleLegend { get; }

    /// <summary>
    /// The smallest and largest bubble diameter in points (MATLAB <c>bubblesize</c>). It belongs to
    /// the axes rather than to a chart because two bubble charts drawn together must be read against
    /// one scale, or the reader cannot compare them.
    /// </summary>
    [Category("Appearance"), DisplayName("Bubble size range")]
    public DataRange BubbleSizeRange
    {
        get => _bubbleSizeRange;
        set => SetProperty(ref _bubbleSizeRange, Sane(value), InvalidationKind.Render);
    }

    /// <summary>
    /// The data values mapped onto the ends of <see cref="BubbleSizeRange"/> (MATLAB
    /// <c>bubblelim</c>), or null to take them from the data. Null is not a range a script can read,
    /// so <c>get</c> answers with the effective limits instead — see <see cref="BubbleScale"/>.
    /// </summary>
    [Browsable(false)]
    public DataRange? BubbleSizeLimits
    {
        get => _bubbleSizeLimits;
        set => SetProperty(ref _bubbleSizeLimits, value is { } range ? Sane(range) : null, InvalidationKind.Render);
    }

    /// <summary>
    /// How this axes turns a bubble chart's size value into a diameter: the size range as set, and the
    /// value limits either as set or as taken from every bubble chart drawn here. Reading the limits
    /// off the siblings is what makes two charts share one scale without either being told about the
    /// other.
    /// </summary>
    [Browsable(false)]
    public BubbleScale BubbleScale => new(ResolveBubbleLimits(), _bubbleSizeRange);

    /// <summary>The bubble value limits in force, worked out from the data when none were set.</summary>
    public DataRange ResolveBubbleLimits()
    {
        if (_bubbleSizeLimits is { } fixedLimits)
        {
            return fixedLimits;
        }

        DataRange limits = DataRange.Empty;
        foreach (PlotObject plot in Plots)
        {
            if (!plot.Visible || plot is not IBubbleData { BubbleSizing: true, SizeData: { } sizes })
            {
                continue;
            }

            foreach (double size in sizes)
            {
                if (double.IsFinite(size))
                {
                    limits = limits.Include(size);
                }
            }
        }

        return limits.IsEmpty ? DataRange.Unit : limits;
    }

    /// <summary>Orders a pair and refuses the non-finite, so a bad pair cannot make bubbles vanish.</summary>
    private static DataRange Sane(DataRange range)
    {
        if (!double.IsFinite(range.Min) || !double.IsFinite(range.Max))
        {
            return DataRange.Unit;
        }

        return range.Min <= range.Max ? range : new DataRange(range.Max, range.Min);
    }

    /// <summary>
    /// The Z axis. Always constructed so its label/range/tick configuration persists, but only
    /// consulted (for autoscale, projection, and drawing) when <see cref="Is3D"/> is true.
    /// </summary>
    public AxisModel ZAxis { get; }

    /// <summary>
    /// The radial ruler of a polar axes. Always constructed, like <see cref="ZAxis"/>, but only
    /// consulted when <see cref="IsPolar"/> is true.
    /// </summary>
    public AxisModel RAxis { get; }

    /// <summary>The angular ruler of a polar axes. Its range and ticks are in degrees.</summary>
    public AxisModel ThetaAxis { get; }

    /// <summary>The primary (first) X axis.</summary>
    public AxisModel PrimaryXAxis => XAxes[0];

    /// <summary>The primary (first) Y axis.</summary>
    public AxisModel PrimaryYAxis => YAxes[0];

    /// <summary>
    /// Which Y ruler the y-facing verbs read and write, and which new plots bind to (MATLAB
    /// <c>yyaxis left</c> / <c>yyaxis right</c>). Like <see cref="Hold"/> this is an editing mode
    /// rather than part of the figure's appearance, so it is neither saved nor shown in the inspector:
    /// a reloaded two-ruler figure comes back with the left side active, which is where MATLAB starts.
    /// </summary>
    [Browsable(false)]
    public int ActiveYAxisIndex
    {
        get => _activeYAxisIndex;
        set => _activeYAxisIndex = System.Math.Clamp(value, 0, YAxes.Count - 1);
    }

    /// <summary>The Y ruler <see cref="ActiveYAxisIndex"/> names, falling back to the primary one.</summary>
    public AxisModel ActiveYAxis =>
        _activeYAxisIndex > 0 && _activeYAxisIndex < YAxes.Count ? YAxes[_activeYAxisIndex] : PrimaryYAxis;

    [Category("General")]
    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value ?? string.Empty, InvalidationKind.Layout);
    }

    /// <summary>How the axes title is drawn (font, size, weight, color).</summary>
    [Category("General"), DisplayName("Title style")]
    public TextStyle TitleStyle
    {
        get => _titleStyle;
        set => SetProperty(ref _titleStyle, value, InvalidationKind.Layout);
    }

    /// <summary>
    /// A second line under the title (MATLAB <c>subtitle</c>), for the qualification a title should
    /// not have to carry — the conditions a run was made under, the units, the date.
    /// </summary>
    [Category("General")]
    public string Subtitle
    {
        get => _subtitle;
        set => SetProperty(ref _subtitle, value ?? string.Empty, InvalidationKind.Layout);
    }

    /// <summary>How the subtitle is drawn. Smaller and lighter than the title, so it reads as second.</summary>
    [Category("General"), DisplayName("Subtitle style")]
    public TextStyle SubtitleStyle
    {
        get => _subtitleStyle;
        set => SetProperty(ref _subtitleStyle, value, InvalidationKind.Layout);
    }

    [Category("Appearance")]
    public Color Background
    {
        get => _background;
        set => SetProperty(ref _background, value, InvalidationKind.Render);
    }

    /// <summary>Whether a script chose <see cref="Background"/> (its <c>Color</c>): a theme then leaves it alone (open item 40).</summary>
    [Browsable(false)]
    public bool BackgroundManual { get; set; }

    /// <summary>Whether a script chose <see cref="TitleStyle"/>: a theme then leaves it alone (open item 40).</summary>
    [Browsable(false)]
    public bool TitleStyleManual { get; set; }

    /// <summary>
    /// The fill behind this axes' whole cell, or null to let the figure show through (M84).
    /// </summary>
    /// <remarks>
    /// <see cref="Background"/> — MATLAB's <c>Color</c> — fills the plot box. This fills the cell the
    /// box sits in, ticks, labels and all, which is what MATLAB's <c>UIAxes.BackgroundColor</c> means
    /// and the one property a <c>uiaxes</c> documents that a plain <c>axes</c> does not. Null by
    /// default, so an axes nobody made through <c>uiaxes</c> draws exactly as it always has.
    /// </remarks>
    [Category("Appearance"), DisplayName("Background colour")]
    public Color? BackgroundColor
    {
        get => _backgroundColor;
        set => SetProperty(ref _backgroundColor, value, InvalidationKind.Render);
    }

    /// <summary>
    /// This axes' placement within the figure expressed as fractions in [0, 1] of the figure size
    /// (X and Y measured from the top-left). Defaults to the whole figure.
    /// </summary>
    [Category("Appearance"), DisplayName("Bounds")]
    public Rect2D NormalizedBounds
    {
        get => _normalizedBounds;
        set => SetProperty(ref _normalizedBounds, value, InvalidationKind.Layout);
    }

    private UiContainerModel? _container;
    private UiUnits _units = UiUnits.Normalized;
    private Rect2D? _pixelBounds;
    private UiGridCell? _gridCell;
    private bool _replaceChildrenOnly;
    private bool _positionIsOuter;

    /// <summary>
    /// Whether MATLAB's <c>Position</c> is this axes' outer rectangle rather than its plot box —
    /// true of a <c>uiaxes</c>, whose <c>PositionConstraint</c> starts as <c>outerposition</c> (U5).
    /// </summary>
    [Browsable(false)]
    public bool PositionIsOuter
    {
        get => _positionIsOuter;
        set => SetProperty(ref _positionIsOuter, value, InvalidationKind.None);
    }

    /// <summary>
    /// Whether this axes was made by <c>uiaxes</c> (app-building plan, U7): MATLAB's
    /// <c>matlab.ui.control.UIAxes</c>, which is an axes and a class of its own. It is the axes
    /// placed by its outer box, which nothing but <c>uiaxes</c> asks for.
    /// </summary>
    [Browsable(false)]
    public bool IsUiAxes => _positionIsOuter;

    /// <summary>
    /// MATLAB's <c>NextPlot = 'replacechildren'</c>, which is what a <c>uiaxes</c> starts with
    /// (app-building plan, U5): a new plot takes away what was drawn and leaves the title, the
    /// labels and the grid alone, so an app that titles its axes once and redraws on every change
    /// keeps its title.
    /// </summary>
    [Browsable(false)]
    public bool ReplaceChildrenOnly
    {
        get => _replaceChildrenOnly;
        set => SetProperty(ref _replaceChildrenOnly, value, InvalidationKind.None);
    }

    /// <summary>
    /// The cell this axes sits in while its container is a grid (app-building plan, U5): MATLAB's
    /// <c>Layout.Row</c> and <c>Layout.Column</c>. The grid pins <see cref="PixelBounds"/> to it.
    /// </summary>
    [Browsable(false)]
    public UiGridCell? GridCell
    {
        get => _gridCell;
        set => SetProperty(ref _gridCell, value, InvalidationKind.Layout);
    }

    /// <summary>
    /// The panel this axes is placed in, or null when it is placed in the figure itself (app-building
    /// plan, U2). The axes stays in its figure's list either way; this is what its fractions are
    /// fractions of, what it is clipped to, and what MATLAB's <c>Parent</c> answers.
    /// </summary>
    [Browsable(false)]
    public UiContainerModel? Container
    {
        get => _container;
        set => SetProperty(ref _container, value, InvalidationKind.Layout);
    }

    /// <summary>MATLAB's <c>Units</c> for this axes' position rectangles; normalized by default.</summary>
    [Browsable(false)]
    public UiUnits Units
    {
        get => _units;
        set => SetProperty(ref _units, value, InvalidationKind.Layout);
    }

    /// <summary>
    /// The rectangle this axes is pinned to while its <see cref="Units"/> are not normalized, as
    /// MATLAB's pixel rectangle (1-based left and bottom, Y upward) in its container: the plot box
    /// when <see cref="InnerTarget"/> is set, the cell otherwise. Null while normalized. It is what
    /// keeps an axes placed in pixels where it is when its figure is resized.
    /// </summary>
    [Browsable(false)]
    public Rect2D? PixelBounds
    {
        get => _pixelBounds;
        set => SetProperty(ref _pixelBounds, value, InvalidationKind.Layout);
    }

    /// <summary>
    /// The rectangle the renderer places this axes by — <see cref="InnerTarget"/> if the plot box is
    /// pinned, <see cref="NormalizedBounds"/> otherwise — as fractions of an area of the given size,
    /// Y downward. An axes pinned in absolute units is converted against that size here, so it holds
    /// its pixels whatever the area becomes.
    /// </summary>
    public Rect2D PlacementIn(Size2D area)
    {
        if (_pixelBounds is not { } pixels || area.Width <= 0 || area.Height <= 0)
        {
            return _innerTarget ?? _normalizedBounds;
        }

        return new Rect2D(
            (pixels.X - 1) / area.Width,
            1 - (((pixels.Y - 1) + pixels.Height) / area.Height),
            pixels.Width / area.Width,
            pixels.Height / area.Height);
    }

    /// <summary>The size in pixels of the area this axes is placed in: its panel's, or its figure's.</summary>
    public Size2D ReferenceSize() =>
        _container?.InnerPixelSize ?? (Parent as FigureModel)?.Size ?? new Size2D(560, 420);

    /// <summary>
    /// Fractional padding added around the data extent when a ruler auto-scales under the
    /// <c>padded</c> limit method: about 7%, as R2025b pads (open item 99).
    /// </summary>
    [Category("Behavior"), DisplayName("Auto-scale padding")]
    public double AutoScalePadding
    {
        get => _autoScalePadding;
        set => SetProperty(ref _autoScalePadding, System.Math.Max(0, value), InvalidationKind.Layout);
    }

    /// <summary>
    /// When true, one data unit spans the same number of pixels on both axes (MATLAB <c>axis equal</c>):
    /// the plot area is shrunk to a centered rectangle of the correct aspect so circles render round.
    /// Used by polar, Smith, and Nyquist plots. Only meaningful with linear scales.
    /// </summary>
    [Category("Behavior"), DisplayName("Equal aspect")]
    public bool EqualAspect
    {
        get => _equalAspect;
        set => SetProperty(ref _equalAspect, value, InvalidationKind.Layout);
    }

    /// <summary>
    /// When true, plotting into these axes adds to what is already there instead of replacing it
    /// (MATLAB <c>hold on</c>). Hold belongs to the axes, as in MATLAB, so it ends when the axes does —
    /// a new figure or <c>clf</c> starts unheld. It is a transient editing mode, not part of the
    /// figure's appearance, so it is neither saved to a <c>.graph</c> file nor shown in the inspector.
    /// </summary>
    [Browsable(false)]
    public bool Hold { get; set; }

    /// <summary>
    /// When true (default), the rectangular axis frame is drawn around the plot area. Polar and Smith
    /// charts turn it off because they draw their own circular grid instead.
    /// </summary>
    [Category("Appearance"), DisplayName("Frame visible")]
    public bool FrameVisible
    {
        get => _frameVisible;
        set => SetProperty(ref _frameVisible, value, InvalidationKind.Render);
    }

    /// <summary>
    /// When true, this axes renders as a 3D coordinate box: plots implementing the 3D drawing
    /// interface are projected through the camera angles below, and dragging rotates the view
    /// instead of panning. Set automatically by the surface-plot verbs.
    /// </summary>
    [Category("3D View"), DisplayName("3D")]
    public bool Is3D
    {
        get => _is3D;
        set
        {
            // Entering three dimensions turns the wall grid on, which is the figure every 3D verb
            // has always produced (the old renderer drew it unconditionally) and what MATLAB's own
            // surf and plot3 show. Leaving changes nothing: 2D axes keep whatever grid they chose.
            if (value && !_is3D)
            {
                Grid.ShowMajor = true;
            }

            SetProperty(ref _is3D, value, InvalidationKind.Layout);
        }
    }

    /// <summary>
    /// When true, this axes renders as a circle: every plot's first coordinate is read as an angle and
    /// its second as a radius, the rings and spokes of <see cref="RAxis"/> and <see cref="ThetaAxis"/>
    /// stand in for the rectangular grid, and no Cartesian frame, ticks or labels are drawn. Set by
    /// <c>polaraxes</c> and by the angular plotting verbs, the same way the surface verbs set
    /// <see cref="Is3D"/>.
    /// </summary>
    [Category("Polar"), DisplayName("Polar")]
    public bool IsPolar
    {
        get => _isPolar;
        set => SetProperty(ref _isPolar, value, InvalidationKind.Layout);
    }

    /// <summary>Which compass point θ = 0 sits at (MATLAB <c>ThetaZeroLocation</c>).</summary>
    [Category("Polar"), DisplayName("Theta zero location")]
    public ThetaZeroLocation ThetaZeroLocation
    {
        get => _thetaZeroLocation;
        set => SetProperty(ref _thetaZeroLocation, value, InvalidationKind.Render);
    }

    /// <summary>
    /// A further rotation of the whole chart, in degrees, on top of <see cref="ThetaZeroLocation"/>
    /// (M83).
    /// </summary>
    /// <remarks>
    /// MATLAB has no such property, and this build needs one for a reason its four-word cousin cannot
    /// meet: a drag that turns the chart moves it by whatever angle the pointer moved, and
    /// <see cref="ThetaZeroLocation"/> holds four compass points. Shifting <c>ThetaLim</c> was the
    /// other candidate and does not rotate anything — the visible turn decides which angles are drawn,
    /// not where a drawn one lands. Recorded as a divergence in ADR 0083.
    /// </remarks>
    [Category("Polar"), DisplayName("Theta zero offset")]
    public double ThetaZeroOffset
    {
        get => _thetaZeroOffset;
        set => SetProperty(ref _thetaZeroOffset, value, InvalidationKind.Render);
    }

    /// <summary>Which way θ increases (MATLAB <c>ThetaDirection</c>).</summary>
    [Category("Polar"), DisplayName("Theta direction")]
    public ThetaDirection ThetaDirection
    {
        get => _thetaDirection;
        set => SetProperty(ref _thetaDirection, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The unit angles are read and written in (MATLAB <c>ThetaAxisUnits</c>). It governs the numbers
    /// crossing the boundary, not the drawing: <see cref="ThetaAxis"/> always holds degrees, because a
    /// ruler that changed units under its own ticks could not be compared with itself.
    /// </summary>
    [Category("Polar"), DisplayName("Theta axis units")]
    public AngleUnits ThetaAxisUnits
    {
        get => _thetaAxisUnits;
        set => SetProperty(ref _thetaAxisUnits, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The angle in degrees along which the r tick labels are written (MATLAB <c>RAxisLocation</c>).
    /// The default 80° keeps them off the horizontal spoke, where a data curve most often runs.
    /// </summary>
    [Category("Polar"), DisplayName("R axis location")]
    public double RAxisLocation
    {
        get => _rAxisLocation;
        set
        {
            RAxisLocationManual = true;
            SetProperty(ref _rAxisLocation, value, InvalidationKind.Render);
        }
    }

    /// <summary>
    /// True once a script has chosen the angle the r labels are written along (MATLAB
    /// <c>RAxisLocationMode</c> 'manual'). It carries its own flag rather than reading a nullable,
    /// because 80° is both the automatic answer and an angle a script may legitimately ask for.
    /// </summary>
    [Browsable(false)]
    public bool RAxisLocationManual { get; set; }

    /// <summary>The camera azimuth in degrees (rotation about the vertical axis; MATLAB view() convention).</summary>
    [Category("3D View")]
    public double Azimuth
    {
        get => _azimuth;
        set => SetProperty(ref _azimuth, value, InvalidationKind.Render);
    }

    /// <summary>The camera elevation in degrees, clamped to [-90, 90].</summary>
    [Category("3D View")]
    public double Elevation
    {
        get => _elevation;
        set => SetProperty(ref _elevation, System.Math.Clamp(value, -90, 90), InvalidationKind.Render);
    }

    /// <summary>
    /// The camera roll in degrees: how far it is turned about the direction it is already looking
    /// (MATLAB <c>camroll</c>). Positive rolls the camera anticlockwise, so the scene inside the plot
    /// area appears to turn clockwise.
    /// </summary>
    [Category("3D View")]
    public double Roll
    {
        get => _roll;
        set => SetProperty(ref _roll, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The relative side lengths of the 3D plot box (MATLAB <c>pbaspect</c>). The default cube is what
    /// every 3D axes had before M45; only the ratios matter, since the box is scaled to fit the plot
    /// area either way.
    /// </summary>
    [Category("3D View"), DisplayName("Plot box aspect")]
    public Vector3D PlotBoxAspect
    {
        get => _plotBoxAspect;
        set
        {
            // pbaspect and daspect both shape the same box, so the one written last is the one in
            // charge; a stored data aspect would silently override this write every frame.
            _dataAspectRatio = null;
            SetProperty(ref _plotBoxAspect, value, InvalidationKind.Render);
        }
    }

    /// <summary>
    /// Where the camera stands, in data coordinates (MATLAB <c>CameraPosition</c>), or null to
    /// stand where <see cref="Azimuth"/> and <see cref="Elevation"/> put it. Null is what every
    /// figure drew before M74, so an untouched axes projects exactly as it always did.
    /// </summary>
    [Browsable(false)]
    public Vector3D? CameraPosition
    {
        get => _cameraPosition;
        set => SetProperty(ref _cameraPosition, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The point the camera looks at, in data coordinates (MATLAB <c>CameraTarget</c>), or null for
    /// the center of the plot box. A manual target is what the plot area centers on.
    /// </summary>
    [Browsable(false)]
    public Vector3D? CameraTarget
    {
        get => _cameraTarget;
        set => SetProperty(ref _cameraTarget, value, InvalidationKind.Render);
    }

    /// <summary>
    /// Which data direction points up the screen (MATLAB <c>CameraUpVector</c>), or null for +z,
    /// the up every 3D axes has used. <see cref="Roll"/> turns the camera about its own axis after
    /// this vector has chosen the frame.
    /// </summary>
    [Browsable(false)]
    public Vector3D? CameraUpVector
    {
        get => _cameraUpVector;
        set => SetProperty(ref _cameraUpVector, value, InvalidationKind.Render);
    }

    /// <summary>
    /// How wide a cone the camera sees, in degrees (MATLAB <c>CameraViewAngle</c>), or null to fit
    /// the plot box to the plot area — which is what MATLAB's own automatic view angle means.
    /// </summary>
    [Browsable(false)]
    public double? CameraViewAngle
    {
        get => _cameraViewAngle;
        set
        {
            if (value is { } angle && (double.IsNaN(angle) || angle <= 0 || angle >= 180))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value), angle, "The camera view angle is an angle strictly between 0 and 180 degrees.");
            }

            SetProperty(ref _cameraViewAngle, value, InvalidationKind.Render);
        }
    }

    /// <summary>Parallel rays or a viewpoint (MATLAB <c>Projection</c>). Consulted only in 3D.</summary>
    [Browsable(false)]
    public ProjectionType Projection
    {
        get => _projection;
        set => SetProperty(ref _projection, value, InvalidationKind.Render);
    }

    /// <summary>How the faces of each 3D object are ordered (MATLAB <c>SortMethod</c>).</summary>
    [Browsable(false)]
    public SortMethodType SortMethod
    {
        get => _sortMethod;
        set => SetProperty(ref _sortMethod, value, InvalidationKind.Render);
    }

    /// <summary>
    /// Whether plotted content is confined to the plot area (MATLAB <c>Clipping</c>). Off lets a
    /// curve run out into the margins, which is how MATLAB shows data that leaves the limits.
    /// </summary>
    [Browsable(false)]
    public bool Clipping
    {
        get => _clipping;
        set => SetProperty(ref _clipping, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The alpha-data limits this axes maps transparency over (MATLAB <c>ALim</c>), or null while
    /// each plot spreads its own alpha data over the whole map.
    /// </summary>
    [Browsable(false)]
    public DataRange? AlphaLimits
    {
        get => _alphaLimits;
        set => SetProperty(ref _alphaLimits, value, InvalidationKind.Render);
    }

    /// <summary>
    /// The transparencies alpha data is looked up in (MATLAB <c>Alphamap</c>), or null for the
    /// even ramp from clear to opaque. Unlike a colormap this is a plain list of numbers, because
    /// that is what MATLAB's alphamap is.
    /// </summary>
    [Browsable(false)]
    public IReadOnlyList<double>? Alphamap
    {
        get => _alphamap;
        set => SetProperty(ref _alphamap, value, InvalidationKind.Render);
    }

    /// <summary>How alpha data is spread over <see cref="AlphaLimits"/> (MATLAB <c>AlphaScale</c>).</summary>
    [Browsable(false)]
    public ColorScaleType AlphaScale
    {
        get => _alphaScale;
        set => SetProperty(ref _alphaScale, value, InvalidationKind.Render);
    }

    /// <summary>
    /// Where the pointer last crossed this axes, as the two ends of the line of sight through it
    /// (MATLAB <c>CurrentPoint</c>). Interaction state, not document state: it is never serialized,
    /// and a figure that has never been pointed at answers zeros.
    /// </summary>
    [Browsable(false)]
    public (Vector3D Front, Vector3D Back) CurrentPoint => (_currentPointFront, _currentPointBack);

    /// <summary>
    /// Records where the pointer is. Deliberately silent — a redraw provoked by moving the mouse
    /// would chase its own tail, and nothing is drawn from this.
    /// </summary>
    public void SetCurrentPoint(Vector3D front, Vector3D back)
    {
        _currentPointFront = front;
        _currentPointBack = back;
    }

    /// <summary>
    /// The plot box this axes was asked to occupy, in the same fractions and the same downward Y as
    /// <see cref="NormalizedBounds"/>, or null while the cell is what was asked for. Setting it makes
    /// the renderer derive the cell each frame by inflating this rectangle by the margins it measured,
    /// which is what MATLAB's <c>PositionConstraint</c> of <c>'innerposition'</c> means.
    /// </summary>
    [Browsable(false)]
    public Rect2D? InnerTarget
    {
        get => _innerTarget;
        set => SetProperty(ref _innerTarget, value, InvalidationKind.Layout);
    }

    /// <summary>
    /// R2025b's default plot box: the margins a new axes keeps between its cell and its plot box,
    /// as fractions of the cell — <c>Position [0.13 0.11 0.775 0.815]</c> in an
    /// <c>OuterPosition</c> of <c>[0 0 1 1]</c> (open item 87, probe <c>probe_87</c>), measured
    /// left, top, right, bottom. The margins grow when the ticks, labels and title need more.
    /// </summary>
    public static readonly Thickness MatlabPlotBoxMargins = new(0.13, 1 - 0.11 - 0.815, 1 - 0.13 - 0.775, 0.11);

    /// <summary>
    /// The least margins the plot box keeps inside its cell while the cell is what was asked for, as
    /// fractions of the cell (left, top, right, bottom), or null for the tight layout JGraph has
    /// always drawn: the plot box as large as the decorations leave it. A MATLAB-dialect axes takes
    /// <see cref="MatlabPlotBoxMargins"/> when it is made, so its <c>Position</c> reads what R2025b's
    /// does; a pinned plot box (<see cref="InnerTarget"/>) ignores it, and so does a <c>uiaxes</c>.
    /// </summary>
    [Browsable(false)]
    public Thickness? PlotBoxMargins
    {
        get => _plotBoxMargins;
        set => SetProperty(ref _plotBoxMargins, value, InvalidationKind.Layout);
    }

    /// <summary>
    /// Whether <see cref="PlotBoxMargins"/> place this axes' plot box: the cell is what was asked
    /// for, the axes is not a <c>uiaxes</c>, and the margins are set.
    /// </summary>
    public bool KeepsPlotBoxMargins => _plotBoxMargins is not null && _innerTarget is null && !_positionIsOuter;

    /// <summary>
    /// The decoration margins an axes of <paramref name="cell"/>'s size keeps clear: the measured
    /// ones, each widened to the <see cref="PlotBoxMargins"/> fraction of the cell when that is more.
    /// </summary>
    public Thickness MarginsWithin(Thickness measured, Rect2D cell)
    {
        if (!KeepsPlotBoxMargins)
        {
            return measured;
        }

        Thickness keep = _plotBoxMargins!.Value;
        return new Thickness(
            System.Math.Max(measured.Left, keep.Left * cell.Width),
            System.Math.Max(measured.Top, keep.Top * cell.Height),
            System.Math.Max(measured.Right, keep.Right * cell.Width),
            System.Math.Max(measured.Bottom, keep.Bottom * cell.Height));
    }

    /// <summary>
    /// Which cell of the figure's tiled layout this axes was handed, counting from one, or null when
    /// it is not in one. MATLAB reaches this through <c>ax.Layout.Tile</c>, which is what it is for:
    /// an axes in a layout can be moved to another cell by naming the cell.
    /// </summary>
    [Browsable(false)]
    public int? LayoutTile
    {
        get => _layoutTile;
        set => SetProperty(ref _layoutTile, value, InvalidationKind.Layout);
    }

    /// <summary>
    /// The gestures this axes answers to without a tool being chosen first (MATLAB
    /// <c>Interactions</c>). Made on first use with what a fresh axes has always done — pan, zoom and
    /// a click that pins a data tip, plus rotate once there is a third direction to turn.
    /// <para>
    /// Deliberately not serialized: it says how a window behaves, not what a figure is. A saved
    /// figure opened again is as interactive as a fresh one, which is what a reader expects.
    /// </para>
    /// </summary>
    [Browsable(false)]
    public IList<InteractionModel> Interactions
    {
        get
        {
            if (_interactions is null)
            {
                _interactions = [new PanInteractionModel(), new ZoomInteractionModel(),
                    new DataTipInteractionModel()];
                if (_is3D)
                {
                    _interactions.Add(new RotateInteractionModel());
                }

                foreach (InteractionModel interaction in _interactions)
                {
                    Adopt(interaction);
                }
            }

            return _interactions;
        }
    }

    /// <summary>
    /// The toolbar shown over this axes when the pointer is inside it, made on first use with
    /// MATLAB's own default buttons. It is window chrome: the renderer never draws it, so an export
    /// never carries it, and only whether it is shown is worth keeping in a saved figure.
    /// </summary>
    [Browsable(false)]
    public AxesToolbarModel Toolbar
    {
        get
        {
            if (_toolbar is null)
            {
                _toolbar = new AxesToolbarModel();
                Adopt(_toolbar);
            }

            return _toolbar;
        }
        set
        {
            _toolbar = value;
            Adopt(value);
        }
    }

    /// <summary>Whether this axes answers to a given gesture, and with what setting.</summary>
    public T? InteractionOf<T>()
        where T : InteractionModel =>
        _interactionsDisabled ? null : Interactions.OfType<T>().FirstOrDefault();

    /// <summary>
    /// Turns every default gesture off, or back on (MATLAB <c>disableDefaultInteractivity</c>). The
    /// list itself is kept, so enabling gives back whatever a script had chosen rather than the
    /// defaults — which is what makes the pair a switch rather than a reset.
    /// </summary>
    public bool InteractionsDisabled
    {
        get => _interactionsDisabled;
        set => SetProperty(ref _interactionsDisabled, value, InvalidationKind.None);
    }

    /// <summary>
    /// The small object MATLAB reaches this axes' place in a tiled layout through, made on first
    /// use. It is a view of the three properties above rather than a second copy of them.
    /// </summary>
    [Browsable(false)]
    public TiledLayoutOptionsModel LayoutOptions
    {
        get
        {
            if (_layoutOptions is null)
            {
                _layoutOptions = new TiledLayoutOptionsModel(this);
                Adopt(_layoutOptions);
            }

            return _layoutOptions;
        }
    }

    /// <summary>How many rows of the grid the tile covers (MATLAB <c>ax.Layout.TileSpan</c>).</summary>
    [Browsable(false)]
    public int LayoutRowSpan
    {
        get => _layoutRowSpan;
        set => SetProperty(ref _layoutRowSpan, System.Math.Max(1, value), InvalidationKind.Layout);
    }

    /// <inheritdoc cref="LayoutRowSpan" />
    [Browsable(false)]
    public int LayoutColumnSpan
    {
        get => _layoutColumnSpan;
        set => SetProperty(ref _layoutColumnSpan, System.Math.Max(1, value), InvalidationKind.Layout);
    }

    /// <summary>Which rectangle a placement fixes (MATLAB <c>PositionConstraint</c>).</summary>
    [Browsable(false)]
    public PositionConstraintType PositionConstraint
    {
        get => _positionConstraint;
        set => SetProperty(ref _positionConstraint, value, InvalidationKind.Layout);
    }

    /// <summary>
    /// What the renderer measured for this axes on the last frame, or null before the first one.
    /// Written by the renderer and read by the layout properties; deliberately silent and never
    /// serialized, since it describes a drawing rather than a document.
    /// </summary>
    [Browsable(false)]
    public AxesLayoutSnapshot? LastLayout { get; set; }

    /// <summary>
    /// The colormap this axes actually hands out: its own if it has chosen one, otherwise the
    /// figure's, otherwise none at all. MATLAB's colormap lives on the figure and an axes overrides
    /// it, so a figure-level map has to be visible from here or setting one would reach nothing.
    /// </summary>
    public Colormap? ResolveColormap() => _colormap ?? (Parent as FigureModel)?.Colormap;

    /// <summary>The transparencies this axes looks alpha data up in, read through to the figure.</summary>
    public IReadOnlyList<double>? ResolveAlphamap() => _alphamap ?? (Parent as FigureModel)?.Alphamap;

    /// <summary>The view angle an axes uses when it has not been told one (MATLAB's own default).</summary>
    public const double DefaultCameraViewAngle = 6.6086;

    /// <summary>
    /// Points the camera at the given angles, releasing every manual camera slot. MATLAB's
    /// <c>view</c> does exactly this: it is the verb that says "let the angles decide again".
    /// </summary>
    public void SetViewAngles(double azimuth, double elevation)
    {
        _cameraPosition = null;
        _cameraTarget = null;
        _cameraUpVector = null;
        _cameraViewAngle = null;
        Azimuth = azimuth;
        Elevation = elevation;
    }

    /// <summary>True while the camera is entirely the angles' to decide and the rays are parallel.</summary>
    public bool HasAutomaticCamera => HasAutomaticCameraPlacement && _cameraViewAngle is null;

    /// <summary>
    /// True while nothing but the view angle has been chosen: the camera still stands where the
    /// angles put it and the rays are still parallel. A chosen angle alone is a zoom about the
    /// framing those angles give, so it does not send the picture through the placed-camera path —
    /// which would have had to invent a stand-off, and whose stand-off used to be derived from the
    /// very angle it was scaling by, so the two cancelled and <c>camva</c> did nothing at all.
    /// </summary>
    public bool HasAutomaticCameraPlacement =>
        _cameraPosition is null && _cameraTarget is null && _cameraUpVector is null
        && _projection == ProjectionType.Orthographic;

    /// <summary>
    /// How much tighter than the automatic framing a chosen view angle draws: a cone half as wide
    /// shows half as much across, so the picture is twice the size. One when no angle was chosen.
    /// </summary>
    public double CameraZoomFactor =>
        _cameraViewAngle is { } angle
            ? System.Math.Tan(DefaultCameraViewAngle * System.Math.PI / 360.0)
                / System.Math.Tan(angle * System.Math.PI / 360.0)
            : 1.0;

    /// <summary>The point the camera looks at, chosen or derived.</summary>
    public Vector3D EffectiveCameraTarget()
    {
        if (_cameraTarget is { } chosen)
        {
            return chosen;
        }

        RecomputeDataBounds();
        return new Vector3D(
            (PrimaryXAxis.Range.Min + PrimaryXAxis.Range.Max) / 2,
            (ActiveYAxis.Range.Min + ActiveYAxis.Range.Max) / 2,
            (ZAxis.Range.Min + ZAxis.Range.Max) / 2);
    }

    /// <summary>
    /// Which way is up the screen, chosen or derived. The derived answer is +z for every view that
    /// looks at the box from the side, but a camera looking straight down cannot use +z as its up —
    /// it is looking along it — so a top-down view answers the azimuth's own north instead. MATLAB
    /// does the same: <c>view(2); camup</c> is [0 1 0], not [0 0 1].
    /// </summary>
    public Vector3D EffectiveCameraUpVector()
    {
        if (_cameraUpVector is { } chosen)
        {
            return chosen;
        }

        if (System.Math.Abs(System.Math.Abs(_elevation) - 90) > 1e-6)
        {
            return new Vector3D(0, 0, 1);
        }

        double azimuth = _azimuth * System.Math.PI / 180.0;
        double facing = _elevation >= 0 ? 1 : -1;
        return new Vector3D(-System.Math.Sin(azimuth) * facing, System.Math.Cos(azimuth) * facing, 0);
    }

    /// <summary>The view angle, chosen or MATLAB's default.</summary>
    public double EffectiveCameraViewAngle() => _cameraViewAngle ?? DefaultCameraViewAngle;

    /// <summary>
    /// Where the camera stands, chosen or derived from the angles. The derived stand-off is the one
    /// the view angle implies, so reading the position, the angle and the projection back together
    /// describes a camera that would draw the picture on screen.
    /// </summary>
    public Vector3D EffectiveCameraPosition()
    {
        if (_cameraPosition is { } chosen)
        {
            return chosen;
        }

        Vector3D target = EffectiveCameraTarget();
        double azimuth = _azimuth * System.Math.PI / 180.0;
        double elevation = _elevation * System.Math.PI / 180.0;

        // The same direction Projection3D looks along, so campos and the picture agree.
        double dx = System.Math.Sin(azimuth) * System.Math.Cos(elevation);
        double dy = -System.Math.Cos(azimuth) * System.Math.Cos(elevation);
        double dz = System.Math.Sin(elevation);

        double xSpan = System.Math.Abs(PrimaryXAxis.Range.Max - PrimaryXAxis.Range.Min);
        double ySpan = System.Math.Abs(ActiveYAxis.Range.Max - ActiveYAxis.Range.Min);
        double zSpan = System.Math.Abs(ZAxis.Range.Max - ZAxis.Range.Min);
        double diagonal = System.Math.Sqrt((xSpan * xSpan) + (ySpan * ySpan) + (zSpan * zSpan));
        if (diagonal <= 0 || double.IsNaN(diagonal))
        {
            diagonal = 1;
        }

        // The stand-off is the one the default angle implies, and not the one the chosen angle
        // implies: MATLAB leaves CameraPosition where it is when camva narrows the cone, and a
        // stand-off that grew with the angle would put the box back at the size it already was.
        double half = DefaultCameraViewAngle * System.Math.PI / 360.0;
        double distance = diagonal / 2 / System.Math.Tan(half);

        return new Vector3D(
            target.X + (dx * distance * (xSpan > 0 ? xSpan / diagonal : 1)),
            target.Y + (dy * distance * (ySpan > 0 ? ySpan / diagonal : 1)),
            target.Z + (dz * distance * (zSpan > 0 ? zSpan / diagonal : 1)));
    }

    /// <summary>Adds a secondary X axis at the given position and returns it.</summary>
    public AxisModel AddXAxis(AxisPosition position = AxisPosition.Top)
    {
        var axis = new AxisModel(AxisOrientation.Horizontal, position);
        XAxes.Add(axis);
        return axis;
    }

    /// <summary>Adds a secondary Y axis at the given position and returns it.</summary>
    public AxisModel AddYAxis(AxisPosition position = AxisPosition.Right)
    {
        var axis = new AxisModel(AxisOrientation.Vertical, position);
        YAxes.Add(axis);
        return axis;
    }

    /// <summary>
    /// Makes the Y ruler at <paramref name="index"/> the active one, adding rulers on the right until
    /// it exists. Asking twice for the same side is not an error and does not add a second ruler, which
    /// is what lets a script say <c>yyaxis right</c> before each of several plots.
    /// </summary>
    public AxisModel UseYAxis(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        while (YAxes.Count <= index)
        {
            AddYAxis();
        }

        ActiveYAxisIndex = index;
        return YAxes[index];
    }

    /// <summary>Returns the X axis a plot object is bound to, falling back to the primary axis.</summary>
    public AxisModel GetXAxisFor(PlotObject plot) =>
        plot.XAxisIndex >= 0 && plot.XAxisIndex < XAxes.Count ? XAxes[plot.XAxisIndex] : PrimaryXAxis;

    /// <summary>Returns the Y axis a plot object is bound to, falling back to the primary axis.</summary>
    public AxisModel GetYAxisFor(PlotObject plot) =>
        plot.YAxisIndex >= 0 && plot.YAxisIndex < YAxes.Count ? YAxes[plot.YAxisIndex] : PrimaryYAxis;

    /// <summary>
    /// Recomputes each axis' <see cref="AxisModel.DataBounds"/> from the plots bound to it and, for
    /// axes with <see cref="AxisModel.AutoScale"/> enabled, updates their visible
    /// <see cref="AxisModel.Range"/> to fit (with <see cref="AutoScalePadding"/> applied).
    /// </summary>
    public void RecomputeDataBounds()
    {
        UpdateAxisBounds(XAxes, isX: true);
        UpdateAxisBounds(YAxes, isX: false);
        UpdateZAxisBounds();
        UpdatePolarBounds();
    }

    /// <summary>
    /// Fits the angular rulers to the data. A polar plot keeps θ where an ordinary plot keeps x and r
    /// where it keeps y, so the extents the pass above already found are the ones needed here.
    /// </summary>
    /// <remarks>
    /// The r ruler is fitted without <see cref="AutoScalePadding"/> and always reaches the origin when
    /// the data is positive: a ring drawn a little outside the largest sample is what a reader measures
    /// against, and a circle whose middle is not zero is a chart that lies about proportion.
    /// </remarks>
    private void UpdatePolarBounds()
    {
        if (!_isPolar)
        {
            return;
        }

        DataRange rBounds = DataRange.Empty;
        DataRange thetaBounds = DataRange.Empty;
        GraphicsGroupIndex? groups = GraphicsGroupIndex.For(this);
        foreach (PlotObject plot in Plots)
        {
            if (!plot.Visible || groups?.Shown(plot) == false)
            {
                continue;
            }

            DataRange r = plot.GetYDataBounds();
            if (!r.IsEmpty)
            {
                rBounds = rBounds.Union(r);
            }

            DataRange theta = plot.GetXDataBounds();
            if (!theta.IsEmpty)
            {
                thetaBounds = thetaBounds.Union(theta);
            }
        }

        RAxis.DataBounds = rBounds;
        ThetaAxis.DataBounds = thetaBounds;

        if (RAxis.AutoScale)
        {
            DataRange fitted = rBounds.IsEmpty ? DataRange.Unit : rBounds.EnsureValid();
            RAxis.Range = new DataRange(System.Math.Min(0, fitted.Min), fitted.Max);
        }
    }

    /// <summary>Unions the Z extents of visible 3D plots into <see cref="ZAxis"/> (all 3D plots share it).</summary>
    private void UpdateZAxisBounds()
    {
        DataRange bounds = DataRange.Empty;
        GraphicsGroupIndex? groups = GraphicsGroupIndex.For(this);
        foreach (PlotObject plot in Plots)
        {
            if (plot.Visible && plot is IHasZData zData && groups?.Shown(plot) != false)
            {
                DataRange plotBounds = zData.GetZDataBounds();
                if (groups?.MatrixFor(plot) is { } moved)
                {
                    plotBounds = GraphicsGroupIndex.MovePlot(moved, plot, plotBounds).Z; // its points, moved (open item 348)
                }

                if (!plotBounds.IsEmpty)
                {
                    bounds = bounds.Union(plotBounds);
                }
            }
        }

        ZAxis.DataBounds = bounds;

        if (ZAxis.AutoScale)
        {
            FitRange(ZAxis, bounds);
        }
    }

    /// <summary>One extent of a plot a transform moves: its data box, moved (open item 296).</summary>
    private static DataRange MovedBounds(double[,] matrix, PlotObject plot, bool isX)
    {
        DataRange z = plot is IHasZData zData ? zData.GetZDataBounds() : DataRange.Empty;
        (DataRange x, DataRange y, _) = GraphicsGroupIndex.MovePlot(matrix, plot, z); // its points, moved (open item 348)
        return isX ? x : y;
    }

    private void UpdateAxisBounds(GraphObjectCollection<AxisModel> axes, bool isX)
    {
        GraphicsGroupIndex? groups = GraphicsGroupIndex.For(this);
        for (int i = 0; i < axes.Count; i++)
        {
            AxisModel axis = axes[i];
            DataRange bounds = DataRange.Empty;

            foreach (PlotObject plot in Plots)
            {
                // A member of a hidden group is not drawn, and R2025b leaves it out of the limits
                // too; a transform's members are fitted where its matrix puts them (open item 296).
                if (!plot.Visible || groups?.Shown(plot) == false)
                {
                    continue;
                }

                int boundIndex = isX ? plot.XAxisIndex : plot.YAxisIndex;
                if (boundIndex != i)
                {
                    continue;
                }

                DataRange plotBounds = groups?.MatrixFor(plot) is { } moved
                    ? MovedBounds(moved, plot, isX)
                    : isX ? plot.GetXDataBounds() : plot.GetYDataBounds();
                if (!plotBounds.IsEmpty)
                {
                    bounds = bounds.Union(plotBounds);
                }
            }

            axis.DataBounds = bounds;

            if (axis.AutoScale)
            {
                FitRange(axis, bounds);
            }
        }
    }

    /// <summary>
    /// Turns a ruler's data extent into its visible limits under its <see cref="LimitMethod"/>:
    /// aligned to its ticks as R2025b's default is (open item 99), padded by
    /// <see cref="AutoScalePadding"/> with R2025b's snap to a tick, or exactly tight. The first two
    /// depend on how many ticks the ruler can carry, so they are fitted against the pixels the
    /// renderer last measured, or an estimate of them before the first frame; the renderer then
    /// refits against the frame's own pixels through <see cref="RefitRulers"/>.
    /// </summary>
    private void FitRange(AxisModel axis, DataRange bounds) => FitRange(axis, bounds, BudgetFor(axis));

    private void FitRange(AxisModel axis, DataRange bounds, TickBudget budget)
    {
        // A categorical ruler takes in every category and the data, half a category beyond each
        // end (open item 120, measured: three bars stand in [0.1 3.9], two points in [0.5 2.5]).
        if (axis.RulerCategories is { Count: > 0 } categories)
        {
            DataRange spanned = new(1, categories.Count);
            spanned = bounds.IsEmpty ? spanned : spanned.Union(bounds);
            axis.Range = new DataRange(spanned.Min - 0.5, spanned.Max + 0.5);
            return;
        }

        DataRange fitted = bounds.IsEmpty ? DataRange.Unit : bounds;
        bool decades = axis.Scale == AxisScaleType.Logarithmic && fitted.Min > 0 && fitted.Max > 0;
        switch (axis.LimitMethod)
        {
            case LimitMethod.Tight:
                fitted = TickRule.AroundValue(fitted).EnsureValid();
                break;
            case LimitMethod.Tickaligned:
                fitted = decades ? AlignToDecades(fitted.EnsureValid()) : TickRule.Align(fitted, budget).EnsureValid();
                break;
            default:
                if (decades)
                {
                    fitted = fitted.EnsureValid();
                    if (_autoScalePadding > 0)
                    {
                        fitted = ExpandForScale(fitted, axis.Scale, _autoScalePadding);
                    }
                }
                else
                {
                    fitted = TickRule.Pad(fitted, _autoScalePadding, budget).EnsureValid();
                }

                break;
        }

        axis.Range = fitted;
    }

    /// <summary>
    /// The ticks a ruler may carry (open item 99): R2025b's count for the ruler's pixel length and
    /// font, with the length taken from the plot box the renderer last measured for this axes or,
    /// before any frame, an estimate of it. The angular rulers of a polar axes were not measured and
    /// keep their target count.
    /// </summary>
    public TickBudget BudgetFor(AxisModel ruler)
    {
        ArgumentNullException.ThrowIfNull(ruler);
        Rect2D plot = PlotAreaPixels();
        return BudgetFor(ruler, plot.Width, plot.Height);
    }

    /// <summary>
    /// The plot box in pixels: the one the renderer last measured, or the estimate a script gets
    /// before the first frame - what a ruler's tick budget and its labels' automatic angle are read
    /// against (open items 99 and 126).
    /// </summary>
    public Rect2D PlotAreaPixels()
    {
        ApplyAutoFont(); // the font is read at the box it follows (open item 118)
        return (LastLayout ?? AxesLayoutSnapshot.Estimate(this, ReferenceSize())).PlotAreaPx;
    }

    /// <summary>The same budget for a plot box of known size.</summary>
    public TickBudget BudgetFor(AxisModel ruler, double plotWidth, double plotHeight)
    {
        ArgumentNullException.ThrowIfNull(ruler);
        int target = ruler.TargetMajorTickCount;
        if (ReferenceEquals(ruler, RAxis))
        {
            return TickRule.PolarRadius(target); // the same at every size (open item 119)
        }

        if (ReferenceEquals(ruler, ThetaAxis))
        {
            return TickBudget.Of(target);
        }

        // The scored bands read the nominal font, before the automatic shrink of a small axes; the
        // capped bands beyond them read the drawn one (probe_119d, open item 119).
        double drawn = ruler.TickLabelStyle.FontSize;
        double font = drawn / AutoFontScale;
        if (_is3D)
        {
            // A 3-D ruler is budgeted by the longer of its edge's run across the page and rise up it,
            // with the box stretched to fill the plot area as R2025b draws it (probe_99c).
            var edges = TickRule.EdgePixels3D(plotWidth, plotHeight, Azimuth, Elevation);
            (double pixels, bool upward) = ReferenceEquals(ruler, ZAxis) ? edges.Z
                : ruler.Orientation == AxisOrientation.Horizontal ? edges.X
                : edges.Y;
            return TickBudget.ForRuler(pixels, font, upward, target, drawn);
        }

        bool vertical = ReferenceEquals(ruler, ZAxis) || ruler.Orientation != AxisOrientation.Horizontal;
        return TickBudget.ForRuler(vertical ? plotHeight : plotWidth, font, vertical, target, drawn);
    }

    /// <summary>
    /// Refits every auto-scaling ruler against the plot box the renderer has just laid out and says
    /// whether any limit moved. Aligned and padded limits depend on how many ticks fit, and the
    /// frame's own pixels are the ones that count (open item 99).
    /// </summary>
    public bool RefitRulers(double plotWidth, double plotHeight)
    {
        if (_isPolar)
        {
            return false;
        }

        bool moved = false;
        foreach (AxisModel axis in XAxes)
        {
            moved |= Refit(axis, plotWidth, plotHeight);
        }

        foreach (AxisModel axis in YAxes)
        {
            moved |= Refit(axis, plotWidth, plotHeight);
        }

        if (_is3D)
        {
            moved |= Refit(ZAxis, plotWidth, plotHeight);
        }

        return moved;
    }

    private bool Refit(AxisModel axis, double plotWidth, double plotHeight)
    {
        if (!axis.AutoScale || axis.LimitMethod == LimitMethod.Tight)
        {
            return false;
        }

        DataRange before = axis.Range;
        FitRange(axis, axis.DataBounds, BudgetFor(axis, plotWidth, plotHeight));
        return axis.Range != before;
    }

    /// <summary>A log ruler's aligned limits are whole decades.</summary>
    private static DataRange AlignToDecades(DataRange range) =>
        new(
            System.Math.Pow(10, System.Math.Floor(System.Math.Log10(range.Min))),
            System.Math.Pow(10, System.Math.Ceiling(System.Math.Log10(range.Max))));

    /// <summary>
    /// Expands a fitted range by a fraction of its span for auto-scale padding. On a logarithmic axis
    /// the padding is applied in log space (a fraction of the decade span) so a small positive minimum
    /// is not driven to or below zero, which would collapse the visible range.
    /// </summary>
    private static DataRange ExpandForScale(DataRange range, AxisScaleType scale, double fraction)
    {
        if (scale == AxisScaleType.Logarithmic && range.Min > 0 && range.Max > 0)
        {
            double logMin = System.Math.Log10(range.Min);
            double logMax = System.Math.Log10(range.Max);
            double pad = (logMax - logMin) * fraction;
            return new DataRange(System.Math.Pow(10, logMin - pad), System.Math.Pow(10, logMax + pad));
        }

        return range.Expand(fraction);
    }
}

/// <summary>
/// One handed-out seat in an axes' series cycle: the 0-based index, the palette color it resolves
/// to under the default palette, and the line-style entry that goes with it.
/// </summary>
public readonly record struct SeriesSlot(int Index, Color Color, SeriesLineStyle Style);
