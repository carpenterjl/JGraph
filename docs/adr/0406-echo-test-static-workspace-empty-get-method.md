# ADR 0406 — The real-WebView2 echo test hears its page again, the hidden-page loader puts its host back, and a metaproperty with no accessor answers a 0-by-0 function_handle

## Status

Accepted, 2026-12-06. Open item 371 and open item 379's first part (chips wave 11, lane 11H). Builds
on ADR 0208 (uihtml), ADR 0385 (the static workspace refusal), ADR 0396 (App Designer's added
properties) and ADR 0371 (the metadata values' leftovers).

## Context

- **The echo test (item 371).** `UiHtmlU9bTests.TheEchoPageRunsInARealWebView2_WhenTheRuntimeIsThere`
  failed 10 times in 10 runs alone at 0163dfd5 (each run 45 s: both of its waits ran out), with
  nothing seen. A trace of the hidden host (`HiddenHtmlPageHost`, `HtmlPageBridge`; a throwaway log,
  removed) showed the WebView2 side working in full on runtime 158.0.4370.61 and the shared user-data
  folder: the controller made in 0.26 s, the page served from the virtual host
  (`https://uihtml.jgraph.localhost/static/<token>/u9b_echo.html`, 200), `loaded`, `ready 5`, `setup`
  and `echo 5` received 0.37 s after the start, and `pong`, `data` and `setdone` within a millisecond of
  the script's two events. The UI trace (`JGRAPH_UI_TRACE`) showed every message queued and dispatched
  to the component's callbacks. The callbacks failed: they were
  `@(s, e) eval('global SEEN; SEEN{end+1} = ...')`, and `eval` of a `global` declaration (or of any
  new variable) inside an anonymous function adds to its static workspace. R2025b refuses that,
  `MATLAB:err_static_workspace_violation`, "Attempt to add "SEEN" to a static workspace." (measured from
  a function and from a script, probes `static371`, `static371s`), and this build has refused it the
  same way since ADR 0385 (4b5f82ac, in wave 9's code). The runtime's update on 2026-12-05 came at the
  same time and changed nothing here.
- **Why it passed in a full suite.** The test asserts only when the real host loads.
  `UiHtmlPages.TryLoadHidden` loaded the host once per process and then returned at once whenever it
  had tried before; a fixture's teardown (`MatlabParityFixtureTests`) and the U9b tests set
  `UiHtmlPages.Hidden` back to null after a stand-in, so later in a run the test found no host and
  returned without asserting - a vacuous pass, which is what wave 9's and wave 10's gates saw.
- **`GetMethod` and `SetMethod` (item 379).** Measured in R2025b 25.2 (`-noFigureWindows -batch`,
  probes `p379`, `p379b`, `p379d`): a property with no accessor answers a 0-by-0 `function_handle` -
  a class's plain property (`?C` and `findprop` alike), a dependent property's missing setter, a
  graphics object's property (`findprop(line, 'XData')`, a `GraphicsMetaProperty`), a property
  `addprop` adds (`matlab.metadata.DynamicProperty`, unset, and after `p.GetMethod = []`); one with a
  `get.`/`set.` method answers its handle, as here already. The 0-by-0 handle is `class`
  `function_handle`, `size` `[0 0]`, `isempty`, `numel` 0, `isa(g, 'function_handle')` true;
  `isnumeric`, `isstruct`, `isobject` false; `isequal(g, [])` false and two of them equal;
  `func2str(g)` is `MATLAB:character:MustBeScalar`, "Function_handle argument must be scalar."; the
  echo is a blank line, `g =`, a blank line, `0×0 empty function_handle array`, a blank line, and
  `disp(g)` prints nothing; `[g, @sin]` is
  `@sin`, `[g, 1]` `MATLAB:UnableToConvert`; `repmat(g, 2, 2)` refuses nonscalar handle arrays; inside
  a struct's display it is `[]`, inside a cell's `{0×0 function_handle}`. Here every one of them was a
  0-by-0 double. A uicomponent's property with an accessor (a button's `Text`, `Enable`) answers a
  handle naming R2025b's own internal file (`MultilineTextComponent.m>...get.Text`). Writing
  `p.GetMethod = @(obj) ...` on a `DynamicProperty` changes what a read of the property answers
  (it is a handle object in R2025b); a number is `MATLAB:class:RequireClass`.

## Decision

### The echo test

The test keeps what the callbacks hear in the component's `UserData` through `set(s, 'UserData',
[s.UserData, {...}])`, an expression an anonymous function may hold, and waits on `h.UserData`; its
assertion now prints what was seen and the session's error text, so a failing callback names itself.
Nothing was changed in the hidden host, the bridge, the waits or the user-data folder: none of them
was at fault, and the page answers well inside the waits. Where the runtime or the host is missing the
test still returns, and now asserts that the loader said why (`UiHtmlPages.Unavailable`).

### The loader (`UiHtmlPages.TryLoadHidden`)

The loader remembers the host it installed (`_loadedHidden`); asked again after `Hidden` was cleared,
it puts that host back instead of leaving none. The application installs its hosts through
`UiHtmlWeb.InstallWindows` and never clears them, so only a run that swaps stand-ins in and out (the
tests) sees a difference: the real page test asserts in a full suite too.

### The 0-by-0 function handle (`JgsBuiltins.EmptyFunctionHandle`, `IsEmptyFunctionHandle`)

A handle here is one callable, so the empty one is an empty array that carries the class's name, the
form an empty metadata array already takes (`EmptyMetaArray`): a 0-by-0 struct array of no fields named
`function_handle`. `class`, `size`, `isempty`, `numel`, `ndims`, `isa`, `isnumeric`, `isstruct`,
`isequal` and `cellfun` answer R2025b's with no change. Three questions are taught it:
`isobject` answers false (a separate early branch), `func2str` refuses it in R2025b's words, a
MATLAB-dialect `disp` prints nothing, and a MATLAB-dialect echo shows R2025b's lines (a blank line,
`g =`, a blank line, the header, a blank line). `[g, @sin]` already answered `@sin`. `GetMethod` and `SetMethod` answer it wherever there is
no accessor: a class's metaproperty (`PropertyFields`), a dynamic one (`DynamicMetaProperty`) and a
graphics object's (`JgsGraphicsProperties.Members`).

## Consequences

- The real-WebView2 echo test passes alone and in its class (counts in the handoff), and asserts in a
  full suite instead of passing vacuously.
- A script reading `p.GetMethod` of a property with no accessor sees R2025b's class, size and
  emptiness; `isempty(p.GetMethod)` agreed before and still does.
- Tests: `UiHtmlU9bTests.TheEchoPageRunsInARealWebView2_WhenTheRuntimeIsThere` (rewritten),
  `UiHtmlU9bTests.TheLoaderPutsBackItsHostAfterAStandInLeaves`,
  `AppDesignerPlainTextTests.TheRunsAddedPropertiesCarryR2025bsAttributes` (the accessors line), the
  fixture `oi379_get_method` (20 rows, one div), and `oi_values_leftovers`' `div_empty_get_method`, now
  exact.

## Divergences

- **A uicomponent's property with an accessor answers a 0-by-0 `GetMethod`**, where R2025b's names
  its own internal accessor (`MultilineTextComponent.m>MultilineTextComponent.get.Text` for a button's
  `Text`); this build has no such files. Fixture row `div_button_text_get`.

## Still open

- `function_handle.empty` is not resolved (there is no `function_handle` builtin to read it off);
  `[g, 1]` (R2025b `MATLAB:UnableToConvert`), `repmat(g, ...)` (R2025b refuses nonscalar handle
  arrays), `g()`, saving one to a MAT-file, and its display inside a struct or a cell take the empty
  struct array's roads, not R2025b's.
- A `DynamicProperty`'s `GetMethod` and `SetMethod` cannot be written so that they change the
  property's reads and writes: `findprop` answers a fresh value, not R2025b's handle object, and this
  build has no `addprop` outside App Designer's run (`dynamicprops` is not a superclass here).
- Window check (main session): a uihtml in a shown app window, as item 371 asked; and item 379's window
  checks (the Options window's HTML components group and its persistence, F12 and the context menu in a
  uihtml page with the switch on and off, the editor's Ctrl+S status line on a plain-text app with a
  grammar line).
