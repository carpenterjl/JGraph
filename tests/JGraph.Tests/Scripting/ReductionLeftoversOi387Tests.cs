using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 387 (ADR 0415): a reduction's string, cell, struct, char or integer subject read as
/// R2025b reads it, median of char, a 'native' sum or mean of char, accumarray's cell of subscript
/// vectors, and the integer conversions of sprintf, num2str, int2str and string over int64 and uint64
/// values at their class's end. Every script runs in both storage lanes and must print the same
/// lines; the recorded R2025b answers are in the parity fixture oi387_reduction_leftovers. JGS code
/// keeps its own answers.
/// </summary>
[Collection("JG facade")]
public class ReductionLeftoversOi387Tests : IDisposable
{
    public ReductionLeftoversOi387Tests() => JG.Reset();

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

    // --- a string, cell or struct subject ----------------------------------------------------------

    [Theory]
    [InlineData("v = sum(\"abc\");", "MATLAB:sum:wrongInput")]
    [InlineData("v = prod(\"abc\");", "MATLAB:prod:wrongInput")]
    [InlineData("v = prod(\"a\");", "MATLAB:prod:wrongInput")]
    [InlineData("v = mean([\"a\" \"b\"]);", "MATLAB:sum:wrongInput")]
    [InlineData("v = var(string.empty);", "MATLAB:sum:wrongInput")]
    [InlineData("v = median(\"abc\", 1);", "MATLAB:median:wrongInput")]
    [InlineData("v = mode(\"a\");", "MATLAB:mode:wrongInput")]
    [InlineData("v = cumsum(\"abc\");", "MATLAB:cumsum:wrongInput")]
    [InlineData("v = max(\"abc\");", "MATLAB:max:wrongInput")]
    [InlineData("v = any({1});", "MATLAB:any:wrongInput")]
    [InlineData("v = diff(struct('a', 1));", "MATLAB:math:mustBeNumericCharOrLogical")]
    [InlineData("v = median({1});", "MATLAB:sort:InputType")]
    [InlineData("v = mode(struct('a', 1));", "MATLAB:UndefinedFunction")]
    public void AStringCellOrStructSubjectIsRefusedInTheVerbsWords(string code, string identifier)
    {
        foreach (bool packed in new[] { true, false })
        {
            (string output, bool success, string? message) = RunWith(packed, $"try\n{code}\ncatch err\nfprintf('%s\\n', err.identifier);\nend", JgsDialect.Matlab);
            Assert.True(success, $"{(packed ? "packed" : "boxed")}: {message}");
            Assert.Equal(identifier + "\n", output.Replace("\r\n", "\n"));
        }
    }

    [Fact]
    public void AStringOptionStillReachesTheVerb()
    {
        AssertBothLanes("""
            fprintf('%g %g %g %g\n', sum([1 2 3], "all"), mean([1 NaN 3], "omitnan"), max([1 5; 7 2], [], "all"), var([1 2 4], 0, "all"));
            v = cumsum([1 2 3], "reverse"); fprintf('%s\n', mat2str(v));
            """, "6 2 7 2.33333\n[6 5 3]\n");
    }

    // --- char subjects -------------------------------------------------------------------------------

    [Fact]
    public void ACharSubjectIsItsCodes()
    {
        AssertBothLanes("""
            fprintf('%g %g %g %g %g %g\n', sum('abc'), mean('abc'), var('abc'), std('abc'), max('abc'), nnz('abc'));
            fprintf('%d %d %s %s\n', any(''), all(''), mat2str(diff('abc')), class(sum('ab', 'double')));
            [lo, hi] = bounds('abc'); fprintf('%g %g\n', lo, hi);
            """, "294 98 1 1 99 3\n0 1 [1 1] double\n97 99\n");
    }

    [Theory]
    [InlineData("v = cumsum('abc');", "MATLAB:cumsum:wrongInput")]
    [InlineData("v = cumprod(['ab'; 'cd'], 2);", "MATLAB:cumprod:wrongInput")]
    [InlineData("v = cummax('a');", "MATLAB:cummax:wrongInput")]
    [InlineData("v = cummin('');", "MATLAB:cummin:wrongInput")]
    [InlineData("v = sum('abc', 'native');", "MATLAB:sum:nativeAccumOnChar")]
    [InlineData("v = mean(['ab'; 'cd'], 'native');", "MATLAB:sum:nativeAccumOnChar")]
    [InlineData("v = prod('a', 'native');", "MATLAB:prod:charInput")]
    [InlineData("v = median('');", "MATLAB:NaN:invalidInputClass")]
    [InlineData("v = mode('');", "MATLAB:NaN:invalidInputClass")]
    [InlineData("v = var('');", "MATLAB:NaN:invalidInputClass")]
    [InlineData("v = median('abc', 'Weights', [1 1 1]);", "MATLAB:weights:InvalidData")]
    [InlineData("v = max('a', 'b');", "MATLAB:max:wrongSecondInputText")]
    [InlineData("v = min('ab', 'a');", "MATLAB:min:secondInputDimAll")]
    public void CharIsRefusedWhereR2025bRefusesIt(string code, string identifier)
    {
        foreach (bool packed in new[] { true, false })
        {
            (string output, bool success, string? message) = RunWith(packed, $"try\n{code}\ncatch err\nfprintf('%s\\n', err.identifier);\nend", JgsDialect.Matlab);
            Assert.True(success, $"{(packed ? "packed" : "boxed")}: {message}");
            Assert.Equal(identifier + "\n", output.Replace("\r\n", "\n"));
        }
    }

    [Fact]
    public void MedianOfCharIsCharWhereItIsOneElement()
    {
        AssertBothLanes("""
            v = median('abc'); fprintf('%s %s\n', class(v), v);
            v = median('abcd'); fprintf('%s %g\n', class(v), v);
            v = median(['ab'; 'cd'; 'ef']); fprintf('%s %s\n', class(v), v);
            v = median(['ab'; 'cd']); fprintf('%s %s\n', class(v), mat2str(v));
            v = median(['ab'; 'cd'], 3); fprintf('%s %s\n', class(v), mat2str(size(v)));
            v = median('abc', 1); fprintf('%s %s\n', class(v), v);
            """, "char b\ndouble 98.5\nchar cd\ndouble [98 99]\nchar [2 2]\nchar abc\n");
    }

    [Fact]
    public void MeanOfALogicalAskedForNativeIsTheDoubleMean()
    {
        // R2025b answers 1/3 here, sum(x, 'native') being true: a recorded divergence (ADR 0415).
        AssertBothLanes("""
            v = mean([true false true], 'native'); fprintf('%s %.4f\n', class(v), v);
            """, "double 0.6667\n");
    }

    // --- var and std ---------------------------------------------------------------------------------

    [Theory]
    [InlineData("v = var(int8([1 2 4]));", "MATLAB:var:integerClass")]
    [InlineData("v = std(uint64([1 2 4]), 0, 'all');", "MATLAB:var:integerClass")]
    [InlineData("v = var(int8([]));", "MATLAB:var:integerClass")]
    [InlineData("v = var(1:3, true(1, 3));", "MATLAB:var:invalidWgts")]
    [InlineData("v = var(1:3, int8([1 2 4]));", "MATLAB:var:invalidWgts")]
    [InlineData("v = var('abc', 2);", "MATLAB:var:invalidWgts")]
    [InlineData("v = var([1 2 4], 'bogus');", "MATLAB:var:unknownFlag")]
    public void VarAndStdReadTheirArgumentsAsVarDotMDoes(string code, string identifier)
    {
        foreach (bool packed in new[] { true, false })
        {
            (string output, bool success, string? message) = RunWith(packed, $"try\n{code}\ncatch err\nfprintf('%s\\n', err.identifier);\nend", JgsDialect.Matlab);
            Assert.True(success, $"{(packed ? "packed" : "boxed")}: {message}");
            Assert.Equal(identifier + "\n", output.Replace("\r\n", "\n"));
        }
    }

    [Fact]
    public void VarStillTakesALogicalSubjectAndScalarZeroOrOneWeights()
    {
        AssertBothLanes("""
            fprintf('%g %g %g %g\n', var(true(1, 3)), var(1:3, int8(1)), var(1:3, true), var(1:3, int8([])));
            """, "0 0.666667 0.666667 1\n");
    }

    // --- accumarray with a cell of subscripts ---------------------------------------------------------

    [Fact]
    public void AccumarrayReadsACellOfSubscriptVectors()
    {
        AssertBothLanes("""
            v = accumarray({[1; 2; 1], [1; 1; 2]}, [10; 20; 30]); fprintf('%s\n', mat2str(v));
            v = accumarray({[1 2 1], [1 1 2]}, [10; 20; 30], [3 3]); fprintf('%s\n', mat2str(v));
            v = accumarray({[1; 2; 1]}, [10; 20; 30]); fprintf('%s\n', mat2str(v));
            v = accumarray({int8([1; 2; 1]), single([1; 1; 2])}, 5, [], @max, -1); fprintf('%s\n', mat2str(v));
            v = accumarray({[1; 2; 1], [1; 1; 2], [1; 2; 2]}, [10; 20; 30]); fprintf('%s %g\n', mat2str(size(v)), v(2, 1, 2));
            v = accumarray({zeros(0, 1), zeros(0, 1)}, 5); fprintf('%s\n', mat2str(size(v)));
            v = accumarray({[1; 2; 1], [1; 1; 2]}, [10; 20; 30], [], [], 0, true); fprintf('%d %s\n', issparse(v), mat2str(full(v)));
            """, "[10 30;20 0]\n[10 30 0;20 0 0;0 0 0]\n[40;20]\n[5 5;5 -1]\n[2 2 2] 20\n[0 0]\n1 [10 30;20 0]\n");
    }

    [Theory]
    [InlineData("v = accumarray({}, 1);", "MATLAB:accumarray:badIndInput")]
    [InlineData("v = accumarray({[1; 2], [1; 1; 2]}, [10; 20; 30]);", "MATLAB:accumarray:badCellIndInput")]
    [InlineData("v = accumarray({[1; 2; 1], 'abc'}, [10; 20; 30]);", "MATLAB:accumarray:badCellIndInput")]
    [InlineData("v = accumarray({[1; 2; 1], true(3, 1)}, [10; 20; 30]);", "MATLAB:accumarray:badCellIndInput")]
    [InlineData("v = accumarray({[1 2; 1 1], [1 1; 2 2]}, [10; 20; 30]);", "MATLAB:accumarray:badCellIndInput")]
    [InlineData("v = accumarray({[1; 2; 1], [1; 1; 2]}, [10; 20]);", "MATLAB:accumarray:badSizeValInputCellInd")]
    [InlineData("v = accumarray({[1; 0; 1], [1; 1; 2]}, [10; 20; 30]);", "MATLAB:accumarray:nonPosIntIndValues")]
    [InlineData("v = accumarray({[1; 2; 1], [1; 1; 2], [2; 1; 1]}, [10; 20; 30], [3 3]);", "MATLAB:accumarray:badSzInputCellInd")]
    [InlineData("v = accumarray({[1; 2; 1]}, [10; 20; 30], [3 3]);", "MATLAB:accumarray:badSzInputVecInd")]
    [InlineData("v = accumarray({[1; 2; 1], [1; 1; 2], [2; 1; 1]}, [10; 20; 30], [], [], 0, true);", "MATLAB:accumarray:nonmatrixSparseOutput")]
    [InlineData("v = accumarray({[1; 2; 1], true(3, 1)}, [10; 20; 30], [], [], 0, true);", "MATLAB:accumarray:badCellIndInput")]
    public void AccumarrayRefusesACellAsR2025bDoes(string code, string identifier)
    {
        foreach (bool packed in new[] { true, false })
        {
            (string output, bool success, string? message) = RunWith(packed, $"try\n{code}\ncatch err\nfprintf('%s\\n', err.identifier);\nend", JgsDialect.Matlab);
            Assert.True(success, $"{(packed ? "packed" : "boxed")}: {message}");
            Assert.Equal(identifier + "\n", output.Replace("\r\n", "\n"));
        }
    }

    // --- 64-bit integers at the class's end -------------------------------------------------------------

    [Fact]
    public void SprintfWritesA64BitClasssEnd()
    {
        AssertBothLanes("""
            fprintf('%s\n', sprintf('%d|%i|%u|%x|%o|%e', intmax('int64'), intmax('int64'), intmax('int64'), intmax('int64'), intmax('int64'), intmax('int64')));
            fprintf('%s\n', sprintf('%d|%u|%x|%X', intmax('uint64'), intmax('uint64'), intmax('uint64'), intmax('uint64')));
            fprintf('%s\n', sprintf('%d|%u|%+d|%025d', intmin('int64'), intmin('int64'), intmax('int64'), intmax('int64')));
            fprintf('%s\n', sprintf('%d,', [intmax('int64'), int64(7)]));
            fprintf('%s\n', sprintf('%d|%f', uint64(2)^63 + uint64(2048), intmax('int64')));
            fprintf('%d\n', intmax('int64'));
            """, "9223372036854775807|9223372036854775807|9223372036854775807|7fffffffffffffff|777777777777777777777|9.223372e+18\n"
                + "1.844674e+19|18446744073709551615|ffffffffffffffff|FFFFFFFFFFFFFFFF\n"
                + "-9223372036854775808|-9.223372e+18|+9223372036854775807|0000009223372036854775807\n"
                + "9223372036854775807,7,\n"
                + "9.223372e+18|9223372036854775808.000000\n"
                + "9223372036854775807\n");
    }

    [Fact]
    public void Num2strInt2strAndStringWriteA64BitClasssDigits()
    {
        AssertBothLanes("""
            fprintf('%s|%s|%s\n', num2str(intmax('int64')), int2str(intmin('int64')), num2str(intmax('uint64')));
            fprintf('%s|%s\n', num2str(int64(2)^60), char(string(uint64(18446744073709549568))));
            fprintf('[%s]\n', num2str([intmax('int64'), int64(7)]));
            fprintf('%s\n', strjoin(string([intmin('int64'); intmax('int64')]), ','));
            fprintf('[%s]\n', num2str(int64([1 -2 3])));
            """, "9223372036854775807|-9223372036854775808|18446744073709551615\n"
                + "1152921504606846976|18446744073709549568\n"
                + "[9223372036854775807                    7]\n"
                + "-9223372036854775808,9223372036854775807\n"
                + "[1 -2  3]\n");
    }

    // --- JGS keeps its own answers ---------------------------------------------------------------------

    [Fact]
    public void JgsCodeKeepsItsOwnReadings()
    {
        foreach (bool packed in new[] { true, false })
        {
            // JGS's sum still refuses text in its own sentence; the R2025b reading is MATLAB code's.
            (_, bool success, string? message) = RunWith(packed, "v = sum('abc');", JgsDialect.Jgs);
            Assert.False(success, packed ? "packed" : "boxed");
            Assert.Contains("sum expects", message);
            Assert.DoesNotContain("wrongInput", message);
        }
    }
}
