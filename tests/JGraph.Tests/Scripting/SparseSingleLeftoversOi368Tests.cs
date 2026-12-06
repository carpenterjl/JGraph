using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Numerics;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 368 (ADR 0397): etree's modes, accumarray with a function that answers cells,
/// gallery's sparse families, and a dense single prod, cumsum, cumprod, var and std in single in
/// R2025b's order. Every script runs in both storage lanes and must print the same lines; the
/// recorded R2025b answers are in the parity fixture oi368_sparse_single_leftovers.
/// </summary>
[Collection("JG facade")]
public class SparseSingleLeftoversOi368Tests : IDisposable
{
    public SparseSingleLeftoversOi368Tests() => JG.Reset();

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

    private static void AssertBothLanes(string code, string expected, JgsDialect? dialect = null)
    {
        foreach (bool packed in new[] { true, false })
        {
            (string output, bool success, string? message) = RunWith(packed, code, dialect ?? JgsDialect.Matlab);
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

    // --- etree ------------------------------------------------------------------------------------

    [Fact]
    public void EtreeColumnRowAndLowerModes()
    {
        AssertBothLanes("""
            A = sparse([1 0 1; 0 1 0; 1 1 1; 0 0 1]);
            [p, q] = etree(A, 'col'); fprintf('%d ', p, q); fprintf('\n');
            p = etree(A, 'row'); fprintf('%d ', p); fprintf('\n');
            B = sparse([1 0 1; 1 1 0; 0 1 1]);
            fprintf('%d ', etree(B, 'lo'), etree(B), etree(B, 'Sy')); fprintf('\n');
            fprintf('%d\n', isequal(etree(A, 'row'), etree(A', 'col')));
            """, "2 3 0 1 2 3 \n3 3 4 0 \n2 3 0 3 0 0 3 0 0 \n1\n");
    }

    [Fact]
    public void EtreeEmptyAndFullInputs()
    {
        AssertBothLanes("""
            [p, q] = etree(sparse(0, 3), 'col'); fprintf('%s %s %d %d %d|', mat2str(size(p)), mat2str(size(q)), q);
            [p, q] = etree(sparse(0, 0)); fprintf('%s %s|', mat2str(size(p)), mat2str(size(q)));
            fprintf('%d ', etree(ones(2, 2, 2), 'col')); fprintf('\n');
            """, "[1 3] [1 3] 1 2 3|[1 0] [1 0]|2 3 4 0 \n");
    }

    [Fact]
    public void EtreeRefusesInR2025bsWordsAndOrder()
    {
        AssertRefusedBothLanes("etree(sparse(2, 3), 'sym');", "Matrix must be square.");
        AssertRefusedBothLanes("etree(sparse(2, 3), 'foo');", "Second input argument must be 'sym', 'col', 'row', or 'lo'.");
        AssertRefusedBothLanes("etree(speye(2), 'column');", "Second input argument must be 'sym', 'col', 'row', or 'lo'.");
        AssertRefusedBothLanes("etree('ab', 'foo');", "Input matrix must be of type double, single, or logical.");
        AssertRefusedBothLanes("etree(speye(2), 'col', 1);", "Too many input arguments.");
        AssertRefusedBothLanes("[a, b, c] = etree(speye(2));", "Too many output arguments.");
    }

    [Fact]
    public void EtreeInJgsCodeTakesAModeAndKeepsItsOneArgumentForm()
    {
        // JGS numbers from zero (a root is still written 0, as its one-argument form writes it).
        AssertBothLanes("""
            print(isequal(etree(sparse([1, 0, 1; 0, 1, 0; 1, 1, 1; 0, 0, 1]), 'col'), [1, 2, 0]))
            """, "true\n", JgsDialect.Jgs);
        (_, bool success, string? message) = RunWith(true, "etree(sparse([1, 0, 1; 0, 1, 0]));", JgsDialect.Jgs);
        Assert.False(success);
        Assert.Contains("etree needs a square matrix", message);
    }

    // --- accumarray answering cells ----------------------------------------------------------------

    [Fact]
    public void AccumarrayCollectsBinsIntoCells()
    {
        AssertBothLanes("""
            c = accumarray([2; 1; 2; 1; 2], [1; 2; 3; 4; 5], [], @(x) {x});
            fprintf('%s %s %s %s\n', class(c), mat2str(size(c)), mat2str(c{1}), mat2str(c{2}));
            c = accumarray([1; 3], [1; 2], [], @(x) {x});
            fprintf('%s %s\n', class(c{2}), mat2str(size(c{2})));
            c = accumarray([1; 3], [1; 2], [], @(x) {x}, {'none'});
            fprintf('%s\n', c{2});
            c = accumarray([1; 2; 1], 'abc'.', [], @(x) {x});
            fprintf('%s %s %s\n', class(c{1}), mat2str(size(c{1})), c{1});
            c = accumarray([1; 2; 1], int8([1; 2; 3]), [], @(x) {x});
            fprintf('%s\n', class(c{1}));
            c = accumarray(zeros(0, 1), zeros(0, 1), [3 1], @(x) {x}, {0});
            fprintf('%s %d\n', class(c), c{3});
            """, "cell [2 1] [2;4] [1;3;5]\ndouble [0 0]\nnone\nchar [2 1] ac\nint8\ncell 0\n");
    }

    [Fact]
    public void AccumarrayCellFillIsNotSharedBetweenBins()
    {
        AssertBothLanes("""
            c = accumarray([1; 1; 2], [1; 2; 3], [4 1], @(x) {x}, {[9 9]});
            c{3}(1) = 5;
            fprintf('%d ', c{2}, c{3}, c{4}); fprintf('\n');
            """, "3 5 9 9 9 \n");
    }

    [Fact]
    public void AccumarrayRefusesMixedOrWideCellAnswers()
    {
        AssertRefusedBothLanes("accumarray([1; 3], [1; 2], [], @(x) {x}, 0);",
            "Fifth input and output from the function '@(x){x}' did not have the same class.");
        AssertRefusedBothLanes("accumarray([1; 3], [1; 2], [], @sum, {0});",
            "Fifth input and output from the function 'sum' did not have the same class.");
        AssertRefusedBothLanes("accumarray([1; 2; 1], [1; 2; 3], [], @(x) {x, x});", "returned a non-scalar value.");
        AssertRefusedBothLanes("accumarray([1; 3], [1; 2], [], @(x) {x}, {1, 2});", "Fifth input must be a full scalar.");
        AssertRefusedBothLanes("accumarray([1; 2], [1; 2], [], @(x) struct('a', x));",
            "returned a value that was not numeric, logical, char, or a cell.");
    }

    // --- gallery's sparse families -----------------------------------------------------------------

    [Fact]
    public void GalleryBuildsTheSparseFamilies()
    {
        AssertBothLanes("""
            fprintf('%d %d\n', isequal(gallery('poisson', 5), delsq(numgrid('S', 7))), issparse(gallery('poisson', 2)));
            T = gallery('tridiag', 3, 'single'); fprintf('%s %d %s\n', class(T), issparse(T), mat2str(full(T)));
            [A, T] = gallery('neumann', 4); fprintf('%s %s\n', mat2str(full(A)), mat2str(full(T)));
            fprintf('%s %d\n', mat2str(full(gallery('toeppen', 4, 7))), nnz(gallery('toeppen', 5)));
            [c, d, e] = gallery('dorr', 5); fprintf('%d %d %d %d\n', issparse(c), numel(c), numel(d), numel(e));
            """, "1 1\nsingle 1 [2 -1 0;-1 2 -1;0 -1 2]\n[4 -2 -2 0;-2 4 0 -2;-2 0 4 -2;0 -2 -2 4] [2 -2;-2 2]\n"
            + "[0 10 1 0;-10 0 10 1;7 -10 0 10;0 7 -10 0] 14\n0 4 5 4\n");
    }

    [Fact]
    public void GalleryRefusesInGallerysWords()
    {
        AssertRefusedBothLanes("gallery('poisson');", "Not enough input arguments.");
        AssertRefusedBothLanes("gallery('poisson', 3, 'int8');", "Invalid class name.");
        AssertRefusedBothLanes("gallery('neumann', 8);", "N must be a perfect square.");
        AssertRefusedBothLanes("gallery('tridiag', [1 2], [3 4], [6 7]);", "Dimensions of vector arguments are incorrect.");
    }

    // --- dense single reductions -------------------------------------------------------------------

    [Fact]
    public void SingleProdUsesFourLanesOverAVectorAndFoldsDownMatrixColumns()
    {
        AssertBothLanes("""
            k = (1:100)'; x = single(1 + (mod(k*7919, 1009) - 504) * 3e-4);
            a = ones(1, 4, 'single');
            for i = 1:100
                a(mod(i - 1, 4) + 1) = a(mod(i - 1, 4) + 1) * x(i);
            end
            lanes = ((a(1) * a(2)) * a(3)) * a(4);
            f = single(1);
            for i = 1:100
                f = f * x(i);
            end
            X = reshape([x; x(1:50)], 50, 3);
            g = ones(1, 3, 'single');
            for j = 1:3
                for i = 1:50
                    g(j) = g(j) * X(i, j);
                end
            end
            fprintf('%d %d %d %d %d\n', isequal(prod(x), lanes), isequal(prod(x'), lanes), isequal(prod(X), g), ...
                isequal(prod(x, 'omitnan'), f), isequal(prod(x, [1 2]), f));
            fprintf('%s\n', class(prod(x)));
            """, "1 1 1 1 1\nsingle\n");
    }

    [Fact]
    public void SingleCumsumAndCumprodAreLeftFoldsInSingle()
    {
        AssertBothLanes("""
            k = (1:60)'; y = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15));
            s = zeros(60, 1, 'single'); acc = single(0);
            for i = 1:60
                acc = acc + y(i); s(i) = acc;
            end
            r = zeros(60, 1, 'single'); acc = single(0);
            for i = 60:-1:1
                acc = acc + y(i); r(i) = acc;
            end
            y2 = y; y2([1 7]) = NaN; c = cumsum(y2, 'omitnan');
            fprintf('%d %d %d %d %s\n', isequal(cumsum(y), s), isequal(cumsum(y, 'reverse'), r), c(1), isequal(c(7), c(6)), class(cumprod(y)));
            """, "1 1 0 1 single\n");
    }

    [Fact]
    public void SingleVarIsVarMsArithmeticOverSingleSums()
    {
        AssertBothLanes("""
            k = (1:100)'; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15));
            m = sum(x) / 100;
            v = sum(abs(x - m).^2) / 99;
            fprintf('%d %d %d %s\n', isequal(var(x), v), isequal(std(x), sqrt(v)), isequal(var(x, 1), sum(abs(x - m).^2) / 100), class(var(x)));
            """, "1 1 1 single\n");
    }
}
