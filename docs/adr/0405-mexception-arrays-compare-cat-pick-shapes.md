# ADR 0405 — MException arrays compare element by element and join past the second dimension, a struct or object array's linear pick takes R2025b's shape, a graphics handle's class is named in a conversion refusal, and nargin/nargout of MException's methods refuse as R2025b

## Status

Accepted, 2026-12-06. Open item 375, ADR 0399's MException and report leftovers (chips wave 11, lane 11A),
except the parser's syntax-error wording (part 6), which needs the parser's own messages and stays open, and
the -batch `{`/`[` marks and Exit Status line, which stay with item 365's decision.

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`): probes `p1eq` to
`p7` in the lane's scratch folder (about 600 cases of `==`, `~=` and the other operators beside every class,
`cat` past the second dimension for MException and struct arrays, 14 arrays by 18 subscript forms of a linear
pick, the conversion refusals beside `groot`, an axes and a figure, growth of an MException array and
`nargin`/`nargout` of eight names by text and by handle), run in both engines and diffed, and the fixture
itself.

- **`==` and `~=`.** Two MException arrays compare element by element by value: identifier, message,
  causes, stack and correction alike, so a copy is equal, an element of an array equals the scalar it came
  from and a caught exception is not the one thrown (its stack differs). The sizes must be one size with no
  expansion, so `me == [me m2]` is `MATLAB:dimagree` "Matrix dimensions must agree.". Beside a value of any
  other class (a number, char, cell, struct, string, function handle, integer) every element is unequal when
  the sizes agree (`[me m2] == [1 2]` is `[false false]`, `~=` `[true true]`); an empty value of another
  class answers a logical empty of its own size (`me == []` is 0-by-0, `me == zeros(1, 0)` 1-by-0, `[me m2]
  == {}` 0-by-0); any other size is `MATLAB:dimagree`, an empty MException beside a scalar one as well.
  `eq(me, me, 1)` is `MATLAB:maxrhs`, `eq(me)` `MATLAB:minrhs`. Here an MException was a struct to the
  operators and `arr == arr` answered one logical.
- **The other operators.** `<`, `<=`, `>`, `>=`, `&`, `|`, `xor`, `+`, `-`, `~` and their function forms
  with an MException on either side are `MATLAB:math:mustBeNumericCharOrLogical` "Invalid data type.
  Argument must be numeric, char, or logical."; `me && 1` and `if me` are `MATLAB:invalidConversion`
  "Conversion to logical from MException is not possible.".
- **`cat` past the second dimension.** `cat(3, me, m2)` is a 1-by-1-by-2 MException array, `cat(4, ...)`
  1-by-1-by-1-by-2; the 0-by-0 double and the 0-by-0 struct are left out (`cat(3, me, [])` is `me`), an
  empty of any other size is a dimension mismatch, and any other class is the constructor's
  `MATLAB:UnableToConvert` refusal. Plain struct arrays join the same way (`cat(3, s1, s2)` is 1-by-1-by-2;
  a 0-by-0 struct with no fields joins as an empty of the model's fields; field names must match). An N-D
  MException or struct array subscripts, compares, squeezes, permutes, reshapes, repeats and deletes as an
  array; `'` and `.'` of one are `MATLAB:transpose:NDArray`; its `getReport`, `rethrow`, `throwAsCaller` and
  `addCause` are ADR 0399's `MATLAB:class:RequireScalar`. Here `cat` past the second dimension refused every
  struct array.
- **A linear pick's shape.** `x(k)` with one subscript takes R2025b's numeric rule for a struct, MException
  or object array: when `x` has one dimension that is not 1 and the subscript has at most one, the picks lie
  along `x`'s dimension (`s(1:0)` of a row is 1-by-0, of a column 0-by-1, `s([1 2]')` of a row 1-by-2);
  otherwise they take the subscript's shape (`m(1:0)` of a matrix is 1-by-0, `m(zeros(0, 1))` 0-by-1, `s([])`
  0-by-0, `m(ones(1, 1, 2))` 1-by-1-by-2). A logical mask is read as `find` of it: a 1-by-N row mask picks a
  row, any other mask a column, and a scalar `false` 0-by-0. Here every empty pick of a struct array was
  0-by-0 and a matrix's picks were a row whatever the subscript's shape.
- **The conversion refusal's class.** `[groot, me]` (a handle first) is `MATLAB:invalidConversion`
  "Conversion to matlab.ui.Root from MException is not possible."; `[me, groot]` is the constructor's
  `MATLAB:UnableToConvert` "The following error occurred converting from matlab.ui.Root to MException:"; the
  same for an axes (`matlab.graphics.axis.Axes`), through `horzcat`, `vertcat` and `cat(3, ...)`. Writing a
  handle into an MException array, `a(2) = groot`, is `MATLAB:UnableToConvert` "Unable to perform assignment
  because value of type 'matlab.ui.Root' is not convertible to 'MException'.", a number, char or struct
  likewise with its own class. Any empty of another class beside an MException is left out of a bracket
  (`[me, zeros(1, 0)]`, `[me, {}]`, `[me, '']` and `[me, struct([])]` are `me`). Here the handle was named
  `double`, the empties other than `[]` were refused and a number written into an MException array made a
  struct.
- **`nargin` and `nargout`.** By name, `throw`, `throwAsCaller`, `getReport`, `addCause`, `addCorrection`,
  `MException` and `MException.last` are `MATLAB:narginout:notValidMfile` "Not a valid MATLAB file."; through
  a handle, `@throw` and the other methods are `MATLAB:narginout:functionDoesnotExist` "Function throw does
  not exist."; `rethrow` is a function (nargin 1, nargout 0 by name and by handle) and `@MException` answers
  -1 for both. Here `throw` and `throwAsCaller` answered 0 (ADR 0399's Consequences said R2025b refuses
  `rethrow`; it does not) and the other methods answered their catalog counts.

## Decision

### Equality and the operators (`JgsBuiltins.ExceptionLeftovers.cs`, `Interpreter.cs`, `Interpreter.LogicalOperands.cs`)

In MATLAB code `ApplyBinary` sends any operator with an MException on either side to a separate early block:
`==` and `~=` go to `ExceptionEquality`, which follows the rules above and compares two elements with
`SameException` (`JgsStdlib.DeepEquals` per property); every other operator throws `ExceptionOperandRefusal`.
`MatlabNotOperand` asks the same refusal first, and `RefuseLogicalConversion` names `MException` for an
MException.

### cat past the second dimension (`Interpreter.BracketVerbs.cs`, `Interpreter.ExceptionArrays.cs`, `Interpreter.StructCatAlong.cs`, `Interpreter.Structs.cs`)

`cat`'s wrapper reads two new early cases before ADR 0390's struct block: a dimension past 2 with an
MException among the pieces goes to `ExceptionCatAlong` (empties become empty MException arrays of their
size, a leading graphics handle is `ExceptionToHandleRefusal`, any other class the constructor's refusal, then
`StructCatAlong` and the class kept), and a dimension past 2 over plain structs and double empties goes to
`StructCatAlong` through `StructCatPieces`, which gives a double empty or a fieldless 0-by-0 struct the
model's fields. `ConcatenateStructs`' N-D branch takes MException pieces, so `[nd nd]` of an N-D MException
array is N-D. The transpose evaluator refuses an N-D struct or MException array with `NdTransposeRefusal`.

### The pick shape (`Interpreter.StructPickShape.cs`, `Interpreter.Structs.cs`)

`LinearPickShape(targetDims, index, count)` is R2025b's rule; `IndexStructElements`' one-subscript road uses
it in MATLAB code when the subscript is an array, so a struct, MException or object array's pick (object
arrays index through the same road) takes its shape. A scalar subscript is untouched.

### The bracket and the refusals (`Interpreter.ExceptionArrays.cs`, `JgsBuiltins.Errors.cs`, `Interpreter.Structs.cs`)

`ExceptionTakesBracket` decides the MException road: the first piece that is not an empty of another class
is an MException or a function handle. `ConcatenateExceptions` leaves out `IsEmptyBesideException` pieces
and refuses a leading graphics handle. `ConversionClassOf` names a minted graphics handle's class
(`GraphicsClassOfHandle`, through the handle registry) in `ExceptionConversionRefusal`;
`AssignIntoStruct` refuses a value that is not an MException written into an MException array with
`ExceptionAssignmentRefusal`.

### nargin and nargout (`JgsBuiltins.Eval.cs`)

`DeclaredArgumentCount` asks `ExceptionMethodCountRefusal` after the by-name lookup (a name that resolves to
no function or to a built-in) and in the named-handle branch, and answers -1 for `@MException`.

## Consequences

- New parity fixture `oi375_mexception_leftovers` (442 rows from R2025b 25.2, one divergence, packed and
  boxed) with the helper class `Oi375Obj`, and new `MExceptionLeftoversOi375Tests` (each road in both value
  lanes).
- `nargout('throw')` and `nargout('throwAsCaller')` now refuse as R2025b does; ADR 0399's Consequences line
  that they answer 0 is superseded. `nargout('rethrow')` stays 0.
- A struct array's empty or shaped pick changes size in MATLAB code (`s(1:0)` of a row was 0-by-0, now
  1-by-0); code that tested `isequal(size(s(1:0)), [0 0])` sees R2025b's answer. The JGraph dialect is
  unchanged.

## Divergences

- **The hidden `arguments` of an MException.** R2025b's `eq` also compares the values an MException was
  made from (`MException('a:b', 'x %d', 1) == MException('a:b', 'x 1')` is false); this build keeps only the
  formatted message, so they compare equal. Row `eq_args_text` is `div=ADR0405`.

## Still open

- **`me == strings(0)`** is a 1-by-1 false in R2025b (a string empty is not an empty to its `eq`); it is a
  0-by-0 logical here, as for the other empties. Not in the fixture.
- **The numeric engine's own pick shapes.** `x([1; 1])` of a scalar, `d(false)`, `m(false)`,
  `m(ones(1, 1, 2))`, `zeros(1, 1, 2)(1:0)` and `cell(false)` take another shape here than in R2025b; object
  arrays index through a numeric stand-in, so their mask and page picks follow it (`omat(ones(1, 1, 2))` is
  1-by-2 here, 1-by-1-by-2 in R2025b). Another lane's area; the fixture leaves that one row out.
- **`nargin('error')`** is -1 in R2025b and -2 here (read from the catalog's `error(message, args...)`); the
  fixture leaves it out.
- **Plain struct operators.** `s == s`, `s < 1` and `~s` are `MATLAB:math:mustBeNumericCharOrLogical` in
  R2025b and answer or refuse otherwise here.
- **`transpose(snd)`** in function form is not refused for an N-D struct array.
- **`cell2mat`** of an N-D cell of MExceptions, `[table, me]`'s identifier, `[1, groot, me]`
  (`CannotConvertDoubleToHandle` in R2025b) and a figure's whole-number handle, which is still named `double`.
- **The parser's syntax-error wording** (item 375 part 6): needs the parser's messages, ADR 0399's divergence.
