# ADR 0410 — A literal's separators read as R2025b reads them, T.Row = [] removes a table's row names, and an empty written into a char array is char's empty of it

## Status

Accepted, 2026-12-06. Open item 373 (chips wave 11, lane 11B): the values parts of ADR 0402's leftovers, but a
heterogeneous `findobj(mc, …)` and a class's hidden members (see Still open). The time-type arithmetic of the same
item is lane 11C's.

## Context

Probes `p11b1` to `p11b7` (about 330 rows, R2025b 25.2, `-noFigureWindows -batch`) ran every row in a function's
`eval` in both engines and were diffed; JGraph's side ran in the MATLAB dialect. R2025b's own sources were read
where a rule needed its order: `tabular/@tabular/dotAssign.m`, `tabular/+matlab/+internal/+tabular/+private/
rowNamesDim.m` and `datatypes/struct/setfield.m`.

- **A literal's separators.** R2025b skips separators before the first element: `[;]`, `[,]`, `[;;]`, `[,;]`,
  `[;,]`, `[ ; ]`, `[,;,]` and the same across line breaks are `[]` (0-by-0 double), `{;}` and `{,}` are `{}`,
  `[;1]`, `[,1]` and `[;,1]` are `1`. A run of separators after an element is one separator: a comma keeps the
  row, any `;` or line break in it starts a new one - `[1;;2]`, `[1;,2]`, `[1, ;2]`, `[1 ,; 2]` are 2-by-1 and
  `[1 2;;3 4]` 2-by-2. A comma straight after a comma is a parse error (`[1,,2]`, `[,,]`, `[1;,,2]`,
  `MATLAB:m_unbalanced_parens`). A line break after a comma is a row break: `[1, 2,` / `3, 4]` is 2-by-2 and
  `{'a',` / `'b'}` 2-by-1; a continuation (`...`) is not. `x(2) = [;]` deletes as `x(2) = []` does. Here every
  leading separator was a parse error, `[1;;2]` silently dropped its `2` (a double advance after the second
  `;`), `[1, ;2]` was a parse error, `[1 ,; 2]` a row, and the lexer swallowed a line break after a comma.
- **A table's row names written by dot.** dotAssign.m sends a dot name equal to the row dimension's to the row
  labels: the literal `[]` (also `[;]`, `([])`) removes them (`removeLabels`); any other value is read as a
  column when it is a vector and must have the table's height (`MATLAB:table:RowDimensionMismatch`, so
  `t.Row = {}`, `''`, `""`, `zeros(0)` and a variable holding `[]` are the height refusal), then goes through
  `setLabels`. `t.Row(1) = []` is `MATLAB:table:NestedSubscriptingWithDotRowsDeletion`; a write into the names
  (`t.Row{1} = 'z'`, `t.Row(2) = {'q'}`) sets the changed list, which a write past the end lengthens with empties.
  `tt.Time = []` on a timetable is `MATLAB:timetable:CannotRemoveRowTimes`. Here `t.Row = v` made a variable
  named `Row` and `t.Row = []` was the height refusal.
- **Row names checked.** rowNamesDim's `validateAndAssignLabels`: a cell of character vectors or a string array,
  each name holding a character that is not white space and none missing, else `MATLAB:table:InvalidRowNames`;
  a 0-by-0 one (`{}`, `strings(0)`) removes the names; the names are trimmed; one for each row, else
  `MATLAB:table:IncorrectNumberOfRowNames` (`cell(1, 0)` included); none twice, else
  `MATLAB:table:DuplicateRowNames` ("Duplicate table row name: 'a'."). `t.Properties.RowNames = []` and `= ''`
  are `InvalidRowNames`. Here `[]` and `cell(1, 0)` removed the names and the refusals were one JGS sentence.
- **setfield and subsasgn on a table.** setfield.m writes `s.(f) = v` with `v` a variable, so
  `setfield(t, 'Row', [])` and `setfield(t, 'Var1', [])` never delete (the height refusal); `subsasgn(t, s, [])`
  deletes as the literal does. Here setfield deleted.
- **Empty sizes.** A value written into a char array is converted by `char` first, so an empty string array is
  `char`'s empty of it, of size `[d1 0 d2 … dn]` without trailing ones (a column `[d1 0]`): `x = 'abc';
  x(1, 2) = strings(0)` names `0-by-0-by-0`, `strings(1, 0)` `1-by-0-by-0`, `strings(0, 0, 0)` `0-by-0-by-0-by-0`;
  an empty duration, datetime, calendarDuration or categorical is the 0-by-0 (`seconds([])` by two subscripts is
  the size refusal, by one the count refusal). `char(strings(0))` is 0-by-0-by-0. `strings(0, 0, 0)`,
  `strings(2, 3, 0)` and `strings([0 0 0])` make N-D string arrays. An empty char of at most one row
  (`char(zeros(1, 0))`, `char(zeros(0, 0))`, `blanks(0)`) written into a string, duration, datetime or categorical
  array is one empty text (`""`, `NaN`, `NaT`, undefined), also by brace into a string; `char(zeros(2, 0))` is two
  and the count refusal; into a calendarDuration it is `InvalidAssignment` as `''` is. `false(0)` into a char is
  `Conversion to char from logical` (already so here).
- **`subsasgn(x, s, v)` with a duration `v`.** R2025b dispatches to the duration class's own `subsasgn`, which
  reads the non-duration `x` with a dot index and fails, empty `v` or not: `subsasgn(1:3, substruct('()', {2}),
  seconds(1))` is `MATLAB:structRefFromNonStruct`, a string `x` `noSuchMethodOrField` for `subsasgnParens`, a
  struct `x` `nonExistentField`. The statement `x(2) = seconds(1)` is `MATLAB:UnableToConvert`.

## Decision

### Separators (`Parser.ParseLiteralRows`, `Parser.SkipSeparatorRun`, `Lexer`)

`ParseLiteralRows` consumes, after each element, one run of separators with `SkipSeparatorRun(out bool rowBreak)`
(`,`, `;`, and a line break in MATLAB), refusing a comma straight after a comma with the parser's own "Expected
an expression" error; a run holding a row break ends the row. In the MATLAB dialect a run before the first
element is skipped. `IsRowSeparator` is gone (its double advance dropped a token). The MATLAB lexer keeps a line
break after a comma inside a bracket (`NewlineIsSignificant`); a continuation still swallows its own. JGS keeps a
leading separator as an error; its `[1;;2]` now keeps the `2`.

### Row names (`Interpreter.Composite.cs`, `JgsBuiltins.RowNameWrites.cs`)

`SetTableMember` sends the row dimension's name (`TableDimensionDot == 0`) to `WithRowNamesWritten` in the MATLAB
dialect: the literal removes the names, a whole value is height-checked as dotAssign.m does, and
`MatlabRowNamesWritten` checks and returns the names. A deletion literal on a timetable's row-times name is
`CannotRemoveRowTimes`. The nested write reads the names (`TableRowNamesValue`), refuses `t.Row(…) = []`, writes
into them and sets them back. `WithTableProperties(…, matlab)` checks `RowNames` with `MatlabRowNamesWritten`.
setfield's three-argument form calls subsasgn's body with `deletesByValue: false`.

### Empty sizes (`Interpreter.EmptyTextWrites.cs`, `JgsBuiltins.EmptyCharShapes.cs`)

`EmptyCharShapeOf` is `char`'s size of an empty string array (`JgsBuiltins.EmptyStringCharShape`), time or
categorical. `AssignIntoCharRow` refuses such a value by two subscripts against a non-empty block
(`RefuseEmptyCharShapeIntoBlock`) before its own roads; `ReconcileWrittenValue` turns it into that empty char for a
char matrix (`EmptyAsCharFor`) and turns an empty char row into `""` for a string, duration, datetime or
categorical target that does not delete (`EmptyCharAsText`; `AssignIntoCategorical` asks it too, and a brace write
into a string array takes the 1-by-0 char as `""`). The calendarDuration refusal of `''` takes a char matrix.
`char` of an empty string array answers `EmptyCharOfShape`; `strings` takes any number of sizes or a size vector.

## Consequences

- New parity fixture `oi373_values_leftovers` (303 rows from R2025b 25.2, packed and boxed) and test class
  `MatlabOi373ValuesLeftoversTests`.
- MATLAB code that wrote `[a, b,` on one line and `c]` on the next now builds two rows, as R2025b does; code that
  relied on the old reading (one row) changes. Brace indexing split after a comma (`c{1,` / `2}`) is a parse error,
  as R2025b's is.
- `t.Row = names` sets a table's row names instead of adding a variable `Row`; `t.Row = []` removes them.
- `setfield(t, name, [])` on a table no longer deletes.

## Divergences

- **`subsasgn(x, s, v)` of a duration `v` into a non-duration `x`** (fixture rows `sa1`, `sa2`): R2025b's dispatch
  to the duration class's `subsasgn` fails on a dot index of `x` (`MATLAB:structRefFromNonStruct`); JGraph writes
  `v` into `x` as the statement `x(2) = v` does and answers its refusal (`MATLAB:UnableToConvert`, or the count).
  R2025b's answer is its implementation reading the wrong argument, not a rule.

## Still open

- **A heterogeneous `findobj(mc, …)`** and a class's hidden members: R2025b answers a `matlab.metadata.MetaData`
  array whose elements keep their own classes (`findobj(?cls, '-regexp', 'Name', '^a')` over a property `a` and a
  method `a2` is a 2-by-1 `matlab.metadata.MetaData`, `r(1)` a `matlab.metadata.Property`, `r(2)` a
  `matlab.metadata.Method`), and a bare `findobj(mc)` is R2025b's own "Cannot form a heterogeneous array" refusal.
  The metadata values here are classed struct arrays with one class name each; a mixed array needs a value type
  of its own (class, size, per-element class on indexing, display, `numel`, concatenation), which is not a small
  change. Left; `FindInMetaclass` still refuses it as `JGraph:findobj:HeterogeneousMetadata`.
- **Non-empty values converted by `char` into a char array** (measured on the way): `x(1, 2) = ["a" "b"]` names
  `1-by-1-by-2`, `x(1, 2) = "zz"` `1-by-2`, `x(1, 2) = seconds(1)` `1-by-5` (`'1 sec'`), and
  `x(1, 2) = categorical({'q'})` writes `'q'`; here the count refusal answers the first three and the categorical
  deletes the element. `char` of a non-empty string row is N-D in R2025b (`char(["a" "b"])` is 1-by-1-by-2).
- `x = ''; x(1, 1) = strings(0)` is R2025b's "indices on the left side are not compatible" refusal; here the
  size refusal against `0-by-0-by-0`.
- The parse errors' wording (`MATLAB:m_unbalanced_parens`, "Invalid expression…") is not R2025b's; the fixture
  prints only that both engines refuse.
