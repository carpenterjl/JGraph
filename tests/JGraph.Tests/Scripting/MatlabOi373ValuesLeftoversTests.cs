using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 373 (ADR 0410): the values leftovers after ADR 0402, each measured in R2025b first (probes p11b1 to
/// p11b7; the parity fixture <c>oi373_values_leftovers</c> holds the full matrices). A literal's separators read as
/// R2025b reads them (<c>[;]</c> and <c>[,]</c> are <c>[]</c>), <c>T.Row = []</c> removes a table's row names, an
/// empty written into a char array is <c>char</c>'s empty of it, and an empty char row written into a string or a
/// time is one empty text.
/// </summary>
[Collection("JG facade")]
public class MatlabOi373ValuesLeftoversTests : IDisposable
{
    private readonly RecordingScriptOutput _output = new();

    public MatlabOi373ValuesLeftoversTests() => JG.Reset();

    public void Dispose() => JG.Reset();

    private Task<ScriptRunResult> RunMatlab(string code) =>
        new MatlabScriptEngine().RunAsync(code, new ScriptContext(_output, static (_, _) => { }), default);

    private static object Scalar(ScriptRunResult result, string name)
    {
        object? raw = Assert.Single(result.Variables, v => v.Name == name).RawValue;
        return raw switch
        {
            double[] { Length: 1 } numbers => numbers[0],
            string[] { Length: 1 } texts => texts[0],
            _ => raw!,
        };
    }

    private static string Text(ScriptRunResult result, string name) => Assert.IsType<string>(Scalar(result, name));

    private static double Number(ScriptRunResult result, string name) => Assert.IsType<double>(Scalar(result, name));

    /// <summary>The identifier the statement fails with, or "ok" when it runs.</summary>
    private async Task<string> IdentifierOf(string statement)
    {
        ScriptRunResult result = await RunMatlab($"id = 'ok'; try; {statement} catch err; id = err.identifier; end");
        Assert.True(result.Success, result.Message);
        return Text(result, "id");
    }

    private static Expr MatlabExpression(string source) =>
        Assert.IsType<ExprStmt>(Assert.Single(Parser.Parse(source, sourceId: "", JgsDialect.Matlab))).Expression;

    // --- the parser ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("[;]")]
    [InlineData("[,]")]
    [InlineData("[;;]")]
    [InlineData("[,;]")]
    [InlineData("[;,]")]
    [InlineData("[ ; ]")]
    [InlineData("[,;,]")]
    [InlineData("[\n;\n]")]
    public void ASeparatorAloneIsTheEmptyBracket(string source)
    {
        ArrayLiteral literal = Assert.IsType<ArrayLiteral>(MatlabExpression(source));
        Assert.Empty(literal.Elements);
    }

    [Theory]
    [InlineData("{;}")]
    [InlineData("{,}")]
    [InlineData("{;,}")]
    public void ASeparatorAloneIsTheEmptyCell(string source)
    {
        CellLiteral literal = Assert.IsType<CellLiteral>(MatlabExpression(source));
        Assert.Single(literal.Rows);
        Assert.Empty(literal.Rows[0]);
    }

    [Theory]
    [InlineData("[1;;2]", 2, 1)]
    [InlineData("[1 2;;3 4]", 2, 2)]
    [InlineData("[1;,2]", 2, 1)]
    [InlineData("[1, ;2]", 2, 1)]
    [InlineData("[1 ,; 2]", 2, 1)]
    [InlineData("[;1;2]", 2, 1)]
    [InlineData("[1,\n2]", 2, 1)]
    [InlineData("[1, 2,\n3, 4]", 2, 2)]
    public void ARunOfSeparatorsIsOneRowBreak(string source, int rows, int width)
    {
        MatrixLiteral literal = Assert.IsType<MatrixLiteral>(MatlabExpression(source));
        Assert.Equal(rows, literal.Rows.Count);
        Assert.All(literal.Rows, row => Assert.Equal(width, row.Count));
    }

    [Theory]
    [InlineData("[;1]")]
    [InlineData("[,1]")]
    [InlineData("[ ,1]")]
    [InlineData("[1, ...\n2]")]
    public void LeadingSeparatorsAndContinuationsKeepOneRow(string source)
    {
        Expr expression = MatlabExpression(source);
        IReadOnlyList<Expr> elements = expression is ArrayLiteral flat ? flat.Elements : Assert.Single(Assert.IsType<MatrixLiteral>(expression).Rows);
        Assert.InRange(elements.Count, 1, 2);
    }

    [Theory]
    [InlineData("[1,,2]")]
    [InlineData("[,,]")]
    [InlineData("[1 , , 2]")]
    [InlineData("[1;,,2]")]
    [InlineData("c{1,\n2}")]
    public void TwoCommasInARowAreAParseError(string source) =>
        Assert.ThrowsAny<JgsSyntaxException>(() => Parser.Parse(source, sourceId: "", JgsDialect.Matlab));

    [Fact]
    public void JgsKeepsItsOwnLiteralsButTakesARunOfRowBreaks()
    {
        // A leading separator stays a JGS parse error; [1;;2] no longer drops its last element.
        Assert.ThrowsAny<JgsSyntaxException>(static () => Parser.Parse("[;1]", sourceId: ""));
        MatrixLiteral rows = Assert.IsType<MatrixLiteral>(
            Assert.IsType<ExprStmt>(Assert.Single(Parser.Parse("[1;;2]", sourceId: ""))).Expression);
        Assert.Equal(2, rows.Rows.Count);
    }

    [Fact]
    public async Task EmptySeparatorLiteralsRunAndDelete()
    {
        ScriptRunResult result = await RunMatlab(
            "a = [;]; b = [,]; c = {;}; x = 1:3; x(2) = [;]; m = [1, 2,\n3, 4]; "
            + "na = numel(a); nb = numel(b); nc = numel(c); nx = numel(x); rm = size(m, 1); ca = class(a); cc = class(c);");
        Assert.True(result.Success, result.Message);
        Assert.Equal(0, Number(result, "na"));
        Assert.Equal(0, Number(result, "nb"));
        Assert.Equal(0, Number(result, "nc"));
        Assert.Equal(2, Number(result, "nx"));
        Assert.Equal(2, Number(result, "rm"));
        Assert.Equal("double", Text(result, "ca"));
        Assert.Equal("cell", Text(result, "cc"));
    }

    // --- a table's row names ---------------------------------------------------------------------------------

    [Fact]
    public async Task TheRowLiteralRemovesTheRowNames()
    {
        ScriptRunResult result = await RunMatlab(
            "t = table([1;2], 'RowNames', {'a';'b'}); t.Row = []; n = numel(t.Properties.RowNames); w = width(t); "
            + "u = table([1;2], 'RowNames', {'a';'b'}); u.Row = {'c'; 'd'}; first = u.Properties.RowNames{1}; "
            + "v = table([1;2], 'RowNames', {'a';'b'}); v.Row{2} = 'z'; second = v.Properties.RowNames{2}; "
            + "p = table([1;2], 'RowNames', {'a';'b'}); p.Properties.RowNames = strings(0); np = numel(p.Properties.RowNames);");
        Assert.True(result.Success, result.Message);
        Assert.Equal(0, Number(result, "n"));
        Assert.Equal(1, Number(result, "w"));
        Assert.Equal("c", Text(result, "first"));
        Assert.Equal("z", Text(result, "second"));
        Assert.Equal(0, Number(result, "np"));
    }

    [Theory]
    [InlineData("t.Row = {};", "MATLAB:table:RowDimensionMismatch")]
    [InlineData("E = []; t.Row = E;", "MATLAB:table:RowDimensionMismatch")]
    [InlineData("t.Row = [1; 2];", "MATLAB:table:InvalidRowNames")]
    [InlineData("t.Row = {'a'; 'a'};", "MATLAB:table:DuplicateRowNames")]
    [InlineData("t.Row(1) = [];", "MATLAB:table:NestedSubscriptingWithDotRowsDeletion")]
    [InlineData("t = setfield(t, 'Row', []);", "MATLAB:table:RowDimensionMismatch")]
    [InlineData("t.Properties.RowNames = [];", "MATLAB:table:InvalidRowNames")]
    [InlineData("t.Properties.RowNames = cell(1, 0);", "MATLAB:table:IncorrectNumberOfRowNames")]
    [InlineData("t.Properties.RowNames = {'a'; ''};", "MATLAB:table:InvalidRowNames")]
    public async Task RowNameWritesAreCheckedInR2025bsOrder(string statement, string identifier) =>
        Assert.Equal(identifier, await IdentifierOf("t = table([1;2], 'RowNames', {'a';'b'}); " + statement));

    [Fact]
    public async Task ATimetablesRowTimesCannotBeRemoved() =>
        Assert.Equal("MATLAB:timetable:CannotRemoveRowTimes",
            await IdentifierOf("tt = timetable(seconds([1;2]), [1;2]); tt.Time = [];"));

    // --- empty sizes -------------------------------------------------------------------------------------------

    [Fact]
    public async Task AnEmptyStringOrTimeIntoACharIsCharsEmptyOfIt()
    {
        ScriptRunResult result = await RunMatlab(
            "m1 = ''; try; x = 'abc'; x(1, 2) = strings(0); catch e; m1 = e.message; end; "
            + "m2 = ''; try; x = 'abc'; x(1, 2) = seconds([]); catch e; m2 = e.message; end; "
            + "m3 = ''; try; x = 'abc'; x(1, 2) = strings(1, 0); catch e; m3 = e.message; end; "
            + "s = mat2str(size(char(strings(0)))); z = mat2str(size(strings(2, 3, 0)));");
        Assert.True(result.Success, result.Message);
        Assert.EndsWith("the size of the right side is 0-by-0-by-0.", Text(result, "m1"));
        Assert.EndsWith("the size of the right side is 0-by-0.", Text(result, "m2"));
        Assert.EndsWith("the size of the right side is 1-by-0-by-0.", Text(result, "m3"));
        Assert.Equal("[0 0 0]", Text(result, "s"));
        Assert.Equal("[2 3 0]", Text(result, "z"));
    }

    [Fact]
    public async Task AnEmptyCharRowIntoAStringOrTimeIsOneEmptyText()
    {
        ScriptRunResult result = await RunMatlab(
            "x = [\"a\" \"b\" \"c\"]; x(2) = char(zeros(1, 0)); s = strlength(x(2)); n = numel(x); "
            + "d = seconds(1:3); d(2) = char(zeros(1, 0)); md = double(isnan(d(2))); "
            + "c = categorical({'a' 'b'}); c(2) = char(zeros(1, 0)); uc = double(isundefined(c(2))); "
            + "w = [\"a\" \"b\"]; w{2} = char(zeros(1, 0)); ws = strlength(w(2));");
        Assert.True(result.Success, result.Message);
        Assert.Equal(3, Number(result, "n"));
        Assert.Equal(0, Number(result, "s"));
        Assert.Equal(1, Number(result, "md"));
        Assert.Equal(1, Number(result, "uc"));
        Assert.Equal(0, Number(result, "ws"));
        Assert.Equal("MATLAB:matrix:singleSubscriptNumelMismatch", await IdentifierOf("x = [\"a\" \"b\"]; x(2) = char(zeros(2, 0));"));
        Assert.Equal("MATLAB:calendarDuration:InvalidAssignment", await IdentifierOf("x = calmonths(1:3); x(2) = char(zeros(1, 0));"));
    }

    [Fact]
    public void JgsKeepsALineBreakAfterACommaInsignificant()
    {
        // The MATLAB lexer's new row break after a comma is not JGS's: there [1, 2,\n3] is one list of three.
        ArrayLiteral list = Assert.IsType<ArrayLiteral>(
            Assert.IsType<ExprStmt>(Assert.Single(Parser.Parse("[1, 2,\n3]", sourceId: ""))).Expression);
        Assert.Equal(3, list.Elements.Count);
    }
}
