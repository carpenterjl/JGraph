using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open items 373 and 374 (ADR 0408): text beside a datetime or a duration in a sum or a comparison, a
/// time or categorical on the left of a table, the floating verbs and not over non-numbers, and sinpi
/// and cospi. The parity fixture <c>oi374_time_table_leftovers</c> holds R2025b's answers; these hold
/// both storage lanes, the zero-element cases, and the JGS dialect keeping its own answers.
/// </summary>
[Collection("JG facade")]
public class TimeTextTable11cTests : IDisposable
{
    public TimeTextTable11cTests() => JG.Reset();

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

    private static void AssertBothLanes(string code, string expected)
    {
        foreach (bool packed in new[] { true, false })
        {
            (string text, bool ok, string? message) = RunWith(packed, code);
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
    public void TextBesideADatetimeReadsAsADurationOrADatetimeInBothLanes()
    {
        AssertBothLanes("""
            d = datetime(2020, 1, 1);
            r = d + '1:00:00';
            fprintf('%s %d %d\n', class(r), r.Hour, r.Minute);
            r = d - "00:30:00";
            fprintf('%d %d %d\n', r.Day, r.Hour, r.Minute);
            fprintf('%d %d\n', d < '2021-01-01', '2021-01-01' > d);
            r = d - '2019-12-31';
            fprintf('%s %g\n', class(r), hours(r));
            r = d + {'1:00:00'; '2:00:00'};
            fprintf('%d %d %d %d\n', size(r), r.Hour);
            r = d < {'2019-01-01', '2021-01-01'};
            fprintf('%d %d\n', r);
            """, "datetime 1 0\n31 23 30\n1 1\nduration 24\n1 2 1 2\n0 1\n");
    }

    [Fact]
    public void TextBesideADatetimeRefusesInR2025bsWordsInBothLanes()
    {
        AssertBothLanes("""
            d = datetime(2020, 1, 1);
            ids('r = d + ''2021-01-01''', 'r = d < ''1:00:00''', 'r = d + ["a" "b"]', 'r = d + [''1:00:00''; ''2:00:00'']', ...
                'r = d + ''abc''', 'r = d - ''abc''', 'r = ''1:00:00'' - d', 'r = d + {1}', 'r = d == {''abc'', ''def''}');
            """ + "\n" + Ids, string.Join('\n',
            "MATLAB:datetime:DatetimeAdditionNotDefined", "MATLAB:datetime:CompareTimeOfDay", "MATLAB:datetime:AutoConvertStringScalar",
            "MATLAB:datetime:AdditionNotDefined", "MATLAB:datetime:AutoConvertStringAdd", "MATLAB:datetime:AutoConvertString",
            "MATLAB:datetime:SubtractionNotDefined", "MATLAB:datetime:AdditionNotDefined", "MATLAB:datetime:AutoConvertStrings") + "\n");
    }

    [Fact]
    public void ADurationComparesTextButRefusesItInASumInBothLanes()
    {
        AssertBothLanes("""
            fprintf('%d ', hours(1) == '1:00:00', hours([1 2]) == {'1:00:00', '2:00:00'}, seconds(90) == '00:01:30', hours(1) ~= "1:00:00");
            fprintf('\n');
            ids('r = hours(1) + ''1:00:00''', 'r = hours(1) - {''1:00:00''}', 'r = "1:00:00" + hours(1)');
            """ + "\n" + Ids, "1 1 1 1 0 \nMATLAB:duration:AdditionNotDefined\nMATLAB:duration:SubtractionNotDefined\nMATLAB:duration:AdditionNotDefined\n");
    }

    [Fact]
    public void TheJgsDialectKeepsItsOwnTextOperands()
    {
        // None of R2025b's words reach a JGS session: text is no time operand there, and the floating
        // verbs and not keep JGraph's own answers.
        string[] snippets =
        [
            "d = datetime(2020, 1, 1); r = d + '1:00:00';",
            "d = datetime(2020, 1, 1); r = d < '2021-01-01';",
            "r = hours(1) == '1:00:00';",
            "r = ~{1};",
            "r = seconds(1) + table([1;2], 'VariableNames', {'x'});",
        ];
        foreach (bool packed in new[] { true, false })
        {
            foreach (string snippet in snippets)
            {
                (_, _, string? message) = RunWith(packed, snippet, JgsDialect.Jgs);
                Assert.DoesNotContain("AutoConvert", message ?? string.Empty);
                Assert.DoesNotContain("CompareTimeOfDay", message ?? string.Empty);
                Assert.DoesNotContain("Argument must be numeric, char, or logical", message ?? string.Empty);
                Assert.DoesNotContain("Addition is not defined between duration and table", message ?? string.Empty);
            }
        }
    }

    [Fact]
    public void ATimeOnTheLeftOfATableRefusesItInItsOwnWordsInBothLanes()
    {
        AssertBothLanes("""
            t = table([1;2;3], [4;5;6], 'VariableNames', {'x', 'y'});
            du = seconds(1); dt = datetime(2020, 1, 1); cd = calmonths(1); ca = categorical({'a'});
            ids('r = du + t', 'r = dt + t', 'r = dt - t', 'r = cd < t', 'r = max(du, t)', 'r = max(cd, t)', 'r = du ./ t', ...
                'r = ca < t', 'r = min(ca, t)', 'r = atan2(du, t)', 'r = nthroot(dt, t)');
            """ + "\n" + Ids, string.Join('\n',
            "MATLAB:duration:AdditionNotDefined", "MATLAB:datetime:AdditionNotDefined", "MATLAB:datetime:SubtractionNotDefined",
            "MATLAB:math:mustBeNumericCharOrLogical", "MATLAB:duration:InvalidComparison", "MATLAB:calendarDuration:UnsupportedMethod2Inputs",
            "MATLAB:duration:DivisionNotDefined", "MATLAB:categorical:InvalidComparisonTypes", "MATLAB:categorical:InvalidComparisonTypes",
            "MATLAB:math:mustBeFloat", "MATLAB:nthroot:ComplexInput") + "\n");
    }

    [Fact]
    public void ANumberBesideATableStillAnswersAsTabularMathInBothLanes()
    {
        AssertBothLanes("""
            t = table([1;2], 'VariableNames', {'x'});
            r = 1 + t;
            fprintf('%g ', r.x); fprintf('\n');
            td = table(seconds([1;2]), 'VariableNames', {'d'});
            ids('r = td + seconds(1)', 'r = seconds(1) + td');
            """ + "\n" + Ids, "2 3 \nMATLAB:table:math:InvalidObjectArray\nMATLAB:duration:AdditionNotDefined\n");
    }

    [Fact]
    public void ATimeSumShowsATimeOfDayByItsMomentsInBothLanes()
    {
        AssertBothLanes("""
            x = datetime(2020, 1, 1) + hours(1); fprintf('%s | %s\n', string(x), x.Format);
            x = datetime(2020, 1, 1, 1, 0, 0) - hours(1); fprintf('%s | %s\n', string(x), x.Format);
            x = datetime(2020, 1, 1) + '1:30:00'; fprintf('%s\n', string(x));
            x = datetime(2020, 1, 1, 'Format', 'yyyy-MM-dd') + hours(1); fprintf('%s\n', string(x));
            """, "01-Jan-2020 01:00:00 | dd-MMM-uuuu HH:mm:ss\n01-Jan-2020 | dd-MMM-uuuu\n01-Jan-2020 01:30:00\n2020-01-01\n");
    }

    [Fact]
    public void ZeroElementTimeComparisonsAreEmptyLogicalsInBothLanes()
    {
        AssertBothLanes("""
            r1 = datetime(2020, 1, 1) < {}; r2 = hours(1) == duration.empty; r3 = datetime.empty < '2020-01-01';
            r4 = NaT < '2020-01-01';
            fprintf('%s %d %d | %s %d %d | %s %d %d | %s %d\n', class(r1), size(r1), class(r2), size(r2), class(r3), size(r3), class(r4), r4);
            ids('r = hours([1 2]) == cell(1, 0)', 'r = datetime(2020,1,1) + {}', 'r = seconds(1) + table()');
            """ + "\n" + Ids, "logical 0 0 | logical 0 0 | logical 0 0 | logical 0\nMATLAB:sizeDimensionsMustMatch\nMATLAB:datetime:DatetimeAdditionNotDefined\nMATLAB:duration:AdditionNotDefined\n");
    }

    [Fact]
    public void AVariablesOwnFunctionRefusesANonNumberInBothLanes()
    {
        AssertBothLanes("""
            tc = table([1;2], categorical({'a';'b'}), 'VariableNames', {'x', 'c'});
            try
                r = sin(tc);
            catch e
                fprintf('%s | %s | %s\n', e.identifier, e.cause{1}.identifier, e.message);
            end
            ids('r = sqrt(categorical({''a''}))', 'r = exp(seconds(1))', 'r = sin({1})', 'r = log(struct(''a'', 1))', 'r = sin(["a" "b"])', ...
                'r = ~{1}', 'r = not(struct(''a'', 1))', 'r = ~seconds(1)', 'r = ~categorical({''a''})');
            """ + "\n" + Ids, "MATLAB:table:math:VarFunFailed | MATLAB:math:mustBeFloat | Applying the function 'sin' to the variable 'c' generated an error.\n"
            + string.Join('\n', "MATLAB:math:mustBeFloat", "MATLAB:math:mustBeFloat", "MATLAB:math:mustBeFloat", "MATLAB:math:mustBeFloat",
                "MATLAB:math:mustBeFloat", "MATLAB:math:mustBeNumericCharOrLogical", "MATLAB:math:mustBeNumericCharOrLogical",
                "MATLAB:math:mustBeNumericCharOrLogical", "MATLAB:math:mustBeNumericCharOrLogical") + "\n");
    }

    [Fact]
    public void NotOfANumberAndOfTextStillAnswersInBothLanes()
    {
        AssertBothLanes("""
            fprintf('%d ', ~[0 2], ~'a', not(true), ~sparse(0)); fprintf('\n');
            """, "1 0 0 0 1 \n");
    }

    [Fact]
    public void SinpiAndCospiAreExactAtTheHalfIntegersInBothLanes()
    {
        AssertBothLanes("""
            x = [0 0.25 0.5 1 1.5 2 -0.5 -1 2^53];
            fprintf('%.17g ', sinpi(x)); fprintf('\n');
            fprintf('%.17g ', cospi(x)); fprintf('\n');
            fprintf('%g %g %g\n', 1/sinpi(-0), 1/sinpi(-1), 1/cospi(0.5));
            fprintf('%s %s %d %d\n', class(sinpi(single(0.5))), class(cospi(1)), size(sinpi(zeros(0, 3))));
            z = sinpi(0.5 + 2i);
            fprintf('%.6f %.6f\n', real(z), imag(z));
            """, "0 0.70710678118654757 1 0 -1 0 -1 -0 0 \n1 0.70710678118654757 0 -1 0 1 0 -1 1 \n-Inf -Inf Inf\nsingle double 0 3\n267.746761 0.000000\n");
    }

    [Fact]
    public void SinpiOfATableAppliesToEachVariableInBothLanes()
    {
        AssertBothLanes("""
            t = table([0.5; 1.5], 'VariableNames', {'x'});
            r = sinpi(t);
            fprintf('%g ', r.x); fprintf('\n');
            """, "1 -1 \n");
    }
}
