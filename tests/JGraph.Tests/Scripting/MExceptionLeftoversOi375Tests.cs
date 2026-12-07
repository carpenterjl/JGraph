using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 375 (ADR 0405): MException leftovers after ADR 0399 - <c>==</c> and <c>~=</c> element by element,
/// <c>cat</c> of MException and struct arrays past the second dimension, the shape of a linear pick of a struct or
/// MException array, the conversion refusal's class for a graphics handle and <c>nargin</c>/<c>nargout</c> of
/// MException's methods.
/// </summary>
/// <remarks>
/// The parity fixture <c>oi375_mexception_leftovers</c> holds R2025b's answers; these pin one road each, so a
/// regression names itself. Each road runs in both value lanes (packed and boxed).
/// </remarks>
[Collection("JG facade")]
public class MExceptionLeftoversOi375Tests : IDisposable
{
    private const string Helpers = """

        function caught(f)
        try
            f();
            disp('no error');
        catch e
            disp(e.identifier);
            disp(e.message);
        end
        end
        """;

    private readonly MatlabScriptEngine _engine = new();
    private readonly RecordingScriptOutput _output = new();
    private readonly string? _packed = Environment.GetEnvironmentVariable("JGRAPH_JGS_PACKED");

    public MExceptionLeftoversOi375Tests() => JG.Reset();

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("JGRAPH_JGS_PACKED", _packed);
        JG.Reset();
    }

    private string RunAndRead(string code, bool boxed)
    {
        Environment.SetEnvironmentVariable("JGRAPH_JGS_PACKED", boxed ? "0" : _packed);
        ScriptRunResult result = _engine.RunAsync(
            code + Helpers,
            new ScriptContext(_output, (_, _) => { }, Path.GetTempPath(), resolvePath: null, figureFiles: new TestFigureFiles()),
            CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(result.Success, result.Message + _output.ErrorText);
        return _output.NormalText.Trim().Replace("\r\n", "\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualityAnswersOneValuePerElement(bool boxed)
    {
        string text = RunAndRead("""
            me = MException('a:b', 'one');
            m2 = MException('c:d', 'two');
            arr = [me m2 me];
            disp(mat2str(arr == arr));
            disp(mat2str(arr ~= [me me me]));
            disp(mat2str(arr == [1 2 3]));
            disp(mat2str(size(me == zeros(1, 0))));
            disp(class(me == me));
            caught(@() me == arr);
            """, boxed);
        Assert.Equal(
            "[true true true]\n[false true false]\n[false false false]\n[1 0]\nlogical\nMATLAB:dimagree\nMatrix dimensions must agree.",
            text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OtherOperatorsAreRefused(bool boxed)
    {
        string text = RunAndRead("""
            me = MException('a:b', 'one');
            caught(@() me < me);
            caught(@() ~me);
            caught(@() me + 1);
            """, boxed);
        string refusal = "MATLAB:math:mustBeNumericCharOrLogical\nInvalid data type. Argument must be numeric, char, or logical.";
        Assert.Equal(string.Join("\n", refusal, refusal, refusal), text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CatPastTheSecondDimensionStacksPages(bool boxed)
    {
        string text = RunAndRead("""
            me = MException('a:b', 'one');
            m2 = MException('c:d', 'two');
            c = cat(3, me, m2);
            disp(mat2str(size(c)));
            disp(class(c));
            disp(c(2).identifier);
            s = cat(4, struct('a', 1), struct('a', 2), []);
            disp(mat2str(size(s)));
            disp(s(2).a);
            caught(@() c');
            """, boxed);
        Assert.Equal(
            "[1 1 2]\nMException\nc:d\n[1 1 1 2]\n2\nMATLAB:transpose:NDArray\n"
            + "TRANSPOSE does not support N-D arrays. Use PAGETRANSPOSE/PAGECTRANSPOSE to transpose pages or PERMUTE to reorder dimensions of N-D arrays.",
            text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEmptyPickKeepsTheShapeOfTheIndexOrTheVector(bool boxed)
    {
        string text = RunAndRead("""
            s = struct('a', {1, 2, 3});
            disp(mat2str(size(s(1:0))));
            disp(mat2str(size(s([]))));
            disp(mat2str(size(s(zeros(0, 1)))));
            disp(mat2str(size(s(false(1, 3)))));
            t = s';
            disp(mat2str(size(t(1:0))));
            m = reshape(struct('a', {1, 2, 3, 4}), 2, 2);
            disp(mat2str(size(m(1:0))));
            disp(mat2str(size(m(zeros(0, 1)))));
            arr = [MException('a:b', 'one') MException('c:d', 'two')];
            disp(mat2str(size(arr(1:0))));
            """, boxed);
        Assert.Equal("[1 0]\n[0 0]\n[1 0]\n[1 0]\n[0 1]\n[1 0]\n[0 1]\n[1 0]", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JoiningAnExceptionToAGraphicsHandleNamesTheHandlesClass(bool boxed)
    {
        string text = RunAndRead("""
            me = MException('a:b', 'one');
            caught(@() [groot, me]);
            caught(@() [me, groot]);
            disp(mat2str(size([me, zeros(1, 0), {}])));
            """, boxed);
        Assert.Equal(
            "MATLAB:invalidConversion\nConversion to matlab.ui.Root from MException is not possible.\n"
            + "MATLAB:UnableToConvert\nThe following error occurred converting from matlab.ui.Root to MException:\n"
            + "No constructor 'MException' with matching signature found.\n[1 1]",
            text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CountsOfTheExceptionMethodsAreRefusedAsR2025bDoes(bool boxed)
    {
        string text = RunAndRead("""
            caught(@() nargout('throw'));
            caught(@() nargin('throwAsCaller'));
            caught(@() nargout(@throw));
            disp(nargout('rethrow'));
            disp(nargin('rethrow'));
            disp(nargout(@MException));
            """, boxed);
        Assert.Equal(
            "MATLAB:narginout:notValidMfile\nNot a valid MATLAB file.\n"
            + "MATLAB:narginout:notValidMfile\nNot a valid MATLAB file.\n"
            + "MATLAB:narginout:functionDoesnotExist\nFunction throw does not exist.\n0\n1\n-1",
            text);
    }
}
