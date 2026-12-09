using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 381 (ADR 0418): text beside a datetime or a duration in isequal, max and min; R2025b's datetime guesses
/// for text with no format; MATLAB:dimagree; the bit verbs, kron, brackets, max and mean beside a table; the argument
/// checks of realsqrt, reallog and nextpow2; and non-empty values converted by char or string where they are written.
/// The parity fixture <c>oi381_values_time_table</c> holds R2025b's answers; these hold both storage lanes, the
/// zero-element cases, and the JGS dialect keeping its own answers.
/// </summary>
[Collection("JG facade")]
public class ValuesTimeTable381Tests : IDisposable
{
    public ValuesTimeTable381Tests() => JG.Reset();

    public void Dispose() => JG.Reset();

    private static (string Text, bool Success, string? Message) RunWith(bool packed, string code, JgsDialect? dialect = null)
    {
        bool previous = JgsPacking.Enabled;
        JgsPacking.Enabled = packed;
        try
        {
            JG.Reset();
            var output = new RecordingScriptOutput();
            var context = new ScriptContext(output, (_, _) => { }, null);
            ScriptRunResult result = JgsRunner.Run(code, context, default, sourceId: "", hook: null, dialect ?? JgsDialect.Matlab);
            return (output.NormalText, result.Success, result.Message + output.ErrorText);
        }
        finally
        {
            JgsPacking.Enabled = previous;
        }
    }

    private static void AssertBothLanes(string code, string expected, JgsDialect? dialect = null)
    {
        foreach (bool packed in new[] { true, false })
        {
            (string text, bool ok, string? message) = RunWith(packed, code, dialect);
            Assert.True(ok, $"{(packed ? "packed" : "boxed")}: {message}");
            Assert.Equal(expected, text);
        }
    }

    private const string Ids = """

        function ids(varargin)
        for k = 1:nargin
            try
                evalin('caller', [varargin{k} ';']);
                fprintf('ok\n');
            catch e
                fprintf('%s\n', e.identifier);
            end
        end
        end
        """;

    [Fact]
    public void IsequalReadsTextBesideATimeAsTheComparisonDoesInBothLanes()
    {
        AssertBothLanes("""
            d = datetime(2020, 1, 1);
            fprintf('%d %d %d\n', isequal(d, '2020-01-01'), isequal(d, "01-Jan-2020"), isequal(d, {'2020-01-01'}));
            fprintf('%d %d\n', isequal(datetime(2020, 1, [1 2]), {'2020-01-01', '2020-01-02'}), isequaln(d, '1:00:00'));
            lastwarn('');
            fprintf('%d\n', isequal(d, 'abc'));
            [~, id] = lastwarn;
            fprintf('%s\n', id);
            fprintf('%d %d\n', isequal(hours(1), '1:00:00'), isequal(hours([1 2]), ["1:00:00" "2:00:00"]));
            """, "1 1 1\n1 0\n0\nMATLAB:datetime:AutoConvertStrings\n1 1\n");
    }

    [Fact]
    public void MaxAndMinReadTextAndExpandTimesInBothLanes()
    {
        AssertBothLanes("""
            r = max(datetime(2020, 1, 1), {'2021-01-01', '2019-01-01'});
            fprintf('%s %d %d %d %d\n', class(r), size(r), r.Year);
            r = min(hours(1), '0:30:00');
            fprintf('%s %g\n', class(r), minutes(r));
            r = max(hours(1), hours([0 3]));
            fprintf('%g %g\n', hours(r));
            """ + "\nids('max(datetime(2020, 1, [1 2]), datetime(2020, 1, 1:3))', 'max(datetime(2020, 1, 1), ''2021-01-01'', 2)', "
            + "'max(datetime(2020, 1, 1), [], table(1))', 'max(hours(1), [], ''2:00:00'')', 'max(hours(1), [], table(1))');" + Ids,
            "datetime 1 2 2021 2020\nduration 30\n1 3\nMATLAB:sizeDimensionsMustMatch\nMATLAB:datetime:TwoInWithDimCaseNotSupported\n"
            + "MATLAB:datetime:UnknownNaNFlagAllLinearFlag\nMATLAB:duration:MinMaxUnknownOption\nMATLAB:table:math:TabularOption\n");
    }

    [Fact]
    public void DatetimeTextIsGuessedAsR2025bGuessesItInBothLanes()
    {
        AssertBothLanes("""
            d = datetime(2020, 1, 1);
            lastwarn('');
            r = d - '1/2/2020';
            [~, id] = lastwarn;
            fprintf('%g %s\n', hours(r), id);
            lastwarn('');
            r = d - '13/1/2020';
            [~, id] = lastwarn;
            fprintf('%g [%s]\n', days(r), id);
            fprintf('%g %g %g\n', days(d - 'Jan 1, 2019'), days(d - '02.01.2020'), days(d - '1/13/2020'));
            fprintf('%d\n', datetime(2020, 1, 1, 'Format', 'MM/dd/yyyy') == '1/1/2020');
            r = datetime(2020, 1, [1 2]) == {'', ''};
            fprintf('%d %d\n', r);
            """ + "\nids('d == ''2020/01/01''');" + Ids,
            "-24 MATLAB:datetime:AmbiguousDateString\n-12 []\n365 -1 -12\n1\n0 0\nMATLAB:datetime:AutoConvertString\n");
    }

    [Fact]
    public void SizeMismatchesOfTimesNameTheirClassesInBothLanes()
    {
        AssertBothLanes("ids('datetime(2020, 1, [1 2]) < {''2020-01-01'', ''2020-01-02'', ''2020-01-03''}', "
            + "'datetime(2020, 1, [1 2]) - datetime(2020, 1, 1:3)', 'datetime(2020, 1, [1 2]) + hours(1:3)', "
            + "'hours([1 2]) + hours(1:3)', 'hours([1 2]) < {''1:00:00'', ''2:00:00'', ''3:00:00''}', "
            + "'datetime(2020, 1, [1 2]) < datetime(2020, 1, [1; 2])');" + Ids,
            "MATLAB:dimagree\nMATLAB:dimagree\nMATLAB:dimagree\nMATLAB:sizeDimensionsMustMatch\nMATLAB:sizeDimensionsMustMatch\nok\n");
    }

    [Fact]
    public void TablesBesideTimesAndBitVerbsRefuseInR2025bWordsInBothLanes()
    {
        AssertBothLanes("ids('bitand(hours(1), table(1))', 'bitor(table(1), 1)', 'bitxor(categorical({''a''}), 1)', 'bitcmp(table(1))', "
            + "'kron(hours(1), timetable(hours(1), 1))', '[hours(1), table(1)]', '[datetime(2020, 1, 1); table(1)]', "
            + "'[categorical({''a''}), table(1)]', '[calmonths(1), table(1)]', '[table(1), hours(1)]', "
            + "'mean(datetime(2020, 1, 1), table(1))', 'mean(datetime(2020, 1, 1), 1.5)', 'mean(datetime(2020, 1, 1), ''all'', table(1))', "
            + "'mean(datetime(2020, 1, 1), ''x'')', 'r = [table(1), []]', 'r = bitand(5, 3)');" + Ids,
            "MATLAB:Bitand:operandsNotNumeric\nMATLAB:Bitor:operandsNotNumeric\nMATLAB:bitxor:operandsNotNumeric\nMATLAB:bitcmp:firstArgNotInt\n"
            + "MATLAB:table:UndefinedFunction\nMATLAB:duration:cat:InvalidConcatenation\nMATLAB:datetime:cat:InvalidConcatenation\n"
            + "MATLAB:categorical:cat:TypeMismatch\nMATLAB:calendarDuration:cat:InvalidConcatenation\nMATLAB:table:horzcat:InvalidInput\n"
            + "MATLAB:datetime:InvalidVecDim\nMATLAB:datetime:InvalidVecDim\nMATLAB:datetime:UnknownMeanOption\n"
            + "MATLAB:datetime:UnknownMeanOptionAllFlag\nok\nok\n");
    }

    [Fact]
    public void RealVerbsCheckTheirArgumentsAsR2025bDoesInBothLanes()
    {
        AssertBothLanes("""
            r = nextpow2('a');
            fprintf('%s %g\n', class(r), r);
            r = nextpow2([true false]);
            fprintf('%s %g %g\n', class(r), r);
            r = nextpow2(3+4i);
            fprintf('%g\n', r);
            r = nextpow2('');
            fprintf('%s %d %d\n', class(r), size(r));
            fprintf('%g\n', realsqrt(4));
            """ + "\nids('realsqrt(\"a\")', 'realsqrt(''a'')', 'reallog(hours(1))', 'reallog({1})', 'nextpow2(\"a\")', 'nextpow2(hours(1))', "
            + "'nextpow2(calmonths(1))');" + Ids,
            "double 7\ndouble 0 0\n3\ndouble 0 0\n2\nMATLAB:validators:mustBeReal\nMATLAB:math:mustBeFloat\nMATLAB:math:mustBeFloat\n"
            + "MATLAB:validators:mustBeReal\nMATLAB:math:mustBeNumericCharOrLogical\nMATLAB:math:mustBeFloat\nMATLAB:math:mustBeNumericCharOrLogical\n");
    }

    [Fact]
    public void ValuesWrittenIntoTextConvertByCharOrStringInBothLanes()
    {
        AssertBothLanes("""
            r = 'abc'; r(2:3) = ["y" "z"]; fprintf('%s\n', r);
            r = 'abcdefg'; r(2:6) = seconds(1); fprintf('%s\n', r);
            r = 'abc'; r(1, 2) = categorical({'q'}); fprintf('%s\n', r);
            r = 'abcdef'; r(2:4) = calmonths(1); fprintf('%s\n', r);
            s = ["a" "b" "c"]; s(2) = hours(1); s(3) = datetime(2020, 1, 1); fprintf('%s|', s); fprintf('\n');
            s = ["a" "b"]; s(2) = 5; fprintf('%s|', s); fprintf('\n');
            """ + "\nids('r = ''abc''; r(1, 2) = \"zz\"', 'r = ''abc''; r(1, 2) = seconds(1)', 'r = ''abc''; r(2) = string(missing)', "
            + "'r = [\"a\" \"b\"]; r{2} = 5', 'r = ''abc''; r(2:1) = \"\"');" + Ids,
            "ayz\na1 secg\naqc\na1moef\na|1 hr|01-Jan-2020|\na|5|\nMATLAB:subsassigndimmismatch\nMATLAB:subsassigndimmismatch\n"
            + "MATLAB:UnableToConvert\nMATLAB:string:UnsupportedCurlyAsgnValue\nok\n");
    }

    [Fact]
    public void JgsDialectKeepsItsOwnAnswers()
    {
        // None of R2025b's words reach a JGS session: the hooks, the guesses and the conversions are MATLAB code's.
        string[] snippets =
        [
            "r = realsqrt(\"a\");",
            "r = nextpow2(\"a\");",
            "r = bitand(hours(1), 1);",
            "r = [hours(1), table(1)];",
            "r = max(datetime(2020, 1, 1), [], table(1));",
            "r = mean(datetime(2020, 1, 1), 1.5);",
            "d = datetime(2020, 1, 1); r = d < '1/2/2020';",
            "r = 'abc'; r(1, 2) = \"zz\";",
        ];
        foreach (bool packed in new[] { true, false })
        {
            foreach (string snippet in snippets)
            {
                (_, _, string? message) = RunWith(packed, snippet, JgsDialect.Jgs);
                Assert.DoesNotContain("MATLAB:", message ?? string.Empty);
                Assert.DoesNotContain("AmbiguousDate", message ?? string.Empty);
                Assert.DoesNotContain("Value must be real", message ?? string.Empty);
                Assert.DoesNotContain("BIT Ops", message ?? string.Empty);
                Assert.DoesNotContain("InvalidConcatenation", message ?? string.Empty);
            }
        }
    }
}
