# ADR 0391 — -batch prints an uncaught error as its report and a warning on standard output, the command window's size, an MException's dot methods and method list, rethrow of a caught exception only, fread of nothing, and carets under a dynamic field

## Status

Accepted, 2026-12-01. Open item 357, ADR 0385's leftovers (chips wave 9, lane 9F), but its compiler-probe
oracle re-run, the App Designer and window warning checks and the timing of `EvaluateCallAnchored` (they need
the user), and the two parts written up under "Still open".

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`): probes `b1script`
to `b10wrap` run as `matlab -batch <name>` with standard output and standard error captured to files and read
byte by byte, `p1fread` to `p6rw` as one line per case in both engines and diffed (about 900 lines), and the
two new fixtures.

- **`matlab -batch`'s printing.** An error no catch takes is written to standard error as its report — what
  `getReport` answers for it caught where the run began (the "Error using" header when error() or a throw
  raised it in a file, the message wrapped at 180 columns as ADR 0385 measured, the "Error in" blocks with their
  code and carets, the causes) — between `{` + backspace and `}` + backspace + space, then the line
  `ERROR: MATLAB error Exit Status: 0x00000001`, and the exit code is 1. An error in the command string itself
  (`matlab -batch "error('x')"`) is its message alone. A warning goes to standard output as
  `Warning: <message>` wrapped at the console width with "Warning: " counted (a line holds 179 characters;
  `'Warning: ' + 166 a's + ' bbb'` stays on one line, 167 a's break before `bbb`), then, when backtrace is on
  and a file is running, its backtrace as `> In b3helper>b3sub (line 7)` then `In b3helper (line 3)` per
  frame; each of the two parts sits between `[` + backspace and `]` + backspace + space. A warning raised in
  the command string has no backtrace. `evalc` captures the bracketed form, its backtrace with hyperlinks.
- **The command window's size.** `get(0, 'CommandWindowSize')` is `[180 45]` under `-batch`, for the double
  0 and the whole name in any case (`"CommandWindowSize"` too); `get(groot, ...)`, a partial name, a cell of
  names and `[0 0]` are refused as any unknown property is, and `get(int8(0), ...)` is `MATLAB:get:BadHandle2`.
  `set(0, 'CommandWindowSize', v)` is `MATLAB:root:SetZeroNotAllowed` "Calling set(0,'CommandWindowSize', ...)
  is not allowed". `matlab.desktop.commandwindow.size` (size.m: `[cols rows]`, `[80 25]` when deployed) is
  `[180 45]`, takes no input (`MATLAB:TooManyInputs`) and gives one output (`MATLAB:TooManyOutputs`).
- **An MException's dot methods.** `me.addCause(c)`, `me = me.addCause(c)`, `me.addCause(a).addCause(b)`,
  `me.getReport`, `me.getReport('basic')`, `me.throw()`, `me.throw`, `me.throwAsCaller()`, `err.rethrow()`,
  `me.isequal(x)`, `me.eq(x)`, `me.ne(x)` call the methods; a name that is neither a property nor a method is
  `MATLAB:noSuchMethodOrField` "Unrecognized method, property, or field 'nosuch' for class 'MException'.";
  `me.addCause()` is `MATLAB:class:UndefinedMethod`, `me.addCause(5)` `MATLAB:class:RequireClass` "Invalid
  input for argument 2 (rhs2):" and "Value must be 'MException scalar'." on a line of its own; a 2-by-1 array's
  `getReport` and `addCause` are `MATLAB:class:RequireScalar`. `rethrow` takes only an exception a catch bound:
  `rethrow(MException(...))` is `MATLAB:MException:rethrow:uncaughtException` "RETHROW can only throw a
  previously caught exception."; a copy of a caught one, one held in a cell or a field, and `addCause` of a
  caught one are caught, `addCause` of an uncaught one is not. `throw(me, 1)` is `MATLAB:maxrhs`.
  `MException.last` in a script or a function is `MATLAB:MException:MustCallLastFromCommandLine`.
- **The method list.** `methods(me)` and `methods('MException')` are MException, addCause, addCorrection, eq,
  getReport, isequal, last, ne, rethrow, throw, throwAsCaller; the printed listing puts `last` under "Static
  methods:"; `-full` is seventeen signatures. `?MException`'s `MethodList` is 24 long: the constructor three
  times (two hidden), throw, throwAsCaller, rethrow, getReport, the protected getUsing and getStack, the hidden
  showReport, addCause, addCorrection, eq/ne/isequal three times, the static last, the hidden protected
  BuiltinThrow and empty; the throws, addCause, addCorrection and last sealed; its `Description` "Basic MATLAB
  Exception". `ismethod(me, 'last')` is true, `ismethod(me, 'getUsing')` false.
- **fread of nothing.** Reading at the end of a file or from an empty one answers a 0-by-0 of the class kept
  (double, uint8, char, int16, single) with a count of 0, whatever the size — none, n, Inf, 0, [m n], [m Inf],
  [0 n], [m 0], [0 Inf]; `[Inf n]` and `[Inf Inf]` are `MATLAB:badsize_mx` "Invalid size.". A read into
  `[m n]` that gets fewer than m values is a column of them (`[6 1]` of five values is 5-by-1, `[5 2]` 5-by-1),
  otherwise m rows padded with zeros, characters as numbers alike.
- **Carets under a dynamic field.** A report's carets under an error a dynamic field raised underline the whole
  reference from its name: `s.(f)`, `s.(['z' 'q'])`, `s.c.(f)`, `s.(g).b`, `s.('d'){2}`, `s2(2).(f)`,
  `s.c.(f).(f)`, `s.(upper(f))`, `s.(g)(1).x`, `s . (f)` with its blanks, `numel(s.(f))` and the assignment
  `s.(f) = 3`. JGraph put one caret under the dot.
- **A write straight after a read.** R2025b's `'a+'`, `'r+'` and `'w+'` drop a write that follows an `fread`
  which stopped short of the end of the file with no `fseek` or `frewind` between: `fprintf` and `fwrite` answer
  0, the file is unchanged, `ferror` is clean, and a second write is dropped too; after an `fread` to the end,
  an `fgetl`, `fgets` or `fscanf`, or `fseek(fid, 0, 'cof')`, the write lands where the position says. `ftell`
  and `feof` do not count as a reposition. C leaves the sequence undefined and MATLAB's fopen documentation
  asks for an fseek between a read and a write.

## Decision

### The -batch console (`ScriptContext.BatchConsole`, `ConsoleHeight`)

`BatchRunner` sets `BatchConsole` and `ConsoleHeight` (`BatchConsoleHeight` = 45) beside ADR 0385's width for a
run that is not a deployed program's. `JgsRunner` writes an uncaught error that left a file frame as
`Interpreter.UncaughtReport` makes it: the exception a catch at the base would bind (`StackOf`, the caught
value, its report notes, its raised or using mark), reported by `JgsBuiltins.MatlabReport` (getReport's MATLAB
form, wrapped). An error that left no file frame — one in the JGS command itself — keeps its diagnostic, and
the closing `jgraph: script failed — ...` line stays (the parity comparer and the stress runner read it).
`JGraphScriptGlobals.WriteWarning(text, line)` prints a warning raised by MATLAB code on standard output,
wrapped with `WrapToConsole`, with the backtrace `WarningBacktrace` gives (`JgsBuiltins.WarningBacktraceText`,
dbstack's frames and names) when backtrace is on; `warning(...)` passes its line. A warning JGS code raises,
and every warning of a host without `BatchConsole`, are written as before. The parity runner sets the height,
not `BatchConsole`: its recordings are CHK lines.

### The command window's size

`matlab.desktop.commandwindow.size` is a built-in of the session registrar (`CommandWindowSize`): the host's
width and height, or `[80 25]` for a host that reports none, size.m's deployed answer. `get` answers
`get(0, 'CommandWindowSize')` ahead of the graphics root (`CommandWindowSizeGet`, the double 0 and the whole
name only) and `set` refuses the write (`CommandWindowSizeSet`), in MATLAB code.

### MException

`MemberOf` binds an MException's method to the value when the dot names one of them that is no field
(`JgsBuiltins.ExceptionDotMethod`: addCause, eq, getReport, isequal, ne, rethrow, throw, throwAsCaller) and
refuses any other name in R2025b's words (`ExceptionDotRefusal`), MATLAB dialect only. `addCause` and
`getReport` refuse with R2025b's identifiers; a catch marks the value it binds caught (`MarkCaught`), `lasterror`
too, `addCause` carries its first argument's marks to its answer (`CopyExceptionMarks`), and `rethrow` refuses
an MException without the mark. `ClassMethodsListing` knows MException's names, its static `last` and its
seventeen `-full` lines; `MetaClassOfValue` lists `ExceptionMetaMethods`, R2025b's 24. `MException.last` is a
static that refuses. `ismethod` answers MException's names.

### fread

In MATLAB code a read of nothing answers `JgsEmpty.Zero()` (then the class kept), a short read into `[m n]` is a
column, `[0 Inf]` reads nothing, and `[Inf n]` is `MATLAB:badsize_mx` (fread's size only; sscanf and fscanf keep
their words).

### Carets

`JgsErrorReport.Underline` walks from a raised place or an argument anchor that is a field dot or a subscript's
bracket back to the reference's name (`ReferenceStartBefore`) and underlines the chain from there; a name
followed by a dynamic field is its chain (`DynamicFieldAfter`); a chain reads through blanks around a field's
dot (`SpacedFieldAt`).

### A write straight after a read: kept

The correctness rule decides it. The sequence is undefined in C and MATLAB's documentation asks for a seek, so
there is no answer R2025b owes; what it does is the C runtime's state machine showing through — a write is
silently lost with `ferror` clean, while the same write after an `fgetl` or a read to the end lands. JGraph
writes where the file position says (at the end for `'a+'`), which is what the write after an `fseek(fid, 0,
'cof')` does in R2025b, and answers the count written. Recorded as a divergence.

## Consequences

- New parity fixtures `oi357_mexception_carets` (100 rows) and `oi357_fread_window` (257 rows, 4 divergences),
  from R2025b 25.2, green in the packed and boxed lanes; `BatchConsoleFormTests` (8 tests).
- `jgraph -batch` writes a MATLAB script's uncaught error as R2025b's report (several lines, carets included)
  where it wrote `path(line,col): message`, and a MATLAB warning on standard output with its backtrace where it
  wrote `Warning: ...` on standard error; anything reading `-batch`'s standard error for the old form sees the
  report. The closing line is unchanged.
- `rethrow(MException(...))` is refused in MATLAB code; it threw the exception before.
- `ExceptionFidelityM167Tests.AddCauseRefusesWhatIsNotAnException` expected the RequireClass message on one line
  (written from memory) and now expects R2025b's two.
- `matlab.desktop.commandwindow.size` has a catalog entry, a dispatch sweep (`dispatch/*9f*`) and a nargout row.

## Divergences

- **A write straight after a short fread is kept.** R2025b drops it and answers 0 (C's undefined behaviour);
  JGraph writes at the position, at the end for `'a+'` (see the decision). Rows `rw_ap_r1`, `rw_ap_r3`,
  `rw_rp_r1`, `rw_wp_r1`.

## Still open

- `-batch`'s control bytes are not written: R2025b wraps the error report in `{`/`}` and each warning part in
  `[`/`]`, each followed by a backspace (its desktop's colour marks, invisible in a terminal), and closes a
  failed run with `ERROR: MATLAB error Exit Status: 0x00000001` where JGraph writes `jgraph: script failed — ...`.
  Writing them is a change to what every `jgraph -batch` run prints that tools read (the parity comparer, the
  stress runner, the head2head runners), so it waits on the user.
- A warning a built-in raises (rank deficient, singular matrix, the file readers') has no backtrace under
  `-batch`: the built-in does not know its line. `evalc` keeps JGraph's capture of a warning (R2025b's has the
  brackets and a hyperlinked backtrace). The verbose setting's "(Type "warning off id" ...)" line is not written,
  and `warning('verbose', 'on')` is read as a message here.
- A syntax error in a file keeps JGraph's `path(line,col): Error: File: ...` form (R2025b: `File: path Line: 2
  Column: 10` over its own words).
- The application's command window reports no width (it answers `[80 25]`); measuring its control's characters
  is the window's work.
- `me.addCorrection(...)` (no corrections here), `x = me.throw()` (R2025b's UndefinedMethod) and `me.throw(1)`
  (R2025b's UndefinedMethod where `throw(me, 1)` is maxrhs) are not R2025b's; `[me; me]` is a struct array here
  (the bracket's class, lane 9E's), so an MException array's dot methods are not reached.
- `[a, b] = matlab.desktop.commandwindow.size` without parentheses is refused as needMoreRhsOutputs (R2025b
  TooManyOutputs); `which` and `exist` call it a built-in (R2025b: its file, and 0).
