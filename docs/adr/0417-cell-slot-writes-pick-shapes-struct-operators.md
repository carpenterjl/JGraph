# ADR 0417 — A write through a cell slot a variable names keeps what the slot holds, linear picks take R2025b's shape for a scalar, a lone false and pages, a plain struct has no operators, and the MException and nargin leftovers of ADR 0405

## Status

Accepted, 2026-12-08. Open item 383, and open item 384's indexing, struct-operator and MException parts
that need no parser rewrite (chips wave 12, lane 12A). The parser's syntax-error wording, its empty
identifier and `File:` naming the bare file, and `eq_args_text` stay as they are (div rows); a figure's
handle named as a figure in conversion refusals stays open (below).

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`): probes `r383`
(a script and a function doing the same writes), `p384`, `p384b`, `p384c`, `p384d` and `pnargin` in the
lane's scratch folder, one line per case in both engines and diffed, and the fixture itself.

- **`p{c}.A = v` and `p{c}.A.B = v`.** In MATLAB code, a write past a cell slot named by anything but a
  number literal - a variable, `c - 1 + 1`, `cc{1}`, two subscripts, a mask - replaced what the slot held
  with a new struct: `p{c} = uipanel(g); p{c}.Layout.Row = 1` left a struct in `p{c}` (R2025b sets the
  panel's row), and the same for a handle object, a value object, a struct (its other fields lost), a
  datetime (`p{c}.Year = 2001`), a field's cell (`w.list{c}.A.B`) and a nested cell (`p{c}{c}.A.B`), in a
  script and in a function alike; `p{2}.A.B` worked. The chip's "inside a function works" did not hold
  in this build. The cause was the composite-write walk (ADR 0167's get, modify, set), which reads a
  level only where a peek sees it without running anything: a brace's slot only under a literal number,
  so any other subscript was taken for a slot that does not exist yet, and the level was created from
  nothing and stored over the slot. R2025b writes into the slot that is there; an empty slot (`[]`)
  still starts a struct (`p{c + 1}.A.B = 8` on `cell(1, 3)` makes a struct, measured). With two
  subscripts the ordinary roads refused a value object even under literals (`p{2, 1}.N = 7`: "Cannot
  set a field on a Oi383V"), where R2025b writes it.
- **The numeric engine's and a cell's linear picks.** R2025b's rule (ADR 0405's `LinearPickShape`)
  holds for numbers, cells and object arrays too: a scalar's picks take the subscript's shape (`x([1;
  1])` is 2-by-1, `x(zeros(0, 1))` 0-by-1, `x(ones(1, 1, 2))` 1-by-1-by-2), a lone `false` picks a
  0-by-0 from anything (`d(false)`, `m(false)`, `z(false)`, `c(false)`), an N-D subscript keeps its
  pages (`m(ones(1, 1, 2))`, `c(ones(1, 1, 2))`), and an N-D array with one dimension that is not 1
  picks along it (`zeros(1, 1, 2)` gives `(1:0)` 1-by-1-by-0, `(1:2)` and `([1; 2])` 1-by-1-by-2). Here
  the two-dimensional rule made each of those a row or a column, and an object array, which indexes
  through a numeric stand-in, followed it (`omat(ones(1, 1, 2))` was 1-by-2). In the boxed value lane
  only, an empty pick out of a logical array (`L(1:0)`, `L([])`) came back double; the packed lane kept
  logical.
- **A plain struct's operators.** `s == s`, `s ~= 1`, `s < 1`, `1 > s`, `s <= s`, `s >= 1`, `s + 1`, `1 -
  s`, `s * 2`, `s .* 2`, `s / 2`, `2 \ s`, `s ^ 2`, `s .^ 2`, `s & true`, `s | 1`, `s == 'a'`, `s ==
  {1}`, `s == []`, `s == int8(1)`, `s == @sin`, `s == obj`, `[s s] == [s s]`, `struct([]) ==
  struct([])` and the function forms (`eq`, `ne`, `lt`, `plus`, `xor`) are
  `MATLAB:math:mustBeNumericCharOrLogical` "Invalid data type. Argument must be numeric, char, or
  logical." (`~s`, `-s`, `not` and `uminus` already were, ADR 0408). Beside a string the string's
  comparison speaks (`s == "a"`, `s ~= "a"`, `s < "a"`, `s == ["a" "b"]`: `MATLAB:string:ComparisonNotDefined`
  "Comparison between struct and string is not supported.", `"a" == s` names them the other way); beside a
  datetime the datetime's (`s == dt`, `s ~= dt`, `s < dt`: `MATLAB:datetime:InvalidComparison` "Comparison
  is not defined between struct and datetime arrays."), and `s == hours(1)` the duration's. An MException
  beside a struct keeps ADR 0405's `eq` (a false). Here `s == s` answered true, `s == 1` false, and the
  rest refused in this build's own words without an identifier.
- **`transpose(snd)`** of an N-D struct or MException array, and `ctranspose`, are ADR 0405's
  `MATLAB:transpose:NDArray`; here the function forms answered the array unchanged.
- **`cell2mat` of MExceptions** joins them as cell2mat.m does (`{me, m2}` is a 1-by-2 MException array,
  `reshape({me, m2, me, m2}, 1, 2, 2)` a 1-by-2-by-2 one); here it answered a double.
- **A table bracket's identifier.** `[t, me]`, `[t, 5]`, `[t, s]`, `horzcat(t, me)` and `cat(2, t, me)` are
  `MATLAB:table:horzcat:InvalidInput`; `[t; me]`, `[t; 5]`, `vertcat(t, me)` and `cat(1, t, me)`
  `MATLAB:table:vertcat:InvalidInput`. The message was right, the identifier empty.
- **A double beside a graphics handle in an MException bracket.** `[1, groot, me]`, `[groot, 1, me]`, `[1;
  groot; me]`, `[2.5, groot, me]`, `horzcat(1, groot, me)` and `cat(3, 1, groot, me)` are
  `MATLAB:graphics:CannotConvertDoubleToHandle` "Cannot convert double value 1 to a handle" (2.5 for the
  2.5); `['a', groot, me]` is `MATLAB:invalidConversion` "Conversion to matlab.ui.Root from char is not
  possible."; a whole number that names a live figure converts, so `[double(f), ax, me]` names the axes'
  class and `[double(f), groot, me]` the root's. Here the double was the MException constructor's refusal.
- **A string array beside an MException** is one value to its `eq`: `me == strings(0)`, `me ==
  strings(0, 1)`, `me == ["a" "b"]`, `me == strings(2, 2)`, `"a" == me` and `strings(0) == me` are a 1-by-1
  false (`~=` true), `MException.empty == "a"` a 0-by-0, and `[me m2] == "a"`, `== strings(1, 2)` or `~=
  strings(0)` are `MATLAB:dimagree`. Here a string empty refused and a string row compared element by
  element.
- **`nargin` of builtins.** `nargin('error')` is -1 in R2025b (-2 here, from the catalog's `error(message,
  args...)`). Of 225 common names measured by name, 101 answered another number than the catalog's
  (`zeros` -1 for 2, `max` 4 for 1, `sum` 4 for 2, `datetime` -2 for 6, ...); `nargin(@error)` and
  `nargin(@zeros)` answer as the names do. Five R2025b answers here are refusals (`nan`, `inf`, `pi`,
  `newline`, `keyboard` are no function to this build's lookup) and two R2025b refusals answer here
  (`nargin('string')` is `notValidMfile`, `nargin('validateattributes')` `MATLAB:narginout:doesNotApply`).

## Decision

### The walk reads a slot any inert subscript names (`Interpreter.Composite.cs`)

`ClassifyLevel`'s brace case asks `InertCellSlot` after the literal peek: when every subscript is inert
(`AllInert`: it runs no script code, so reading it here and again on the writing road cannot be told
apart), the subscripts are read over the cell's positions (`IndexInto` of a position grid, so `end`,
several subscripts and a mask name what they name on any read) and the one slot they name is the
level. With one subscript the walk goes on through it, as it does after a literal; with several the
slot's value is copied into the scratch slot, the rest of the path is written there, and the value is
put back whole through the ordinary `p{c, k} = v` (`LevelKind.Create` with a start), since the ordinary
roads write through one subscript only. An empty slot, a slot past the end and a subscript that may
run code keep the roads they had. MATLAB code only (the JGS dialect has no `p{c}.f` form).

### The pick shape (`Interpreter.StructPickShape.cs`, `Interpreter.cs`)

`MatlabLinearPickShape(result, target, index)` puts a gathered pick in `LinearPickShape`'s shape in
MATLAB code when the target is a scalar, the subscript a lone logical, or either is N-D - the cases
where the two-dimensional rule differs - and leaves every other pick as it was. `GatherOrIndex` became
a wrapper over the unchanged `GatherOrIndexCore` that asks it for an array or logical subscript, the
cell paren read asks it after its `OrientGather`, and `IndexIntoCore`'s affine road (ADR 0159) is not
taken for an N-D array in MATLAB code, so its pages reach the general gather. An empty pick out of a
boxed logical array is made a boxed logical empty of its shape.

### Struct operators (`JgsBuiltins.IndexingLeftovers384.cs`, `Interpreter.cs`)

`ApplyBinary` asks `PlainStructOperandRefusal` in MATLAB code right after ADR 0405's MException block:
for the arithmetic, relational and elementwise logical operators with a plain struct (class `struct`:
no tagged stand-in, keyed collection, interpolant, handle or calendarDuration, and `class` answers
`struct`) on either side it answers the string's or
the time's comparison refusal beside a string or a datetime (or a duration under `==`), nothing beside
another class with operators of its own (a table, categorical, calendarDuration, object, .NET value or
a non-plain struct), and the refusal otherwise.

### MException leftovers

- `transpose`/`ctranspose`'s wrapper (`JgsBuiltins.Rearranged.cs`) refuses an N-D struct or MException
  array with `NdTransposeRefusal` before the position gather, as a separate early block.
- `cell2mat`'s MATLAB wrapper (`Interpreter.BracketVerbs.cs`) sends a non-empty cell of nothing but
  MExceptions to `CellContentsChecked`, and `JoinAlongDimension` joins MExceptions past the second
  dimension with `ExceptionCatAlong`.
- `ConcatenateTables` (`Interpreter.TableConcat.cs`) gives its refusal `TableBracketRefusalId`: horzcat's
  for a row holding a table, vertcat's for a row without one (which R2025b joins by its own class first).
- `ConcatenateExceptions` and `ExceptionCatAlong` ask `RefuseDoubleBesideHandle` first: it walks the
  pieces up to the first MException and refuses a double meeting a minted graphics handle, a char
  before one, and converts a whole number naming a live figure; with a handle seen before the
  MException it is ADR 0405's `ExceptionToHandleRefusal`. Any other class keeps ADR 0405's road.
- `ExceptionEquality` treats a string array as one value (an early block).

### nargin (`JgsBuiltins.Eval.cs`, `JgsBuiltins.IndexingLeftovers384.cs`)

`DeclaredArgumentCount` reads `MeasuredMatlabInputCounts` in MATLAB code before the catalog: the 101
names whose R2025b count was measured and differed. Every other name keeps the catalog's count (ADR
0124's divergence, narrowed).

## Consequences

- New parity fixture `oi383_384_indexing_leftovers` (210 rows from R2025b 25.2, packed and boxed) with
  helper classes `Oi383Handle` and `Oi383Value`, and new `IndexingLeftoversOi383Tests` (each road in both
  value lanes).
- `oi377_grid_leftovers` writes its row of panels and buttons through `p{c}` directly again (lane 11G
  had used a temporary for this bug); R2025b re-recorded the same 257 rows.
- A script that compared structs with `==` (or added to one) in MATLAB code now stops with R2025b's
  refusal; `isequal` is the comparison. The JGS dialect is unchanged.
- A pick of a scalar, a lone `false` and an N-D pick change shape in MATLAB code; a script that tested
  `size(x(false))` sees 0-by-0.
- `nargin` of the 101 measured builtins answers R2025b's number in MATLAB code.

## Divergences

None added.

## Still open

- **A figure's handle in a conversion refusal** is named `double` (`[f, me]`, `[me, f]`, `a(2) = f`;
  R2025b names `matlab.ui.Figure`): a figure here is its number (`class(figure)` is `double` in this
  build), so `[1, me]` and `[f, me]` cannot be told apart without a figure value of its own.
- **`[groot, 1]` and `[1, groot]` without an MException** join as doubles here; R2025b refuses them as it
  refuses `[1, groot, me]` (the graphics bracket's road, not measured further).
- **`[t, me, t]` and `[t, t; me, me]`** are `MATLAB:table:DuplicateVarNames` in R2025b (it joins the tables
  first); here the first is the InvalidInput refusal and the second has no identifier.
- **`s + "a"`, `s + dt`** keep this build's words (R2025b: `MATLAB:invalidConversion` "Conversion to string
  from struct is not possible.", `MATLAB:datetime:AdditionNotDefined`); `s == categorical(...)` names the
  classes the other way round; `any(s)` refuses in this build's words (R2025b `MATLAB:any:wrongInput`).
- **`cat(3, {me}, {m2})`**, a cell joined past the second dimension, is refused here ("cat along dimension 3
  joins numeric arrays"); `cell2mat` of an N-D cell made by `reshape` works.
- **`nargin`** of `nan`, `inf`, `pi`, `newline` and `keyboard` (R2025b -1, -1, 0, 0, 0) is refused here,
  `nargin('string')` and `nargin('validateattributes')` answer here where R2025b refuses, and the names
  not measured keep the catalog's count.
- **The parser's syntax-error wording**, its empty identifier and `File:` naming the bare file (item 375
  part 6, ADR 0399's divergence), and **`eq_args_text`** (ADR 0405's divergence) are unchanged.
