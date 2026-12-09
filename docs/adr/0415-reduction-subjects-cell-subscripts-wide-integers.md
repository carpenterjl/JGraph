# ADR 0415 — A reduction's string, char or integer subject, accumarray's cell of subscripts, and a 64-bit class's end in printf, num2str and string

## Status

Accepted, 2026-12-08. Open item 387, ADR 0407's leftovers that need no decision (chips wave 12, lane
12E). R2025b's dense double sum lane order, the threading of single sum, prod and var, single
`mtimes`, the matrix 2-norm and complex `abs` are left alone (below).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`), with
probes `p1` to `p3` in lane 12E's scratch and the parity fixture `oi387_reduction_leftovers`. The
probes also read `var.m`, `median.m`, `mean.m`, `num2str.m` and `int2str.m` from the R2025b install.

- **A string subject.** `prod("abc")` was refused as `MATLAB:prod:charInput` here, but R2025b
  refuses it as `MATLAB:prod:wrongInput`. A builtin that does not keep string arguments gets a
  string scalar demoted to the char row it holds (`DemoteStringScalars`), so every reduction read
  `"abc"` as `'abc'`. R2025b refuses a string array, cell or struct under each verb's own
  identifier:
  - `sum`, `prod`, `any`, `all`: `wrongInput`.
  - `mean`, `var`, `std`: `MATLAB:sum:wrongInput`, because they call `sum`.
  - `median`, `mode`: `wrongInput`, "must be numeric".
  - the four running reductions: `wrongInput`, "First input argument".
  - `max`, `min`, `bounds`: `wrongInput`, "First input array is an invalid data type".
  - `diff`, `nnz`: `MATLAB:math:mustBeNumericCharOrLogical`.
  - Where the M-file sorts first, the refusal is the sort's: `median({1})` is
    `MATLAB:sort:InputType`, and `mode(struct)` is `MATLAB:UndefinedFunction` for `sort` on a
    `struct`.
  - `nnz("abc", 1)` counts its arguments first (`MATLAB:maxrhs`).
  - A string *option* is unchanged: `sum(x, "all")` and `mean(x, "omitnan")` work as before.
- **A char subject** is its codes: `sum('abc')` is 294, `var('abc')` is 1, `max('abc')` is 99,
  `nnz('hi')` is 2. This build refused several of these in JGS words. Some calls R2025b refuses:
  - `cumsum`, `cumprod`, `cummax` and `cummin` of char, empty included (`wrongInput`).
  - A `'native'` sum or mean of char (`MATLAB:sum:nativeAccumOnChar`).
  - `prod` of char with `'native'`, even of one character (`MATLAB:prod:charInput`).
  - `median`, `mode` or `var` of an empty char (`MATLAB:NaN:invalidInputClass`). `var` refuses
    only a 0-by-0 one with no dimension.
  - `median` of char with `'Weights'` (`MATLAB:weights:InvalidData`).
- **median of char** (`median.m`) is char where each median is one element, an odd count or a
  third-dimension median of a 2-D char. A median of two elements goes through `meanof` and is double:
  - `median('abc')` is `'b'`;
  - `median('abcd')` is 98.5;
  - `median(['ab';'cd'])` is `[98 99]`.
- **var and std of integers** were not refused. `var.m` refuses an integer subject before anything
  else (`MATLAB:var:integerClass`), empty included. It also refuses weights that are logical or
  integer unless they are empty or a scalar 0 or 1. A scalar weight other than 0 or 1 is refused
  unless the reduced length is 1 (`var('abc', 2)`, `MATLAB:var:invalidWgts`). A text argument that is
  neither a NaN flag nor `'all'` is `unknownFlag`.
- **A cell of subscript vectors to accumarray** failed on the dense road. In R2025b:
  - An empty cell is `badIndInput`.
  - Each cell must hold a real numeric vector (not logical, not char, not a matrix), all of equal
    length; otherwise the call is `badCellIndInput`.
  - The values must be a scalar or one per subscript (`badSizeValInputCellInd`).
  - Subscripts must be positive integers (`nonPosIntIndValues`).
  - With two or more cells a size needs one element per cell (`badSzInputCellInd`); one cell reads
    as a column subscript (`badSzInputVecInd`).
  - Two or more empty vectors with no size give a 0-by-0.
  - On the sparse road a cell of three is `nonmatrixSparseOutput`, and a logical or matrix cell is
    `badCellIndInput`.
- **A 64-bit class's end in printf.** int64 and uint64 are held as doubles here (item 261), so
  `intmax('int64')` is held as 2^63 and `intmax('uint64')` as 2^64. sprintf printed those held
  values: `%d` of `intmax('int64')` read `9223372036854775808`. R2025b prints:
  - the integer conversions of the exact integer;
  - `%d` or `%i` of a uint64 above `intmax('int64')` as `%e`;
  - `%u`, `%x` or `%o` of a negative int64 as `%e`;
  - the float conversions of `double(x)`.

  `num2str` of an integer array goes through `int2str.m`, which writes `%ld` or `%lu` in a width of
  `floor(log10(max|x|)) + 3` and trims. `string` of an int64 writes its digits.

## Decision

### The reductions' subject (`RegisterReductionSubjects`, `ReadReductionSubject`)

Eighteen verbs are wrapped: sum, prod, any, all, mean, var, std, median, mode, cumsum, cumprod,
cummax, cummin, max, min, bounds, diff, nnz.

- **Where it sits.** The wrapper is registered in `JgsBuiltins.Eval.cs` after
  `RegisterR2025bRefusals` and before `RegisterTableMath`, which stays last, so a table still
  reaches each variable through the verb.
- **Strings.** The wrapper keeps string arguments, so it sees a string subject as a string. It hands
  the call on unchanged, and the verb underneath demotes a string option as before.
- **What it reads.** In MATLAB code only (`JgsRunningDialect.ThreadIsMatlab`) it refuses a string
  array, cell or struct with the verb's identifier (`ReductionSubjectRefusals`), and runs the char
  rules above. A char subject that passes becomes its codes (`CodesOfChar`). A char second operand
  of max or min stays text, for the verb's own refusals (`max('a', 'b')` is
  `MATLAB:max:wrongSecondInputText`).
- **median of char.** It is turned back into char (`CharOfCodes`) when `MedianIsOneElement` holds.
- **mean of a logical with `'native'`** is asked of the verb as `'double'` (below).
- **JGS code** keeps its own answers and sentences.

`CheckedProdArguments` (ADR 0407) now refuses a one-character char subject with `'native'` too.

### var and std (`CheckVarArguments`, `VarReducedLength`)

`integerClass` comes first. Next come the flag words: a prefix of a NaN flag or of `'all'` passes,
other text is `unknownFlag`. Then the weights: logical or integer weights are refused unless they
are empty or a scalar 0 or 1. A numeric scalar other than 0 or 1 is refused when the length along
the reduced dimension (`VarReducedLength`) is not 1.

### accumarray's cell (`AccumCellSubscripts`)

`AccumCellSubscripts` checks R2025b's rules in R2025b's order and turns the cell into a subscript
matrix, one column per cell. `MatlabAccumArray` calls it for a cell on the dense road, and gives a
0-by-0 for two or more empty vectors with no size. `SparseAccumArray` calls it for a cell of three
or more, before its `nonmatrixSparseOutput` refusal. Its own cell reader now refuses a logical cell
or one holding a matrix, as `badCellIndInput`.

### A 64-bit class's end (`JgsSprintf`, `WideIntegerWholeText`, `WideIntegerStrings`)

- **sprintf.** `FormatMatlab` notes which argument groups are int64 or uint64 and passes the class
  to `RenderNumber`. An int64 held at 2^63 or above prints as `long.MaxValue`. A uint64 held at 2^64
  or above, under `%u`, `%x`, `%X` or `%o`, prints as `ulong.MaxValue` (`RenderInteger`'s new
  `exact` magnitude). The `%e` fallbacks and the float conversions keep the held double, which is
  R2025b's `double(x)`.
- **num2str and int2str.** With no format, they write a 2-D int64 or uint64 array through
  `WideIntegerWholeText`, which follows `int2str.m`'s layout with exact end values.
- **string.** `string` of one writes its digits through `WideIntegerStrings`.

Values between 2^53 and the class's end are still the held double's (item 261).

## Consequences

- New fixture `oi387_reduction_leftovers` (1025 lines, three `div=ADR0415`), and new
  `ReductionLeftoversOi387Tests`.
- Four divergence rows are closed and now exact. `m156_text`'s `cls_int64_max` and
  `cls_uint64_max` were ADR 0156's. `oi_numeric_classes_warnings`'s `int64_max_text` and
  `uint64_max_text` were ADR 0355's. Both fixtures were re-recorded; R2025b's values were the same
  and only the rule changed.
- Old tests updated:
  - `MatlabScalarArgumentTests.SomethingThatIsNotANumberIsStillRefusedByName` reads
    `sum('abc')` as 294, and a string or cell as `MATLAB:sum:wrongInput`.
  - `MatlabNonZeroCountsM143Tests.Nnz_StillRefusesWhatIsNotANumber` reads `nnz('hi')` as 2, and a
    cell in R2025b's words.
- MATLAB code that summed, averaged or took the extremes of char text now gets numbers where it got
  a refusal. Code that took `cumsum` of char, or `var` of an integer array, is now refused.

## Divergences

- **mean of a logical array asked for `'native'`** is the true mean here: 2/3 for
  `[true false true]`. R2025b answers 1/3, because its `'native'` sum of a logical saturates at
  `true` before dividing (`mean_lg_n`). Correctness outranks parity.
- **num2str of an int64 or uint64 at its class's end with a format** (`num2str(intmax('int64'),
  '%d,')`) prints `9.223372e+18,` here, where R2025b prints the exact digits (`nf_1`, `nf_9`).
  `Num2StrFormatted` lays its rows out as doubles, so the class is gone before the format runs.

## Still open

- **A uint64 between 2^63 and 2^64 under `%d`**, and every value between 2^53 and a class's end,
  is the held double's until item 261 stores 64-bit integers exactly. `disp` and the command
  window's display of `intmax('int64')` are a value-display path and were not touched.
- **var with single weights** (`var(1:3, single([1 2 4]))`) gives a single answer, whose
  arithmetic belongs to var and not to this item, so the fixture leaves that row out.
- **Left by the brief:**
  - R2025b's dense double sum lane order (the user's decision);
  - the threading of single sum, prod and var past about 88,500 elements;
  - single `mtimes` and the matrix 2-norm (providers);
  - complex `abs` ulps.
