# ADR 0390 — Zero signs of a flagged factor and Smith's tie, joins of empties, mat2str of 64-bit integers, structs past the second dimension, rem and mod of a duration, and kron of a categorical

## Status

Accepted, 2026-12-01. Open items 355 and 358 but item 358's psi residue and complex integers
(chips wave 9, lane 9E). Follows ADRs 0383 and 0386.

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`), with lane
9E's probes `probe_mul`, `probe_divbits`, `probe_empty`, `probe_misc`, `probe_355`, `probe_b2`,
`tstruct` and `ttab` (about 2,000 cases, one line per case in both engines, diffed, and 10,368
products and quotients compared by every zero's sign).

- **A flagged factor's -0.** `complex(1, -0) * complex(-0, -1)` was formed from `1 + 0i`:
  `NumericBinary` and `JgsBroadcast.Map` read an element through `JgsValue.ComplexNum`, which turns
  a zero imaginary part into a real number, so the -0 a flagged array keeps in its plane (ADR 0386)
  never reached `MultiplyMatlab` or `DivideMatlab`. 64 of 5,184 products and 65 of 5,184 quotients
  over parts {0, -0, 1, -1, Inf, -Inf, NaN, 2} differed in a zero's sign, on the scalar road, the
  array road (`X .* z`, `z ./ X`, `X / z`, `.\`) and implicit expansion alike.
- **Smith's tie.** Six more quotients differed whatever the flags: `(1+1i)/(1-1i)` had a -0 real
  part, `0/(-1+1i)` was -0. .NET's `Complex.Divide` sends `|c| == |d|` down the `c/d` branch; R2025b's
  quotient is MATLAB Coder's `rdivide`: the `d/c` branch when `|c| > |d|`, the `c/d` branch when
  `|c| < |d|`, and a tie as `(a·s + b·t) / |c|`, `(b·s - a·t) / |c|` with `s, t = ±0.5` by the signs
  of c and d. All 400 random quotients agree with that to the bit (and with Smith's, which differs
  only at a tie), and every zero's sign of the finite ones.
- **Joins of empties.** `[zeros(0,3); zeros(1,0)]` was 0-by-0 (R2025b 0-by-3). Over every pair of
  0-by-0, 0-by-1, 1-by-0, 0-by-2, 2-by-0, 0-by-3, 3-by-0, 1-by-1-by-0 and 0-by-3-by-2 under `[a; b]`,
  `[a, b]`, `vertcat`, `horzcat`, `cat(1, ...)` and `cat(2, ...)`, and every triple of six of them
  (780 joins), the bracket, `vertcat` and `horzcat` are a left fold of a pairwise join: a 0-by-0
  piece is left out first; two blocks of one width stack; two 1-by-0/0-by-1 blocks make a 0-by-0
  that joins what follows; one such block beside another is left out; two blocks of no rows take the
  wider; anything else gives up, and the whole join is 0-by-0 whatever follows
  (`[zeros(0,3); zeros(2,0); zeros(0,3)]`). An N-D empty beside an empty it disagrees with is 0-by-0
  too (it was refused). Empties that are all logical are a logical empty (`[false(0,3); false(1,0)]`
  was a double); cells, strings and structs follow the same shape rule (`[cell(0,3); cell(1,0)]` is
  0-by-3; each was 0-by-0). `cat(1, ...)` and `cat(2, ...)` are strict: with any empty that is not
  0-by-0 they leave out only a 0-by-0 and refuse every other disagreement,
  `cat(1, zeros(1, 0), [1 2 3])` and `cat(1, cell(0, 1), cell(1, 0))` included
  (`MATLAB:catenate:dimensionMismatch`; here they answered as the bracket).
- **mat2str of int64 and uint64** wrote `%.15g` (`9.00719925474099e+15`). R2025b's mat2str.m writes
  `%d`/`%u` unless a precision too short for the largest magnitude is given, and under `'class'`
  wraps each element at or past flintmax in its own class call (`int64([int64(9.01e+15) 1.23e+04])`),
  a scalar so wrapped standing alone.
- **int64 and uint64 past 2^53 in a join.** This engine keeps every integer class in doubles:
  `int64(9007199254740993)` is ...992 before any join (the literal, `x + 2`, indexing and `repmat`
  lose the digit too). Keeping every digit is a storage change for the whole engine, not a join's.
- **cell2mat of an N-D cell of structs** refused ("double expects a number"). R2025b's cell2mat.m
  joins with `cat` along each dimension, and `cat(3, s1, s2)` is a 1-by-1-by-2 struct array; here
  `cat(dim > 2, ...)` refused structs and a bracket of N-D struct arrays flattened them. R2025b leaves
  out a 0-by-0 piece (`cat(3, struct('a', {}), struct('a', {}))` is 0-by-0-by-2), refuses a field
  set that differs (`structFieldBad`), a size that differs (`dimensionMismatch`), and a struct beside
  a number or cell (`MATLAB:UnableToConvert`, "converting from double to struct"), and cell2mat
  turns the last into `MATLAB:cell2mat:CatFailed`.
- **num2cell of an N-D struct array** was a row of cells; R2025b's is in the array's shape.
- **max and min of a sparse matrix and a complex number** already answer R2025b's complex sparse
  matrix on main (35 cases agree, -0 parts included); pinned in the fixture.
- **rem and mod of a duration.** The item read `MATLAB:duration:InvalidNumericConversion`; that was
  wave 8's printing (it took `double` of the answer). R2025b's duration has its own rem and mod:
  `rem(hours(5), hours(2))` is `hours(1)`; a double or logical counts days (`rem(hours(5), 2)` is
  5 hours, `rem(5, hours(2))` 0); `'01:30:00'` or `"01:30:00"` is read as a duration (`'1:30'` and
  `'a'` are `MATLAB:duration:AutoConvertString`); a complex double is `MATLAB:datetime:ComplexNumeric`;
  an integer, a single (complex too), a cell, a struct, a function handle, a table, or a categorical
  after the duration is `MATLAB:duration:InvalidComparison` naming both classes in order; a
  categorical before it `mustBeNumericCharOrLogical`; a datetime keeps that refusal; a
  calendarDuration on either side is `MATLAB:calendarDuration:UnsupportedMethod2Inputs`; a third
  argument `MATLAB:TooManyInputs`. The sizes expand; the answer is a duration in the first
  duration's format. Here they answered milliseconds as numbers.
- **bitshift, kron, atan2 and hypot.** A char matrix already agreed everywhere but `kron` beside an
  integer (`MATLAB:mixedClasses`; it answered saturated int8). A categorical or a table under
  `bitshift` is `MATLAB:bitshift:numericArg`; under `atan2`/`hypot` a categorical, and under `hypot` a
  table, is `MATLAB:math:mustBeFloat` (they answered the codes or refused in JGraph's words). `kron`
  of a table is kron.m's `reshape` failing (`MATLAB:table:UndefinedFunction`), and of a categorical
  is categorical/times over the reshaped operands: `kron(ct, ct)` is the 1-by-4 categorical
  `{'a a' 'a b' 'b a' 'b b'}`, `kron(ct, 1)` is `ct`, a scalar char or a 1-element cellstr names a
  category, any other number `MATLAB:categorical:times:TypeMismatch`. `atan2` of a table is R2025b's
  table math (a table answer, per-variable errors), which this engine does not have at all
  (`tb + 1`, `sin(tb)` are refused too).

## Decision

### Signed zeros on the operator road (`Interpreter.FlaggedZeroSigns.cs`)

`ApplyBinaryCore` asks `TryFlaggedNegativeZeroBinary` (MATLAB code, one early `if` before implicit
expansion) for `*`, `/` and their dotted and swapped forms when an operand is a flagged planar array
holding a -0 imaginary part (`HoldsNegativeZeroImaginary`). It reads each element from the planes
(`PlanarElement`), expands the shapes as `JgsBroadcast.Map` does, forms a pair with no imaginary part
as the real product or quotient and any other pair by `MultiplyMatlab`/`DivideMatlab`. Every other
operand pair keeps its road.

### Smith's quotient (`JgsBuiltins.SmithMatlab`)

`DivideMatlab`'s general branch is MATLAB Coder's `rdivide` instead of `Complex.Divide`; its NaN
recovery and the real-divisor and imaginary-divisor branches are unchanged.

### Joins of empties (`JgsEmpty`, `JgsBuiltins.CatStrictEmpties.cs`, `MatlabConcat`)

`JoinDown` is the fold above and `JoinAcross` the same over swapped shapes. Both dialects' callers
share them (the bracket's `EmptyJoin`, `MatlabConcat`, and `TryJoinEmpties` under the JGS
`cat`/`horzcat`/`vertcat`); the JGS verbs reach them only when every piece is an empty array, and
`vertcat(zeros(0, 3), zeros(1, 0))` in JGS code still answers its own 1-by-0. `EmptyJoin` makes a logical empty when every piece is logical (MATLAB code).
`ConcatenateCells`, `ConcatenateStructs` and `ConcatenateStringArrays` settle a bracket of nothing
but empties by the same rule (`EmptyShapeOf`). `JoinMatlabCatPieces` takes a `bracket` flag and
answers 0-by-0 for disagreeing empties with an N-D piece. The `cat` wrapper refuses
`cat(1|2, ...)` through `CatStrictlyDisagrees` (numbers, logicals, chars, cells) before the bracket.

### mat2str (`JgsBuiltins.WideIntegerText.cs`)

`MatStrWideIntegers` is mat2str.m's int64/uint64 road over the stored doubles, a value at or past the
class's end written as the end (`mat2str(intmax('uint64'))` is `18446744073709551615`).

### Structs past the second dimension (`Interpreter.StructCatAlong.cs`)

`StructCatAlong` joins plain struct arrays along any dimension by cat's strict rule (fields by name,
the first piece's order); `StructCatRefusal` is the struct-beside-something-else refusal. The `cat`
wrapper and `JoinAlongDimension` (cell2mat's N-D loop) use them; the cell2mat wrapper admits an N-D
cell of structs; a bracket with an N-D struct array joins through `StructCatAlong`; `MatlabNum2Cell`
takes an N-D struct array with one argument (a 2-D one keeps its road).

### rem, mod, bitshift, kron, atan2, hypot (`JgsBuiltins.MixedClassLeftovers355.cs`)

`McRemMod` asks `McDurationRemMod` first (`McDurationOperand` reads each side in milliseconds or
refuses it). `McBitShift` refuses a categorical or table; `McAtan2Hypot` refuses a categorical (and
a table under hypot) and leaves `atan2` of a table to its road; `McKron` refuses a table, sends a
categorical to `McCategoricalKron` (`McReshapedForKron`, then `JgsCategorical.Times`), and refuses a
char matrix beside an integer.

## Consequences

- New parity fixture `oi358_signs_empties_leftovers` (591 rows from R2025b 25.2, every row agreeing,
  packed and boxed) with helpers `p9e_zs` (a value with its zero signs written out), `p9e_structs`
  (a struct array as one line) and `p9e_grow`.
- A MATLAB script that stacks empties of different shapes, `cat`s an empty beside a non-empty, joins
  N-D struct arrays, or takes rem/mod of durations gets R2025b's answer or refusal where it got
  another; `cat(1, zeros(1, 0), x)` now refuses as R2025b does. A quotient's zero sign changes only
  at `|c| == |d|`.

## Divergences

None opened.

## Still open

- **int64 and uint64 past 2^53** lose their last digits everywhere (stored as doubles); a join and
  `mat2str` keep what the double holds. Needs an integer storage for the engine.
- **atan2 of a table**, and table math in general (`tb + 1`, `sin(tb)`, R2025b's per-variable rules
  and `MATLAB:table:math:*` refusals), are not implemented.
- `rem`/`mod` of a duration and a sparse number (`rem(hours(5), sparse(2))`, R2025b 5 hours) take
  the sparse road and answer milliseconds; a char matrix or a string array of several as the text
  operand was not measured.
- `max(sparse([1 2]), single(1i))` answers a dense single here (R2025b a sparse single; sparse
  single is lane 9B's).
- From item 358, not this lane's: psi's residue (needs DPSIFN's text) and complex integers in a
  bracket (item 339).
