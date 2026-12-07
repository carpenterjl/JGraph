# ADR 0408 — Text beside a datetime or duration is the time it reads as, a time or categorical on the left of a table refuses it in its own words, the floating verbs and not refuse a non-number, and sinpi and cospi answer

## Status

Accepted, 2026-12-06. Open items 373 (its time-arithmetic part; chips wave 11, lane 11C) and 374, but
the month, day and minute of a year past about `1e9` (see Still open). Lane 11B has item 373's parser,
table row names, empties and metadata.

## Context

Probes `p11c1`, `p11c2` and `p11c4` (about 4,500 rows, R2025b 25.2, `-noFigureWindows -batch`) ran each
row in a function's `eval` in both engines and diffed them. JGraph ran in the MATLAB dialect. The
readings below come from R2025b's own source (`datetime/private/autoConvertStrings.m`,
`datetime.arithUtil`, `datetime.compareUtil`, `duration/private/detectFormatFromData.m`) and from the
probes.

- **Text beside a datetime.** `plus`, `minus` and the relational operators send a char row, a string
  scalar or a cellstr to `autoConvertStrings`. That function marks the `Inf`, `NaN` and blank elements
  first. It then tries the text as a duration (`hh:mm:ss`, or `dd:hh:mm:ss` when the first element has
  three colons). The text is a duration when the first element read is the first non-blank one. When an
  `Inf` comes first instead, the answer is `CompareTimeOfDay`. Otherwise the elements read as durations
  become `NaT` and the whole text is read as a datetime: first in the datetime's display format, then in
  a guessed format, in the datetime's time zone.
  - A converted duration is always a 1-by-N row, whatever the text's shape.
  - The refusals:
    - Text that reads as nothing: `AutoConvertString` for one element, `AutoConvertStrings` for more.
      `plus` rewrites either to `AutoConvertStringAdd`.
    - A string array of more than one element: `AutoConvertStringScalar`.
    - A datetime plus text read as a datetime: `DatetimeAdditionNotDefined`.
    - A text duration minus a datetime: `SubtractionNotDefined`.
    - A comparison with text read as a duration: `CompareTimeOfDay`.
    - A char matrix, or a cell that is not a cellstr: the datetime's `AdditionNotDefined`,
      `SubtractionNotDefined` or `InvalidComparison`, naming the class.
  - Here text was never a datetime operand.
- **Text beside a duration.** A comparison reads the text by `detectFormatFromData`. That is the
  reading `McDurationText` already gives `rem` and `mod` (ADR 0401). `plus` and `minus` refuse text, a
  cell or a string array: `duration:AdditionNotDefined` and `SubtractionNotDefined` name both classes.
- **Two times compared.** When one operand is empty, the answer is an empty logical. When the sizes do
  not expand, the answer is `MATLAB:sizeDimensionsMustMatch`. Here the empty answer was a double, and
  unequal lengths gave JGraph's own sentence.
- **A datetime sum's display.** A datetime whose format was never set shows a time of day by the
  moments it holds, worked out again for every answer: `datetime(2020, 1, 1) + hours(1)` is
  `01-Jan-2020 01:00:00` with the format `dd-MMM-uuuu HH:mm:ss`, and `datetime(2020, 1, 1, 1, 0, 0) -
  hours(1)` is `01-Jan-2020` (probe `p11c6`). Here the answer kept its operand's format, so the first
  showed the date alone.
- **A time or categorical on the left of a table.** These classes dispatch first, so the table never
  sees the call. R2025b's refusals, by class:
  - **duration**: `AdditionNotDefined`, `SubtractionNotDefined`, `MultiplicationNotDefined`,
    `DivisionNotDefined`, `MatrixDivisionNotDefined`, and `DurationDivisionNotDefined` ("Cannot divide
    a table array by a duration array.").
  - **datetime**: "Cannot add a datetime array and a table array.", "Cannot subtract a table array from
    a datetime array.", and `InvalidComparison`.
  - **calendarDuration**: comparisons are `mustBeNumericCharOrLogical`. `max`, `min`, `rem` and `mod`
    are `UnsupportedMethod2Inputs`.
  - **Every time class**:
    - `mpower`: `InvalidNumericConversion`.
    - `max`, `min`, `rem` and `mod`: `InvalidComparison`. `rem` and `mod` of a datetime are
      `mustBeNumeric`.
    - `atan2`, `atan2d`, `pow2` and `hypot`: `mustBeFloat`.
    - `nthroot`: `nthroot:ComplexInput`.
    - `realpow`: `mustBeReal`.
    - `round`: `InvalidUnit`, `UseDateshiftMethod` or `round:FirstArg`.
  - **categorical**: the orderings, `max` and `min` are `InvalidComparisonTypes`. `xor` is
    `mustBeNumeric`.
  - Here these fell to the table math of ADR 0401, or to JGraph's earlier words.
- **A variable's own function.** `sin(table(categorical(…)))` is `VarFunFailed` with the cause
  `mustBeFloat`, because R2025b's floating verbs refuse a categorical, duration, datetime,
  calendarDuration, cell, plain struct or string array outright. `not` and `~` refuse the same values
  as `mustBeNumericCharOrLogical`. Here `sin` of a categorical answered its codes. The categorical
  wrapper refused `sqrt`, `exp`, `log` and `log10` in the arithmetic words, where R2025b says
  `mustBeFloat`.
- **`sinpi` and `cospi`** were not JGraph functions. In R2025b both are exact at the half-integers.
  A zero of `sinpi` carries the sign of `x`, a zero of `cospi` is `+0`, and an integer past `2^52` is a
  zero or ±1. Elsewhere R2025b's kernel is within one ulp of the correctly rounded value.

## Decision

### Text operands (`JgsBuiltins.TimeText.cs`)

`TimeTextOperands`, called from `ApplyBinary` in MATLAB code when either operand is a time, implements
`autoConvertStrings`:

- `DatetimeTextOperand` uses `TryDurationTexts`, the loop extracted from `McDurationText`, then
  `DatetimeTexts`, which goes through `JgsTime.TryParse` in the datetime's format and then with none, in
  its zone.
- A duration's comparison reads text through `McDurationText`.
- After any reading, two datetimes or two durations under a relational operator are handed on as their
  milliseconds. The ordinary comparison then answers the empty logical, and `sizeDimensionsMustMatch`
  for sizes that do not expand.

### A datetime sum's format (`JgsBuiltins.TimeMath.cs`)

`TimeBinary` wraps the former body, now `TimeBinaryCore`. In MATLAB code, a datetime answer whose tag has
the default or date-only format and no script-set format takes `JgsTime.DatetimeTag` of its own moments,
the rule a constructor already follows.

### A time on the left of a table (`JgsBuiltins.TimeTable.cs`)

`TimeLeftOfTableRefusal(fn, left, right)` holds the rows measured above. `TimeTableOperatorName` names
an operator token. Two places ask for the refusal, MATLAB code only:

- `ApplyBinary`, right after the table branch;
- `RegisterTableMath`'s wrapper, before the measured table answer.

### The floating verbs and not (`JgsBuiltins.FloatSubjects.cs`, `Interpreter.LogicalOperands.cs`, `JgsBuiltins.Categorical.cs`)

- The `MustBeFloatBuiltins` guard refuses `IsNonNumericFloatSubject` values. Those are a time, a
  categorical, a string array, a cell, a plain struct and a calendarDuration. `realsqrt`, `reallog`,
  `det`, `rcond`, `airy` and `besselj` are left out, because R2025b refuses those in other words.
- `MatlabNotOperand` refuses the same values for `~` and `not`.
- The categorical wrapper no longer lists `sqrt`, `exp`, `log` and `log10`.
- Through the table, each refusal becomes `VarFunFailed` with its cause.

### sinpi and cospi (`JgsBuiltins.SinPi.cs`)

The argument is folded exactly by its nearest half-integer to `|r| ≤ 1/4` and a quarter-turn count. A
14-term double-double series gives the correctly rounded `sin(πr)` or `cos(πr)`. A complex argument is
taken from its parts. Both functions are registered through `MathX`, with these entries:

- catalog;
- output counts;
- the float-class carry;
- sparse elementwise;
- dispatch sweep `11c`;
- `nargout-r2025b.tsv`.

## Consequences

- New parity fixture `oi374_time_table_leftovers` (4,245 rows from R2025b 25.2, every row agreeing,
  packed and boxed). It holds the 25 left-of-table rows that ADR 0401 left out of `oi364_table_math`
  and many more.
- New test class `TimeTextTable11cTests`.
- In MATLAB code:
  - `datetime + '1:00:00'` and `d < '2025-01-01'` answer, and `hours(1) + '1:00:00'` stops with
    R2025b's refusal.
  - `sin`, `exp`, `log` and the other floating verbs, and `~`, stop on a categorical, a time, a cell,
    a struct or a string array.
  - A datetime sum with the default format shows a time of day exactly when its moments have one.
  - A script that read a categorical's codes through `sin` sees the refusal.
- JGS code is unchanged.

## Divergences

None opened or closed.

## Still open

- **Months, days and times of a year past about `1e9`.** R2025b keeps a datetime in two doubles and is
  exact to about year `1e13`; one double of milliseconds here rounds to the nearest 2^k ms. Matching it
  is a storage change to double-double for every time value, so it is not attempted here.
- **R2025b's `weekday` of the years -1e9, -1e10 and -1e12** (probe `p11c1` yi17-yi19) is one more than
  the same date 2e9 years later. The 400-year cycle makes those two dates identical, and R2025b's own
  `day(d, 'dayofyear')` agrees for them. JGraph gives the cycle-consistent answer. Not in a fixture.
- **Rows left out of the fixture** (measured, not matched):
  - `isequal`, `max` and `min` of a time beside text;
  - R2025b's datetime guesses `'1/2/2020'` (with its `AmbiguousDateString` warning) and `'Jan 1, 2019'`;
  - a text size mismatch's `MATLAB:dimagree`;
  - `bitand(time, table)` (`operandsNotNumeric`) and `kron`'s timetable class name;
  - `[duration, table]`, `max(du, [], t)` and `mean(datetime, t)`;
  - `realsqrt`, `reallog` and `nextpow2` of the non-numbers (R2025b's `mustBeReal` and mixed words);
  - `gammaln` and `psi` of a string;
  - a table of durations plus a number (ADR 0064 refuses a duration plus a plain number).
