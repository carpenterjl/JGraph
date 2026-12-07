# ADR 0409 — A figure keeps its own current axes, the makers leave their axes as R2025b's do, and set(h) and fieldnames(h) list a graphics object's names

## Status

Accepted, 2026-12-06. Open item 372 (the graphics leftovers of ADR 0403) but a tiled layout nested in a
tiled layout, the ten tiny `k 10^e` tick spans and the `pi/4` ulp (chips wave 11, lane 11F).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`), with probes
`pa` to `ph` in lane 11F's scratch, and is pinned by the fixture `oi372_graphics_leftovers` (150 lines).

- **A figure's `CurrentAxes`.** R2025b's figure keeps a current axes of its own, apart from the
  session's: `subplot(ax)` for an axes of a figure that is not current makes `ax` that figure's
  `CurrentAxes` and leaves `gcf` and `gca` alone, as does `subplot(m, n, p, 'Parent', f)` selecting an
  axes `f` already has; `figure(f)` then goes back to that axes, not to `f`'s last one. An axes added
  to `f` afterwards becomes its current one; a deleted current axes gives way to the last one. This
  build had one current axes for the session and took a figure's last axes whenever the figure was
  selected (ADR 0403's `spax_current_axes`). R2025b's `set(f, 'CurrentAxes', ax)` works the same way:
  for the current figure it makes `ax` current, for another it is remembered; `[]` changes nothing
  while the figure has axes; a value that is no handle and an axes of another figure are refused in
  R2025b's sentences. `CurrentObject`, `CurrentPoint`, `PointerShapeCData` and `PointerShapeHotSpot`
  are writable as well (they were read-only here), with R2025b's checks: a 1-by-2 point, a 16-by-16 or
  32-by-32 shape of 1, 2 and NaN, a 1-by-2 hot spot in [1 32].
- **What the makers set on their axes.** A scale write turns that axis's minor ticks on (to `'log'`)
  or off (to `'linear'`) only when the scale changes, through the axes (`XScale`) and through its ruler
  (`ax.XAxis.Scale`, whose `MinorTick` is the axes' `XMinorTick`); `axes('XScale', 'log')` reads its
  minor ticks on. `loglog`, `semilogx` and `semilogy` that replace the axes (or draw under
  `'replacechildren'`) turn the minor ticks of their log axes on; under `hold on` they keep the axes'
  scales, so `semilogx` into a held linear axes draws linearly. `contour`, `contourf` and `contour3`
  that replace the axes set `Layer` `'top'`; they and `surfc` and `meshc` set the three
  `LimitMethod`s `'tight'` held or not, `histogram2`, `fplot`, `fplot3`, `fimplicit`, `fimplicit3`,
  `fcontour`, `fsurf` and `fmesh` only when they replace the axes. `pie` replacing the axes sets
  `DataAspectRatio` `[1 1 1]`. `polarplot` and `polarhistogram` turn their polar axes' box on unless
  drawn into a held one (even after the box was turned off); `polarscatter` and `polaraxes` leave it
  off. `spy` turns the y axis downward, held or not. A replacing plot, and `cla reset`, put all of
  these back. In this build each of them read its default.
- **`set(h)` and `fieldnames(h)`.** R2025b's `set(f)` lists the five figure names above, and
  `set(ax)` leaves out `NextSeriesIndex`, which is read-only (`get(ax)` lists it); `set(h)` of an object
  with a visible dynamic property (App Designer's `AD_CodeName`) lists it last with `{}`, and leaves the
  hidden ones out. `fieldnames(h)` of a graphics handle is the column of names `properties(h)` and
  `get(h)` give, the visible added ones last: the first element's for an array, the class's for a
  deleted object, the same with `'-full'`, the root's for `groot`. This build refused a handle in
  `fieldnames` ("expects a struct").
- **A tiled layout's text.** `t.Title`, `t.Subtitle`, `t.XLabel` and `t.YLabel` and what `title(t)`,
  `subtitle(t)`, `xlabel(t)` and `ylabel(t)` return are already ADR 0382's `matlab.graphics.layout.Text`
  objects; the fixture pins their fourteen names, defaults, writes, refusals and deletion.
- **A tiled layout nested in a tiled layout.** R2025b takes `tiledlayout(t, m, n)`: the inner layout is
  a child of `t` in a tile (`Layout.Tile`, `TileSpan`), its `Position` the tile's inner box, and the
  axes `nexttile(t2)` makes are placed in normalized units of the inner layout. This build refuses it.

## Decision

### A figure's own current axes

`JG` remembers, per figure, the axes last made current in it together with the figure's last axes at
that moment (`FigureCurrentAxes`): the remembered axes is the figure's while no axes has been added
since and it is still a child, otherwise the last one. Selecting a figure (`figure(f)`, `figure(n)`)
takes it when `JG.FiguresKeepCurrentAxes` answers true, which the script layer installs as "the
running dialect is MATLAB". `subplot(ax)` for a figure that is not current and `set(f, 'CurrentAxes',
ax)` remember without selecting. The JGS dialect keeps the last axes, and its `CurrentAxes` and the
four other figure names stay read-only.

### The makers' settings

The makers above are wrapped in the MATLAB dialect (`SettleMakersAxes372`, after
`SettleMakersAxes369` in the wrapper order, before `RefuseGroupsAtAxesVerbs`). Each setting is written
as a script's write, so ADR 0395's priors put it back on the next replacing plot and on `cla reset`.
The scale-to-minor-tick rule sits on the `XScale`, `YScale`, `ZScale` and ruler `Scale` writers, MATLAB
dialect only; the ruler's `MinorTick` is the axes' own.

### set(h) and fieldnames(h)

`set(h)` lists what is writable in the dialect running (`ListsAsWritable372`) and appends the visible
added properties; `fieldnames` answers a graphics handle in the MATLAB dialect before its struct path.

### Nested layouts left

A nested layout needs a layout as a tile, its own coordinate frame for the axes inside it, children
and drawing: a model change well past a leftover, so it is left (see Still open).

## Consequences

- MATLAB-dialect scripts that select figures back and forth now land on the axes they left there.
- `loglog`, `contour`, `polarplot` and the others read R2025b's settings, and a later `plot` resets
  them; code that set them by hand still wins until the next replacing plot.
- The JGS dialect is unchanged: a figure selected again takes its last axes, a log scale leaves the
  minor ticks alone, `contour` keeps `Layer` `'bottom'`, `fieldnames` refuses a handle.

## Divergences

- **`set(ax)`'s list** keeps out `LineStyleOrderIndex`, which this build holds read-only (ADR 0073)
  where R2025b lists it (`setlist_axes`).

Closed: ADR 0403's `spax_current_axes`.

## Still open

- **A tiled layout in a tiled layout**: R2025b's answers are in lane 11F's handoff (the recorded rows
  `nl_*`); the inner layout's `Position` is the outer tile's inner box, its axes are placed in its own
  normalized frame.
- **The ten tiny `k 10^e` tick spans and the `pi/4` ulp** of ADR 0403: not reached.
- **Seen in passing, not this item's**: `feather(1:3)` and `compass(1:3)` with a real argument are
  refused here (R2025b takes them), and a MATLAB-dialect `compass` draws in polar axes where R2025b's
  are Cartesian with `Visible` `'off'`; `line()` makes a chart line here where R2025b makes a
  `matlab.graphics.primitive.Line` with fewer names; `addprop` of a graphics handle is undefined here;
  `class(h)` of a graphics handle is `'double'` (ADR 0234).
