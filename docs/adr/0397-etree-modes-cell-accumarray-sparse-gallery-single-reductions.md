# ADR 0397 — etree takes its four modes, accumarray collects bins into cells, gallery builds its sparse families, and a dense single prod, cumsum, cumprod, var and std run in single in R2025b's order

## Status

Accepted, 2026-12-06. Open item 368 but the dense double `sum` order (a decision), the single sum's
threading, the single matrix product and 1-norm (providers) and the version 7.3 complex int16
(item 339) (chips wave 10, lane 10D).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`), with
probes `oi368 misc` (200 cases, one line each in both engines), `oi368 bits` and `bits2` (1,100
random single vectors of 1 to 1,000,000 elements and 40 shapes, their R2025b prod, cumsum, cumprod,
var and std written by their bits and fitted in Python against candidate models), and the fixture
itself.

- **`etree(A, mode)`.** R2025b's etree is CHOLMOD's: `'sym'` (the default) is the elimination tree of
  the upper triangle, `'lo'` that of the lower triangle (`etree(A.', 'sym')`), `'col'` the column
  elimination tree, the tree of `A'*A`, for any shape, and `'row'` the tree of `A*A'`
  (`etree(A', 'col')`). The second output is the postorder (children before their parent, smaller
  numbers first). A mode is a case-blind prefix of one of the four words (`'c'`, `'co'`, `'COL'`,
  `'Lo'`, a string `"col"`); `'column'`, `'colx'`, `'low'`, `''`, a number or a cell are
  `MATLAB:etree:InvalidMode` ("Second input argument must be 'sym', 'col', 'row', or 'lo'."). The
  input is a double, single or logical matrix, sparse or full (an N-D array is read as `size(A,1)`
  rows; any other class is `MATLAB:CHOLMODext:UnsupportedTypeForSparse`), its stored non-zeros the
  pattern (a purely imaginary entry counts). `'sym'` and `'lo'` refuse a rectangle
  (`MATLAB:etree:InvalidInput`, "Matrix must be square."); the class is read first, then the mode,
  then the square. An empty matrix answers 1-by-0 trees, a 0-by-3 one's column tree `[0 0 0]` with
  postorder `1:3`. Three arguments are `TooManyInputs`, three outputs `InvalidNumberOfOutputs`. Here
  etree took one argument.
- **accumarray with a function that answers cells.** When the function's first answer is a cell
  (`@(x) {x}`), the answer is a cell array of the subscripts' shape: each bin's one cell element, an
  empty bin `[]` (0-by-0 double) or the element of a one-element cell fill (`{7}`, `{'none'}`; `[]`
  and `{}` are the default). Each bin reaches the function as a column of the values' class (single,
  logical, char, int8, complex with the bin real when its imaginary parts are all zero) in arrival
  order. A cell answer of more than one element is `MATLAB:accumarray:nonscalarFunOutput` ("The
  function '@(x){x,x}' returned a non-scalar value."), a cell beside a non-cell answer or a
  non-cell fill beside cell answers (or a cell fill beside numeric ones, `@sum` and no function
  alike, and a cell after a number) `inconsistentFillvalAndFunOutput`, a struct or string answer `badFunOutputClass`, a fill of
  more than one element (cell or numeric) `nonscalarOrSparseFillvalInput` ("Fifth input must be a
  full scalar."). With no bin called, a cell fill makes the answer a cell. The function is named as
  `func2str` writes an anonymous one and without its `@` otherwise. Here a cell answer was refused.
- **gallery's sparse families.** `poisson`, `tridiag`, `neumann`, `toeppen` and `dorr` are files in
  `elmat/private` built from their arguments alone, with `gallery.m`'s argument reading: a trailing
  `'single'`/`'double'` is the class, any other trailing word `invalidClassName`, otherwise the
  class is the superior float of the value arguments, and the class name takes the family's last
  parameter slot (`gallery('poisson', 3, 4)` is `poisson(3)`). R2025b builds them single when asked.
  `dorr.m`'s default theta stays a double (its `cast` is discarded), and where its single bands
  meet a double term the two meet in double and round once (`gallery('dorr', 5, 'single')`'s last
  diagonal entry is 2.7199998, not 2.7200001). Here all five were refused.
- **Dense single prod.** A product down a column vector or along a row vector, or `'all'`, is sum's
  rule (ADR 0394): fewer than 44 elements left to right, from 44 four lanes `((a0 a1) a2) a3`, past
  about 88,500 elements split across threads. A product down the columns of a matrix, along any
  other dimension (a 1-by-1-by-100 array along the third too), over a vector of dimensions (even of
  a vector; the answer keeps the array's dimensions with the named ones 1) or with `'omitnan'` (NaN
  as one) is a left fold per output — unlike sum, whose columns take the lanes. Here every single
  prod was taken in double and rounded once.
- **Dense single cumsum and cumprod** are left folds in single (from the end for `'reverse'`, a NaN
  under `'omitnan'` repeating the running value) at every length; here they ran in double.
- **Dense single var and std** are `var.m` and `std.m` (R2025b files) over sum's single sums: the
  mean `sum(x)./n`, `abs(x - m).^2` in single, its sum over the denominator, weights normalized by
  their own sum, `'omitnan'` and `'all'` and a leading block of dimensions as written there; every
  probed case to 88,500 elements matches by its bits. Here they ran in double.

## Decision

### etree (`JgsBuiltins.SparseEtreeModes.cs`)

`EtreeWithMode` reads the pattern (`EtreePattern`), the mode (`EtreeMode`) and the square check in
R2025b's order and builds the tree by `UpperEtree` (the upper triangle), `TransposedPattern` then
`UpperEtree` (`'lo'`), `ColumnEtree` (the column tree through ADR 0394's `ColamdColumnEtree` with the
identity order) or `TransposedPattern` then `ColumnEtree` (`'row'`); the postorder is the existing
`Postorder`. MATLAB code reaches it for every call; JGS code for a call with a mode, its one-argument
form keeping its own words (an early block at the top of `EliminationTree`). Numbers are written from
the dialect's base.

### accumarray (`JgsBuiltins.Arrays.cs`)

`MatlabAccumArray`'s two function branches are one: each bin goes to the function as
`AccumBinColumn` builds it, and the first answer decides between the numeric road (unchanged) and
the cell road. A cell fill is read before anything is called; `AccumFunctionText` and
`AccumFillClassMismatch` give R2025b's names and words (the single-fill refusal of ADR 0394 now names
an anonymous function with its `@`, as R2025b does). An element placed in several bins (the fill) or
taken out of an answer is shared through `JgsHolders.Share`. Complex values reach a function as
complex bins; every other road still refuses an imaginary part. An empty numeric fill `[]` is the
default fill (it was refused), and a one-element bin handed straight back as an array is its number
(it was refused).

### gallery (`JgsBuiltins.MatrixBuilders.GallerySparse.cs`)

`GallerySparseFamily` runs before the refusal list in `TestMatrix`: `gallery.m`'s argument reading,
then each file's arithmetic in its order (`TridiagonalToeplitz`, `Tridiagonal` for spdiags' bands,
`Kron` for poisson's and neumann's sums, `DorrBands` with each single step rounded), answered by
`GallerySparseValue` (duplicates summed, zeros left out, single or double, complex where an entry
is). The refusals of a bad order are the ones the files' `ones`/`spdiags` make. `wathen` stays
refused (random densities).

### Single reductions (`JgsBuiltins.SingleDenseReductions.cs`)

`SingleDenseProductOrRun` (prod, cumsum, cumprod) and `SingleDenseSpread` (var, std) hook in as
separate early blocks in `WrapColumnwise`'s MATLAB-dialect body after ADR 0394's sum block. They
take real dense single arrays and hand back to the general road for complex values, empty arrays,
`'double'`, a vector of dimensions that is not a leading block, a var weight or option they do not
read. `SingleSumsAlong` is sum's single sum (ADR 0394's `SingleRunSum`) along a dimension past the
array's too, which var needs.

## Consequences

- New parity fixture `oi368_sparse_single_leftovers` (325 rows from R2025b 25.2) and test class
  `SparseSingleLeftoversOi368Tests` (both storage lanes; the JGS dialect's etree).
- `MatlabMatrixBuilderM102Tests.GalleryRefusesTheFamiliesItCannotReproduce` no longer lists
  `poisson` and `tridiag`.
- Every dense single prod, cumsum, cumprod, var and std in MATLAB code now runs in single: a script
  that relied on the once-rounded double answer sees R2025b's value.
- accumarray hands an integer, logical or char value list to a function in its class (it handed a
  double column); a function answering numbers still makes a double answer here.

## Divergences

None new.

## Still open

- **A single prod or var past about 88,500 elements** keeps the four lanes; R2025b splits it across
  its threads there, as it does the sum (ADR 0394): machine-dependent, no fixture row.
- **accumarray with an integer, logical or char value list and a function answering numbers**
  answers double here; R2025b answers the function's class (not measured beyond the cell road).
- **A complex single prod, cumsum, cumprod, var or std** keeps the double road (not measured).
- **`prod(x, 'double')` of a single array** keeps the double road (not measured).
- **A single var or std of a 1-by-1-by-N array along the third dimension** takes `SingleSumsAlong`'s sums
  here; prod folds there in R2025b, var was not probed.
- The rest of item 368 as ADR 0394 left it: the dense double `sum`'s four lanes (a decision), the
  single sum's threading, the single 1-norm's order and the single matrix product (providers), the
  version 7.3 complex int16 (item 339).
