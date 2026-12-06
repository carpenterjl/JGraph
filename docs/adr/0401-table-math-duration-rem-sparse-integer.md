# ADR 0401 — A table's math is R2025b's tabular math, rem and mod of a duration read a sparse number full and text element by element, and a sparse matrix beside an integer is refused under max, min, rem and mod

## Status

Accepted, 2026-12-06. Open item 364 but its int64/uint64 precision (item 261) and `psi` (chips
wave 10, lane 10C).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`), with
probes `probe_ops` (the operators over tables, timetables and arrays of every class and shape),
`probe_fun` (the elementwise, cumulative and reducing functions, units, dimensions and options),
`probe_sp` and `probe_sp2` (rem and mod of a duration beside sparse numbers and text, max and min of
a sparse matrix beside single and integer operands, the other sparse-integer verbs) and `probe_q3`
(a table as a condition, the operator identifiers), one line per case in both engines and diffed,
and R2025b's own `tabular` sources (`binaryFunHelper`, `unaryFunHelper`, `reductionFunHelper`,
`minMaxValidationHelper`, `diff.m` and the units helpers) read for the rules the probes could not
enumerate.

- **The operators.** `t + 1`, `1 - t`, `t .* m`, `t ./ t2`, `t .^ 2`, the relations, `&`, `|`, `xor`
  and `~t` answer a table: each variable combined with the other operand's matching part. Two tables
  must hold the same variable names, in any order (`DifferentVars`); the answer has the left
  operand's order. Row names or row times are matched in sorted order (the left operand's order
  kept, `DifferentRowLabels` when they differ, `MixedRowLabels` for row names beside row times); a
  one-row table without labels expands against the other's height (`ImplicitExpansionRowLabels` when
  that row has labels), any other height is `WrongHeight`. A table and an array: the array must be
  numeric or logical (`InvalidObjectArray`, naming the table's class first and the array's second,
  for char, string, cell, categorical, duration, struct and function handles), two-dimensional
  (`NDArray`), of height one or the table's (`ArrayWrongHeight`) and width one or the table's
  variable count (`ArrayWrongWidth`); its columns go to the variables in turn. A variable the
  operation refuses is `VarFunFailed` ("Applying the function 'plus' to the variable 'x' generated
  an error.") with the variable's own error as its cause (`t + int8(2)`'s
  `mixedClasses`, a categorical variable's `mustBeNumericCharOrLogical`). Dimension names come from
  whichever operand set them; `te + te` and `te + 1` of a 0-by-0 table are 0-by-0, a 0-by-2 table
  stays 0-by-2 and a 3-by-0 table 3-by-0. A sparse operand answers as each variable's operation
  does (`t + sparse(2)` full, `sparse(2) .* t` sparse).
- **What a table refuses.** `-t`, `+t`, `t * 1`, `1 * t`, `t / 1`, `1 \ t`, `sign`, `isnan`, `real`
  and the function forms `uminus`, `uplus`, `mtimes`, `mrdivide`, `mldivide` are
  `MATLAB:math:mustBeNumericCharOrLogical`; `t ^ 2` and `2 ^ t` are
  `MATLAB:table:InvalidNumericConversion` ("Undefined function 'double' for input arguments of type
  'table'. To convert to numeric, use the TABLE2ARRAY function, ..."); `t'` and `t.'` are
  `MATLAB:table:UndefinedTransposeFunction` ("Use the ROWS2VARS function instead."). The identifiers
  say `table` for a timetable too; the message names the class. `if t`, `while t`, `t && x` and
  `t || x` are `MATLAB:invalidConversion` ("Conversion to logical from table is not possible.").
- **Which class answers.** A duration, datetime, calendarDuration or categorical on the left of a
  table is the dispatching class: its own method answers (`seconds(1) + t` is
  `duration:AdditionNotDefined`, `rem(seconds(1), t)` `duration:InvalidComparison`,
  `categorical == t` `categorical:InvalidComparisonTypes`), or the builtin when the class has none
  (`atan2(seconds(1), t)` is `mustBeFloat`). On the right, and for char, string, cell, struct and
  function handles on either side, the table's math answers (`InvalidObjectArray`).
- **Units.** `plus`, `minus`, `max` and `min` keep units that match, warn
  `MATLAB:table:math:AssumeSameUnits` when one side has none and refuse units that differ
  (`IncompatibleUnits`); `times` and the divisions keep the side with units and warn
  `AssumeUnitless` when one side is plain, dropping the units of a plain number divided by a table;
  `power` refuses units on the exponent and drops them; relations require matching units and answer
  none; logical operations answer none. The elementwise functions drop units but `abs`, `ceil`,
  `fix`, `floor` and `round` (and the cumulative functions but `cumprod`).
- **The functions.** The two-operand functions (`atan2`, `atan2d`, `rem`, `mod`, `nthroot`,
  `realpow`, `pow2` with two arguments) follow the operators' rules; a third argument is
  `MATLAB:TooManyInputs`. The one-operand functions apply to each variable; an extra argument reaches
  the variable's function (`sin(t, 2)` is `VarFunFailed` with `maxrhs`), `round(t, n)` takes `n` but
  a table as an option is `TabularOption`. The cumulative functions take a dimension, `'reverse'` and
  NaN flags; along dimension 2 the variables are joined horizontally (`MultiColumnVarAmbiguous` for
  a multicolumn variable, `RowOperationUnitsMismatch` for units that differ, int8 beside single
  joins as int8), and a timetable's row times must be sorted (`UnsortedRowtimes`). `sum`, `mean`,
  `median`, `mode`, `prod`, `std`, `var`, `max` and `min` reduce each variable (a timetable answers a
  table, row labels removed), along dimension 2 to one variable named for the function (labels kept,
  a timetable stays one) or over `'all'`/`[1 2]` to a 1-by-1 table named for the function; a
  dimension past 2 is the identity; their extra outputs (mode's frequency, max's index) are tables
  of the same shape; `max(t, [], 'all')` with two outputs is `MinMaxAllLinearIndices` and
  `'linear'` `MinMaxLinearIndices`; `max(t, 2)` with two outputs is `maxlhs`. `diff` takes an order
  and dimension 1 or 2 (`DiffND` past 2, "Invalid argument at position 3."), keeps row labels from
  the second row, and needs sorted row times. A table variable that is itself a table answers by
  the same rules (`abs` and `sum` of a nested table recurse; `sum(t, 2)` with one is
  `TabularVarAmbiguous`).
- **rem and mod of a duration beside a sparse number.** R2025b reads the sparse number full, as
  days: `rem(hours(5), sparse(2))` is 5 hours, a full duration; `rem(sparse(2), hours(5))` 3 hours;
  `rem(hours(5), sparse(0))` NaN and `mod` 5 hours; a complex sparse number is
  `MATLAB:datetime:ComplexNumeric`; an empty one a 0-by-0 duration. Here the duration road refused
  the sparse operand.
- **rem and mod of a duration beside text.** A char row (the 0-by-0 char too), a string array of any
  size or a cell of char rows is read element by element as a duration; a missing string is NaN.
  The formats are tried hh:mm:ss first, dd:hh:mm:ss first when the first element with a colon has
  three, and the first format under which any element reads answers, every other element NaN;
  elements that are all NaN, Inf or empty answer as such; otherwise the first other element is
  `AutoConvertString`. A char matrix, any other char empty, a cell holding a string or a number is
  `MATLAB:duration:InvalidComparison`; sizes that do not expand are `sizeDimensionsMustMatch`. Here
  only a scalar text was read.
- **A sparse matrix beside single or an integer.** `max(sparse([1 2]), single(1i))` and every max/min
  of a sparse matrix beside a single scalar, vector, matrix, NaN, -0, complex or empty operand
  already answered R2025b's sparse single (ADR 0394's leftovers); a sparse matrix beside an integer
  under `max`, `min`, `rem` and `mod` is `MATLAB:sparseInteger` ("Sparse integer array arithmetic
  operations are not supported."), which here answered a number.

## Decision

### Table operators (`Interpreter.cs`, `JgsBuiltins.TableMath.cs`)

In MATLAB code, `ApplyBinary` hands a table operand on either side to `TableOperator`, which maps
the operator to its function name and units helper and calls `TableBinary` with
`ApplyBinary` itself as each variable's operation; `^`, `*`, `/` and `\` are refused there.
`ApplyUnary` answers `~t` through `TableUnary("not", ...)` and refuses `-t` and `+t`;
`ApplyTranspose` refuses a table. Each is a separate early `if` at the top of the method, read only
when the dialect is MATLAB and an operand is a table; JGS code keeps its answers.
`RefuseLogicalConversion` (the MATLAB-only refusal behind `if`, `while`, `&&` and `||`) names table
and timetable. `TableMathYields` is the dispatch rule above: a duration, datetime,
calendarDuration, categorical or object on the left of a table leaves the operator (and the
two-operand functions, `pow2` and two-operand `max`/`min`) to the road it had before.

`TableBinary` is `binaryFunHelper`: `TableBinaryBoth` matches variables (`TmReordered`) and row
labels (`TmRowOrder`, a stable sort match), and expands a one-row table; beside an array
`TmSplitColumns` stripes the columns. `TmUnitsHelper` is the units rule per helper
(`TableMathUnits`), `TmFailedWithCause` the `VarFunFailed` error with its cause, `TmRebuilt` the
answer table with the template's metadata. `TableUnary` is `unaryFunHelper` (dimension 2 by
horizontal concatenation through the interpreter's own bracket rules), `TableReduction`
`reductionFunHelper` (`TmVarReduction`, `TmEmptyReduction`, `TmUniqueName`, `TmWithUnits`),
`TableMaxMin` `minMaxValidationHelper`, `TableDiff` `diff.m`.

### Table functions (`RegisterTableMath`, `JgsBuiltins.Eval.cs`)

`RegisterTableMath` re-registers each math verb as a wrapper that answers only in MATLAB code with
a table or timetable argument and otherwise calls the verb it wraps: the two-operand names, `pow2`,
the one-operand names (with and without units), `log2`, the cumulative and reducing names, `max`,
`min` and `diff`, and the refused names. It is registered last in `JgsBuiltins.Eval.cs`, after
`RegisterR2025bRefusals`, so it is the outermost wrapper of each name. Each variable goes to the
wrapped verb; a variable that is itself a table goes to the verb as the session has it, so nested
tables recurse. No new name is registered.

### Table variables (`JgsValueColumn.cs`)

In MATLAB code a complex array is held as a `JgsValueColumn` (`Needs`), so `table([1+2i; 3; 4])`
builds (it was refused; JGS code still refuses it), and a sparse matrix's height is read
(`RowsOf`), so a table answer with sparse variables builds.

### rem and mod of a duration (`JgsBuiltins.MixedClassLeftovers355.cs`, `JgsBuiltins.SparseClasses.cs`)

`McDurationOperand` reads text through `McDurationText` (the element-by-element reading above,
`McLiteralNonFinite` for NaN, Inf and empty text, `McDurationNotComparable` for the refusal), refuses
a complex sparse number as `ComplexNumeric` and reads any other sparse number full. In
`WrapSparseFunctions`' restored-verb wrapper a separate early block, MATLAB code only, sends
`rem`/`mod` with a duration operand on to the duration road and refuses a sparse operand beside an
integer under `max`, `min`, `rem` and `mod` as `MATLAB:sparseInteger`.

## Consequences

- New parity fixture `oi364_table_math` (635 rows) with helpers `p10c_tab` (a table's class, size,
  row labels, dimension names, units and variables on one line; a refusal's identifier, message and
  first cause) and `p10c_cond` (a table as a condition), every row agreeing in the packed and boxed
  lanes; no divergence, no boxed overlay. Transcendental answers are written to 15 places (`acos` of
  a negative number to 14): the kernels' last bits differ from R2025b's and are not this item's.
- New test class `TableMath10cTests` (both storage lanes, a table with no variables, the error's
  cause, units, the JGS dialect keeping its refusal, rem/mod of a duration, sparse beside integer).
- Every math verb listed above now has a MATLAB-dialect wrapper outermost; a call without a table
  argument pays one `Any` over its arguments.
- A table operand under an operator in MATLAB code is answered rather than refused; a script that
  caught the old refusal sees R2025b's answer.

## Divergences

None opened or closed.

## Still open

- **Gaps under a table's variables, not of the table math.** `seconds(1) + 1` (a duration plus a
  number counts days in R2025b) is refused here, so `table(seconds(...)) + 1` is `VarFunFailed`;
  `sin` of a categorical or duration answers numbers rather than `mustBeFloat`; JGraph's own
  messages for `{...} + 1` and `abs` of a cell differ from R2025b's (the fixture leaves those causes
  out); `log2`, `std` and `var` have no two-output form; `sinpi` and `cospi` are not JGraph
  functions; `sum` does not take an empty dimension vector. Each answers through the table as the
  variable's verb answers alone.
- **A duration, datetime or calendarDuration on the left of a table** keeps the road it had, in
  JGraph's words: R2025b's `AdditionNotDefined`, `SubtractionNotDefined`,
  `MultiplicationNotDefined`, `DivisionNotDefined`, `DurationDivisionNotDefined` and
  `InvalidComparison` of those classes against a table (operators, `max`, `min`), the builtin
  refusals `atan2`, `atan2d`, `pow2`, `nthroot`, `realpow` give a duration, `min(categorical, t)`'s
  `InvalidComparisonTypes` and `round(duration, t)`'s `InvalidUnit` are not matched (10B's time
  types); `xor(duration, t)` answers a table where R2025b refuses. The fixture keeps the rows that
  agree.
- **`t.Properties.VariableUnits` of a table whose units are all empty** reads `{}` here and
  `{'', ''}` in R2025b; the fixture avoids reading it.
- **The other sparse-beside-integer verbs** (`nthroot`, `realpow`, `power`, `plus`, `times` are
  `sparseInteger`; `nthroot(int8, sparse)` `mixedClasses`; `atan2`/`hypot` `mustBeFloat`; `kron`
  `MATLAB:sparse:invalidMatrix`; `bitand` `MATLAB:Bitand:sparseArgs`; `idivide`
  `idivide:mixedClasses`) were measured but not checked or changed here.
- **int64/uint64 precision** (item 261) and **`psi`** (needs the user's OK to fetch its reference).
