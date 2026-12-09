using System.ComponentModel;

namespace JGraph.Core.Model;

/// <summary>
/// Where one axes sits in a tiled layout — MATLAB's <c>ax.Layout</c>, a small object with two
/// properties on it. It is a view of the axes rather than a thing of its own: reading it asks the
/// axes, and writing it moves the axes and lays the grid out again.
/// <para>
/// It exists because MATLAB reaches a tile's place through a nested object rather than through a
/// property on the axes, and a script that says <c>ax.Layout.Tile = 3</c> is saying something this
/// build can act on. A layout nested in a layout's tile answers with one too (<c>t2.Layout</c>, open
/// item 380), a view of the nested layout's own place.
/// </para>
/// </summary>
public sealed class TiledLayoutOptionsModel : GraphObject
{
    private readonly AxesModel? _axes;
    private readonly TiledLayoutModel? _nested;

    public TiledLayoutOptionsModel(AxesModel axes, ColorbarModel? colorbar = null)
    {
        _axes = axes ?? throw new ArgumentNullException(nameof(axes));
        Colorbar = colorbar;
        Name = "Tile";
    }

    /// <summary>The place of a layout nested in a layout's tile (open item 380).</summary>
    public TiledLayoutOptionsModel(TiledLayoutModel nested)
    {
        _nested = nested ?? throw new ArgumentNullException(nameof(nested));
        Name = "Tile";
    }

    /// <summary>The axes this describes the place of; null for a nested layout's place.</summary>
    [Browsable(false)]
    public AxesModel? Axes => _axes;

    /// <summary>The nested layout this describes the place of; null for an axes' place.</summary>
    [Browsable(false)]
    public TiledLayoutModel? NestedLayout => _nested;

    /// <summary>A colorbar with its own outer placement, when this is furniture's layout.</summary>
    [Browsable(false)]
    public ColorbarModel? Colorbar { get; }

    /// <summary>Assigns a shared colorbar band and rearranges the grid.</summary>
    public void SetSide(string side)
    {
        if (Colorbar is null || side is not ("east" or "west" or "north" or "south"))
            throw new ArgumentException("A colorbar tile side must be east, west, north, or south.", nameof(side));
        Colorbar.LayoutSide = side;
        Colorbar.FigureBox = null;
        Rearrange();
    }

    /// <summary>Which cell of the grid the axes holds, counting from one.</summary>
    [Category("Layout")]
    public int Tile
    {
        get => _nested?.LayoutTile ?? _axes!.LayoutTile ?? 0;
        set
        {
            if (_nested is not null)
            {
                _nested.LayoutTile = value;
                Rearrange();
                return;
            }

            if (Colorbar is not null) Colorbar.LayoutSide = null;
            _axes!.LayoutTile = value;
            Rearrange();
        }
    }

    /// <summary>How many rows of the grid the tile covers.</summary>
    [Category("Layout"), DisplayName("Row span")]
    public int RowSpan
    {
        get => _nested?.LayoutRowSpan ?? _axes!.LayoutRowSpan;
        set
        {
            if (_nested is not null)
            {
                _nested.LayoutRowSpan = value;
            }
            else
            {
                _axes!.LayoutRowSpan = value;
            }

            Rearrange();
        }
    }

    /// <inheritdoc cref="RowSpan" />
    [Category("Layout"), DisplayName("Column span")]
    public int ColumnSpan
    {
        get => _nested?.LayoutColumnSpan ?? _axes!.LayoutColumnSpan;
        set
        {
            if (_nested is not null)
            {
                _nested.LayoutColumnSpan = value;
            }
            else
            {
                _axes!.LayoutColumnSpan = value;
            }

            Rearrange();
        }
    }

    private void Rearrange()
    {
        if (_nested is not null)
        {
            _nested.Arrange(); // the whole nest, from its outermost layout
            return;
        }

        (_axes!.Parent as FigureModel)?.TiledLayout?.Arrange();
    }
}
