# ADR 0396 — The editor's save of a plain-text app names its grammar lines, an app's added properties carry R2025b's attributes, and uihtml's DevTools are an Options switch

## Status

Accepted, 2026-12-06. Open item 304 but its part (c), the Windows-1252 fall-back on a machine with
another code page; open item 70 part (3) (chips wave 10, lane 10H). Builds on ADR 0338 (the
plain-text app's bytes and marker lines) and ADR 0208 (uihtml).

## Context

- **The editor's save (item 304a).** ADR 0338 made the designer's `Save` and `SaveAs` of a
  plain-text app name every `%[app:layout]` or `%[app:runConfiguration]` line standing in the user's
  code, since R2025b's loader and run refuse such a file (`DesignDocument.PlainTextNote`). The
  script editor's own save of the same `.m` file, outside the designer, wrote it through
  `File.WriteAllText` with a bare "Saved path", so a user editing the class as text was not told.
- **`AD_CodeName`'s attributes (item 304b).** ADR 0338 gave every component of a running plain-text
  app the dynamic property `AD_CodeName` but left its attributes unmodelled: `findprop` answered an
  empty metaproperty. Measured in R2025b 25.2 headless (`-noFigureWindows -batch`, the feature
  `AppDesignerPlainTextFileFormat` on, a two-component app, probes `p304`, `p304b`, `p304c` in the
  lane's scratch) and read from its sources (`AppManagementService.addDynamicProperties`,
  `addDynamicPropertiesToFigure`, `DesktopAppRunner`, `createInitCodeLinesForComponent`):
  - `findprop(app.GoButton, 'AD_CodeName')` is a 1-by-1 `matlab.metadata.DynamicProperty` (and
    `isa` a `matlab.metadata.Property` and a `meta.property`), its 22 properties in the order of a
    `matlab.metadata.Property`: `Description` and `DetailedDescription` `''`, `GetAccess` and
    `SetAccess` `'public'`, `Dependent`, `Constant`, `Abstract` false, **`Transient` true, `Hidden`
    false**, both observables false, `AbortSet` false, **`NonCopyable` true**, `WeakHandle` false,
    `PartialMatchPriority` 1, `HasDefault` false, `GetMethod` and `SetMethod` 0-by-0
    `function_handle`, `Validation` a 0-by-0 `matlab.metadata.Validation`, `DefiningClass` a 0-by-0
    `matlab.metadata.Class`. Reading `DefaultValue` raises `MATLAB:class:NoDefaultPermitted`,
    "Property AD_CodeName is dynamic and therefore cannot have a default value."
  - The attributes are the adder's arguments: `addDynamicProperties(model, name, value, hidden =
    false, transient = true)`. The figure's `RunningAppInstance` is transient and visible,
    `RunningInstanceFullFileName` and `AppViewCacheFile` transient and hidden;
    `DesktopAppRunner`'s `IsRunningInAppDesigner` transient and hidden. All are dynamic properties.
  - A visible one ends `properties(h)`, `fieldnames(h)` and `get(h)`, after the class's own, in the
    order added (the button's 33rd and last name is `AD_CodeName`; the figure's last two
    `AD_CodeName RunningAppInstance`); `set(h)` lists it with `{}`. A hidden one is not listed, and
    `findall(f, '-property', 'RunningInstanceFullFileName')` finds nothing, though `isprop` is true.
    `metaclass(h).PropertyList` lists neither.
  - The name is exact: `isprop(b, 'ad_codename')` is false, `findprop` empty, `get` of a start of the
    name (`'AD_Code'`) or another case `MATLAB:hg:InvalidProperty`.
  - Round trip: none of them is written into a file. They are made by the run's generated code, not
    held in the app file (the plain-text file and the `.mlapp` hold the component's code name in the
    layout's `name` attribute); `savefig` of a running app's figure and `openfig` give a figure and
    button with neither `AD_CodeName` nor `RunningAppInstance` (transient), and `copyobj` of a
    button gives one without `AD_CodeName` (non-copyable). This build already wrote none of them
    into a `.fig` or `.graph` and copied none, so nothing in the readers or writers changes.
- **DevTools (item 70 part 3).** ADR 0208 turned WebView2's DevTools and default context menu off in
  every uihtml page, with the app-building plan's section L saying they stay off unless the user
  turns them on in Options. The switch existed (`HiddenHtmlPageHost.DevTools`, read by the hidden
  host and by a figure window's view) but nothing set it.

## Decision

### The editor's save (`AppDesignerDocument.PlainSaveStatus`)

The script editor's write of a document as a plain file (`ScriptWorkspaceWindow.TryWriteDocument`'s
last branch) takes its status line from `AppDesignerDocument.PlainSaveStatus(path, text)`. For a
`.m` whose text is a plain-text app (`DesignPlainText.IsPlainTextApp`) it is "Saved path." followed
by the designer's own note (`DesignDocument.PlainTextNote`, the same grammar lines, the same words);
for anything else, and for an app with no such line, it is "Saved path" as before. The file is
written as it stands, as the designer's save writes it. The save to another name (an `.mlapp` or a
renamed app) already went through the designer's `SaveAs` and its note.

### The added properties' attributes (`JgsGraphicsProperties.AddedProperties.cs`)

Every property in `JgsHandleEntry.AddedProperties` is one of App Designer's adders', so its
attributes are R2025b's for that name: transient, non-copyable, and hidden for
`RunningInstanceFullFileName`, `IsRunningInAppDesigner` and `AppViewCacheFile`
(`HiddenAddedProperties`), visible otherwise. Then:
- `findprop(h, name)` of an added property answers `JgsBuiltins.DynamicMetaProperty` (class
  `matlab.metadata.DynamicProperty`, R2025b's fields and values); its `DefaultValue` raises
  R2025b's `NoDefaultPermitted` line (`MetadataMember`); `isa` takes it for a
  `matlab.metadata.Property` and a `meta.property`.
- `properties(h)` (the cell and the printed listing) and `get(h)` end with the visible ones in the
  order added (`ListedAddedProperties`, `AddedPropertyNames`).
- `findall(..., '-property', name)` finds an object by a visible added property only
  (`HasVisibleAddedProperty`).
- Reads, writes and `isprop` are as they were, exact-name.

### DevTools in Options (`UserSettings.UiHtmlDevTools`, `UiHtmlPages.DevTools`)

`UserSettingsDto.UiHtmlDevTools` (default false; a file without it loads false) is persisted with
the other settings and edited by the Options dialog's new "HTML components" group ("Enable DevTools
and the context menu in uihtml pages", `OptionsViewModel.UiHtmlDevTools`). The switch moves to
`JGraph.Scripting.UiHtmlPages.DevTools`, which both hosts can reach (the WebView2 host is loaded by
path, so the application cannot name it); `HiddenHtmlPageHost.DevTools` reads and writes it. The
application copies the setting in at start and on every save of the settings, as it does the C
compiler; `jgraph -batch` copies it at start, and a deployed program leaves it off. A page reads the
switch as it opens; one already open keeps how it opened.

## Consequences

- Saving a plain-text app from the script editor says, as the designer does, when R2025b will not
  open or run it.
- `findprop(app.X, 'AD_CodeName')`, `properties(app.X)` and `get(app.X)` answer as R2025b's do in a
  running plain-text app; so do the figure's `RunningAppInstance` (visible, listed) and
  `RunningInstanceFullFileName` (hidden, not listed, not found by `findall`) in any running app.
- uihtml's DevTools can be turned on in Options; they stay off by default and in a deployed program.
- Tests: `AppDesignerPlainTextTests.TheEditorsSaveOfAPlainTextAppNamesAGrammarLineAsTheDesignersDoes`,
  `AppDesignerPlainTextRunTests`'s `TheRunsAddedPropertiesCarryR2025bsAttributes`,
  `UserSettingsFormatTests.UiHtmlDevToolsAreOffUnlessTurnedOnAndRoundTrip` and
  `TheHostsDevToolsSwitchStartsOff`.

## Divergences

Closed since: ADR 0406 (open item 379, chips wave 11) made a dynamic metaproperty's `GetMethod` and
`SetMethod`, and every other metaproperty's with no accessor, R2025b's 0-by-0 `function_handle`.

## Still open

- `set(h)` and `set(h, name)` do not list an added property (R2025b lists a visible one with `{}`).
- `fieldnames(h)` of a graphics handle is refused here whatever its properties (R2025b answers its
  property names, a visible added one last); not this item's.
- The visual check of the Options group and of DevTools opening (F12, the context menu) in a
  figure window's uihtml page after the switch is turned on, which needs a window.
- Item 304c (the Windows-1252 fall-back on a machine with another code page) and item 70 parts (1)
  and (2) (`exportapp`/`getframe` of a figure holding a uihtml, a markup page's relative addresses).
