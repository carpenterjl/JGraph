# ADR 0394 — symamd and colamd are SuiteSparse COLAMD, numgrid and delsq are R2025b's files, a dense single sum adds in R2025b's four lanes, and the sparse and single leftovers of ADR 0381 answer as R2025b's

## Status

Accepted, 2026-12-01. Open item 353 but its single matrix product, the 1-norm of a single vector
and the version 7.3 complex int16 (chips wave 9, lane 9B).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`), with
probes `p9b_a` (50 cases), `p9b_c` (the knob reports and a sum threshold), `p9b_sum` (the reduction
tree of `sum` mapped with `2^24` and two ones over every pair of positions for seven lengths),
`p9b_sum2` and `p9b_sum3` (624 random single vectors of 1 to 1,000,000 elements and 11 matrices,
their R2025b sums, means and norms written by their bits and fitted in Python against candidate
models), the dispatch sweep `dispatch_probe9b`, and the fixture itself, one line per case in both
engines and diffed.

- **`symamd` and `colamd`.** R2025b's `symamd.m` and `colamd.m` call `symamdmex`/`colamdmex`, COLAMD
  version 2.5 (May 5, 2006, as its knob report prints), and postorder the answer by `etree(S(p,p))`
  and `etree(S(:,p), 'col')`. COLAMD is a column approximate minimum degree ordering: degree lists
  taken from the head, supercolumns found by hashing and merged, rows absorbed aggressively, dense
  rows and columns (more than `max(16, knob·√n)` entries) and empty ones set aside and ordered last,
  a garbage collection of its work array when the elbow room (`nnz/5 + n` past `2·nnz`) runs out.
  symamd orders the columns of a matrix M with a row for each entry strictly below the diagonal (so
  only the lower triangle is read), with no dense rows and symamd's knob as the dense column one.
  A 5-by-5 grid is `[1 6 2 7 5 10 4 9 13 21 ...]` under symamd and `[25 5 10 1 6 2 21 ...]` under
  colamd; here symamd was the exact minimum degree ordering and colamd did not exist. R2025b answers
  `[p, stats] = ...` (a 1-by-20 row: dense rows, dense columns, garbage collections, status, the
  1-based jumbled column and row, their count, zeros), takes a real full double knob vector
  (`[dense spumoni]` for symamd, `[denseRow denseCol spumoni]` for colamd, extra elements ignored,
  `[]` the defaults) and prints COLAMD's knob and statistics report when the spumoni knob is
  nonzero. It refuses in its words: `InvalidDataTypeForSparse` for any class but double, single and
  logical, `InvalidInput2` for an N-D array, `KnobMustBeDoubleRealDense` for a knob of any other
  kind (single, char, logical, complex, sparse, cell), `symamdmex:InvalidInput4` for a non-square
  matrix, read in that order (class, dimensions, knobs, square), `MATLAB:maxrhs` past two arguments
  and `MATLAB:maxlhs` past two outputs.
- **`numgrid`, `nested`, `delsq`.** R2025b's `numgrid.m` numbers the points of a region of an n-by-n
  grid down the columns ('S', 'L', 'C', 'D', 'A', 'H', 'B' from `x = ones(n,1)*[-1, (-(n-3):2:(n-3))/(n-1), 1]`,
  'N' from `nested.m` and `private/nestdiss.m`), refuses `n < 2` (`InvalidNumberPoints`) and any
  other region (`InvalidRegionType`, a lower-case letter included; `R == 'N'` reads a string as a
  word and a number as a code, so `numgrid(78, 5)` is the nested numbering); `delsq.m` builds the
  five-point negative Laplacian with `sparse(i, j, s)`, and a numbered point on the border is the
  index error `G(p+k)` makes. None of the three was a JGraph function.
- **Dense single sums.** R2025b adds a run of fewer than 44 contiguous single elements left to
  right, in single; from 44 on, element `i` goes to accumulator `i mod 4` and the four are added
  `((a0 + a1) + a2) + a3` — every one of the 600-odd random vectors up to 88,500 elements fits that
  and no other candidate (eight or sixteen lanes, pairwise folds, unrolled accumulators, a peeled
  head or tail). A reduction across non-contiguous elements (a matrix's second dimension, an N-D
  array's third) is a left fold per output; `'all'` and a column are the contiguous kind; NaN under
  `'omitnan'` counts as zero where it stands; a complex sum sums its parts apart; `'double'` runs the
  same lanes in double; `mean` divides the single sum by the count in single. `sum(single([1e8 3 3]))`
  is 1e8 and a thousand `single(0.1)` 100.00024; here every single sum was taken in double and
  rounded once (100000008 and 100). `dot.m` is `sum(conj(a).*b)`, so `dot` of singles follows.
- **Single norms and products.** `norm(x)`, `norm(x, 'fro')`, `norm(x, p)` and `norm(x, Inf)` of a
  single vector are the double computation rounded once in every probe (sequential and four-lane
  double sums round alike), which is what this build does; `norm(x, 1)` is summed in single in an
  order no model fitted (the four lanes, eight or sixteen, pairwise, unrolled, in double); and
  `single([4097 1]) * single([4097; 1])` is 16785408 there, 16785410 here, the providers' product.
- **`accumarray` of single values.** R2025b answers single, summing each bin in single in arrival
  order (a thousand `single(0.1)` in one bin is 99.999046); a function sees each bin as a single
  column and its answer's class is the answer's; a fill of another class is
  `MATLAB:accumarray:inconsistentFillvalAndFunOutput` ("Fifth input and output from the function
  'sum' did not have the same class."). Here the answer was double.
- **`ismember`'s flags.** `ismember.m` matches `'rows'`, `'legacy'` and `'R2012a'` by a case-blind
  prefix, refuses an unknown flag (`UnknownFlag`, "Valid flags are 'rows', 'legacy'."), a repeated
  one (`RepeatedFlag`), `'legacy'` with `'R2012a'` (`BehaviorConflict`) and either not last
  (`LegacyTrailing`, `R2012aTrailing`). `'legacy'` is `private/ismemberlegacy.m` (and
  `@cell/ismember.m` for cell arrays of char): no class rule, NaN never a member, `locb` the last
  occurrence, `'rows'` padding two char arrays with blanks and answering scalars for one row.
  `ismember(L, true, 'rows')` compares whole rows like any other 'rows' call. Here every flag but
  `'rows'` was refused in JGraph's words and a scalar beside `'rows'` was "needs a matrix".
- **`sparse` with a string size.** `sparse(i, j, v, "c", 100)`, `sparse(1, 1, 1, "3", 4)`,
  `sparse("c", 3)`, `""` and a string array are all `MATLAB:sparsfcn:negSizeOfSparse`; here a string
  scalar reached `sparse` as a char and was read as its code (a 99-by-100 matrix).
- **A single sparse matrix's duplicates.** `sparse(i, j, single(v))` sums the entries of one
  position in single, in the order they arrive (`[1e8 3 3]` is 1e8, `[3 3 1e8]` 100000008, each part
  of a complex value apart); here they were summed in double and rounded once.

## Decision

### COLAMD (`SuiteSparseColamd.cs`, `JgsBuiltins.SparseColamd.cs`)

`SuiteSparseColamd` is a statement-for-statement C# transcription of COLAMD's `colamd`, `symamd`,
`init_rows_cols`, `init_scoring`, `find_ordering`, `order_children`, `detect_super_cols`,
`garbage_collection` and `clear_mark` (BSD-3-Clause, the licence carried in the file's header), with
64-bit integers as in the `SuiteSparse_long` build, the structures' unions as single fields (a write
through `score` is read back through `order`, as in C), the jumbled-matrix roads kept although a
MATLAB matrix never takes them, and the workspace `colamdmex` and `symamdmex` allocate
(`COLAMD_recommended`), so garbage collections land where COLAMD's do. A transcription for ADR 0381's
reason: the ties fall out of the order the lists are walked. `ColamdOrdering` checks the arguments in
R2025b's order, reads the knobs, prints the knob and statistics report for a nonzero spumoni knob,
and postorders by `ColamdSymmetricEtree` (the upper triangle of `S(p,p)`) or `ColamdColumnEtree`
(the column elimination tree of `S(:,p)`) through the existing `Postorder`. MATLAB code reaches
symamd's COLAMD; JGS code keeps the exact minimum-degree symamd; colamd answers in both, numbered
from the dialect's base.

### numgrid, nested, delsq (`JgsBuiltins.SparseGrids.cs`)

`NumberedGrid`, `NestedGrid`/`NestedDissect` and `FivePointLaplacian` are the three files' arithmetic
in their order; delsq hands its triplets to the registered `sparse`, so its class, size and duplicate
rules are sparse's own. The three are registered at the end of the ordering builtins.

### Single sums (`JgsBuiltins.SingleDenseSum.cs`)

`SingleDenseReduction` answers `sum` and `mean` of a dense single array (real or complex), along a
dimension, `'all'` or a leading block of dimensions, with `'omitnan'`, `'double'` and `'native'`; it
hands back to the general road for an empty array, a dimension past the array's and a vector of
dimensions that is not a leading block. It hooks in as a separate early block in `WrapColumnwise`'s
MATLAB-dialect body, beside ADR 0381's sparse one. The four lanes run at every length: past about
88,500 elements R2025b splits the sum across its threads (below).

### accumarray, sparse, ismember (`JgsBuiltins.Arrays.cs`, `JgsBuiltins.Sparse.cs`, `JgsBuiltins.MembershipFlags.cs`)

`MatlabAccumArray` sums single values in single (or hands each bin to the function as a single
column), stamps the answer single when the values (or the function's answers) are, and refuses a
fill of the other class where single meets double. `sparse(i, j, v, ...)` sums a single `v`'s
duplicates in arrival order (`SingleSummedDuplicates`) before building the matrix.
`WrapMembershipFlags`, registered after `WrapSparseFunctions`, reads `ismember`'s flags for plain
operands (numeric, logical, char, a cell array of char) in MATLAB code: `'legacy'` is
`LegacyMembership`, `'rows'` beside a scalar `ScalarRowsMembership`, and every other call goes to the
road underneath with its flags normalized; anything else (strings, tables, categoricals, objects,
sparse) keeps its road. `WrapSparseStringSizes`, registered after it, keeps its string arguments so
it can refuse a string size, and lets the builtin underneath demote the rest as before.

## Consequences

- New parity fixture `sparse_colamd_single_sum` (274 rows) from R2025b 25.2, every row agreeing in
  the packed and boxed lanes but the two divergences below, no boxed overlay; its `am_sweep` row
  folds 360 pseudo-random symamd and colamd orderings (probe `p9b_rand`, garbage collections
  included) to checksums.
- `MatlabSparseCompletionTests` gains a 40-by-40 grid through both orderings (their garbage
  collection) and a JGS-dialect colamd.
- Dispatch sweep `dispatch_probe9b` (`classify-9b.csv`, `dispatch-probe9b.csv`, `nargout-9b.tsv`):
  the four names are R2025b files under every pattern; `nargout-r2025b.tsv` and the generated
  `JgsBuiltinOutputCounts.cs` gain `delsq`, `nested` and `numgrid` (one output) and `colamd`
  (variable). `matlab-builtin-coverage.md` counts 1,291 and `matlab-toolbox-coverage.md` takes
  `colamd` off sparfun's missing list.
- Every dense single `sum`/`mean` in MATLAB code (and `dot` of singles, through `sum`) now adds in
  single; a script that relied on the once-rounded double sum sees R2025b's value instead.
- An `ismember` call with an unknown or repeated flag is refused in R2025b's words rather than
  JGraph's.

## Divergences

- **`norm(x, 1)` of a single vector is the double sum rounded once** (`sn_1_100`): R2025b sums it in
  single in an order no probed model fits (62051736 against 62051740); shorter vectors and the other
  norms agree.
- **A dense single matrix product is computed in double and rounded** (`sn_mtimes`):
  `single([4097 1]) * single([4097; 1])` is 16785408 in R2025b, 16785410 here; the product goes
  through the linear-algebra providers, which this wave does not change (rule 19).
- **A dense single sum past about 88,500 contiguous elements keeps the four lanes**: R2025b splits it
  across its threads there (88,500 fits the lanes, 89,000 does not, on a six-thread machine), an
  answer that depends on the thread count; no fixture row, being machine-dependent.

## Still open

- **The single 1-norm and matrix product** above; a dense single `prod`, `cumsum` and `cumprod`
  were not measured and keep the double road, as do `var`/`std` of a single array.
- **R2025b's dense double `sum` also runs four lanes from 44 elements** (p9b_sum3's `'double'`
  sums of a single vector fit the same model in double); JGraph's double sum is a left fold in
  grains (ADR 0328) and was left alone: changing it moves every fixture that sums 44 or more doubles.
- **`etree(S, 'col')`, `'row'`, `'sym'` and `'lo'`** are refused here (one argument only); colamd
  computes its column tree internally.
- **`accumarray` with a function answering a cell** (`@(x) {x}`) is refused for any class.
- **`gallery('poisson', n)`** is still refused (ADR 0133), though `delsq(numgrid('S', n+2))` now builds
  the same matrix.
- **Complex integer arrays** (item 339): a version 7.3 file's complex `int16` still loads as double.
