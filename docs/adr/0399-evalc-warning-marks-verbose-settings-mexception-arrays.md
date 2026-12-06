# ADR 0399 — evalc keeps a warning's marks and linked backtrace, a built-in's warning has its backtrace under -batch, the verbose and backtrace settings are settings, MException arrays keep their class, an MException's dot methods refuse as R2025b's dispatch, and a load error prints as its report

## Status

Accepted, 2026-12-06. Open item 365, ADR 0391's report and batch leftovers (chips wave 10, lane 10G), but
the `{`/`[` control bytes and the closing `ERROR: MATLAB error Exit Status` line (the user's decision), the
compiler-probe oracle re-run, the window items and `EvaluateCallAnchored`'s timing, which stay with the user.

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`): probes `a1builtin`
and `a2builtin` (a built-in's warning from a script, a function, a local function, an anonymous body and a
cellfun callback, run as `matlab -batch <name>` with standard output read byte by byte), `b1evalc` and
`b2evalc` (30 evalc captures), `c1verbose`, `c2verbose`, `c3order` and `c5all` (80-odd forms of the verbose,
backtrace and debug settings, `'all'` beside them and the out-of-order warning), `d1mex`, `d2arr` and `c4edge` (135 cases of MException dot
calls, arrays and addCorrection), `e1size` (17 cases of `matlab.desktop.commandwindow.size`), `g1syn` to
`g4multi` (a syntax error in the script `-batch` runs, in a file it calls, caught, and in `eval`), the
dispatch sweep `dispatch_probe10g`, and the fixture itself; the line-per-case probes run in both engines and
diffed.

- **A built-in's warning under -batch.** `x = A \ b` in a file prints `Warning: Matrix is singular to working
  precision.` and then, when backtrace is on, its backtrace, as a warning() call's does: `> In a1helper (line
  3)` then `In a1builtin (line 3)`. A built-in's backtrace has a line end before its closing mark, so a blank
  line follows it (`[`+BS`> In a1builtin (line 4)`CR LF`]`+BS+space). An anonymous body's frame is
  `a1builtin>@(v)inv(v) (line 11)`, at the line the handle was written on. A warning() call's own backtrace
  has no such line end. Here a built-in's warning (anything but warning() itself: `\`, `inv`, `str2num`,
  the MAT-file reader) printed its message alone. R2025b folds a constant expression such as
  `[1 1; 1 1] \ [1; 2]` while it parses the file and prints its warning then, before the file runs and with
  no backtrace; the probes and fixture use variables.
- **evalc's capture.** `evalc` answers what the desktop would have shown, marks and all: the message between
  `[` + backspace and `]` + backspace + space and a line end, wrapped at 180 columns with "Warning: "
  counted, then, when backtrace is on and a file is running, the backtrace between the same marks with each
  frame as two hyperlinks, `<a href="matlab:matlab.lang.internal.introspective.errorDocCallback('f>sub',
  'C:\...\f.m', 30)" style="font-weight:bold">f>sub</a> (<a href="matlab: opentoline('C:\...\f.m',30,0)">line
  30</a>)`, frames joined by a line end and `In `, a built-in's with a line end before the closing mark. An
  anonymous body written in a file is linked with its file and line, one written in the evalc text by its name
  alone, `errorDocCallback('f>@()warning(''anon w'')')`, with no line. Quotes in a name are doubled. A
  warning raised at the prompt or in the evalc text with no file running has no backtrace. With verbose on,
  the message's part ends `\n(Type "<a href="matlab:warning off ID">warning off ID</a>" to suppress this
  warning.)\n`, for a warning with no identifier too (`warning off ` and a blank). Here evalc captured
  `Warning: hi` and a line end, without marks, links or backtrace.
- **The verbose setting.** Under -batch a verbose warning prints `(Type "warning off my:id" to suppress this
  warning.)` under its message, then a blank line (the part's line end before its closing mark), then the
  backtrace. `warning('verbose')` and `warning('backtrace')` (one argument, any case) turn the setting on and
  answer its previous state as a struct (`identifier`, `state`); `warning('verbose', 'on')` and `'off'` (the
  value in any case) set it and answer the same; any other text value is
  `MATLAB:warning:illegalVerboseSetting` "Illegal verbose setting 'query'." (`illegalBacktraceSetting` for
  backtrace), a value that is not text `MATLAB:badopt` "Unknown command option.", a third argument
  `MATLAB:maxrhs`. `warning('on', 'Verbose')` sets it whatever its case; `warning('error', 'Verbose')` is
  `MATLAB:warning:unknownSettingOrId` naming `'Verbose'`. `warning('debug', ...)` and `warning(state,
  'debug')` are `MATLAB:warning:debugOptionIsObsolete` "The warning function's debug option is obsolete.
  Instead of using 'warning debug on', please use 'dbstop if warning'." (`'warning debug off'` and `'dbclear
  if warning'` for off). An identifier or `'all'` followed by a single on, off or query (any case) is shown as
  the warning "Inputs to WARNING might be out of order. The 'on', 'off', or 'query' option should be the first
  input to WARNING." and then as the warning it spells (`warning('my:id', 'on')` warns `on` under `my:id`),
  each with its backtrace; text with no identifier's shape (`warning('x %s', 'on')`) is a message.
  `warning('off', 'all')` and `warning on` leave both settings as they were (backtrace stays on, verbose off).
  Here `warning('verbose', 'on')` warned "verbose" and set nothing, and `'all'` reset both settings with the
  identifiers.
- **An MException's dot methods asked too much.** Through a dot, a call with more inputs or outputs than the
  method's signature is `MATLAB:class:UndefinedMethod` "No method 'throw' with matching signature found for
  class 'MException'.": `me.throw(1)`, `me.throwAsCaller(1)`, `err.rethrow(1)`, `x = me.throw()`, `x =
  err.rethrow()`, `x = me.throwAsCaller()`, `[x, y] = me.getReport()`, `[x, y] = me.addCause(c)`. The function
  forms answer `throw(me, 1)` `MATLAB:maxrhs` and `x = throw(me)` `MATLAB:maxlhs`. On an array, `throw`,
  `rethrow` and `throwAsCaller` are `MATLAB:class:RequireScalar` "Invalid input for argument 1 (rhs1):" and
  "Value must be a scalar." (as ADR 0391 measured for `getReport` and `addCause`), `arr.nosuch` and
  `arr.length()` `MATLAB:noSuchMethodOrField`. Here `x = me.throw()` threw `me`, `arr.throw()` threw the first
  element and `arr.nosuch` was "Unrecognized field name".
- **addCorrection.** This build has no `matlab.lang.correction` classes; R2025b answers `me.addCorrection(1)`
  and `addCorrection(me, 1)` `MATLAB:MException:NonScalarCorrection` "Correction must be a scalar
  matlab.lang.correction.Correction object.", `me.addCorrection()` `MATLAB:minrhs`, a third argument
  `MATLAB:maxrhs`, an array `MATLAB:MException:NonScalarMException` "MException must be scalar.",
  `addCorrection()` "Unrecognized function or variable 'addCorrection'." and `addCorrection('x', 1)`
  "Undefined function 'addCorrection' for input arguments of type 'char'." (`MATLAB:UndefinedFunction`). Here
  the name was unknown.
- **MException arrays.** `[me m2]`, `[me; m2]`, `cat`, `horzcat`, `vertcat`, `repmat`, `reshape`, `fliplr`,
  `'`, `.'`, `x(2) = m2`, `arr(2)`, `arr([2 1])`, `arr(mask)`, `arr(end)`, `arr(1:0)` and `z(1) = []` are
  MException arrays; the 0-by-0 double `[]` is left out of a bracket (`[me, []]` is `me`); any other piece is
  converted by calling MException's constructor and refused, `MATLAB:UnableToConvert` "The following error
  occurred converting from double to MException:" and "No constructor 'MException' with matching signature
  found." (for char "Not enough input arguments."); growing past the end with a gap calls the constructor with
  no inputs, `MATLAB:minrhs`. `isa(arr, 'MException')`, `isobject` and `ismethod(arr, 'throw')` are true,
  `isstruct` false. `MException.empty` is 0-by-0, `MException.empty(0, 3)` 0-by-3 and `MException.empty(2,
  3)` `MATLAB:class:emptyMustBeZero` "At least one dimension must be zero.". Writing a property of an
  element, `arr(1).message = 'z'` or `[y.message] = deal(...)`, is `MATLAB:class:SetProhibited` as for a
  scalar (ADR 0391). Here a bracket of MExceptions was a struct array, as were the subscripts and shape verbs'
  answers, `MException.empty` was unknown and an element's property could be written.
- **`[a, b] = matlab.desktop.commandwindow.size`.** Bare, with parentheses, through a handle and with three
  outputs, `MATLAB:TooManyOutputs` "Too many output arguments."; `which` names
  `<matlabroot>\toolbox\matlab\codetools\+matlab\+desktop\+commandwindow\size.m` (the statement form adds
  `  % static method or namespace function`, `-all` a 1-by-1 cell) and `exist` is 0 for every kind. Here the
  bare form was `MATLAB:needMoreRhsOutputs` and `which` and `exist` answered for this build's builtin.
- **A syntax error.** `matlab -batch g1syn` with a syntax error in g1syn.m prints `Error: File: <full path>
  Line: 3 Column: 3`, the parser's message and nothing else, between the marks; a syntax error in a file the
  script calls is the same two lines, a blank line and `Error in g2call (line 2)` with the call's line and the
  call underlined. Here the first was printed as `<path>(3,8): Error: File: g1syn.m Line: 3 Column: 8` and the
  message, and the second's "Error in" block named the line after the call. A caught one's `getReport` is the
  same text. `compare.py` reads only the closing `jgraph: script failed` line, `run-stress.ps1` the last three
  lines of standard error and the head2head runners the exit code and figures, so none reads the line that
  changes.

## Decision

### Warnings (`JGraphScriptGlobals.cs`, `JgsBuiltins.Debug.cs`, `JgsBuiltins.Eval.cs`, `Interpreter.Frames.cs`)

`WriteWarning(text, line, identifier, fromBuiltin)` is the one road. Under evalc in MATLAB code it hands the
warning to `CaptureWarning`, which writes R2025b's marks, the wrapped message, the verbose line with its link
and the linked backtrace (`WarningBacktraceText(interpreter, line, linked: true)`), a built-in's with its
extra line end. Under -batch it prints the wrapped message, the verbose line and a blank line when verbose is
on, and the plain backtrace, a built-in's followed by a blank line. `WriteBuiltinWarning(text, identifier)` is
how a built-in warns: it asks `RunningLine` (the interpreter's `WarningLine`, the statement running, or the
anonymous body's own line when one is innermost) for the line, so a built-in's warning has a backtrace.
`Interpreter.StatementLine` is set where each statement starts and restored after a call returns.
`JgsBuiltins.MatFile`'s `Warn` goes through it. The marks are R2025b's colour codes and part of the text evalc
answers, so they are kept there; on the console they are left out, as ADR 0391 decided.

### The settings (`JgsBuiltins.Matlab.cs`, `JgsWarningState.cs`)

`WarningSettingFirst` reads `warning('verbose'|'backtrace' [, value])` before the message road, answers the
previous state, refuses as R2025b refuses and shows the out-of-order warning (recorded with an empty
identifier, then the warning it spells); `DebugOptionObsolete` is the debug refusal. The state verbs read
`verbose` and `backtrace` in any case. `JgsWarningState` keeps the two settings in fields of their own, which
`'all'` does not reset.

### MException (`JgsBuiltins.Errors.cs`, `Interpreter.ExceptionArrays.cs`, `Interpreter.Structs.cs`, `JgsBuiltins.Rearranged.cs`, `JgsBuiltins.Repmat.cs`, `JgsOutputDemand.cs`)

`ExceptionDotCall` wraps the method a dot names and refuses an input or output count past the method's
signature as `MATLAB:class:UndefinedMethod`, through the new `IJgsOutputRefusing` that `JgsOutputDemand.Refuse`
asks first; `throw`, `rethrow` and `throwAsCaller` refuse an array receiver. `throw` and `throwAsCaller` carry
the output count 0, as `rethrow`'s recorded one is. `addCorrection` is a builtin with R2025b's refusals (it
can accept nothing: there are no corrections here) and a catalog entry, dispatch sweep row and nargout row.
A bracket holding an MException goes to `ConcatenateExceptions`; `KeptCalendar` (the struct array roads'
class keeper) keeps the MException class through a subscript, a deletion, a growth and a transpose;
`GatheredStructs` and repmat's struct tiling keep it through the shape verbs; `AssignIntoStruct` refuses a gap
in an MException array. `MException.empty` is a static of the class in MATLAB code. The property-write
refusal of ADR 0391 also reaches `arr(k).prop = v`. `arr.nosuch` is refused in `StructArrayFieldValues`.

### commandwindow.size (`Interpreter.cs`, `JgsBuiltins.Eval.cs`, `JgsBuiltins.Session.cs`)

A multiple assignment from a dotted built-in named bare whose head is unbound or a built-in calls it for every
output, which refuses as size.m does; `CommandWindowSizeFile` is where `which` finds it, and `exist` answers 0.

### Load errors (`JgsRunner.cs`, `JgsReplSession.cs`, `JgsException.cs`)

`JgsRunner.BatchReport` falls back on `LoadErrorAlone`: a syntax error in the file -batch runs, or one raised
while loading a file with no frame entered, prints its "Error: File: ... Line: ... Column: ..." message alone.
`JgsException.AnchorAt` places a load error raised before any frame at the expression that called the file, so
its "Error in" block names the call. `JgsReplSession` (-batch -showfigures) prints through the same
`BatchReport` instead of the diagnostic's `path(line,col)` form.

## Consequences

- New parity fixture `oi365_report_leftovers` (109 rows from R2025b 25.2, all agreeing, packed and boxed) and new `BatchConsoleFormTests`
  cases (a built-in's warning and its blank line, the verbose line, a syntax error in the script and in a
  called file, the session's report). `NetInteropM178Tests.EvalcCapturesAWarning` now expects the marks.
- Any MATLAB-dialect code that reads an evalc capture of a warning now sees R2025b's bytes, backspaces
  included; code that compared it with `Warning: ...` text, as this build's own test did, must strip them as
  a script for R2025b must.
- `nargout('throw')` and `nargout('throwAsCaller')` answer 0 (R2025b refuses them as `notValidMfile`, as it
  does `rethrow`, which already answered 0).

## Divergences

- **A parser's own message, identifier and file name.** A syntax error's message is this parser's
  ("Expected ')', but found ';'." where R2025b says "Unexpected ';' in parentheses. When creating a matrix,
  use square brackets []."), its identifier is empty (R2025b's `MATLAB:m_improper_grouping` and the like),
  its column can differ where the two parsers stop at different tokens, and `File:` names the file where
  R2025b gives its full path. The fixture prints the file's name and reads only a case where the two
  parsers stop at the same column.

## Still open

- **Elementwise `==` and `~=` on MException arrays**: `arr == arr` is `[1 1]` in R2025b and one logical
  here.
- **`cat(3, me, m2)`**: R2025b's 1-by-1-by-2 MException array; this build joins no struct array past the
  second dimension.
- **`arr(1:0)`** is 1-by-0 in R2025b and 0-by-0 here (a struct array's empty selection, any class).
- **`[me, groot]`** names `matlab.ui.Root` in R2025b's conversion refusal and `double` here (a handle is a
  number in this build).
