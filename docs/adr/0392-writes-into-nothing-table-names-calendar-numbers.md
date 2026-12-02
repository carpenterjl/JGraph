# ADR 0392 — A write into nothing is R2025b's, a table takes DimensionNames and refuses a long dynamic name, cell2table and renamevars, array2table of any 2-D value, a calendarDuration compares nothing and adds a number as days, and a datetime component may be infinite

## Status

Accepted, 2026-12-01. Open item 356 (chips wave 9, lane 9D): the values and time leftovers ADR 0384
listed, but the calendarDuration display (a whole-display decision, with item 194), a heterogeneous
`findobj(mc, …)` and a class's hidden members (see Still open).

## Context

Probes `p9d1` to `p9d5` (about 450 rows, R2025b 25.2, `-batch -noFigureWindows`) ran every row in both
engines and were diffed; JGraph's side ran in the MATLAB dialect as a parity fixture runs. Each write
ran in a function's `eval`, at the script's level through `eval`, written out at the script's level and
written out in a function.

- **A write into nothing.** With no `x` (or no field `s.a`, or a struct `s` without `a`, or `s = []`):
  `x(:) = v` is `v`'s elements as a row (`x(:) = [1; 2]` is `[1 2]`, `x(:) = zeros(0, 3)` a 1-by-0,
  `x(:) = {}` a 1-by-0 cell) and a matrix or N-D `v` is `MATLAB:subsassigndimmismatch`; here `x` was
  the empty it started as, or the count refusal. `x(3) = []`, `x(:) = []`, `x(2, :) = []`, `x([]) = []`,
  `x(3) = ''`, `s.a(3) = []`, `s(2).a(3) = []` are `MATLAB:badnullindex` ("Deletion requires an existing
  variable."); only the literal `[]` and `''` delete there — `x(3) = zeros(0, 0)`, `int8([])`,
  `zeros(1, 0)`, `{}`, `struct([])`, `single([])` and `false(0)` are `MATLAB:subsassigndimmismatch`.
  `x{:} = v` is `x{1} = v` and `x(:).a = v` is `x(1).a = v` (here `expected_one_output_for_assignment`).
  `s(2).a{2} = 1` on a struct without `a` makes `a` a cell (here `cellAssToNonCell`), as it did with no
  `s`.
- **An `end` on nothing.** `x(end+1) = 1`, `x(end) = 1`, `x(1:end) = 1`, `x{end+1} = 1`,
  `x(end+1).a = 1` and `x(end+1, :) = …` with no `x` are `MATLAB:lang:EndUsedOutsideIndexingExpression`
  ("The end operator must be used within an array index expression.") in a script, in eval'd text and in
  a script a function runs; `s.a{end+1} = 1` with no `s` the unresolved name `s.a`
  (`MATLAB:undefinedVarOrClass`, as ADR 0384 made the paren form). In a function's own text every one,
  `s.a(end+1)` included, is the name's `MATLAB:UndefinedFunction` ("Unrecognized function or variable
  'x'."). Here the paren and brace forms answered 1 or `{1}`, `x(end) = 1` was a bad subscript.
- **A table's names.** `t.(f) = 2` with `f` past 2048 characters was cut with the struct's warning
  (ADR 0375); R2025b refuses it as `MATLAB:table:VariableNameLengthMax`, a timetable too, and
  `t.(f)(1) = 2`. `table(…, 'DimensionNames', d)` (any case, the last one given) was data here; R2025b
  takes a cell or a string array of two nonempty names (`InvalidDimNames`, `IncorrectNumberOfDimNames`),
  refuses a duplicate (`DuplicateDimNames`), `Properties` (`ReservedDimNameConflict`), a long one
  (`DimNameLengthMax`) and a name a variable has (`DuplicateDimNamesVarNames`, the default `Row` too:
  `table(1, 'VariableNames', {'Row'})`). `table('DimensionNames', d)` is the 0-by-0 table with them.
- **array2table** of a scalar was a 0-by-0 table here, of text, a cell, a complex or a string refused,
  and of `zeros(3, 0)` 0-by-0; R2025b takes each column of any 2-D value (`MATLAB:array2table:NDArray`
  past two), names one column after the variable itself (`x`, not `x1`), and a function's name
  (`array2table(NaN)`) not at all. Its options are cell2table's.
- **cell2table and renamevars** were missing. cell2table.m runs tabular/container2vars.m: a column of
  text stays a cell, a column whose cells are each one row is concatenated down when that works
  (`{1; 'a'}` is a 2-by-1 char), any other a cell; a non-cell or N-D is `MATLAB:cell2table:NDCell`; the
  options are parseArgs' (`WrongNumberArgs`, `BadParamName`), names in a cell or a string array
  (`InvalidVarNames` for a char row, `ZeroLengthVarname`, `IncorrectNumberOfVarNames`,
  `DuplicateVarNames`, `ReservedVarNameConflict` for `Properties`, `RowNames`, `VariableNames` and `:`,
  `VariableNameLengthMax`) and row names (`IncorrectNumberOfRowNames`). renamevars.m takes names,
  positions, a mask or `:` (`UnrecognizedVarName`, `VarIndexOutOfRange`, `RenameDim` for a dimension's
  name), text new names (`NamesNotText`, `NumNamesMismatch`), refuses being called for nothing
  (`MATLAB:table:renamevars:NoLHS`) and a non-table first argument (`UndefinedFunction`).
- **calendarDuration and the operators.** `==`, `~=`, `<`, `<=`, `>`, `>=`, `eq`, `ne`, `\`, `.\`,
  `mldivide` and `ldivide` with one are `MATLAB:math:mustBeNumericCharOrLogical`; here `==` compared (and
  answered false for two equal ones), the orderings were refused in JGraph's words and `\` reached the
  numeric division. A double or logical added or taken is that many days of the time component,
  elementwise with implicit expansion (`calmonths(3) + 2` is `3mo 48h 0m 0s`, `calmonths(3) + 0` `3mo`,
  `1 - calmonths(3)` `-3mo 24h 0m 0s`, NaN a NaN element, Inf `Inf`); text and a single are
  `MATLAB:calendarDuration:AdditionNotDefined` or `SubtractionNotDefined`, naming both classes in order.
  Here every one was refused.
- **An infinite datetime.** `datetime(Inf, 1, 1)` was a year four million (the year was clamped) and
  `datetime(2020, 1, Inf)` never returned (the display's four-hundred-year walk did not end on an
  infinity); R2025b's is `Inf` (`-Inf`, NaT when both signs are given), whose year is the infinity, every
  other part NaN, and which an added calendarDuration leaves where it is.

## Decision

### Writes into nothing (`Interpreter.Writes.cs`, four hooks in `EvaluateAssign`)

In the MATLAB dialect, `RefuseEndOnNothing` runs before the target's parts and refuses an `end` whose
level reads a name nothing holds, in R2025b's words; `InFunctionText` (a function's frame, not eval'd
text, not a script run in it) picks `UndefinedFunction`. `BraceOnNothing` turns `x{:}` on nothing into
`x{1}` and makes an absent `s(k).a` a cell before a brace write reaches it, and `RefuseDeletionOfNothing`
refuses a literal deletion from nothing, both before the element road (`TryWriteThroughComputedLevel`);
`MemberOnNothing` turns `x(:).a` into `x(1).a`. `WriteIntoNothing`, beside the conjuring, writes
`x(:) = v` as `v`'s row and refuses an empty at one literal place. `IsNothingThere` is an unbound name or
an `IsAbsentField`; `IsDeletionLiteral` the `[]` and `''` written on the right.

### Table names (`JgsBuiltins.DataTypes.cs`, `JgsBuiltins.TableNames.cs`)

`BuildTable` takes `DimensionNames` (`DimensionNamesOption`, `RefuseDimensionNameClash`,
`NondefaultDimensions`). `WithColumn` refuses a long name. `Interpreter.NameForDot` keeps a long dynamic
name whole on a table. The new `RegisterTableNameVerbs` (after `RegisterTableVerbs` in
`JgsBuiltins.Eval.cs`) registers `cell2table` and `renamevars` and re-registers `array2table` over the
categorical wrapper for the MATLAB dialect: `TableOfColumns` runs container2vars.m's text
(`CellColumnsSource`) or a column split (`ArrayColumnsSource`) as MATLAB over the argument, and
`TableConstructorOptions`, `VariableNameList`, `CheckTableVariableNames`, `RenameVariables` and
`RenamedPositions` check in R2025b's words. The workspace wrapper in `JgsRunner.DefineWorkspaceBuiltins`
names `cell2table`'s columns too, one column after the variable itself, never after a function, and keeps
the string arguments it is handed.

### calendarDuration (`JgsBuiltins.TimeMath.cs`, `JgsBuiltins.CalendarDuration.cs`)

`IsTimeArithmetic` sends a comparison or a left division with a calendarDuration to `CalendarBinary` in
the MATLAB dialect (`IsCalendarRefusal`), which refuses it; `CalendarPlusNumbers` adds a number as days.
`CalendarShift` leaves an infinite moment.

### datetime (`JgsTime.cs`, `JgsBuiltins.TimeParts.cs`)

`FromComponents` answers an infinite moment for an infinite component in the MATLAB dialect;
`FormatDatetime` writes it `Inf`/`-Inf`; `WallClock(…, out cycles)` and `WithinNetRange` no longer walk
forever on one; `MapMs` reads its year as the infinity and every other part as NaN.

## Consequences

- New parity fixture `oi_writes_into_nothing_tables` (340 rows from R2025b 25.2, every row agreeing),
  green in the packed and boxed lanes, with the helper script `helpers/oi356_script_end.m`.
- `MatlabM82TimeTests.TheCalendarOperatorsRefuseWhatHasNoMeaning` takes R2025b's refusal of an ordering
  and its answer for `calmonths(1) + 3`.
- Dispatch sweep `9d` (`cell2table`, `renamevars`), the dispatch table rebuilt, `nargout-r2025b.tsv` and
  `JgsBuiltinOutputCounts` with `cell2table`'s row, and the builtin coverage count 1,291.
- A MATLAB script that grew a name it never set with `end` (`x(end+1) = v` with no `x`), deleted from
  nothing, compared calendarDurations or ordered them, or named a table variable past 2048 characters
  through a dynamic name now stops where R2025b does; one that wrote `x(:) = v` into nothing, added a
  number to a calendarDuration, or built a table with `DimensionNames`, `cell2table` or `renamevars` now
  gets R2025b's answer.

## Divergences

None opened.

## Still open

- **The display of a calendarDuration** (ADR 0384's paragraph stands; with item 194).
- **A heterogeneous `findobj(mc, …)`** and a class's hidden members: R2025b's answer is a
  `matlab.metadata.MetaData` array of mixed kinds, which needs a heterogeneous metadata array type here
  (none exists; `FindInMetaclass` still refuses it as `JGraph:findobj:HeterogeneousMetadata`), and the
  walk's hidden members (`transpose`, `ctranspose`, `permute`, `reshape`, `display`, `disp`, `details`,
  `_colonobj` of a value class) are synthesized by R2025b, not listed by the class. Not small; left.
- **Deletion from an existing value, measured on the way:** `x = 1:3; x(2) = zeros(0, 0)` and
  `x(2) = int8([])` delete here where R2025b refuses them (`singleSubscriptNumelMismatch`: only the
  literal `[]` and `''` delete), and `x(2) = ''` is refused here where R2025b deletes; `s.a = 1;
  s.a(3) = []` and `s = struct('a', []); s.a(3) = []` are R2025b's `MATLAB:subsdeldimmismatch` and here a
  bad subscript or nothing.
- `x(:) = seconds(1)` with no `x` is a 0-by-0 duration in R2025b (the object's own colon) and refused
  here.
- A calendarDuration plus an integer (`calmonths(3) + int8(0)`) meets the integer-class refusal before the
  calendar road; R2025b's is `AdditionNotDefined`.
- `datetime(1e10, 1, 1)` is written `1.0000e+10 CE` by R2025b; the year is still clamped to four million here.
- `t.(f)` read with a long `f` and `t.Variables` on a table whose dimension names are not the default:
  R2025b's `UnrecognizedVarName` and `VariablesDimNameNondefault`, JGraph's own sentence here.
