# ADR 0418 — Text beside a time in isequal, max and min, R2025b's datetime guesses, refusals beside a table, the real verbs' argument checks, and a non-empty value converted where it is written

## Status

Accepted, 2026-12-08. Open item 381 (chips wave 12, lane 12D): the rows ADR 0408 measured and left out of
`oi374`, and ADR 0410's non-empty conversions. The heterogeneous `findobj` over metadata, R2025b's `weekday` of
the years -1e9 and beyond, a duration beside a logical or plain number (ADR 0064) and `psi`'s residue stay out
(see Still open).

## Context

Probes `p12d1` to `p12d9` (about 450 rows, R2025b 25.2, `-noFigureWindows -batch`) ran each row in a function's
`eval` in both engines and were diffed; JGraph's side ran in the MATLAB dialect. Where a rule needed its order,
R2025b's sources were read: `@datetime/private/guessFormat.m`, `matlab.internal.datetime.getFormatsForGuessing`,
`@datetime/isequal.m` with `isequalUtil.m`, `@datetime/private/compareUtil.m`, `@duration/compareUtil.m`,
`realsqrt.m`, `reallog.m` and `nextpow2.m`.

- **isequal, isequaln, max and min with text.** `isequalUtil` reads text beside the first datetime with
  `autoConvertStrings`; text read as a duration, a char matrix or a cell that is not a cellstr is `false`, and text
  read as nothing is `false` with the `MATLAB:datetime:AutoConvertStrings` warning. A duration's `isequal` reads
  text as its comparison does. `max` and `min` read text as `<` does, and expand a scalar time against an array.
  Here `isequal` compared a datetime with its text as unequal values, `max(d, {'a', 'b'})` was "both vectors must
  have the same length", and a datetime pair with a dimension was the numeric `caseNotSupported`.
- **R2025b's guesses.** With no input format, `guessFormat` reads the first non-blank, non-NaT text with the
  unambiguous en_US formats first (`uuuu-MM-dd` with seven time parts and the two `'T'` forms; `dd-MMM-uuuu`,
  `uuuu-MMM-dd`, the `MMMM` forms, `MMM-uuuu`, `QQQ-uuuu`, `MMM/dd/uuuu` and its relatives, `dd.MM.uuuu`,
  `MMM d, uuuu`), then the pair `MM/dd/uuuu`, `dd/MM/uuuu` with the same time parts (warning
  `MATLAB:datetime:AmbiguousDateString` when every day is twelve or less, or both read the texts equally well),
  then the spreadsheet and default formats. Fields are read as ICU's strict parser reads them: a number takes the
  digits there (`'1/2/20'` is the year 20), a month name takes the full or short English name, every field is in
  range. A datetime whose display format reads the text (`'MM/dd/yyyy'` beside `'1/1/2020'`) uses it first. Here
  `JgsTime.TryParse` tried a short .NET list: `'1/2/2020'` and `'Jan 1, 2019'` were `AutoConvertString`.
- **Size mismatches.** A sum, difference or comparison of two times whose sizes do not expand is
  `MATLAB:dimagree` "Matrix dimensions must agree." when a datetime is among them, `MATLAB:sizeDimensionsMustMatch`
  for two durations; `max` and `min` are `sizeDimensionsMustMatch` for either.
- **Beside a table.** `bitand`, `bitor` and `bitxor` with a table, a time, a categorical or a calendar duration
  among the operands are their `operandsNotNumeric` ("Operands to BIT Ops must be numeric."); `bitcmp(t)` is
  `MATLAB:bitcmp:firstArgNotInt`. `kron` names the first tabular operand's class (`timetable`). A bracket with a
  table and a time, categorical or calendar duration is the leftmost such class's concatenation refusal
  (`MATLAB:duration:cat:InvalidConcatenation`, `MATLAB:datetime:cat:InvalidConcatenation`,
  `MATLAB:categorical:cat:TypeMismatch`, `MATLAB:calendarDuration:cat:InvalidConcatenation`); a table first is
  `MATLAB:table:horzcat:InvalidInput` or `vertcat:InvalidInput`. `max(x, [], t)` of a number or a duration is the
  table's `TabularOption` at position 2; of a datetime `MATLAB:datetime:UnknownNaNFlagAllLinearFlag`;
  `max(du, [], 'txt')` is `MATLAB:duration:MinMaxUnknownOption`. `mean`, `median` and `mode` of a datetime with a
  table (and, for `mean`, a cell, struct, duration or number that is not a dimension) are
  `MATLAB:datetime:InvalidVecDim`; `mean(dt, 'all', t)` is `UnknownMeanOption`, `mean(dt, 'x')`
  `UnknownMeanOptionAllFlag`.
- **realsqrt, reallog, nextpow2.** Their arguments blocks: `realsqrt` and `reallog` check `mustBeReal` (a string,
  cell, struct, datetime or categorical) and then `mustBeFloat` (char, logical, integer, duration, calendar
  duration); `nextpow2` checks `mustBeNumericCharOrLogical` (a string, cell, struct, datetime, categorical or
  calendar duration) and reads a duration as `mustBeFloat`, a char or logical as its codes, a complex number by its
  magnitude. Here a string scalar reached them as a char, and `nextpow2("a")` answered 7.
- **Values written into text.** R2025b converts a non-empty right side with `char` (into a char array) or `string`
  (into a string array) before the write: `x(1, 2) = "zz"` is the size refusal against `1-by-2`,
  `x(1, 2) = ["a" "b"]` against `1-by-1-by-2`, `x(2:6) = seconds(1)` writes `'1 sec'`, `x(1, 2) = categorical({'q'})`
  writes `'q'`, `x(2:4) = calmonths(1)` writes `'1mo'`; `s(2) = hours(1)` stores `"1 hr"`, `s(2) = datetime(...)`
  its display text. A conversion that cannot happen is `MATLAB:UnableToConvert` with R2025b's cause
  (`MATLAB:invalidConversion`, or a missing string's `CannotConvertMissingElementToChar`). A brace write of a
  non-text into a string array is `MATLAB:string:UnsupportedCurlyAsgnValue`.

## Decision

### Guesses (`JgsTimeGuess.cs`, `JgsBuiltins.TimeText.cs`)

`JgsTimeGuess.TryGuess` is `guessFormat`'s order over the measured en_US list; `JgsTimeGuess.TryParse` reads one
format field by field (`u`, `y`, `M`, `MMM`, `MMMM`, `d`, `H`, `h`, `m`, `s`, `S`, `a`, `Q`, quoted and plain
literals). `DatetimeTextOperand` asks it after the template's display format and before refusing
(`GuessedDatetimeTexts381` gives the warning); `DatetimeTexts` reads a display format with it when
`JgsTimeGuess.Supports` the format. The constructor `datetime(text)` is unchanged (see Still open).

### The verbs (`JgsBuiltins.TimeText381.cs`)

`WrapTimeTextVerbs381` wraps `isequal`, `isequaln`, `max`, `min`, `mean`, `median`, `mode`, `bitand`, `bitor`,
`bitxor`, `bitcmp`, `realsqrt`, `reallog` and `nextpow2`, MATLAB code only. It is registered last in
`RegisterEvalBuiltins`, after `RegisterTableMath`, so it is asked before every earlier wrapper of those names. It
keeps string arguments (the verb under it still gets its char). Each hook answers, rewrites the arguments (text read
as times, a scalar expanded with `repmat`, a char or complex argument of `nextpow2` read by `double` or `abs`) or
refuses; otherwise the call passes through. `TimeSizeMismatch381` is asked by `TimeTextOperands` after the text is
read.

### Tables (`Interpreter.TableConcat.cs`, `JgsBuiltins.TableMath.cs`, `JgsBuiltins.MixedClassLeftovers.cs`)

`ConcatenateTables` asks `RefuseTimeBesideTable381` first in MATLAB code (per row, then across rows) and names the
horzcat or vertcat refusal. `TableMaxMin` refuses a table among a number's or a duration's options with
`TmRefuseTabularOptions`. `kron` names `ClassOf` of the first tabular operand.

### Written conversions (`Interpreter.TextWrites.cs`, `Interpreter.TextConversions381.cs`, `Interpreter.IndexLeftovers.cs`)

`ReconcileWrittenValue` converts a non-empty time, categorical or calendar duration with `string` for a string
target and, for a char matrix target, writes `CharWritten381` of it (a string array by `CharOfStrings381`, `char`'s
N-D block of it, the rest by `char`). `AssignIntoCharRow` does the same and refuses a two-subscript write whose
converted value is not one character with the size refusal. `NotConvertible` attaches `ConversionCause381`'s cause
in MATLAB code. `RefuseStructIntoData` lets a calendar duration into a char. The brace write into a string array
names `UnsupportedCurlyAsgnValue`.

## Consequences

- New parity fixture `oi381_values_time_table` (402 rows from R2025b 25.2, packed and boxed) and test class
  `ValuesTimeTable381Tests`.
- MATLAB code comparing a datetime with month-first or month-name text (`d < '1/2/2020'`, `d == 'Jan 1, 2019'`)
  now reads it, with R2025b's warning where R2025b warns; `isequal(d, text)` reads its text.
- `bitand(table, 1)` refuses instead of running per variable, as R2025b does.
- A string scalar given to `realsqrt`, `reallog` or `nextpow2` is no longer read as a char.

## Divergences

None opened or closed.

## Still open

- **The constructor's guesses.** `datetime('1/2/2020')`, `datetime('Jan 1, 2019')` and the rest of probe `p12d2`'s
  `g` rows still go through `JgsTime.TryParse` and refuse in JGraph's own words where R2025b reads them (and names
  `MATLAB:datetime:UnrecognizedDateStringSuggestLocale` when it cannot). `JgsTimeGuess` is the reader to use; the
  constructor's display format, `AmbiguousDateString` and refusal were not measured far enough to switch it here.
- **`char` of a string row** is still 2-D here (ADR 0106's divergence): `char(["a" "b"])` is 1-by-1-by-2 in
  R2025b. A write converts with the N-D block (`CharOfStrings381`), the `char` builtin does not.
- **A heterogeneous `findobj(mc, …)`** and a class's synthesized hidden members need a mixed-class value type
  (ADR 0410's Still open).
- **R2025b's `weekday` of the years -1e9 and beyond** (ADR 0408's Still open).
- **A duration beside a logical or a plain number** (`max(hours(1), 2)` is two days in R2025b) is ADR 0064's
  decision.
- **`psi`'s residue** needs DPSIFN.
- Left out of the fixture: `x(2) = int64(9007199254740993)` into a string (integer precision of `string`),
  `categorical(missing)` (not constructible here) and `s(2) = {{'x'}}`.
