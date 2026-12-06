# ADR 0402 — A paren write deletes by its text, a time refuses an integer in its own words, a datetime's year may be any size, and a table's unknown dot name is R2025b's sentence

## Status

Accepted, 2026-12-06. Open item 366 (chips wave 10, lane 10B): the values and time leftovers ADR 0392
listed, but a heterogeneous `findobj(mc, …)` and a class's hidden members (see Still open) and the
calendarDuration display (item 194).

## Context

Probes `p10b1` to `p10b7` (about 3,700 rows, R2025b 25.2, `-noFigureWindows -batch`) ran every row
in a function's `eval` in both engines and were diffed; JGraph's side ran in the MATLAB dialect.

- **Deletion.** R2025b deletes by the statement's text, not the value. Only a literal `[]` (also
  `([])`, `[[]]`, `[ ]`) or `''` (also `['']`, `('')`) on the right of a paren write deletes:
  `x(2) = zeros(0, 0)`, `int8([])`, `single([])`, `false(0)`, `[[] []]`, `[] + []`, `zeros(0)`, a
  variable holding `[]`, a function answering `[]` and a `deal`'s `[]` are writes, refused as the count
  (`singleSubscriptNumelMismatch`) or the size (`subsassigndimmismatch`, naming `0-by-0` for `''`), or
  a conversion. Here every empty double deleted. `''` deletes from a number, a logical, a char, a cell,
  a struct, a sparse matrix and an object array, and is the value it converts to in a string array, a
  datetime, a duration (`NaN`), a calendarDuration (`InvalidAssignment`), a categorical (undefined) and a
  table (`RowDimensionMismatch`). A position past the end is `subsdeldimmismatch` ("Matrix index is out
  of range for deletion.", a logical mask's `true` past the end included); a sparse vector's own words
  are `index_to_remove_exceeds_matrix_dimensions`, a table's `RowIndexOutOfRange`. `T.v(2) = []` that
  would change a table's height is `EmptyAssignmentToVariableRows`; `T.x = []` of a name the table does
  not have is `UnrecognizedVarNameDeleting` while `T.x = zeros(0)` is the height refusal. `subsasgn` and
  `setfield` see only the value, and a 0-by-0 double or char deletes there.
- **`x(:) = v` with no `x`** and a datetime, duration, calendarDuration or categorical `v` is that
  class's 0-by-0 for a scalar or empty `v`, the count refusal for more; here it was a double.
- **A time against an integer or a single** is refused by the time class first:
  `calmonths(3) + int8(0)` is `MATLAB:calendarDuration:AdditionNotDefined`, `seconds(3) / int8(2)`
  `MATLAB:duration:MatrixDivisionNotDefined`, `datetime(2020, 1, 1) + single(1)`
  `MATLAB:datetime:AdditionNotDefined`, a power `MATLAB:math:mustBeNumericCharOrLogical`; here the
  integer class's refusal answered. R2025b refuses a logical partner too wherever it is not added to a
  datetime (or a datetime subtracted from it), a divisor's dividend for a duration or a power, and a char
  in every arithmetic but the sums and comparisons that parse it.
- **Huge and tiny years.** R2025b writes a moment `2^52` ms or more from 1970 as its year and era alone,
  whatever the format: `262143 CE`, `1000000 BCE`, the year as `%.4e` from `1e10` (`1.0000e+10 CE`);
  the switch falls inside the year 144683 and inside -140744. `year(datetime(1e10, 1, 1))` is `1e10`;
  `datetime(1e298, 1, 1)` overflows to `Inf`. Months past twelve fold into years
  (`datetime(2020, 120001, 1)` is `01-Jan-12020`). Here the year was clamped to four million, a walk of
  four-hundred-year cycles counted in an `int`, and `datetime(1e7, 1, 1) + calyears(5)` read no year at all.
- **A table's dot name.** `t.(f)` of a name the table does not have, of any length, is
  `MATLAB:table:UnrecognizedVarName` ("Unrecognized table variable name 'f'."); `t.Variables` on a table
  whose variables dimension has another name is `MATLAB:table:VariablesDimNameNondefault` pointing at it.
  Here it was JGS's sentence listing the variables. `t.Row` and `t.Properties.RowNames` of a table without
  row names are a 0-by-0 cell (here 1-by-0).

## Decision

### Deletion by text (`Interpreter.Deletions.cs`)

`EvaluateAssign` is now a wrapper over the old body (`EvaluateAssignCore`): in the MATLAB dialect, for a
plain `=` into anything but a bare name, it sets `_deletionSyntax` to whether the right side is a deletion
literal (`IsDeletionLiteral`, which now also takes `[x]` of one literal) and restores it after. A rebuilt
write (a `PreEvaluated` right side) keeps the statement's answer; a multiple assignment's targets
(`AssignOneOfMany`, `_multipleAssignment`) never delete. `''` is rewritten to the empty `ArrayLiteral`
the roads already delete with when `CharDeletesFrom` finds a built-in container (peeked with
`PeekWriteContainer`), and is otherwise the value. `DeletionSyntaxAllows` (anything but a MATLAB write
whose text does not delete) gates every deletion road: `IsDeletion`, the char row, the cell, the struct,
the categorical, the object array, the sparse matrix and the table's variable. Outside such a write (a
JGS session, `subsasgn`, `setfield`) the value decides as before; `subsasgn` writes a 0-by-0 double or
char back as the literal (`SubsasgnDeletionLiteral`). The refusals R2025b gives a write that does not
delete sit where each road counts: `EmptyIntoShapeless`, `RefuseEmptyIntoShapelessGrid`,
`EmptyCharAsEmpty`, the char row's `0-by-0`, a cell's empty of the written shape, a datetime's
`InvalidNumericAssignment`, a categorical's `InvalidRHS`, a calendarDuration's two, a sparse matrix's
`index_assign_element_count_mismatch`, a table's `RowDimensionMismatch`. `RefuseDeletionPastEnd` refuses a
mask past the end and runs on the char row, the cell, the struct array; every past-end refusal reads the
container first, so `x(end) = []` is unchanged. `IsEmptyPlain` is the one empty test safe on a char or a
scalar.

### x(:) = v into nothing (`ColonOfObjectOnNothing`)

`WriteIntoNothing` declares the class's 0-by-0 (a calendarDuration keeps its format) for a time or
categorical `v` with at most one element, and refuses more.

### Time operands (`JgsBuiltins.TimeOperands.cs`)

`ApplyBinary` asks `TimeOperandRefusal` before any char-code conversion when a side is a time, in the
MATLAB dialect: the calendarDuration, duration and datetime tables of R2025b's identifiers and messages for
an integer, a single, a char, and the logicals R2025b refuses. An integer array's `^` is left to the
integer refusal R2025b gives first. Every pair R2025b computes falls through unchanged; a logical added
to a duration stays this dialect's refusal (ADR 0064).

### Years (`JgsTime.cs`, `JgsBuiltins.TimeParts.cs`, `JgsBuiltins.CalendarDuration.cs`)

`CyclesOutOfRange` and `MovedHome` find a moment's four-hundred-year cycles by an exact remainder in one
step, and `WallClock(…, out double cycles)`, `WithinNetRange` and `FormatDatetime` use them; the cycles
are a `double`, so `YearOf` and the year readers (`FieldReader`, `Parts` and their `double` signatures)
answer any year. `FromAnyComponents` builds a MATLAB-dialect moment of a year outside 1–9999 or a month
outside 1–13 the same way, months folded into years, with no clamp (JGS keeps its four-million clamp).
`FormatDatetime` writes `{year} CE`/`{|year|} BCE` at `YearOnlyMs` (`2^52`) from `PosixEpochMs`, the year
through `YearNumber` (a moment a double rounded to a year's last instant is read as the next year's
first). `DatetimeTag` ignores such a moment when it decides whether an array shows a time of day.
`CalendarShift` moves a date of a far year home before adding months and days, which it takes in whole
cycles.

### Table names (`UnknownTableDot`, `SetTableMember`)

`TableColumnValue`'s refusal is `UnknownTableDot`: R2025b's two sentences in the MATLAB dialect, the old
list in JGS. `SetTableMember` deletes a variable only on the literal and refuses the literal on a missing
name; `RowNameCell` is a 0-by-0 cell in the MATLAB dialect when there are no row names.

## Consequences

- New parity fixture `oi366_values_time_leftovers` (3,137 rows from R2025b 25.2, every row agreeing,
  packed and boxed) and test class `MatlabOi366ValuesTimeTests`.
- A MATLAB script that wrote an empty value into a position (`x(k) = e` with `e = []`, `zeros(0, 0)`,
  `int8([])`, a function's `[]`, `[a(2), b] = deal([], 1)`) now stops with R2025b's refusal instead of
  deleting; `''` written into a string array, a time, a categorical or a table converts instead of
  deleting. `subsasgn` and a JGS session delete by value as before.
- A time against an integer or a single, and the logical and char pairs R2025b refuses, stop with the
  time class's identifier; `datetime(2020, 1, 1) \ true` no longer answers a number.
- A datetime of any year is built, read and shown; a year past `2^31` no longer wraps.

## Divergences

None opened. The rows below are left out of the fixture, not recorded (see Still open).

## Still open

- **`[;]` and `[,]`** are parse errors here; R2025b reads both as `[]` (a parser change, outside this
  lane's small-edit rule).
- **R2025b's own empties' sizes**: `strings(0)` into a char row by two subscripts names `0-by-0-by-0`;
  `char(zeros(1, 0))` into a string array or a duration is the empty text there and the count refusal
  here; `seconds([])` into a char row and `false(0)` by two subscripts are refused in other words;
  `subsasgn(x, s, seconds([]))` is R2025b's `structRefFromNonStruct`.
- **A duration against a logical in a sum or a comparison** (R2025b reads the logical as days) and a
  logical dividend of a duration (`true \ seconds(3)` is `3 sec` there, a double here): ADR 0064's
  refusal of a plain number stands, so the pair is not changed here.
- **A datetime against text**: the sums and comparisons parse the text in R2025b
  (`AutoConvertString`, `AutoConvertStringAdd`); here text is never a datetime operand.
- **Months, days and times of a year past about `1e9`**: R2025b keeps a datetime in two doubles, so its
  minute of `datetime(1e10, 6, 15, 12, 30, 45)` is exact where one double here is a minute off; the
  year and the display agree.
- **`t.Row = []`** on a table with row names removes them in R2025b and is the height refusal here.
- **A heterogeneous `findobj(mc, …)`** and a class's hidden members: as ADR 0392 left them.
