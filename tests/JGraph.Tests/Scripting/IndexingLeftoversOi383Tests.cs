using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open items 383 and 384 (ADR 0417): a write through a cell slot a variable names keeps the value the slot holds,
/// the numeric engine's and a cell's linear picks take R2025b's shape for a scalar, a lone false and pages, a plain
/// struct has no operators, and the MException leftovers of ADR 0405.
/// </summary>
/// <remarks>
/// The parity fixture <c>oi383_384_indexing_leftovers</c> holds R2025b's answers; these pin one road each, so a
/// regression names itself. Each road runs in both value lanes (packed and boxed).
/// </remarks>
[Collection("JG facade")]
public class IndexingLeftoversOi383Tests : IDisposable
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

        function shape(v)
        disp([class(v) mat2str(size(v))]);
        end
        """;

    private readonly MatlabScriptEngine _engine = new();
    private readonly RecordingScriptOutput _output = new();
    private readonly string? _packed = Environment.GetEnvironmentVariable("JGRAPH_JGS_PACKED");
    private readonly string _folder = Directory.CreateTempSubdirectory("oi383_").FullName;

    public IndexingLeftoversOi383Tests()
    {
        JG.Reset();
        File.WriteAllText(Path.Combine(_folder, "Oi383TestValue.m"), """
            classdef Oi383TestValue
                properties
                    A = struct('B', 0)
                    N = 0
                end
            end
            """);
        File.WriteAllText(Path.Combine(_folder, "Oi383TestHandle.m"), """
            classdef Oi383TestHandle < handle
                properties
                    A = struct('B', 0)
                    N = 0
                end
            end
            """);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("JGRAPH_JGS_PACKED", _packed);
        JG.Reset();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // a class file still held; the temp folder is cleaned later
        }
    }

    private string RunAndRead(string code, bool boxed)
    {
        Environment.SetEnvironmentVariable("JGRAPH_JGS_PACKED", boxed ? "0" : _packed);
        ScriptRunResult result = _engine.RunAsync(
            code + Helpers,
            new ScriptContext(_output, (_, _) => { }, _folder, resolvePath: null, figureFiles: new TestFigureFiles()),
            CancellationToken.None).GetAwaiter().GetResult();
        Assert.True(result.Success, result.Message + _output.ErrorText);
        return _output.NormalText.Trim().Replace("\r\n", "\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVariableSlotKeepsItsGraphicsHandle(bool boxed)
    {
        string text = RunAndRead("""
            uf = uifigure('Visible', 'off');
            g = uigridlayout(uf, [2 2]);
            p = cell(1, 2); c = 2;
            p{c} = uipanel(g);
            p{c}.Layout.Row = 2;
            disp(sprintf('%d %d', isgraphics(p{c}), isstruct(p{c})));
            disp(p{c}.Layout.Row);
            p{c}.Title = 'T1';
            disp(p{c}.Title);
            delete(uf);
            """, boxed);
        Assert.Equal("1 0\n2\nT1", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AVariableSlotKeepsItsObjectsStructsAndTimes(bool boxed)
    {
        string text = RunAndRead("""
            c = 2;
            p = cell(1, 2); p{c} = Oi383TestValue; p{c}.N = 3; p{c}.A.B = 4;
            disp([class(p{c}) ' ' num2str(p{c}.N) ' ' num2str(p{c}.A.B)]);
            p = cell(1, 2); p{c} = Oi383TestHandle; p{c}.N = 5; p{c}.A.B = 6;
            disp([class(p{c}) ' ' num2str(p{c}.N) ' ' num2str(p{c}.A.B)]);
            p = cell(1, 2); p{c} = struct('A', struct('B', 0), 'N', 0); p{c}.N = 7; p{c}.A.B = 8;
            disp([class(p{c}) ' ' num2str(numel(fieldnames(p{c}))) ' ' num2str(p{c}.N) ' ' num2str(p{c}.A.B)]);
            p = cell(1, 2); p{c} = datetime(2020, 5, 6); p{c}.Year = 2001;
            disp([class(p{c}) ' ' num2str(year(p{c}))]);
            p = cell(1, 3); p{c} = Oi383TestValue; p{c + 1}.A.B = 9;
            disp([class(p{2}) ' ' class(p{3})]);
            infunction();

            function infunction()
            k = 2;
            q = cell(1, 2); q{k} = Oi383TestValue; q{k}.A.B = 10;
            disp([class(q{k}) ' ' num2str(q{k}.A.B)]);
            end
            """, boxed);
        Assert.Equal(
            "Oi383TestValue 3 4\nOi383TestHandle 5 6\nstruct 2 7 8\ndatetime 2001\nOi383TestValue struct\nOi383TestValue 10",
            text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeveralSubscriptsWriteThroughTheSlot(bool boxed)
    {
        string text = RunAndRead("""
            c = 2; k = 1;
            p = cell(2, 2); p{c, k} = Oi383TestValue; p{c, k}.A.B = 6;
            disp([class(p{c, k}) ' ' num2str(p{c, k}.A.B)]);
            p = cell(2, 2); p{2, 1} = Oi383TestValue; p{2, 1}.N = 7;
            disp([class(p{2, 1}) ' ' num2str(p{2, 1}.N)]);
            mask = [false true];
            p = cell(1, 2); p{mask} = Oi383TestValue; p{mask}.A.B = 8;
            disp([class(p{2}) ' ' num2str(p{2}.A.B)]);
            """, boxed);
        Assert.Equal("Oi383TestValue 6\nOi383TestValue 7\nOi383TestValue 8", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PicksTakeTheMeasuredShapes(bool boxed)
    {
        string text = RunAndRead("""
            x = 5; m = magic(3); z = zeros(1, 1, 2); c = {1 2; 3 4}; L = [true false true];
            shape(x([1; 1])); shape(x(false)); shape(x(zeros(0, 1))); shape(x(ones(1, 1, 2)));
            shape(m(false)); shape(m(ones(1, 1, 2))); shape(m([1; 2]));
            shape(z(1:0)); shape(z([1; 2])); shape(z(1:2));
            shape(c(false)); shape(c(ones(1, 1, 2)));
            shape(L(1:0)); shape(L([])); shape(L(false)); shape(L([1 3]));
            """, boxed);
        Assert.Equal(string.Join("\n",
            "double[2 1]", "double[0 0]", "double[0 1]", "double[1 1 2]",
            "double[0 0]", "double[1 1 2]", "double[2 1]",
            "double[1 1 0]", "double[1 1 2]", "double[1 1 2]",
            "cell[0 0]", "cell[1 1 2]",
            "logical[1 0]", "logical[0 0]", "logical[0 0]", "logical[1 2]"), text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APlainStructHasNoOperators(bool boxed)
    {
        string text = RunAndRead("""
            s = struct('a', 1);
            caught(@() s == s);
            caught(@() s < 1);
            caught(@() s + 1);
            caught(@() eq(s, s));
            caught(@() s == "a");
            caught(@() datetime(2020, 1, 1) == s);
            disp(num2str(isequal(s, s)));
            """, boxed);
        string refusal = "MATLAB:math:mustBeNumericCharOrLogical\nInvalid data type. Argument must be numeric, char, or logical.";
        Assert.Equal(string.Join("\n", refusal, refusal, refusal, refusal,
            "MATLAB:string:ComparisonNotDefined\nComparison between struct and string is not supported.",
            "MATLAB:datetime:InvalidComparison\nComparison is not defined between datetime and struct arrays.",
            "1"), text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MExceptionLeftovers(bool boxed)
    {
        string text = RunAndRead("""
            me = MException('a:b', 'one'); m2 = MException('c:d', 'two');
            caught(@() transpose(cat(3, me, m2)));
            v = cell2mat(reshape({me, m2, me, m2}, 1, 2, 2));
            shape(v);
            caught(@() [table(1), me]);
            caught(@() [table(1); me]);
            caught(@() [1, groot, me]);
            disp(mat2str(me == strings(0)));
            caught(@() [me m2] == "a");
            disp(nargin('error'));
            disp(nargin(@zeros));
            disp(nargin('max'));
            """, boxed);
        Assert.Equal(string.Join("\n",
            "MATLAB:transpose:NDArray",
            "TRANSPOSE does not support N-D arrays. Use PAGETRANSPOSE/PAGECTRANSPOSE to transpose pages or PERMUTE to reorder dimensions of N-D arrays.",
            "MException[1 2 2]",
            "MATLAB:table:horzcat:InvalidInput", "All input arguments must be tables or cell arrays.",
            "MATLAB:table:vertcat:InvalidInput", "All input arguments must be tables or cell arrays.",
            "MATLAB:graphics:CannotConvertDoubleToHandle", "Cannot convert double value 1 to a handle",
            "false",
            "MATLAB:dimagree", "Matrix dimensions must agree.",
            "-1", "-1", "4"), text);
    }
}
