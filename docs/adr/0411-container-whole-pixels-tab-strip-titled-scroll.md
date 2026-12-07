# ADR 0411 — A container's whole pixels in a grid, a tab's size and a side strip, and a titled panel's content box and scroll

## Status

Accepted, 2026-12-06. Open item 377, ADR 0398's leftovers, but HTML, TeX and LaTeX label text and
the window checks (chips wave 11, lane 11G).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`, a
`uifigure` that is never shown, positions read once its view has laid them out), with probes `pa` to
`pj` in lane 11G's scratch, one line per case in both engines and diffed.

- **A container's own place in a grid cell.** Probes `pa`, `pd`, `pg`, `pi`: in seven columns of
  74.29 pixels a panel at 95.29 reads `x` 95 and width 75, one at 179.57 reads 180 and 74; with
  fractional weights, padding (`[7.3 3.6 5.2 9.9]`) and spacing (10.4, 7.7) every edge is the
  exact edge rounded, and halves go up (a cell from 2.5 to 152 reads 3 and 149, one ending at 600.5
  ends at 601: JavaScript's `Math.round`). The classes that read so are `Panel`, `ButtonGroup`,
  `TabGroup` and `Table`; a list box, text area, image, `uihtml`, `uiaxes`, label, check box, drop
  down, edit field, gauge, lamp, tree, date picker, spinner, hyperlink, button, colour picker and a
  nested grid read the exact cell, as this build did. The layout inside keeps the exact cell (a grid
  in a panel of 130.23 reads 128.23 wide); `Units` `'normalized'` and `getpixelposition` read the
  whole pixels. In a grid a panel's `InnerPosition` is its content box's edges rounded: a titled
  panel 480 high reads 458 inside (the band of ADR 0398, 21.77), an untitled one its border in from
  the rounded edges; a table's is its `Position`. Outside a grid a panel's `InnerPosition` keeps its
  `Insets` (a 12-pixel title takes 12) but in whole pixels too (`[10.4 10.6 200.3 100.2]` reads
  `[11 12 199 87]`). This build read the exact cell everywhere.
- **A tab.** The chip's `[1 1 300 200]` is R2025b's answer before its view has laid the group out:
  a tab reads its group's size until then (probe `pb`, `fresh`), and `[1 1 298 175]` once it has, as
  this build reads at once. What differed is fractions and side strips. A tab reads what its group
  leaves it, its width and height each rounded a half up (a grid cell of 74.29 by 112.5 gives a tab
  72 by 88, a free group of 233.6 by 141.3 one 232 by 116). A group's `InnerPosition` is measured in
  the box a browser draws it in: in a grid the cell by its edges (73 by 87 inside that cell); free,
  its left, width, top and height each rounded, the top counted down from its parent's top (a group
  at `[10.4 10.4 233.4 141.4]` in a 500-pixel figure is drawn at `[10 11 233 141]` and reads
  `[11 12 231 116]` inside). A strip along a side (probes `pe`, `pf`) is as wide as the widest
  heading's label (its text and 2) and 27, rounded: "Second" 70, "Second t" 76, "Second tab" 90,
  "MMMMMMM" 99, within 66 and 101. This build took the text rounded up and 24 (85 for "Second tab").
  R2025b's group goes on reading the strip it measured when its `TabLocation` was last set: a group
  made with `'left'` before its tabs reads a 66-pixel strip whatever its headings, while its tab reads
  the real one.
- **A titled panel's content box** (probes `pd`, `ph`): a grid in a titled 100-pixel panel is 78.23
  high at border width 1, 81.23 at 0, 75.23 at 2, 72.23 at 3, 66.23 at 5 and 80.23 borderless (78.23
  borderless at width 3): the title takes a band of a line of its font (`UiFit.LineHeight`), 4 pixels
  and the `BorderWidth`, whether or not the border is drawn, and a `'line'` border its width on every
  side besides. This build had ADR 0398's line and 6 at every width and none with no border drawn.
- **A titled scrollable panel** (probes `pc`, `ph`): R2025b scrolls that content box. Probe_47's
  panel (200 by 100, title `'P'`, children reaching 169 up and 399 across) shows 61.23 pixels at
  once, so it reads `108.765625` at the top; a browser scrolls whole pixels, as far as the content
  less the viewport rounded (108), so the bottom reads `0.765625`; `scroll(p, x, y)` cuts the asked
  offsets down to whole pixels (50.3, 50.5 and 50.7 all read `x` 50; `y` 50 reads `50.765625`, and in
  an untitled panel `y` 50.3 to 50.7 reads 51). A 9-pixel title reads `105.078125` and `1.078125`, a
  20-pixel one `118.609375` and `0.609375`; borderless, width 3, a bottom title and a taller panel
  follow the same arithmetic. This build scrolled the inner area (`Insets`, 70 pixels) and read
  `[1 100]` (ADR 0230's divergence).

## Decision

### Whole pixels where R2025b reads them (`UiGridMath.WholePixels`, `UiObject.ReadPixelPosition`)

`UiGridMath.WholePixels` snaps each edge of a rectangle a half up. `UiObject.ReadPixelPosition` is
what a script reads as `Position`: the exact `PixelPosition`, except a `UiPanelModel` (button groups
too), `UiTabGroupModel` or `UiTableModel` in a grid, which reads whole pixels, and a tab in a
`uifigure`, which reads `[1 1 w h]` of its group's exact inner size rounded. The `Position`,
`InnerPosition` and `OuterPosition` reads of `JgsGraphicsProperties.UiControl` (a grid child), the
components' `ComponentRect`, a tab's three reads and `getpixelposition` call it. `PixelPosition` and
everything that lays out is unchanged.

### Inner rectangles (`UiContainerModel.ReadInnerPixelRect`)

New virtual: in a `uifigure` the inner rectangle by whole-pixel edges, in a classic figure the exact
one. `UiPanelModel` overrides it in a grid to measure from `GridInsets`; `UiTabGroupModel` overrides
it with the drawn box (the rounded cell in a grid, the left, width, top and height rounded
elsewhere) less its insets. The panel's and the tab group's `InnerPosition` reads call it.

### A side strip (`UiTabGroupModel.SideStripWidth`)

`floor(text + 29 + 0.5)` within 66 and 101, `text` being `UiFit.TextWidth` of the widest heading.
The group's `InnerPosition` follows the strip its tabs really have (below).

### A titled panel's content box (`UiPanelModel.GridInsets`)

In a `uifigure` a title's band is `LineHeight + 4 + BorderWidth`, plus the border's own width when
the type is not `'none'`; the sides and the far edge take the border (`Insets`'s), nothing when it is
`'none'`. At width 1 with a line border this is ADR 0398's line and 6.

### A titled scrollable panel (`UiScrolling.MeasureContainer`, `UiScrolling.WholeMaxY`)

A panel's (and a button group's) measure uses `GridArea`, its content box, in place of its inner
area. `WholeMaxY` is how far a browser scrolls down: the content's height less the viewport's, each
rounded a half up. For a panel, a tab and a button group (`ScrollsWholePixels` in
`JgsGraphicsProperties.Scrolling`) the downward offset is kept within it, `scroll(c, 'bottom')`
goes to it, and `scroll(c, x, y)` takes `floor` of both offsets; the location still reads
`1 + MaxY - down` from the exact viewport. Grids and figures keep their arithmetic. The window's
layout (`UiLayout`) scrolls a titled panel's content box too.

## Consequences

- New fixture `oi377_grid_leftovers` (257 lines, one `div=ADR0411`), recorded three times from
  R2025b 25.2 with the same answers; new `UiGridWholePixelsTests`.
- `oi_axes_box_styles_tables_scroll`'s `p_start_y`, `p_bottom_y` and `p_pair_y` read R2025b's
  `108.765625`, `0.765625` and `50.765625` now and are exact.
- A script that read a panel's, button group's, tab group's or table's `Position` in a grid with
  fractional tracks reads whole pixels; one that placed something by it moves by under a pixel.
- A tab group along a side with headings between about 37 and 72 pixels wide gives its tabs up to 5
  pixels less room; a titled panel with a border width other than 1, or with no border drawn, gives
  a grid in it the room R2025b gives (a borderless titled panel's grid is 8 pixels shorter).
- A titled scrollable panel shows 8.77 pixels less at once and scrolls further.

## Divergences

- **A tab group made with its `TabLocation` on a side before its tabs** reads the strip its tabs
  really have in `InnerPosition` here, where R2025b goes on reading the strip it measured when the
  location was set (66 pixels with no tabs; a later retitle or a larger group does not re-measure
  it), so its `InnerPosition` disagrees with its own tab's `Position` (`side_made_group_inner`). The
  true inner rectangle is kept (correctness outranks parity).

## Still open

- **A panel of a fractional height** scrolls a pixel less far here than in R2025b when its height's
  fraction moves the drawn box (probe `ph`: a 100.4-pixel titled panel scrolls 231 there, 230 here):
  the browser draws the panel in whole pixels and scrolls the drawn viewport, while the location is
  read from the exact one. Not in the fixture.
- **A tab read before the view has laid its group out** reads the group's own size in R2025b; this
  build lays out at once. Timing, not kept.
- **A figure's and a grid's** scroll requests with fractions were not measured; they keep the
  arithmetic they had.
- The window checks of open item 377 (a wrapped label while its window is resized, a grid in a tab
  with a bar, a nested scrollable grid in a `'fit'` row, a tab or panel that overflows one way only,
  a button with a picture icon on top), the titled scrollable panel and the rounded containers drawn
  in a window, and HTML, TeX and LaTeX label text, which is the rules' "not in this wave".
