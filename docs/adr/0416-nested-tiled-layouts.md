# ADR 0416 — A tiled layout nested in a tiled layout's tile

## Status

Accepted, 2026-12-08. Open item 380, the nested-layout part (chips wave 12, lane 12B). The 'flow'
shape rule, the tick-label measurement leftovers and item 380's other parts are not in it.

## Context

`tiledlayout(t, m, n)` and `tiledlayout(t, 'flow')` with a tiled layout `t` as the parent had no
nest to go in here: the model held one layout per figure or panel. In R2025b they make a layout
that stands in a tile of `t`, moved by `t2.Layout.Tile` and `t2.Layout.TileSpan` like an axes.
Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`, a 560 by
420 figure that is never shown), with probes `pa` to `pg` in lane 12B's scratch. The `nl_*` rows of
item 380's notes came from a default figure about 1194 pixels wide, so the fixture records them
again in an explicit 560 by 420 one.

- **The object.** `t2.Parent` is `t` and `t.Children` lists `t2` among its axes, newest first.
  `t2.Layout` is a `TiledChartLayoutOptions` (Tile 1, TileSpan `[1 1]`). `t2.Units` is
  `'normalized'`, its `PositionConstraint` reads `'innerposition'`, and its `TightInset` is
  `[0 0 0 0]`. `ancestor(t2, 'figure')` is the figure, and `gca` after `nexttile(t2)` is the new
  axes. A second `tiledlayout(t, ...)` keeps the first: both stand in tile 1 until one is moved.
  Deleting `t2` deletes its axes.
- **Where it stands** (probes `pa`, `pb`, `pc`). To `t`, a nested layout is one more tile. What it
  needs at each edge is the largest tight inset of its own tiles along that edge, plus its own text:
  its YLabel on the left, its Title and Subtitle on top, and its XLabel at the bottom. Each band is
  the text's height plus 13/3. `t2.Position` is the plot box `t` gives that tile, and `t2`'s own
  tiles fill that box exactly: `t2.Position` equals `t2.InnerPosition`, and both are fractions of
  `t.OuterPosition`. `t2.OuterPosition` is `Position` grown by `t2`'s own padding.
- **Its shares** (probes `pd`, `pe`, fixture `nf_share`). The padding (f·W) and the tile gap
  (0.14·W) of R2025b's layout rule (ADR 0403) are read from a share box, not from the box the layout
  stands in. The share box is the parent's share box times the span over the grid, and the root's
  share box is its own box. So any tile of a 2x2 layout in a 560 by 420 figure has a 280 by 210 share
  box, whatever the outer spacing or padding. This holds three levels deep. A nested layout's tiles
  read their automatic font at the default (loose, loose) layout of their share box, as a root layout
  of that size reads it (probe `pf`: a nested 1x1 reads exactly what a root 1x1 in a 280 by 210
  figure reads, in both engines).
- **Frames.** A nested layout's `Position` and `OuterPosition` are fractions of its outer layout's
  `OuterPosition`. Its axes' `Position`, `OuterPosition` and `TightInset` are fractions of the nested
  layout's own `OuterPosition`.
- **Past the grid.** `t2.Layout.Tile = 5` in a 2x2 extrapolates the grid, with a gap where the empty
  cell would be (`ng_past_grid`, `ng_past_span`).
- **nexttile** (probe `pc`). `nexttile(t)` passes over cells a nested layout covers: with one in
  tile 3, the next tiles are 1, 2 and 4. `nexttile(t, k)` on a covered cell deletes the nested
  layout, and its axes with it.
- **A tile refused** (probe `pg`). A nested layout's `Layout.Tile` and an axes' are the same class,
  and both refuse the same values. A number that is not a whole one from 1 up to below `intmax`
  (0, -1, 1.5, NaN, Inf) is `MATLAB:datatypes:TileDataType:ValueNumber`, "Tile must be a positive
  integer less than intmax.". A logical is `MATLAB:datatypes:TileDataType:ParseError`, "Specified
  value is not a valid tile.". Both messages start "Error setting property 'Tile' of class
  'TiledChartLayoutOptions':" and a line break. This build had its own words, with no identifier,
  and took `true` as tile 1.

## Decision

### The nest in the model (`TiledLayoutModel`)

A layout keeps its nested layouts (`Nested`; `Nest`, `Unnest`), and each nested layout keeps where
it stands (`LayoutTile`, `LayoutRowSpan`, `LayoutColumnSpan`) and its own `LayoutOptions` (a
`TiledLayoutOptionsModel` that now wraps either an axes or a nested layout). `Outer` and `Root` walk
up the nest. `AllTiles`, `SelfAndNested` and `LayoutOf(axes)` walk down it. `Arrange` on a nested
layout arranges its root. The model's own arithmetic (`ArrangeOwn`, used by the JGS dialect) places
each nested layout in the cell its tile names and arranges it in that box. `TextBoxes`
(`LayoutTextBoxes`) holds the four bands the MATLAB-dialect arithmetic gave a nested layout's text,
and the renderer draws them there (`FigureRenderer.DrawNestedLayoutText`).

### R2025b's arithmetic, down the nest (`JgsGraphicsProperties.TileLayout369`)

`ArrangeR2025b369` arranges the whole nest from its root. `Arranges369` gathers the tree
(`Nest369`: the layout, its axes cells and its nested layouts, each a `Slot369`). `Compute369` runs
in three steps:

1. It works out each layout's share box down the nest.
2. Font passes: each layout's tiles at the default layout of its share box, until no font or box
   moves.
3. Final passes from the root. Each nested layout is placed by `Place380` with its inner box fixed
   to the plot box its tile was given. Its outer box is that box grown by its own padding. Its tiles
   are applied in its own frame, and `Bounds` and `TextBoxes` are written.

A nested layout's need (`NestNeed369`) is its edge tiles' insets (`Edges369`) plus its text
(`LayoutText369`). `TextBoxes380` puts the text just outside those insets across the inner box. When
any tile cannot be arranged, the whole nest falls back together.

### The builtins (`JgsBuiltins.NestedLayout380`)

`tiledlayout` with a tiled layout as its parent goes to `TiledLayoutInLayout380`, as an early
block. `nexttile` passes over the cells `NestedCells380` reports. A `nexttile(t, k)` that lands on
a covered cell removes the nested layout first (`TakeNestedCells380`, MATLAB dialect). `RemoveLayout`
removes nested layouts depth first, and a nested layout's axes go with it. Every place that asked
"is this the figure's layout?" or "which layout holds this axes?" now asks the root, or
`LayoutOf`: the tree leftovers, the panel layouts of open item 348, and `PastSpans369`.

### Its properties (`JgsGraphicsProperties.NestedLayout380`)

`Layout` reads the nested layout's options. `PositionConstraint` reads `'innerposition'`.
`Position`, `InnerPosition` and `OuterPosition` read fractions of the outer layout's `OuterPosition`
(`LayoutInner369`, `LayoutOuter380`). Writing a nested layout's `OuterPosition` is refused, with a
message naming `Layout.Tile` and `Layout.TileSpan`. A root layout's `OuterPosition` is writable, as
in R2025b.

### A tile refused in R2025b's words (`TileRefusal380`)

In the MATLAB dialect, the `Tile` setter of `TiledChartLayoutOptions` (an axes' place and a nested
layout's) checks first, in an early block, for the two refusals above. The JGS dialect keeps its own
words.

## Consequences

- New fixture `oi380_nested_layouts` (68 lines, four `div=ADR0416`), recorded from R2025b 25.2, and
  new `NestedTiledLayout380Tests`.
- A MATLAB-dialect script that wrote a bad axes tile, and caught the error, now gets R2025b's
  identifier and words. One that wrote `true` gets a refusal where it got tile 1.
- A script that nests a layout now gets R2025b's object, its place and its tiles.
- A tiled layout with no nested layout is arranged exactly as before: the root's share box is its own
  box, and the passes are the ones ADR 0403 had.

## Divergences

- **A lone tile's automatic font in a nested 1x1 layout** (`ng_1x1`) reads 0.95 of the full font
  here and 0.9 in R2025b. A root 1x1 in a 280 by 210 figure reads the same 9.5 against 9 in the two
  engines (and 9 against 8.5 at 220 by 180), so this is item 369's font rule for a lone tile. The
  nesting carries that rule unchanged.
- **Tiles 42 to 44 pixels wide** (`ng_grid13`, `nf_three`) are placed up to 3 pixels apart from
  R2025b's. Their tick labels are measured wider here, which is the tick-label measurement leftover.
- **A decorated nested layout** (`nt_decorated`) is up to a pixel apart. JGraph's labels and titles
  are measured at its 1.1 font base, as in ADR 0403's 9-point rows.

## Still open

- **The .graph document.** Saving does not keep the nest: on reload, `FigureMapper` adopts every
  tiled axes into the root layout.
- **The drawn plot box** of every tile, nested or not, sits a little inside the box a script reads
  (by about 9 pixels at the left of a tile 70 wide), because the renderer widens the margins to the
  labels it measures at the 1.1 font base. The nested tiles draw by the same rule as the root's, and
  the boxes they are handed are R2025b's.
- **A layout nested in a layout that stands in a panel** follows the same arithmetic, but it was not
  measured in R2025b.
- **`t2.Layout.Tile = 'east'`** is accepted by R2025b and refused here, in the words of a colour
  bar's side. **`Layout.Tile = [1 2]`** takes the first number in R2025b and is refused here.
- **`nexttile(t, k)` on a tile that already holds an axes** returns that axes in R2025b and makes a
  new one here. **A full grid** is R2025b's `MATLAB:tiledchartlayout:LayoutFull` ("The layout does
  not have sufficient space."), with or without nesting, where this build wraps. Both predate the
  nest.
- **`class(t.Layout)`** of a root layout is an empty `matlab.ui.layout.LayoutOptions` in R2025b. A
  handle's `class` is `double` here, so the fixture asks `isa`.
- The window check of a nested layout's tiles and text, which is the main session's.
