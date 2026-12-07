using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 376 (ADR 0404): imapprox, cmpermute and cmunique keep R2025b's classes and index bases in
/// MATLAB code, ind2gray refuses the classes R2025b refuses, and ind2rgb has its three-output form. The
/// expectations are R2025b's, measured headless (the oi376 fixture holds the full sweep).
/// </summary>
[Collection("JG facade")]
public sealed class IndexedImageLeftovers376Tests : IDisposable
{
    private readonly List<(int Number, FigureModel Figure)> _figures = new();
    private readonly RecordingScriptOutput _output = new();

    public IndexedImageLeftovers376Tests() => JG.Reset();

    public void Dispose() => JG.Reset();

    private async Task RunMatlab(string code)
    {
        await using IScriptSession session = Assert
            .IsAssignableFrom<IScriptRepl>(new MatlabScriptEngine())
            .CreateSession(new ScriptContext(_output, (number, figure) => _figures.Add((number, figure))));
        ScriptRunResult result = await session.ExecuteAsync(code, sourceId: "", CancellationToken.None);
        Assert.True(result.Success, result.Message + _output.ErrorText);
    }

    [Fact]
    public async Task Imapprox_KeepsAZeroBasedUint8Plane()
    {
        await RunMatlab("""
            X = uint8([0 1 2; 3 2 1]);
            map = [0 0 0; 1 0 0; 0 1 0; 1 1 1];
            [Y, m] = imapprox(X, map, [0 0 0; 1 1 1], 'nodither');
            disp(class(Y)); disp(mat2str(Y)); disp(size(m, 1));
            % A double plane counts from one and comes back zero-based too.
            Z = imapprox(double(X) + 1, map, [0 0 0; 1 1 1], 'nodither');
            disp(class(Z)); disp(double(isequal(Z, Y)));
            % Nothing to cut: the plane is answered as given, a double one as uint8(X - 1).
            disp(class(imapprox(X, map, 10)));
            disp(mat2str(imapprox(double(X) + 1, map, 10)));
            """);

        Assert.Equal(new[] { "uint8", "[0 0 0;1 0 0]", "2", "uint8", "1", "uint8", "[0 1 2;3 2 1]" }, _output.NormalLines);
    }

    [Fact]
    public async Task Imapprox_AUint16PlaneOverMoreThan256EntriesComesBackOneBased()
    {
        await RunMatlab("""
            X = uint16([0 299; 5 100]);
            [Y, m] = imapprox(X, jet(300), 400);
            disp(class(Y)); disp(mat2str(Y)); disp(size(m, 1));
            % The dither-option form takes the map to 256 entries and answers uint8.
            [W, w] = imapprox(X, jet(300), 'nodither');
            disp(class(W)); disp(size(w, 1));
            """);

        Assert.Equal(new[] { "double", "[1 300;6 101]", "300", "uint8", "256" }, _output.NormalLines);
    }

    [Fact]
    public async Task Cmpermute_AnswersInThePlanesClassAndRefusesUint16()
    {
        await RunMatlab("""
            map = [1 0 0; 0 1 0; 0 0 1];
            [Y, m] = cmpermute(uint8([0 1 2]), map, [3 1 2]);
            disp(class(Y)); disp(mat2str(Y)); disp(mat2str(m(1, :)));
            disp(mat2str(cmpermute([1 2 3], map, [3 1 2])));
            try
                cmpermute(uint16([0 1 2]), map, [3 1 2]);
            catch err
                disp(err.identifier);
            end
            """);

        Assert.Equal(new[] { "uint8", "[1 2 0]", "[0 0 1]", "[2 3 1]", "MATLAB:cmpermute:invalidType" }, _output.NormalLines);
    }

    [Fact]
    public async Task Cmunique_SortsTheMapAndAnswersUint8UpTo256Colours()
    {
        await RunMatlab("""
            [Y, m] = cmunique(uint16([0 1; 2 3]), [1 1 1; 0 0 0; 1 1 1; 0.5 0.5 0.5]);
            disp(class(Y)); disp(mat2str(Y)); disp(mat2str(m));
            [g1, g2] = meshgrid(0:19, 0:19);
            Z = cmunique(uint8(cat(3, g1 * 13, g2 * 11, mod(g1 + g2, 3) * 50)));
            disp(class(Z)); disp(max(Z(:)));
            """);

        Assert.Equal(new[] { "uint8", "[2 0;2 1]", "[0 0 0;0.5 0.5 0.5;1 1 1]", "double", "400" }, _output.NormalLines);
    }

    [Fact]
    public async Task Ind2gray_RefusesTheClassesR2025bRefuses()
    {
        await RunMatlab("""
            map = [0 0 0; 0.25 0.5 0.75; 1 0 0; 1 1 1];
            names = {'int8', 'int16', 'uint32'};
            for k = 1:3
                try
                    ind2gray(cast([0 1], names{k}), map);
                catch err
                    disp(err.identifier);
                end
            end
            try
                ind2gray(uint8([0 1]), single(map));
            catch err
                disp(err.identifier);
            end
            disp(class(ind2gray(single([1 2]), map)));
            """);

        Assert.Equal(
            new[] { "MATLAB:ind2gray:invalidType", "MATLAB:ind2gray:invalidType", "MATLAB:ind2gray:invalidType", "MATLAB:images:validate:badMapMatrix", "single" },
            _output.NormalLines);
    }

    [Fact]
    public async Task Ind2gray_ReadsALogicalPlaneAsTheFirstEntryAndWarns()
    {
        await RunMatlab("""
            lastwarn('');
            G = ind2gray([true false], [0 0 0; 1 1 1]);
            [~, id] = lastwarn;
            disp(mat2str(G)); disp(id);
            """);

        Assert.Equal(new[] { "[0 0]", "images:ind2gray:invalidType" }, _output.NormalLines);
    }

    [Fact]
    public async Task Gray2ind_AnswersZeroBasedUint8OrUint16Levels()
    {
        await RunMatlab("""
            [X, m] = gray2ind([0 0.25; 0.5 1], 5);
            disp(class(X)); disp(mat2str(X)); disp(size(m, 1));
            disp(mat2str(gray2ind([-0.5 1.5 NaN Inf], 4)));
            Y = gray2ind(uint8([0 100 255]), 300);
            disp(class(Y)); disp(mat2str(Y));
            disp(mat2str(gray2ind([true false], 4)));
            try
                gray2ind([0 1], 0);
            catch err
                disp(err.identifier);
            end
            """);

        Assert.Equal(
            new[] { "uint8", "[0 1;2 4]", "5", "[0 5 0 255]", "uint16", "[0 117 299]", "[3 0]", "images:gray2ind:inputOutOfRange" },
            _output.NormalLines);
    }

    [Fact]
    public async Task Ind2rgb_GivesThreePlanesAndRefusesAFractionalIndex()
    {
        await RunMatlab("""
            [r, g, b] = ind2rgb(uint8([0 1]), [0 0 0; 0.25 0.5 0.75]);
            disp(mat2str(r)); disp(mat2str(g)); disp(mat2str(b));
            try
                ind2rgb(1.5, [0 0 0; 1 1 1]);
            catch err
                disp(err.identifier);
            end
            """);

        Assert.Equal(new[] { "[0 0.25]", "[0 0.5]", "[0 0.75]", "MATLAB:badsubscript" }, _output.NormalLines);
    }
}
