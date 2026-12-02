using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open items 355 and 358 (ADR 0390): what the parity fixture <c>oi358_signs_empties_leftovers</c>
/// cannot reach: a flagged factor's -0 reaches the product and the quotient in code run as a
/// script, and Smith's tie gives a +0 real part.
/// </summary>
[Collection("JG facade")]
public class Leftovers9eTests : IDisposable
{
    public Leftovers9eTests() => JG.Reset();

    public void Dispose() => JG.Reset();

    private static string Run(string code, JgsDialect dialect)
    {
        var output = new RecordingScriptOutput();
        var context = new ScriptContext(output, (_, _) => { }, null);
        ScriptRunResult result = JgsRunner.Run(code, context, default, sourceId: "", hook: null, dialect);
        Assert.True(result.Success, result.Message + output.ErrorText);
        return output.NormalText;
    }

    [Fact]
    public void AFlaggedNegativeZeroReachesTheProductAndTheQuotient()
    {
        string text = Run("""
            f = complex(1, -0);
            p = f * complex(-0, -1);
            fprintf('%d\n', 1 / real(p) < 0);
            q = complex(0, -0) / complex(0, 1);
            fprintf('%d\n', 1 / real(q) < 0);
            r = (1 + 1i) / (1 - 1i);
            fprintf('%d\n', 1 / real(r) < 0);
            """, JgsDialect.Matlab);
        Assert.Equal("1\n1\n0\n", text);
    }

    [Fact]
    public void RowsOfNothingJoinAsADoubleEmptyNotALogicalOne()
    {
        string text = Run("""
            s = struct('a', {});
            y = [s.a; s.a];
            fprintf('%s %d %d\n', class(y), size(y, 1), size(y, 2));
            z = [true(0, 0); false(0, 0)];
            fprintf('%s\n', class(z));
            """, JgsDialect.Matlab);
        Assert.Equal("double 0 0\nlogical\n", text);
    }
}
