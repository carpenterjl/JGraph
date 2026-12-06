# ADR 0403 — Selecting a figure shows it, a fresh axes has no box or grid, and a tiled layout places its tiles as R2025b does

## Status

Accepted, 2026-12-06. Open item 369 (the graphics leftovers of ADR 0395) but a flowing grid's shape,
the ten tiny `k 10^e` spans, the `pi/4` ulp, a layout nested in a layout, a layout Text as an object,
and every window check (chips wave 10, lane 10A).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`), with
probes `p10a_cur`, `p10a_cur2`, `p10a_def`, `p10a_tl1` to `p10a_tl7` and `p10a_ti` in lane 10A's
scratch, and is pinned by the fixture `oi369_graphics_leftovers` (207 lines).

- **`axes(f1)` and the current figure.** The chip read `axes(f1)` as changing the current figure. It
  does not, in either dialect here or in R2025b: `axes(f)` for a figure that is not current makes a
  new axes in `f` and leaves `gcf` where it was. What R2025b does that this build did not:
  `axes(ax)`, `figure(f)` and `figure(n)` *show* the figure they select (a figure made with
  `'Visible', 'off'` reads `'on'` after it); `nexttile(t)` for a layout in a figure that is not
  current makes that figure current without showing it (this build refused it as not the current
  figure's layout); `subplot(ax)` for an axes of another figure, and `subplot(..., 'Parent', f)`, leave
  the current figure alone (this build made `f` current). `axes(t)` for a layout leaves the current
  figure alone, as here.
- **A fresh axes' box and grid.** R2025b's fresh axes reads `Box`, `XGrid`, `YGrid` and `ZGrid`
  `'off'` whichever verb made it - `axes`, `gca`, `subplot`, `nexttile`, `line`, `patch`, `text`,
  `rectangle` - and so does a uiaxes and the root's `factoryAxesBox`. Of the makers, the replacing 2-D
  ones (`plot`, `bar`, `area`, `stairs`, `stem`, `errorbar`, `histogram`, `image`, `contour`, ...)
  turn the box on; `scatter`, `swarmchart`, `comet` and the 3-D makers (`scatter3`, `surf`, `surfc`,
  `mesh`, `meshc`, `waterfall`, `ribbon`, `bar3`, `stem3`, `quiver3`, `fill3`, `fsurf`, `fmesh`,
  `fplot3`) leave it at its default; the 3-D makers turn the three grids on except `fill3`. Into a
  held 2-D axes, those 3-D makers (and `contour3`) leave the view, the grids and the box as they were.
  A `defaultAxesBox` or `defaultAxesXGrid` held on the root or a figure is what a fresh axes and a
  replaced one read. This build gave every MATLAB-dialect axes its own look, box and grids on.
- **The tiled layout's geometry**, in pixels of a layout W by H (the figure): see the decision.
  Measured over fixed grids 1-by-1 to 3-by-3 and 1-by-4, six figure sizes from 200-by-420 to
  1300-by-1000, all sixteen `TileSpacing`/`Padding` pairs at two sizes, tile titles and labels, the
  layout's title, subtitle and labels at 12, 13 and 20 points, a tile with wider tick labels, a span,
  a partly filled grid, and the tiles' and layout's other reads (tiles `PositionConstraint`
  `'outerposition'`, `Units` `'normalized'`, `OuterPosition` the plot box and its tight inset; the
  layout's `OuterPosition` its whole box, `Position` and `InnerPosition` its inner box). R2025b takes
  `Padding` `'none'` and lays it out as `'tight'`. A tile's automatic font is read at the box its plot
  box and tight inset would make in the default layout: 9 points for every tile of a 2-by-2 grid in a
  560-by-420 figure under all sixteen pairs, 8 at 300-by-250.
- **A lone axes' tight inset at other fonts.** The room between the tick labels and the plot box is
  16/3 pixels at 10 points only: 2.13 at 8, 2.93 at 8.5, 3.73 at 9, 4.53 at 9.5, 5.6 at 11, 5.87 at
  12 - the same whether the font was written or is the automatic one. A level label's overhang past
  the end of the box is half the end label's own width rounded up (`'1'` over a 0-to-1 ruler: 4
  pixels at 10 points), where this build halved the widest label rounded (`'0.1'`, 9.5).
- **A flowing grid's shape** was measured at 157 sizes and counts (`p10a_tl5`, `p10a_tl6`,
  `p10a_tl7`): for two tiles at a height of 420 the grid turns from 2-by-1 to 1-by-2 between widths 690
  and 700; for three, 3-by-1 to 2-by-2 between 370 and 380 and 2-by-2 to 1-by-3 between 1120 and 1130;
  for five, 3-by-2 to 2-by-3 between 600 and 610; for seven, 4-by-2 to 3-by-3 between 420 and 430
  and 3-by-3 to 2-by-4 between 840 and 850. No rule tried fits them all: the aspect of the cells, of
  the tiles' plot boxes or of their outer boxes nearest a constant (log or linear, either way up), the
  largest tile under an aspect, all candidates or only a grown row or column (best fits miss 18 to 35
  of the 157). ADR 0395's note that five tiles in 560 by 420 make `[2 3]` is wrong: R2025b reads
  `[3 2]`.

## Decision

### Selecting a figure (`ShowSelectedFigure369`, `SelectLayoutFigure369`)

In the MATLAB dialect `axes(ax)`, `figure(f)` and `figure(n)` of an existing figure show the figure
they select; `nexttile(t)` makes `t`'s figure current when it is not (a separate early branch before
the refusal, which the JGS dialect keeps); `subplot(ax)` of another figure's axes and
`subplot(..., 'Parent', f)` put the previous figure back as current. The JGS dialect keeps a hidden
figure hidden.

### A fresh axes (`FigureModel.FreshAxes`, `GiveMatlabFreshLook369`, `SettleMakersAxes369`)

A hook on `FigureModel.AddAxes` and `AddSubplot` (`FigureModel.FreshAxes`, set by the property layer)
gives a MATLAB-dialect axes R2025b's look before the figure adopts it, so a default held above it still
wins; the factory table's axes takes the same look. A second hook (`JG.AxesReplaced`) puts the held
grid defaults back after the replacing reset (`ReapplyGridDefaults369`). The makers of three lists in
`JgsBuiltins.Leftovers369.cs` are wrapped (`SettleMakersAxes369`, just before
`RefuseGroupsAtAxesVerbs` in the wrapper order of `JgsBuiltins.cs`): those that leave the box at its
default put it back (`DefaultBox369`), `fill3` leaves the grids off, and the 3-D makers into a held
axes restore its view, grids and box.

### The tiled layout (`ArrangeR2025b369`, `TiledLayoutModel.ArrangeOverride`)

`TiledLayoutModel.Arrange` asks a static override first; the property layer's lays a MATLAB-dialect
layout out by R2025b's rule and answers true, and every other layout keeps the model's arithmetic. The
rule, in pixels of the layout's box W by H:

- each column's room on its left is the largest tight inset of the tiles that start in it, on its
  right of those that end in it; rows likewise;
- the inner box is inset on each side by `max(min(f·W, cap), inset + pad + text)` (H for top and
  bottom): `'loose'` padding f = 0.13 left, 0.11 bottom, 0.095 right, 0.075 top, cap 100 points, pad 8
  points; `'compact'` f = 0.065, 0.0475, 0.055, 0.0375, cap 60 points, pad 4 points; `'tight'` and
  `'none'` the inset and the text alone (`TilePaddingMode.None` is new, written only by the MATLAB
  dialect);
- the gap between two columns is `max(min(0.14·W/(n-1), 100 pt), insets + 8 pt)` for `'loose'`
  spacing, `max(min(0.07·W/(n-1), 60 pt), insets + 4 pt)` for `'compact'`, the two facing insets for
  `'tight'`, none for `'none'`; rows with H;
- the tiles share what is left equally, a span covering its cells and the gaps between them;
- a piece of layout text takes its height in its style and 13/3 pixels: title and subtitle at the
  top, the x label at the bottom, the y label at the left.

A tile reads its automatic font at the outer box the default layout (`'loose'`, `'loose'`, no layout
text) would give it (`AxesModel.AutoFontBox`, new: the box `ApplyAutoFont` reads in place of the plot
box), iterated until no font or box moves, and then the layout's own words place it, iterated until
no box moves. A tile's `NormalizedBounds` is set to its plot box and tight inset and its
`PlotBoxMargins` to the inset, so the renderer draws where the reads say; a tile's `Position`,
`OuterPosition` and `TightInset` and the layout's `Position` and `InnerPosition` lay the layout out
afresh before they answer, so what a tile holds now counts. The rule is not applied (the model's
arithmetic stays) to a layout in a panel or a tab, in a uifigure, with no tiles, or with a tile that
is polar, 3-D, a uiaxes, pinned in place or pixels, or carries a colour bar. The next tile after a
span takes the next free cell (`PastSpans369`).

### A lone axes' tight inset (`R2025bInset`, `R2025bLabelGap`)

`R2025bEstimate`'s inset is its own function now, shared by the tiles. The room between the tick
labels and the box follows the axes font (16/3 pixels at 10 points, 1.6 fewer per point below, 4/15
more per point above, none below 20/3 points), and a level label's overhang past either end is half
that end label's width rounded up.

## Consequences

- MATLAB-dialect scripts read R2025b's tile and layout rectangles in every measured case but where
  this build's text widths miss (below), and a default 1-by-1 layout's tile sits on R2025b's default
  axes box.
- A MATLAB-dialect `figure(f)`, `figure(n)` and `axes(ax)` make a hidden figure visible, which shows a
  window in the app; the JGS dialect is unchanged.
- The automatic font of an axes at other sizes now changes its tight inset's gap; standalone axes at
  automatic fonts below 10 points read the measured gap (only fixtures at 560 by 420 and manual sizes
  pin it).

## Divergences

- **A tile's or a lone axes' tight inset at 9 points** is a pixel narrower on the left here: this
  build measures `'0.8'` at 12 pixels as 17 pixels where R2025b's tick labels take 18 (the text width
  class of ADR 0156), and an axis label's and a title's heights at that size miss by a third of a
  pixel to two thirds (the gaps beside them were measured at 10 points only). Every 2-by-2 layout in a
  560-by-420 figure has 9-point tiles, so 38 layout rows and `ti_font_9` are `div=ADR0403`.
- **A tile under about 62 pixels wide** turns its x tick labels here where R2025b's stay level (three
  rows): this build's tick count for so narrow a ruler is larger.
- **A flowing grid's shape** grows a column, then a row, here (nine rows, `tl_flow_*`): R2025b's rule
  is not pinned (Context).
- **A figure's `CurrentAxes` after `subplot(ax)` of a figure that is not current** reads its last
  axes here, where R2025b reads `ax` (`spax_current_axes`): the figure's own current axes is not kept
  apart from the session's.

## Still open

- **A flowing grid's shape**: the 157 measurements above, and probes `p10a_tl5` to `p10a_tl7`, are
  what a rule has to fit; none tried does.
- **The layout rule outside what was measured**: a layout given its own `Position`, a layout in a
  panel or a tab, colour bars and legends in a layout's outer tiles, empty columns or rows under
  `'tight'` spacing (taken as no inset here), polar and 3-D tiles, and the axis label and title gaps
  at fonts other than 10 points.
- **The window checks**: a MATLAB-dialect `figure(f)`/`axes(ax)` showing a hidden figure's window; a
  fresh axes drawn without box and grid, a `scatter` or `surf` axes without a box, a held 2-D axes
  under `surf` drawn flat; tiles drawn at R2025b's places, a tile's font at its default-layout size,
  `'none'` padding; and ADR 0395's list (its window checks, carried over).
- **Polar axes' `Box`**: R2025b reads `'on'` for a `polarplot` axes where this build reads `'off'`;
  `loglog` turns `XMinorTick` on and `contour` sets `Layer` `'top'` in R2025b. Seen in passing, not
  this item's, and left out of the fixture.
