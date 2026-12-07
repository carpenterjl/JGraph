# ADR 0407 — accumarray answers in its function's class, a complex single reduction runs in R2025b's order, prod reads its arguments and class options as R2025b does, and an integer 'native' sum or prod saturates at every step

## Status

Accepted, 2026-12-06. Open item 378's three parts after ADR 0397 (chips wave 11, lane 11E). The dense
double `sum` order, the single sum's threading past about 88,500 elements, the single matrix
product and norms and the version 7.3 complex int16 (item 339) stay where ADR 0397 left them.

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`), with
probes `oi378 p1`-`p12` (one line each in both engines, the single and double answers written by
their bits and fitted in Python against candidate models) and the fixture itself.

- **accumarray with a function answering numbers.** The answer is in the class of the function's
  first answer (`@max` of int8 values is int8, `@(x) numel(x)` double, `@(x) int8(sum(x))` int8 for
  any value class, `@(x) single(sum(x))` single); every later answer must be one element of the
  same class, or it is `MATLAB:accumarray:inconsistentFillvalAndFunOutput`; an answer of other than
  one element is `nonscalarFunOutput`. A fill must be of the answer's class (`[]` is no fill; a
  char fill is read as its code and is char). A complex answer keeps its imaginary parts. With no
  bin called, a named or absent `sum` answers the values' sum class, any other function the fill's
  class or double. A **named** `@max` or `@min` over char values is char (R2025b takes those two
  functions itself; `@(x) max(x)` is max's double). With no function, single values sum in single,
  real and imaginary parts alike, every other class in double.
- **Complex single reductions.** sum, mean and cumsum add the real and imaginary parts in single as
  the real single reduction does (ADR 0394, 0397). prod and cumprod multiply step by step: a factor
  whose imaginary part alone is zero is a real number, one whose real part alone is zero an
  imaginary number, and only the parts that are there are multiplied (`prod([2 Inf+1i])` is
  `Inf+2i`, `prod([1i Inf])` is `0+Inf*1i`); two general factors take `(ac-bd) + (ad+bc)i`, single
  rounding each product and each sum (214 of 214 prefix products matched by their bits). A complex
  single prod over a leading block of dimensions folds the block as one run. var and std follow
  `var.m`: `m = sum(x,dim)./n`, `sum(abs(x-m).^2,dim)./denom`, the weighted and 'omitnan' branches
  likewise, every sum in single. R2025b's complex `abs` is not correctly rounded in either class
  and matched no model: for parts with few mantissa bits the single one is a single-rounded
  square-add-root (3000 of 3000), but for the differences `x - m` var takes, 4 of 257 values miss
  every candidate (a fused multiply-add of the larger square came closest; a correctly rounded
  magnitude missed 37) and some are an ulp below the true magnitude; the double one misses
  correctly rounded hypot on 357 of 3000 values and a fused form on 18.
- **prod's arguments.** A char array of other than one character is `MATLAB:prod:charInput` (one
  character is its code, `prod('a')` is 97), a string, cell or struct `wrongInput`; a word in the
  dimension's slot that is no option is `unknownOption`, anything after a dimension or `'all'` that
  is no flag `unknownFlag`; two output classes `repeatedFlagOutType`, two NaN flags
  `repeatedFlagNaN`; `[]` in the dimension's slot is the default dimension. `prod(x, 'double')` of
  a complex single array runs in double.
- **Integer 'native' sum and prod.** `sum(int8([100;100;-50]),'native')` is 77 and
  `prod(int8([100 2 -1]),'native')` is -127: a left fold that saturates at every step; `'all'` and a
  leading block of dimensions fold in memory order. JGraph summed in double and saturated once (127
  and -128).
- **max and min of a scalar** answer position 1 for every class, a NaN and a complex number included,
  with a dimension or `'all'`.
- **Single var/std of a 1-by-1-by-N array along the third dimension**, with weights and 'omitnan',
  take sum's four lanes over the run, which is contiguous; JGraph's sums already did (the `v3_*`
  rows pin it, with 2-by-1-by-N, 1-by-2-by-N and 1-by-1-by-1-by-N beside it).

## Decision

### accumarray (`JgsBuiltins.Arrays.cs`)

`MatlabAccumArray` keeps an answer class: single or double with no function (the no-function road
adds real and imaginary parts, in single for single values), the first answer's class on the
function road (`AccumScalarAnswer` reads one element, `MemberClassName` its class; a named max or
min over char values is char). A later answer of another class, or a fill of another class, is
`AccumFillClassMismatch`. `AccumAnswerOfClass` builds the answer (char, logical, a stamped single or
integer class, complex where an imaginary part is not zero).

### Complex reductions (`JgsBuiltins.ComplexReductionLeftovers.cs`, `JgsBuiltins.MatrixShape.cs`)

`ComplexProductStep` is the product step, used by `ComplexFold`'s prod and cumprod in both classes;
`ComplexReduction` passes `single` down so cumsum adds in single, and folds a complex single prod
over a leading block as one run. `ComplexDenseSpread` (a separate early block after the single
var/std block in `WrapColumnwise`) runs var and std of a complex dense array through `SpreadOf` and
`SpreadAlong`, the generalized `var.m` that the real single road (`SingleDenseSpread`) now shares;
`SingleMagnitude` is the single magnitude. Single sums are sum's (four lanes along a contiguous run
from 44 elements, a left fold along a strided one); `SingleSumsAlong` takes `lanes: false` for the
double branch's left folds.

### prod (`JgsBuiltins.ComplexReductionLeftovers.cs`)

`CheckedProdArguments` reads prod's arguments first (a separate early block in `WrapColumnwise`'s
MATLAB-dialect body); a complex single subject asked for `'double'` is widened to double.
`SaturatingNativeFold` (a separate early block after it) answers an integer `sum` or `prod` of 8 to
32 bits asked for `'native'`, along a dimension, `'all'` or a leading block; anything else keeps its
road.

### max and min (`JgsBuiltins.MatrixShape.cs`)

`WrapExtreme`'s two-output form answers a number or logical scalar and position 1 before the
general road.

## Consequences

- New parity fixture `oi378_accumarray_single_leftovers` and test class
  `AccumarraySingleLeftoversOi378Tests` (both storage lanes).
- accumarray with an integer, logical or char value list and a function answering numbers answers
  the function's class; a script that relied on a double answer sees R2025b's class.
- A complex single sum, prod, mean, cumsum, cumprod, var and std run in single; a complex double var
  and std follow `var.m` with left folds (they took the general road).
- An integer `'native'` sum or prod saturates at every step.

## Divergences

- **The complex `abs` inside var and std** is the correctly rounded magnitude here (`double.Hypot`
  in double; in single the root of the exact double sum, rounded once); R2025b's is a vector
  library's, an ulp off here and there, so a complex var or std can differ in its last bits. The
  fixture compares those rows to five significant digits (`sig5`); no row is marked.

## Still open

- **Unrelated, noted:** var and std of an integer array are not refused (R2025b refuses them);
  median of char; `sum(char, 'native')`; cumsum of char is not refused (`MATLAB:cumsum:wrongInput`);
  cell subscripts on accumarray's dense road; the int64 `sprintf` of a large value.
- **An emptied logical in the boxed lane** (`x(1:0)` of a logical row) is double; packed keeps it
  logical.
- **`prod("abc")`** is `MATLAB:prod:charInput` here, `wrongInput` in R2025b: a builtin that does not
  keep string arguments receives a string scalar as char before its own code runs.
- **The complex double var and std's sums** are left folds; whether R2025b's double sum lanes apply
  there is part of the dense double sum decision.
- **An integer 'native' sum or prod over a vector of dimensions that is not a leading block**, and
  of int64 or uint64, keeps the double road.
- The rest of item 378 as ADR 0397 left it.
