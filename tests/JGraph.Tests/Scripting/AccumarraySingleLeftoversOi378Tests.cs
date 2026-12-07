using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 378 (ADR 0407): accumarray answering in its function's class, a complex single
/// reduction in R2025b's order and with its product rule, prod's argument checks and class options,
/// an integer 'native' sum or prod saturating at every step, a scalar's max/min position, and a
/// complex var/std. Every script runs in both storage lanes and must print the same lines; the
/// recorded R2025b answers are in the parity fixture oi378_accumarray_single_leftovers.
/// </summary>
[Collection("JG facade")]
public class AccumarraySingleLeftoversOi378Tests : IDisposable
{
    public AccumarraySingleLeftoversOi378Tests() => JG.Reset();

    public void Dispose() => JG.Reset();

    private static (string Output, bool Success, string? Message) RunWith(bool packed, string code, JgsDialect dialect)
    {
        bool previous = JgsPacking.Enabled;
        JgsPacking.Enabled = packed;
        try
        {
            JG.Reset();
            var output = new RecordingScriptOutput();
            var figures = new List<FigureModel>();
            var context = new ScriptContext(output, (_, figure) => figures.Add(figure), null);
            ScriptRunResult result = JgsRunner.Run(code, context, default, sourceId: "", hook: null, dialect);
            return (output.NormalText, result.Success, result.Message + output.ErrorText);
        }
        finally
        {
            JgsPacking.Enabled = previous;
        }
    }

    private static void AssertBothLanes(string code, string expected)
    {
        foreach (bool packed in new[] { true, false })
        {
            (string output, bool success, string? message) = RunWith(packed, code, JgsDialect.Matlab);
            Assert.True(success, $"{(packed ? "packed" : "boxed")}: {message}");
            Assert.Equal(expected, output.Replace("\r\n", "\n"));
        }
    }

    private static void AssertRefusedBothLanes(string code, string words)
    {
        foreach (bool packed in new[] { true, false })
        {
            (_, bool success, string? message) = RunWith(packed, code, JgsDialect.Matlab);
            Assert.False(success, packed ? "packed" : "boxed");
            Assert.Contains(words, message);
        }
    }

    // --- accumarray -------------------------------------------------------------------------------

    [Fact]
    public void AccumarrayAnswersInTheFunctionsClass()
    {
        AssertBothLanes("""
            s = [1; 3; 1; 3; 1];
            v = accumarray(s, int8([100; 2; 100; -3; 5]), [], @max); fprintf('%s %s\n', class(v), mat2str(double(v')));
            v = accumarray(s, int8([100; 2; 100; -3; 5]), [], @(x) numel(x)); fprintf('%s %s\n', class(v), mat2str(v'));
            v = accumarray(s, [1.5; 2.25; 3; 4; 5], [], @(x) int8(sum(x))); fprintf('%s %s\n', class(v), mat2str(double(v')));
            v = accumarray(s, single([1.5; 2.25; 3; 4; 5]), [], @(x) int8(sum(x)), int8(-1)); fprintf('%s %s\n', class(v), mat2str(double(v')));
            v = accumarray([1; 2; 1], single([1+2i; 3; 4])); fprintf('%s %d %s\n', class(v), isreal(v), mat2str(double(v.')));
            """, "int8 [100 0 2]\ndouble [3 0 2]\nint8 [10 0 6]\nint8 [10 -1 6]\nsingle 0 [5+2i 3]\n");
    }

    [Fact]
    public void AccumarrayKeepsCharUnderANamedMaxOrMin()
    {
        AssertBothLanes("""
            s = [1; 3; 1; 3; 1];
            v = accumarray(s, 'abcde'.', [], @max); fprintf('%s %s\n', class(v), mat2str(double(v')));
            v = accumarray(s, 'abcde'.', [], @min, 'z'); fprintf('%s %s\n', class(v), mat2str(double(v')));
            v = accumarray(s, 'abcde'.', [], @(x) max(x)); fprintf('%s %s\n', class(v), mat2str(v'));
            v = accumarray(zeros(0, 1), char(zeros(0, 1)), [3 1], @max); fprintf('%s\n', class(v));
            """, "char [101 0 100]\nchar [97 122 98]\ndouble [101 0 100]\ndouble\n");
        AssertRefusedBothLanes("v = accumarray([1; 3; 1; 3; 1], 'abcde'.', [], @max, 7);",
            "Fifth input and output from the function 'max' did not have the same class.");
    }

    [Fact]
    public void AccumarrayRefusesAMixedClassOrANonScalarAnswer()
    {
        AssertRefusedBothLanes("v = accumarray([1; 2; 1], int8([1; 2; 3]), [], @(x) [1 2]);",
            "returned a non-scalar value.");
        AssertRefusedBothLanes("v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) int8(sum(x)), 7);",
            "did not have the same class.");
    }

    // --- complex products -------------------------------------------------------------------------

    [Fact]
    public void ComplexProductMultipliesOnlyThePartsThatAreThere()
    {
        AssertBothLanes("""
            v = prod([2 Inf+1i]); fprintf('%g %g\n', real(v), imag(v));
            v = prod(single([2 Inf+1i])); fprintf('%s %g %g\n', class(v), real(v), imag(v));
            v = prod([1i Inf]); fprintf('%g %g\n', real(v), imag(v));
            v = cumprod(single([2 Inf+1i])); fprintf('%s %g %g\n', class(v), real(v(2)), imag(v(2)));
            """, "Inf 2\nsingle Inf 2\n0 Inf\nsingle Inf 2\n");
    }

    // --- prod's arguments -------------------------------------------------------------------------

    [Fact]
    public void ProdReadsItsArgumentsAsR2025bDoes()
    {
        AssertBothLanes("""
            fprintf('%g\n', prod('a'));
            v = prod(int16([300 300]), 2, 'native'); fprintf('%s %d\n', class(v), v);
            v = prod(int16([300 300]), 2, 'double'); fprintf('%s %d\n', class(v), v);
            v = prod([1 2; 3 4], [], 'double'); fprintf('%s %s\n', class(v), mat2str(v));
            """, "97\nint16 32767\ndouble 90000\ndouble [3 8]\n");
        AssertRefusedBothLanes("v = prod('abc', 1);", "PROD does not work with char inputs.");
        AssertRefusedBothLanes("v = prod({1});", "First argument must be numeric or logical.");
        AssertRefusedBothLanes("v = prod(single([1 2]), 'foo');", "Option must be 'all', 'double'");
        AssertRefusedBothLanes("v = prod([1 2], 1, 'foo');", "Option must be 'double', 'native'");
        AssertRefusedBothLanes("v = prod(int8([1 2]), 'double', 'native');", "Can only set one of 'double', 'native', and 'default'.");
    }

    [Fact]
    public void IntegerNativeSumAndProdSaturateAtEveryStep()
    {
        AssertBothLanes("""
            fprintf('%d ', prod(int8([100 2 -1]), 'native'), prod(int8([-128 -1 -1]), 'native'), prod(int8([100 2 -1; 3 4 5]), 'all', 'native')); fprintf('\n');
            fprintf('%d ', prod(int8([100 2 -1; 3 4 5]), 1, 'native')); fprintf('\n');
            fprintf('%d ', sum(int8([100 100 -50]), 'native'), sum(int8([100 100 -50; 1 1 1]), 'all', 'native'), sum(uint8([200 100 0]) - uint8(1), 'native')); fprintf('\n');
            v = sum(int8(reshape([100 2 100 3 -100 5 1 1], 2, 2, 2)), [1 2], 'native'); fprintf('%s %s %d %d\n', class(v), mat2str(size(v)), v(1), v(2));
            v = accumarray([1; 1; 1], int8([100; 100; -50]), [], @(x) sum(x, 'native')); fprintf('%s %d\n', class(v), v);
            """, "-127 -127 -128 \n127 8 -5 \n77 78 255 \nint8 [1 1 2] 127 -93\nint8 77\n");
    }

    // --- max and min of a scalar ------------------------------------------------------------------

    [Fact]
    public void ScalarMaxAndMinAnswerPositionOne()
    {
        AssertBothLanes("""
            [v, i] = max(1+2i); fprintf('%g %g %g\n', real(v), imag(v), i);
            [v, i] = min(NaN); fprintf('%g %g\n', v, i);
            [v, i] = max(4, [], 2); fprintf('%g %g\n', v, i);
            [v, i] = min(int8(-3)); fprintf('%s %d %g\n', class(v), v, i);
            """, "1 2 1\nNaN 1\n4 1\nint8 -3 1\n");
    }

    // --- complex var and std ----------------------------------------------------------------------

    [Fact]
    public void ComplexVarFollowsVarM()
    {
        AssertBothLanes("""
            fprintf('%.17g\n', var([1+2i; 3; 4-1i]), var([1+2i; 3; 4-1i], [1; 2; 3]), var([1+2i; NaN; 4-1i], 'omitnan'));
            v = var(single([1+2i; 3; 4-1i])); fprintf('%s %d\n', class(v), isreal(v));
            v = std(single([3+4i; -3-4i]), 1); fprintf('%s %g\n', class(v), v);
            """, "4.666666666666667\n2.2777777777777777\n8.9999999999999982\nsingle 1\nsingle 5\n");
    }
}
