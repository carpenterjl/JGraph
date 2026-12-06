using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 364 (ADR 0401): R2025b's table math, rem and mod of a duration beside a sparse number
/// or text, and a sparse matrix beside an integer under max, min, rem and mod. The parity fixture
/// <c>oi364_table_math</c> holds R2025b's answers; these hold both storage lanes, the cases with no
/// variables, the error's cause, and the JGS dialect keeping its own answers.
/// </summary>
[Collection("JG facade")]
public class TableMath10cTests : IDisposable
{
    public TableMath10cTests() => JG.Reset();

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

    [Fact]
    public void AMatrixStripesItsColumnsToTheVariablesInBothLanes()
    {
        AssertBothLanes("""
            t = table([1;2;3], [4;5;6], 'VariableNames', {'x', 'y'});
            m = [1 2; 3 4; 5 6];
            r = t .* m;
            fprintf('%g ', r.x, r.y); fprintf('\n');
            s = sum(t, 2);
            fprintf('%s %g %g %g\n', s.Properties.VariableNames{1}, s.sum);
            c = cumsum(table(int8([1;2;3]), single([4;5;6]), 'VariableNames', {'i', 'f'}), 2);
            fprintf('%s %s %g %g %g\n', class(c.i), class(c.f), c.f);
            u = t - [10 20];
            fprintf('%g ', u.x, u.y); fprintf('\n');
            """, "1 6 15 8 20 36 \nsum 5 7 9\nint8 int8 5 7 9\n-9 -8 -7 -16 -15 -14 \n");
    }

    [Fact]
    public void RowLabelsMatchInAnyOrderAndTheLeftOperandKeepsItsOrder()
    {
        AssertBothLanes("""
            a = table([1;2;3], 'VariableNames', {'x'}, 'RowNames', {'a', 'b', 'c'});
            b = table([30;10;20], 'VariableNames', {'x'}, 'RowNames', {'c', 'a', 'b'});
            r = b - a;
            fprintf('%s ', r.Properties.RowNames{:}); fprintf('%g ', r.x); fprintf('\n');
            """, "c a b 27 9 18 \n");
    }

    [Fact]
    public void ATableWithNoVariablesAnswersByItsHeight()
    {
        AssertBothLanes("""
            t = table([1;2;3], [4;5;6], 'VariableNames', {'x', 'y'});
            e = t(:, []);
            p = e + 1; fprintf('%d %d\n', size(p));
            q = e + [10; 20; 30]; fprintf('%d %d\n', size(q));
            s = sum(e); fprintf('%d %d\n', size(s));
            s2 = sum(e, 2); fprintf('%d %d %g\n', size(s2), sum(s2.sum));
            z = sin(table()); fprintf('%d %d\n', size(z));
            """, "3 0\n3 0\n0 0\n3 1 0\n0 0\n");
    }

    [Fact]
    public void AVariableThatFailsCarriesItsCause()
    {
        (string text, bool ok, string? message) = RunWith(true, """
            t = table([1;2;3], 'VariableNames', {'x'});
            try
                t + int8(2);
            catch err
                fprintf('%s|%s\n', err.identifier, err.cause{1}.identifier);
            end
            try
                if t, end
            catch err
                fprintf('%s\n', err.identifier);
            end
            try
                t';
            catch err
                fprintf('%s\n', err.identifier);
            end
            """);
        Assert.True(ok, message);
        Assert.Equal("MATLAB:table:math:VarFunFailed|MATLAB:mixedClasses\nMATLAB:invalidConversion\nMATLAB:table:UndefinedTransposeFunction\n", text);
    }

    [Fact]
    public void UnitsFollowTheHelpersAndWarnWhenAssumed()
    {
        AssertBothLanes("""
            t = table([1;2], [3;4], 'VariableNames', {'x', 'y'});
            t.Properties.VariableUnits = {'m', 's'};
            lastwarn('');
            p = t + 1; [~, id] = lastwarn;
            fprintf('%s %s %s\n', p.Properties.VariableUnits{:}, id);
            q = t .^ 2;
            fprintf('%d\n', isempty(q.Properties.VariableUnits));
            try
                v = t; v.Properties.VariableUnits = {'m', 'kg'};
                t + v;
            catch err
                fprintf('%s\n', err.identifier);
            end
            """, "m s MATLAB:table:math:AssumeSameUnits\n1\nMATLAB:table:math:IncompatibleUnits\n");
    }

    [Fact]
    public void TheJgsDialectKeepsItsOwnAnswers()
    {
        // A table operand is not a MATLAB table in JGS code: the operators and math verbs answer as before.
        (string _, bool ok, string? _) = RunWith(true, """
            t = table([1;2;3]);
            r = t + 1;
            """, JgsDialect.Jgs);
        (string _, bool okMatlab, string? matlabMessage) = RunWith(true, """
            t = table([1;2;3]);
            r = t + 1;
            """);
        Assert.False(ok);
        Assert.True(okMatlab, matlabMessage);
    }

    [Fact]
    public void RemAndModOfADurationReadASparseNumberFull()
    {
        AssertBothLanes("""
            a = rem(hours(5), sparse(2)); b = mod(hours(5), sparse(0)); c = rem(sparse(2), hours(5));
            fprintf('%s %d %g %g %g\n', class(a), issparse(a), hours(a), hours(b), hours(c));
            try
                rem(hours(5), sparse(2i));
            catch err
                fprintf('%s\n', err.identifier);
            end
            d = rem(hours(5), ["02:00:00", "x"]);
            fprintf('%g %g\n', hours(d));
            try
                rem(hours(5), ['01:00:00'; '02:00:00']);
            catch err
                fprintf('%s\n', err.identifier);
            end
            """, "duration 0 5 5 3\nMATLAB:datetime:ComplexNumeric\n1 NaN\nMATLAB:duration:InvalidComparison\n");
    }

    [Fact]
    public void ASparseMatrixBesideAnIntegerIsRefusedAndBesideASingleIsSparseSingle()
    {
        AssertBothLanes("""
            names = {'max', 'min', 'rem', 'mod'};
            for k = 1:4
                try
                    feval(names{k}, sparse([1 2]), int8(1));
                catch err
                    fprintf('%s ', err.identifier);
                end
            end
            fprintf('\n');
            m = max(sparse([1 2]), single(1i));
            fprintf('%s %d %d\n', class(m), issparse(m), isreal(m));
            """, "MATLAB:sparseInteger MATLAB:sparseInteger MATLAB:sparseInteger MATLAB:sparseInteger \nsingle 1 0\n");
    }
}
