using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 366 (ADR 0402): the values and time leftovers after ADR 0392, each measured in R2025b first
/// (probes p10b1 to p10b7; the parity fixture <c>oi366_values_time_leftovers</c> holds the full matrices).
/// A paren write deletes by its text in the MATLAB dialect, not by its value; a time refuses an integer, a
/// single, and the logicals and chars R2025b refuses, in the time class's words; a datetime's year may be
/// any size; a table's dot read of a name it does not have is R2025b's sentence.
/// </summary>
[Collection("JG facade")]
public class MatlabOi366ValuesTimeTests : IDisposable
{
    private readonly RecordingScriptOutput _output = new();

    public MatlabOi366ValuesTimeTests() => JG.Reset();

    public void Dispose() => JG.Reset();

    private Task<ScriptRunResult> RunMatlab(string code) =>
        new MatlabScriptEngine().RunAsync(code, new ScriptContext(_output, static (_, _) => { }), default);

    private Task<ScriptRunResult> RunJgs(string code) =>
        new JgsScriptEngine().RunAsync(code, new ScriptContext(_output, static (_, _) => { }), default);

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

    [Fact]
    public async Task OnlyADeletionLiteralDeletes()
    {
        // The literal [] and '' (and their bracketed spellings) delete; an empty value is a count mismatch.
        ScriptRunResult result = await RunMatlab(
            "a = 1:3; a(2) = []; b = 1:3; b(2) = ''; c = 1:3; c(2) = ([]); d = {1, 2, 3}; d(2) = []; "
            + "na = numel(a); nb = numel(b); nc = numel(c); nd = numel(d);");
        Assert.True(result.Success, result.Message);
        Assert.Equal(2, Number(result, "na"));
        Assert.Equal(2, Number(result, "nb"));
        Assert.Equal(2, Number(result, "nc"));
        Assert.Equal(2, Number(result, "nd"));

        Assert.Equal("MATLAB:matrix:singleSubscriptNumelMismatch", await IdentifierOf("x = 1:3; x(2) = zeros(0, 0);"));
        Assert.Equal("MATLAB:matrix:singleSubscriptNumelMismatch", await IdentifierOf("x = 1:3; e = []; x(2) = e;"));
        Assert.Equal("MATLAB:matrix:singleSubscriptNumelMismatch", await IdentifierOf("x = 1:3; x(2) = int8([]);"));
        Assert.Equal("MATLAB:matrix:singleSubscriptNumelMismatch", await IdentifierOf("x = 1:3; [x(2), y] = deal([], 1);"));
        Assert.Equal("MATLAB:subsdeldimmismatch", await IdentifierOf("x = 1:3; x(5) = [];"));
        Assert.Equal("MATLAB:index_assign_element_count_mismatch", await IdentifierOf("x = sparse(1:3); x(2) = zeros(0, 0);"));
        Assert.Equal("MATLAB:table:EmptyAssignmentToVariableRows", await IdentifierOf("t = table((1:3)'); t.Var1(2) = [];"));
    }

    [Fact]
    public async Task SubsasgnAndAJgsSessionStillDeleteByValue()
    {
        // subsasgn reads the value (R2025b: a 0-by-0 double deletes there), and JGS keeps its value rule.
        ScriptRunResult viaSubsasgn = await RunMatlab("x = subsasgn(1:3, substruct('()', {2}), zeros(0, 0)); n = numel(x);");
        Assert.True(viaSubsasgn.Success, viaSubsasgn.Message);
        Assert.Equal(2, Number(viaSubsasgn, "n"));

        ScriptRunResult jgs = await RunJgs("let x = [1, 2, 3]; let e = []; x(2) = e; let n = numel(x);");
        Assert.True(jgs.Success, jgs.Message);
        Assert.Equal(2, Number(jgs, "n"));
    }

    [Fact]
    public async Task AColonWriteOfATimeIntoNothingIsItsEmpty()
    {
        ScriptRunResult result = await RunMatlab("x(:) = seconds(1); c = class(x); n = numel(x);");
        Assert.True(result.Success, result.Message);
        Assert.Equal("duration", Text(result, "c"));
        Assert.Equal(0, Number(result, "n"));
        Assert.Equal("MATLAB:matrix:singleSubscriptNumelMismatch", await IdentifierOf("x(:) = seconds([1 2]);"));
    }

    [Fact]
    public async Task ATimeAgainstAnIntegerIsTheTimeClasssRefusal()
    {
        Assert.Equal("MATLAB:calendarDuration:AdditionNotDefined", await IdentifierOf("r = calmonths(3) + int8(0);"));
        Assert.Equal("MATLAB:calendarDuration:SubtractionNotDefined", await IdentifierOf("r = int8(0) - calmonths(3);"));
        Assert.Equal("MATLAB:duration:AdditionNotDefined", await IdentifierOf("r = seconds(3) + int8(0);"));
        Assert.Equal("MATLAB:duration:MatrixDivisionNotDefined", await IdentifierOf("r = seconds(3) / int8(2);"));
        Assert.Equal("MATLAB:datetime:AdditionNotDefined", await IdentifierOf("r = datetime(2020, 1, 1) + single(1);"));
        Assert.Equal("MATLAB:datetime:InvalidComparison", await IdentifierOf("r = datetime(2020, 1, 1) == true;"));
        Assert.Equal("MATLAB:math:mustBeNumericCharOrLogical", await IdentifierOf("r = seconds(3) .^ true;"));

        // What R2025b computes stays computed.
        ScriptRunResult kept = await RunMatlab("r = char(datetime(2020, 1, 1) + true); s = char(seconds(3) * true);");
        Assert.True(kept.Success, kept.Message);
        Assert.Equal("02-Jan-2020", Text(kept, "r"));
        Assert.Equal("3 sec", Text(kept, "s"));
    }

    [Fact]
    public async Task AHugeYearIsReadAndWrittenAsR2025bDoes()
    {
        ScriptRunResult result = await RunMatlab(
            "a = char(datetime(1e10, 1, 1)); b = year(datetime(1e10, 1, 1)); c = char(datetime(-1e6, 1, 1)); "
            + "d = char(datetime(262143, 6, 15)); e = char(datetime(144683, 1, 1)); f = year(datetime(1e7, 1, 1) + calyears(5)); "
            + "g = char(datetime(2020, 120001, 1)); h = double(isinf(datetime(1e298, 1, 1)));");
        Assert.True(result.Success, result.Message);
        Assert.Equal("1.0000e+10 CE", Text(result, "a"));
        Assert.Equal(1e10, Number(result, "b"));
        Assert.Equal("1000000 BCE", Text(result, "c"));
        Assert.Equal("262143 CE", Text(result, "d"));
        Assert.Equal("01-Jan-144683", Text(result, "e"));
        Assert.Equal(10000005, Number(result, "f"));
        Assert.Equal("01-Jan-12020", Text(result, "g"));
        Assert.Equal(1, Number(result, "h"));
    }

    [Fact]
    public async Task ATablesUnknownDotNameIsR2025bsSentence()
    {
        ScriptRunResult result = await RunMatlab(
            "t = table(1, 'DimensionNames', {'R', 'V'}); "
            + "try; r = t.Variables; catch err; a = err.identifier; m = err.message; end; "
            + "u = table(1); try; r = u.nosuch; catch err; b = err.identifier; end; "
            + "try; u.x = []; catch err; c = err.identifier; end; n = size(t.R, 1);");
        Assert.True(result.Success, result.Message);
        Assert.Equal("MATLAB:table:VariablesDimNameNondefault", Text(result, "a"));
        Assert.Contains("use 'V' for this table instead", Text(result, "m"), StringComparison.Ordinal);
        Assert.Equal("MATLAB:table:UnrecognizedVarName", Text(result, "b"));
        Assert.Equal("MATLAB:table:UnrecognizedVarNameDeleting", Text(result, "c"));
        Assert.Equal(0, Number(result, "n"));
    }
}
