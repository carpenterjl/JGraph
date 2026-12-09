# ADR 0413 — The empty function_handle in function_handle.empty, brackets and cat, repmat, a call and a subscript, a MAT-file, and inside a struct or a cell

## Status

Accepted, 2026-12-08. Open item 388, the function handle parts (chips wave 12, lane 12F). Builds on
ADR 0406 (the 0-by-0 `function_handle`). Not here: the `DynamicProperty` `GetMethod` part of item 388
(lane 12G), the plain-text app's Windows-1252 fall-back (it needs a Windows-1252 machine), and the
window checks.

## Context

Every expectation below was measured in R2025b 25.2 (`-noFigureWindows -batch`), probes `p12f1` to
`p12f6` and `p12f_save`/`ml_load` in lane 12F's scratch, one line per case in both engines and diffed.
ADR 0406 made the empty handle a 0-by-0 struct array of no fields named `function_handle`; nothing
else knew it.

- **`function_handle.empty`.** There is no `function_handle` builtin here, so the name did not
  resolve. R2025b: `function_handle.empty` (bare or with `()`) is 0-by-0; `(m, n, ...)` any empty
  size, trailing ones past the second dropped but zeros kept (`(0, 0, 0)` is 0-by-0-by-0, `(0, 1, 1)`
  0-by-1, `(1, 1, 0)` 1-by-1-by-0); a negative count is 0; an empty argument is 0 (`(0, [])`, `([])`);
  one scalar `n` is n-by-n, one row is the whole size. Refusals: no zero, `MATLAB:class:emptyMustBeZero`
  ("At least one dimension must be zero."); a fraction, `MATLAB:NonIntegerInput` ("Size inputs must be
  integers."); NaN or Inf, `MATLAB:nonaninf`; char, string or cell, `MATLAB:class:RequireNumeric`
  ("Value must be numeric or logical."); a vector beside other counts, `MATLAB:NonScalarInput`; a
  column alone, `MATLAB:NonIntegerInput` ("Size vector should be a row vector with real elements.");
  `function_handle.foo`, `MATLAB:subscripting:classHasNoPropertyOrMethod`.
- **A bracket.** The empty handle was a struct the bracket dropped, so `[G, 1]` was `1` and `[G, G]`
  a struct. R2025b: a string anywhere beside a handle, even an empty one (`[G, "a"]`,
  `[@sin, strings(1, 0)]`), is `MATLAB:invalidConversion` ("Conversion to string from function_handle
  is not possible."), asked first; any other piece that is not an empty is the conversion to a handle
  (`MATLAB:UnableToConvert`, as open item 129's bracket); one handle among empties is that handle (empties
  of any size: `[G03, @sin, G30]`); two are `MATLAB:err_non_scalar_function_handles`. With no handle
  but empties, the empties join by R2025b's rule for empties (ADR 0390's fold) and the answer must be
  0-by-0, 1-by-0 or 0-by-1: `[G, G]` 0-by-0, `[G, zeros(1, 0)]` 1-by-0, `[G01, G10]` and `[G03; G30]`
  0-by-0, but `[G03, G]` (0-by-3), `[G10; G10]` (2-by-0), `[G, zeros(1, 0, 2)]` refused as an array of
  handles. A literal of one piece is that piece (`[G03]` is the 0-by-3), where `horzcat(G03)` is
  refused.
- **`cat`.** `cat` keeps its own strict rule: a 0-by-0 is left out unless every piece is one, and the
  rest must agree but along the dimension (`cat(1, G03, @sin)` is
  `MATLAB:catenate:dimensionMismatch`, where the bracket leaves the 0-by-3 out); `cat(3, G)` is G,
  `cat(3, G, G)` is 0-by-0-by-2 and refused, `cat(3, @sin)` is `@sin` (refused here before),
  `cat(3, @sin, 1)` the conversion (here the array refusal).
- **`repmat`.** Any handle, empty or not, at any counts: `MATLAB:err_non_scalar_function_handles`
  (after the count of arguments). The empty one was tiled as a struct here.
- **A call and a subscript.** `G()` is G (here "Cannot call a struct"); a subscript picks as an array
  of the handle's shape and stays a handle (`G(:)` 0-by-1, `G03(:, 2:3)` 0-by-2, `G(zeros(1, 0))`
  1-by-0); here every pick was a struct. The refusals say "array bounds": `G(1)` and `G03(2)` are
  "Index exceeds array bounds.", `G(1, :)` "Index in position 1 exceeds array bounds.", `G03(:, 4)`
  "Index in position 2 exceeds array bounds. Index must not exceed 3.", all `MATLAB:badsubscript`.
  `feval(G)` is `MATLAB:feval:argMustBeScalar`, `functions(G)` `MATLAB:character:MustBeScalar`,
  `cellfun(G, ...)` and `arrayfun(G, ...)` `MATLAB:cellfun:functionHandleEmpty` and
  `MATLAB:arrayfun:functionHandleEmpty` ("Function handle must be non-empty.").
- **The questions.** ADR 0406's answers hold for every empty size; `length` of a 0-by-3 was 3 (an empty
  struct array's largest dimension), and `ndims` of a 0-by-2-by-3 was 2.
- **A MAT-file.** Saving one was refused ("a function_handle, which cannot be written"). R2025b writes
  it in `-v6` and `-v7` as a function element (class 16) with its dimensions and name and nothing
  after them, and in `-v7.3` as an empty dataset of its dimensions with `MATLAB_class`
  `function_handle` and `MATLAB_empty` 1.
- **Its text.** The echo of any size is R2025b's `0×3 empty function_handle array` (only 0-by-0 was
  taught). Inside a struct field it is `[]` when 0-by-0 and `[0×3 function_handle]` otherwise; in a cell
  `{0×0 function_handle}`. Here both read "0x0 struct array with no fields".

## Decision

### `function_handle.empty` (`Interpreter.EvaluateMember`, `JgsBuiltins.FunctionHandleStatic`)

In MATLAB code, a dotted name whose head is `function_handle` and no variable or function answers to
that name reads the class's statics (`JgsBuiltins.EmptyFunctionHandles.cs`): `empty` is a maker that
calls itself when read bare, its sizes read as R2025b reads them (`EmptySizeArguments`), anything else
is R2025b's refusal. It is asked before the .NET namespace reading, which would refuse the name.
`EmptyFunctionHandleOfSize` makes the empty handle of any size (N-D through `ReshapeDims`).
No `function_handle` builtin was added: R2025b's bare `function_handle` is a refusal of its own.

### Brackets and `cat` (`Interpreter.JoinFunctionHandles`, `Interpreter.EmptyFunctionHandles.cs`)

A bracket holding an empty handle, or a handle beside a string, and no table, object, sparse matrix or
.NET value, takes the function-handle road (`EmptyFunctionHandleTakesBracket`, a separate early branch
after the MException one in both bracket paths). `JoinFunctionHandles` asks the string first, keeps
its conversion refusal, and with no handle left joins the empties (`JoinEmptyFunctionHandles`, over
`JgsEmpty.JoinAcross`/`JoinDown`). A literal of one piece is that piece. `cat`'s MATLAB wrapper asks
`CatTakesFunctionHandles` after the dimension checks and answers `CatFunctionHandles`.

### `repmat`, a call, a subscript, `feval`, `cellfun`, `arrayfun`, `functions`, `length`, `ndims`

`RepmatMatlab` refuses an empty handle as a handle. `G()` answers G; `IndexStruct` sends an empty
handle to `IndexEmptyFunctionHandle`, which indexes a numeric stand-in of its shape and makes the
empty handle of the picks' shape, rewording the bounds refusals. `FevalTarget`, `functions`, the
`cellfun` guard and `ApplyOverArrays` refuse it in R2025b's words; `length` of an empty struct array
is 0; `ndims` of an empty handle is its dimension count.

### A MAT-file (`MatFileWriter`, `MatFileReader`, `MatV73Writer`, `MatV73Reader`)

Both writers accept it; version 5 writes the bodiless function element, version 7.3 the empty
dataset of class `function_handle`. Both readers make the empty handle of the stored size. R2025b
loads JGraph's three files back as the empty handles they were (sizes 0×0, 0×3, 0×2×3, in a struct
field and a cell), and `whos -file` lists them as R2025b's own.

### Its text (`JgsValue.MatlabNestedSummary`, the echo)

The nested summary answers R2025b's field and cell text; the echo writes the handle's size.

## Consequences

- New parity fixture `oi388_empty_function_handle` (200 rows, 7 of them divergences; passes packed
  and boxed) and test class `EmptyFunctionHandleOi388Tests` (57 cases, both lanes).
- A script that wrote `function_handle.empty` now runs, and a variable holding an empty handle (a
  metaproperty's `GetMethod` read into a struct, say) can be saved and loaded in every MAT version.
- `length` of any empty struct array is now 0 (`length(struct('a', cell(0, 3)))`), as in R2025b.
- Shared paths: the bracket join, `cat`'s MATLAB wrapper, `IndexStruct`, the MAT readers and writers,
  the nested summary and `length`. Their fixtures and classes (lane 12F's handoff lists them) pass in
  both storage lanes.

## Divergences

- **A struct and a cell holding an empty handle are displayed in this build's struct and cell form**
  (`s = struct(f: [])`), as every struct and cell display already is (ADR 0234's rows); only the
  field's and the element's own text is R2025b's. Fixture rows `dp_s_disp`, `dp_s_echo`, `dp_s2_disp`,
  `dp_c_disp`, `dp_c_echo`, `dp_c2_disp`, `dp_c2_echo`.

## Still open

- **Indexed assignment into an empty handle** (`x = G; x(1) = @sin` is `@sin` in R2025b, `x(2) = @sin`
  the array refusal, `x(1) = []` `MATLAB:index:functionHandleDeleteUnsupported`, `x(1) = 1`
  `MATLAB:invalidConversion`) and deletion from a scalar handle (`h(1) = []`): here
  `MATLAB:heterogeneousAssignment` or this build's own sentence. Measured (probe `p12f2`), not done.
- **`G(false)`** is 0-by-0 in R2025b and 0-by-1 here: the subscript rides the numeric engine's pick of
  a false mask from a 0-by-0, lane 12A's area in this wave. Not in the fixture.
- `G == G`, `G.'`/`G'`, `permute(G, ...)` are R2025b's refusals (`MATLAB:math:mustBeNumericCharOrLogical`,
  `MATLAB:transpose:unsupportedType`, `MATLAB:permute:unsupportedType`) and answer here; `fieldnames(G)`
  is `MATLAB:fieldnames:InvalidInput` and `{}` here; `G.a` is `MATLAB:structRefFromNonStruct` and
  `nonExistentField` here; `reshape(G03, 3, 0)` is a 3-by-0 handle and refused here. Bare
  `function_handle` is R2025b's `MATLAB:function_handle:NotAConstructor` (`MATLAB:TooManyOutputs` with
  an output) and `exist('function_handle')` 2; here the name is undefined.
- The `DynamicProperty` `GetMethod` part of item 388 (lane 12G), the Windows-1252 fall-back of the
  plain-text app (a Windows-1252 machine) and item 388's window checks.
