using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 388 (ADR 0413): ADR 0406's empty <c>function_handle</c> carried where it did not reach, each
/// answer measured in R2025b first (probes p12f1 to p12f6; the parity fixture
/// <c>oi388_empty_function_handle</c> holds the full matrix): <c>function_handle.empty</c>, a bracket and
/// <c>cat</c>, <c>repmat</c>, a call and a subscript, <c>feval</c>, a MAT-file save and load, and its text
/// inside a struct field and a cell.
/// </summary>
[Collection("JG facade")]
public class EmptyFunctionHandleOi388Tests : IDisposable
{
    private readonly RecordingScriptOutput _output = new();

    public EmptyFunctionHandleOi388Tests() => JG.Reset();

    public void Dispose() => JG.Reset();

    private Task<ScriptRunResult> RunMatlab(string code) =>
        new MatlabScriptEngine().RunAsync(code, new ScriptContext(_output, static (_, _) => { }), default);

    private static string Text(ScriptRunResult result, string name)
    {
        object? raw = Assert.Single(result.Variables, v => v.Name == name).RawValue;
        return raw switch
        {
            string[] { Length: 1 } texts => texts[0],
            string text => text,
            _ => throw new Xunit.Sdk.XunitException($"{name} is not text: {raw}"),
        };
    }

    /// <summary>What <paramref name="expression"/> answers, as its class and size, or the identifier it fails with.</summary>
    private async Task<string> Describe(string expression)
    {
        ScriptRunResult result = await RunMatlab(
            "G = function_handle.empty; G03 = function_handle.empty(0, 3); G30 = function_handle.empty(3, 0);"
            + " G10 = function_handle.empty(1, 0);"
            + $" try; r = {expression}; d = [class(r) ' ' mat2str(size(r))]; catch err; d = err.identifier; end");
        Assert.True(result.Success, result.Message);
        return Text(result, "d");
    }

    [Theory]
    [InlineData("function_handle.empty", "function_handle [0 0]")]
    [InlineData("function_handle.empty(0, 3)", "function_handle [0 3]")]
    [InlineData("function_handle.empty(0, 2, 3)", "function_handle [0 2 3]")]
    [InlineData("function_handle.empty(0, 0, 0)", "function_handle [0 0 0]")]
    [InlineData("function_handle.empty(1, 1, 0)", "function_handle [1 1 0]")]
    [InlineData("function_handle.empty(0, 1, 1)", "function_handle [0 1]")]
    [InlineData("function_handle.empty(-1, 0)", "function_handle [0 0]")]
    [InlineData("function_handle.empty([0 2])", "function_handle [0 2]")]
    [InlineData("function_handle.empty(2, 2)", "MATLAB:class:emptyMustBeZero")]
    [InlineData("function_handle.empty(0, 1.5)", "MATLAB:NonIntegerInput")]
    [InlineData("function_handle.empty('a')", "MATLAB:class:RequireNumeric")]
    [InlineData("function_handle.empty(0, Inf)", "MATLAB:nonaninf")]
    [InlineData("function_handle.empty(0, [1 2])", "MATLAB:NonScalarInput")]
    [InlineData("function_handle.foo", "MATLAB:subscripting:classHasNoPropertyOrMethod")]
    public async Task FunctionHandleEmptyMakesR2025bsSizes(string expression, string expected) =>
        Assert.Equal(expected, await Describe(expression));

    [Theory]
    [InlineData("[G, G]", "function_handle [0 0]")]
    [InlineData("[G; @sin]", "function_handle [1 1]")]
    [InlineData("[G, zeros(1, 0)]", "function_handle [1 0]")]
    [InlineData("[G01_, G10]", "function_handle [0 0]")]
    [InlineData("[G03]", "function_handle [0 3]")]
    [InlineData("[G03; G30]", "function_handle [0 0]")]
    [InlineData("[G03, G]", "MATLAB:err_non_scalar_function_handles")]
    [InlineData("[G10; G10]", "MATLAB:err_non_scalar_function_handles")]
    [InlineData("[G, 1]", "MATLAB:UnableToConvert")]
    [InlineData("[G, \"a\"]", "MATLAB:invalidConversion")]
    [InlineData("[@sin, strings(1, 0)]", "MATLAB:invalidConversion")]
    [InlineData("horzcat(G03)", "MATLAB:err_non_scalar_function_handles")]
    public async Task ABracketJoinsAnEmptyHandleAsR2025bDoes(string expression, string expected) =>
        Assert.Equal(expected, await Describe(expression.Replace("G01_", "function_handle.empty(0, 1)", StringComparison.Ordinal)));

    [Theory]
    [InlineData("cat(3, G)", "function_handle [0 0]")]
    [InlineData("cat(3, G, G)", "MATLAB:err_non_scalar_function_handles")]
    [InlineData("cat(3, G, @sin)", "function_handle [1 1]")]
    [InlineData("cat(3, @sin)", "function_handle [1 1]")]
    [InlineData("cat(3, @sin, 1)", "MATLAB:UnableToConvert")]
    [InlineData("cat(1, G03, @sin)", "MATLAB:catenate:dimensionMismatch")]
    [InlineData("cat(2, G10, G10)", "function_handle [1 0]")]
    [InlineData("cat(3, G, zeros(1, 0))", "function_handle [1 0]")]
    public async Task CatJoinsHandlesByItsOwnRule(string expression, string expected) =>
        Assert.Equal(expected, await Describe(expression));

    [Theory]
    [InlineData("repmat(G, 1, 1)")]
    [InlineData("repmat(G, 0, 0)")]
    [InlineData("repmat(G03, 2, 1)")]
    public async Task RepmatRefusesAnEmptyHandle(string expression) =>
        Assert.Equal("MATLAB:err_non_scalar_function_handles", await Describe(expression));

    [Theory]
    [InlineData("G()", "function_handle [0 0]")]
    [InlineData("G(:)", "function_handle [0 1]")]
    [InlineData("G([])", "function_handle [0 0]")]
    [InlineData("G03(:, 2:3)", "function_handle [0 2]")]
    [InlineData("G(zeros(1, 0))", "function_handle [1 0]")]
    [InlineData("feval(G)", "MATLAB:feval:argMustBeScalar")]
    [InlineData("cellfun(G, {1})", "MATLAB:cellfun:functionHandleEmpty")]
    [InlineData("arrayfun(G, 1)", "MATLAB:arrayfun:functionHandleEmpty")]
    [InlineData("functions(G)", "MATLAB:character:MustBeScalar")]
    [InlineData("length(G03)", "double [1 1]")]
    public async Task ACallOrASubscriptAnswersAnEmptyHandle(string expression, string expected) =>
        Assert.Equal(expected, await Describe(expression));

    [Theory]
    [InlineData("G(1)", "Index exceeds array bounds.")]
    [InlineData("G(1, 1)", "Index in position 1 exceeds array bounds.")]
    [InlineData("G(:, 1)", "Index in position 2 exceeds array bounds.")]
    [InlineData("G03(:, 4)", "Index in position 2 exceeds array bounds. Index must not exceed 3.")]
    [InlineData("G(0)", "Array indices must be positive integers or logical values.")]
    public async Task ASubscriptPastTheEndSaysArrayBounds(string expression, string expected)
    {
        ScriptRunResult result = await RunMatlab(
            "G = function_handle.empty; G03 = function_handle.empty(0, 3);"
            + $" try; r = {expression}; m = 'ok'; catch err; m = [err.identifier '|' err.message]; end");
        Assert.True(result.Success, result.Message);
        Assert.Equal("MATLAB:badsubscript|" + expected, Text(result, "m"));
    }

    [Theory]
    [InlineData("-v6")]
    [InlineData("-v7")]
    [InlineData("-v7.3")]
    public async Task AnEmptyHandleSurvivesAMatFile(string format)
    {
        string path = Path.Combine(Path.GetTempPath(), $"oi388_{Guid.NewGuid():N}.mat").Replace('\\', '/');
        try
        {
            ScriptRunResult result = await RunMatlab(
                "g = function_handle.empty; g3 = function_handle.empty(0, 3); g23 = function_handle.empty(0, 2, 3);"
                + " s = struct('f', g); c = {g, 1};"
                + $" save('{path}', 'g', 'g3', 'g23', 's', 'c', '{format}'); clear g g3 g23 s c; L = load('{path}');"
                + " d = strjoin(cellfun(@(v) [class(v) ' ' mat2str(size(v))], {L.g, L.g3, L.g23, L.s.f, L.c{1}}, 'UniformOutput', false), ',');");
            Assert.True(result.Success, result.Message);
            Assert.Equal(
                "function_handle [0 0],function_handle [0 3],function_handle [0 2 3],function_handle [0 0],function_handle [0 0]",
                Text(result, "d"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AnEmptyHandleReadsAsR2025bsInsideAStructAndACell()
    {
        ScriptRunResult result = await RunMatlab(
            "s = struct('f', function_handle.empty); s.g3 = function_handle.empty(0, 3);"
            + " c = {function_handle.empty, 1}; a = evalc('disp(s)'); b = evalc('disp(c)');");
        Assert.True(result.Success, result.Message);
        Assert.Contains("f: []", Text(result, "a"), StringComparison.Ordinal);
        Assert.Contains("[0×3 function_handle]", Text(result, "a"), StringComparison.Ordinal);
        Assert.Contains("0×0 function_handle", Text(result, "b"), StringComparison.Ordinal);
        Assert.DoesNotContain("struct array", Text(result, "b"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheJgsDialectHasNoFunctionHandleClassName()
    {
        // function_handle.empty is MATLAB's class static; JGS keeps its own resolution of the name.
        ScriptRunResult result = await new JgsScriptEngine().RunAsync(
            "let x = function_handle.empty", new ScriptContext(_output, static (_, _) => { }), default);
        Assert.False(result.Success);
    }
}
