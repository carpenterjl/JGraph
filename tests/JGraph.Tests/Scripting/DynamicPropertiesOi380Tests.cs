using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open items 380 and 388 (ADR 0414): <c>addprop</c> on a graphics object and on a class deriving from
/// <c>dynamicprops</c>, and the <c>matlab.metadata.DynamicProperty</c> handle it answers, whose
/// <c>GetMethod</c>, <c>SetMethod</c>, <c>Hidden</c> and access change how the property reads, writes
/// and lists. R2025b's answers are pinned by the parity fixture <c>oi380_388_dynamic_props</c>; these
/// tests hold the roads one at a time (App Designer's added properties keep ADR 0396's struct-held
/// metaproperty, which <c>AppDesignerPlainTextTests</c> pins).
/// </summary>
[Collection("JG facade")]
public class DynamicPropertiesOi380Tests : IDisposable
{
    private readonly RecordingScriptOutput _output = new();
    private readonly string _directory;

    public DynamicPropertiesOi380Tests()
    {
        JG.Reset();
        _directory = Path.Combine(Path.GetTempPath(), "jgraph-tests", Path.GetRandomFileName());
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "Dyn380.m"), """
            classdef Dyn380 < dynamicprops
                properties
                    Base = 1
                end
            end
            """);
    }

    public void Dispose()
    {
        JG.Reset();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }

        GC.SuppressFinalize(this);
    }

    private ScriptRunResult RunMatlab(string code) =>
        new MatlabScriptEngine().RunAsync(
            code,
            new ScriptContext(_output, static (_, _) => { }, _directory, resolvePath: null, figureFiles: new TestFigureFiles()),
            CancellationToken.None).GetAwaiter().GetResult();

    private string Value(ScriptRunResult result, string name)
    {
        Assert.True(result.Success, result.Message + _output.ErrorText);
        object? raw = Assert.Single(result.Variables, v => v.Name == name).RawValue;
        return raw switch
        {
            double[] { Length: 1 } numbers => numbers[0].ToString(System.Globalization.CultureInfo.InvariantCulture),
            string[] { Length: 1 } texts => texts[0],
            bool[] { Length: 1 } flags => flags[0] ? "1" : "0",
            bool flag => flag ? "1" : "0",
            string text => text,
            _ => raw?.ToString() ?? "null",
        };
    }

    [Fact]
    public void APropertyAddedToALineReadsWritesAndGoesWithItsMetaproperty()
    {
        ScriptRunResult result = RunMatlab("""
            f = figure('Visible', 'off');
            l = plot(axes(f), 1:3);
            p = addprop(l, 'Foo');
            e = isempty(l.Foo);
            l.Foo = 5;
            v = l.Foo;
            same = findprop(l, 'Foo') == p;
            delete(p);
            gone = ~isprop(l, 'Foo') && ~any(strcmp(fieldnames(l), 'Foo'));
            r = class(addprop(l, 'Foo'));
            delete(f);
            """);
        Assert.Equal("1", Value(result, "e"));
        Assert.Equal("5", Value(result, "v"));
        Assert.Equal("1", Value(result, "same"));
        Assert.Equal("1", Value(result, "gone"));
        Assert.Equal("matlab.metadata.DynamicProperty", Value(result, "r"));
    }

    [Fact]
    public void AGetMethodAnswersEveryReadAndASetMethodTakesEveryWrite()
    {
        ScriptRunResult result = RunMatlab("""
            f = figure('Visible', 'off');
            p = addprop(f, 'Foo');
            f.Foo = 3;
            p.GetMethod = @(obj) 42;
            s = get(f);
            got = [f.Foo, get(f, 'Foo'), s.Foo];
            p.GetMethod = [];
            p.SetMethod = @(obj, v) set(obj, 'UserData', v * 2);
            f.Foo = 10;
            kept = f.Foo;
            ud = f.UserData;
            delete(f);
            valid = isvalid(p);
            """);
        Assert.True(result.Success, result.Message + _output.ErrorText);
        Assert.Equal(new[] { 42.0, 42.0, 42.0 }, Assert.IsType<double[]>(Assert.Single(result.Variables, v => v.Name == "got").RawValue));
        Assert.Equal("3", Value(result, "kept"));
        Assert.Equal("20", Value(result, "ud"));
        Assert.Equal("0", Value(result, "valid"));
    }

    [Fact]
    public void ASetMethodWritingItsOwnPropertyIsR2025bsRecursionRefusal()
    {
        ScriptRunResult result = RunMatlab("""
            f = figure('Visible', 'off');
            p = addprop(f, 'Foo');
            p.SetMethod = @(obj, v) set(obj, 'Foo', v + 1);
            try
                f.Foo = 1;
                id = 'none';
            catch err
                id = err.identifier;
            end
            delete(f);
            """);
        Assert.Equal("MATLAB:recursionLimit", Value(result, "id"));
    }

    [Fact]
    public void ADynamicpropsObjectTakesAPropertyWithItsAccessors()
    {
        ScriptRunResult result = RunMatlab("""
            o = Dyn380;
            q = addprop(o, 'Foo');
            o.Foo = 4;
            a = o.Foo;
            q.GetMethod = @(obj) obj.Base * 10;
            b = o.Foo;
            q.GetMethod = [];
            q.SetMethod = @(obj, v) setfield2(obj, v);
            o.Foo = 7;
            c = o.Base;
            q.SetMethod = [];
            names = strjoin(properties(o)', ',');
            q.Hidden = true;
            hidden = strjoin(properties(o)', ',');
            q.Hidden = false;
            delete(q);
            gone = ~isprop(o, 'Foo');
            function setfield2(obj, v)
            obj.Base = v;
            end
            """);
        Assert.Equal("4", Value(result, "a"));
        Assert.Equal("10", Value(result, "b"));
        Assert.Equal("7", Value(result, "c"));
        Assert.Equal("Base,Foo", Value(result, "names"));
        Assert.Equal("Base", Value(result, "hidden"));
        Assert.Equal("1", Value(result, "gone"));
    }

    [Fact]
    public void AClassWithoutDynamicpropsHasNoAddprop()
    {
        File.WriteAllText(Path.Combine(_directory, "Plain380.m"), """
            classdef Plain380 < handle
            end
            """);
        ScriptRunResult result = RunMatlab("""
            try
                addprop(Plain380, 'Foo');
                id = 'none';
            catch err
                id = err.message;
            end
            """);
        Assert.Equal("Undefined function 'addprop' for input arguments of type 'Plain380'.", Value(result, "id"));
    }
}
