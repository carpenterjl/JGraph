// COLAMD, Copyright (c) 1998-2022, Timothy A. Davis and Stefan Larimore,
// developed in collaboration with John Gilbert, Xerox PARC, and Esmond Ng, Oak Ridge National
// Laboratory. All Rights Reserved.
// SPDX-License-Identifier: BSD-3-Clause
//
// This file is a C# transcription of SuiteSparse COLAMD's colamd, symamd, init_rows_cols,
// init_scoring, find_ordering, order_children, detect_super_cols, garbage_collection and clear_mark
// (COLAMD/Source in SuiteSparse), made for JGraph (open item 353, ADR 0394). It is distributed
// under COLAMD's own licence, reproduced here:
//
// Redistribution and use in source and binary forms, with or without modification, are permitted
// provided that the following conditions are met:
//   * Redistributions of source code must retain the above copyright notice, this list of
//     conditions and the following disclaimer.
//   * Redistributions in binary form must reproduce the above copyright notice, this list of
//     conditions and the following disclaimer in the documentation and/or other materials provided
//     with the distribution.
//   * Neither the name of the organizations to which the authors are affiliated, nor the names of
//     its contributors may be used to endorse or promote products derived from this software
//     without specific prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR
// IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND
// FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR
// CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
// DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
// DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER
// IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT
// OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

namespace JGraph.Scripting.Jgs;

/// <summary>
/// SuiteSparse COLAMD, the column approximate minimum degree ordering R2025b's <c>colamdmex</c> and
/// <c>symamdmex</c> are (open item 353, ADR 0394). A transcription, statement for statement, of the
/// C source, for the reason ADR 0381 gave for AMD: the ties fall out of the order the degree lists,
/// the hash buckets and the rows are walked. The integers are 64-bit, as in the
/// <c>SuiteSparse_long</c> build MATLAB calls. The structures' unions are single fields here, so a
/// write through one name is read back through the other, as in C.
/// </summary>
internal static class SuiteSparseColamd
{
    private const long Empty = -1;
    private const long Alive = 0;
    private const long Dead = -1;
    private const long DeadPrincipal = -1;
    private const long DeadNonPrincipal = -2;

    /// <summary>COLAMD_STATS: the length of the stats vector colamd and symamd fill.</summary>
    internal const int StatsLength = 20;

    private const int DenseRow = 0, DenseCol = 1, DefragCount = 2, Status = 3, Info1 = 4, Info2 = 5, Info3 = 6;

    /// <summary>COLAMD_set_defaults: dense rows and columns past 10·√n, aggressive absorption on.</summary>
    internal const double DefaultDense = 10;

    /// <summary>Colamd_Col, one array a field; shared1..shared4 are the C unions.</summary>
    private sealed class Cols(long n)
    {
        public readonly long[] Start = new long[n + 1];
        public readonly long[] Length = new long[n + 1];
        /// <summary>thickness / parent.</summary>
        public readonly long[] Shared1 = new long[n + 1];
        /// <summary>score / order.</summary>
        public readonly long[] Shared2 = new long[n + 1];
        /// <summary>headhash / hash / prev.</summary>
        public readonly long[] Shared3 = new long[n + 1];
        /// <summary>degree_next / hash_next.</summary>
        public readonly long[] Shared4 = new long[n + 1];

        public bool IsDead(long c) => Start[c] < Alive;
        public bool IsAlive(long c) => Start[c] >= Alive;
        public bool IsDeadPrincipal(long c) => Start[c] == DeadPrincipal;
        public void KillPrincipal(long c) => Start[c] = DeadPrincipal;
        public void KillNonPrincipal(long c) => Start[c] = DeadNonPrincipal;
    }

    /// <summary>Colamd_Row; shared1 is degree / p, shared2 mark / first_column.</summary>
    private sealed class Rows(long n)
    {
        public readonly long[] Start = new long[n + 1];
        public readonly long[] Length = new long[n + 1];
        public readonly long[] Shared1 = new long[n + 1];
        public readonly long[] Shared2 = new long[n + 1];

        public bool IsDead(long r) => Shared2[r] < Alive;
        public bool IsAlive(long r) => Shared2[r] >= Alive;
        public void Kill(long r) => Shared2[r] = Dead;
    }

    private static bool IsMarkedDead(long mark) => mark < Alive;

    private static long OnesComplement(long r) => -r - 1;

    /// <summary>DENSE_DEGREE(alpha, n): (Int) MAX (16.0, alpha * sqrt (n)).</summary>
    private static long DenseDegree(double alpha, long n) => (long)Math.Max(16.0, alpha * Math.Sqrt(n));

    /// <summary>
    /// COLAMD_recommended(nnz, n_row, n_col) less the Col and Row structures colamd carves off its
    /// end again: what is left for the matrix, 2·nnz + n_col + nnz/5.
    /// </summary>
    private static long WorkspaceAfterStructures(long nnz, long nCol) => (2 * nnz) + nCol + (nnz / 5);

    /// <summary>
    /// colamd on an <paramref name="nRow"/>-by-<paramref name="nCol"/> pattern (column pointers
    /// <paramref name="p"/>, sorted row indices <paramref name="ai"/>, MATLAB's own storage), with
    /// colamdmex's workspace. Answers the column permutation, zero-based, and fills
    /// <paramref name="stats"/> (length <see cref="StatsLength"/>) as colamd does.
    /// </summary>
    internal static long[] Colamd(long nRow, long nCol, long[] p, long[] ai, double denseRow, double denseCol, bool aggressive, long[] stats)
    {
        long nnz = p[nCol];
        long alen = WorkspaceAfterStructures(nnz, nCol);
        var a = new long[Math.Max(alen, 1)];
        Array.Copy(ai, a, nnz);
        var perm = new long[nCol + 1];
        Array.Copy(p, perm, nCol + 1);
        ColamdMain(nRow, nCol, alen, a, perm, denseRow, denseCol, aggressive, stats);
        var order = new long[nCol];
        Array.Copy(perm, order, nCol);
        return order;
    }

    /// <summary>
    /// COLAMD_MAIN after its argument checks (MATLAB's input is always valid): <paramref name="p"/>
    /// comes in as the column pointers and leaves as the permutation.
    /// </summary>
    private static void ColamdMain(long nRow, long nCol, long alen, long[] a, long[] p, double denseRow, double denseCol, bool aggressive, long[] stats)
    {
        for (int i = 0; i < StatsLength; i++)
        {
            stats[i] = 0;
        }

        stats[Status] = 0;
        stats[Info1] = -1;
        stats[Info2] = -1;

        if (nCol == 0)
        {
            // === If matrix has no columns, return ===
            stats[DenseRow] = nRow;
            return;
        }

        long nnz = p[nCol];
        var col = new Cols(nCol);
        var row = new Rows(nRow);

        // === Construct the row and column data structures ===
        InitRowsCols(nRow, nCol, row, col, a, p, stats);

        // === Initialize scores, kill dense rows/columns ===
        InitScoring(nRow, nCol, row, col, a, p, denseRow, denseCol, out long nRow2, out long nCol2, out long maxDeg);

        // === Order the supercolumns ===
        long ngarbage = FindOrdering(nRow, nCol, alen, row, col, a, p, nCol2, maxDeg, 2 * nnz, aggressive);

        // === Order the non-principal columns ===
        OrderChildren(nCol, col, p);

        // === Return statistics in stats ===
        stats[DenseRow] = nRow - nRow2;
        stats[DenseCol] = nCol - nCol2;
        stats[DefragCount] = ngarbage;
    }

    /// <summary>
    /// symamd on an n-by-n pattern: M has one row for each entry strictly below the diagonal, with
    /// the entry's row and column as its two columns, so MᵀM has A + Aᵀ's pattern; colamd orders M's
    /// columns with no dense rows and symamd's dense knob as the dense column one.
    /// </summary>
    internal static long[] Symamd(long n, long[] p, long[] ai, double dense, bool aggressive, long[] stats)
    {
        for (int i = 0; i < StatsLength; i++)
        {
            stats[i] = 0;
        }

        stats[Status] = 0;
        stats[Info1] = -1;
        stats[Info2] = -1;

        var count = new long[n + 1];
        var mark = new long[n + 1];

        // === Count the entries in each column of A, and mark which ones to skip ===
        for (long i = 0; i < n; i++)
        {
            mark[i] = -1;
        }

        for (long j = 0; j < n; j++)
        {
            long lastRow = -1;
            for (long pp = p[j]; pp < p[j + 1]; pp++)
            {
                long i = ai[pp];
                if (i <= lastRow || mark[i] == j)
                {
                    // row index are unsorted or repeated (or both), thus col is jumbled.
                    stats[Status] = 1;
                    stats[Info1] = j;
                    stats[Info2] = i;
                    stats[Info3]++;
                }

                if (i > j && mark[i] != j)
                {
                    // row k of M will contain column indices i and j
                    count[i]++;
                    count[j]++;
                }

                // mark the row as having been seen in this column
                mark[i] = j;
                lastRow = i;
            }
        }

        // === Compute column pointers of M ===
        var perm = new long[n + 1];
        perm[0] = 0;
        for (long j = 1; j <= n; j++)
        {
            perm[j] = perm[j - 1] + count[j - 1];
        }

        for (long j = 0; j < n; j++)
        {
            count[j] = perm[j];
        }

        // === Construct M ===
        long mnz = perm[n];
        long nRow = mnz / 2;
        long mlen = WorkspaceAfterStructures(mnz, n);
        var m = new long[Math.Max(mlen, 1)];
        long k = 0;

        if (stats[Status] == 0)
        {
            // Matrix is OK
            for (long j = 0; j < n; j++)
            {
                for (long pp = p[j]; pp < p[j + 1]; pp++)
                {
                    long i = ai[pp];
                    if (i > j)
                    {
                        // row k of M contains column indices i and j
                        m[count[i]++] = k;
                        m[count[j]++] = k;
                        k++;
                    }
                }
            }
        }
        else
        {
            // Matrix is jumbled. Do not add duplicates to M. Unsorted cols OK.
            for (long i = 0; i < n; i++)
            {
                mark[i] = -1;
            }

            for (long j = 0; j < n; j++)
            {
                for (long pp = p[j]; pp < p[j + 1]; pp++)
                {
                    long i = ai[pp];
                    if (i > j && mark[i] != j)
                    {
                        // row k of M contains column indices i and j
                        m[count[i]++] = k;
                        m[count[j]++] = k;
                        k++;
                        mark[i] = j;
                    }
                }
            }
        }

        // === Adjust the knobs for M: there are no dense rows in M ===
        var cstats = new long[StatsLength];

        // === Order the columns of M ===
        ColamdMain(nRow, n, mlen, m, perm, -1, dense, aggressive, cstats);

        // === get the statistics for symamd from colamd ===
        // a dense column in colamd means a dense row and col in symamd
        stats[DenseRow] = cstats[DenseCol];
        stats[DenseCol] = cstats[DenseCol];
        stats[DefragCount] = cstats[DefragCount];

        var order = new long[n];
        Array.Copy(perm, order, n);
        return order;
    }

    /// <summary>init_rows_cols: the column and row forms of the matrix, in A.</summary>
    private static void InitRowsCols(long nRow, long nCol, Rows row, Cols col, long[] a, long[] p, long[] stats)
    {
        // === Initialize columns, and check column pointers ===
        for (long c = 0; c < nCol; c++)
        {
            col.Start[c] = p[c];
            col.Length[c] = p[c + 1] - p[c];
            col.Shared1[c] = 1; // thickness
            col.Shared2[c] = 0; // score
            col.Shared3[c] = Empty; // prev
            col.Shared4[c] = Empty; // degree_next
        }

        // p [0..n_col] no longer needed, used as "head" in subsequent routines

        // === Scan columns, compute row degrees, and check row indices ===
        stats[Info3] = 0; // number of duplicate or unsorted row indices

        for (long r = 0; r < nRow; r++)
        {
            row.Length[r] = 0;
            row.Shared2[r] = -1; // mark
        }

        for (long c = 0; c < nCol; c++)
        {
            long lastRow = -1;
            long cp = p[c];
            long cpEnd = p[c + 1];
            while (cp < cpEnd)
            {
                long r = a[cp++];

                if (r <= lastRow || row.Shared2[r] == c)
                {
                    // row index are unsorted or repeated (or both), thus col is jumbled.
                    stats[Status] = 1;
                    stats[Info1] = c;
                    stats[Info2] = r;
                    stats[Info3]++;
                }

                if (row.Shared2[r] != c)
                {
                    row.Length[r]++;
                }
                else
                {
                    // this is a repeated entry in the column, it will be removed
                    col.Length[c]--;
                }

                // mark the row as having been seen in this column
                row.Shared2[r] = c;
                lastRow = r;
            }
        }

        // === Compute row pointers ===
        // row form of the matrix starts directly after the column form of matrix in A
        row.Start[0] = p[nCol];
        row.Shared1[0] = row.Start[0]; // p
        row.Shared2[0] = -1;
        for (long r = 1; r < nRow; r++)
        {
            row.Start[r] = row.Start[r - 1] + row.Length[r - 1];
            row.Shared1[r] = row.Start[r];
            row.Shared2[r] = -1;
        }

        // === Create row form ===
        if (stats[Status] == 1)
        {
            // if cols jumbled, watch for repeated row indices
            for (long c = 0; c < nCol; c++)
            {
                long cp = p[c];
                long cpEnd = p[c + 1];
                while (cp < cpEnd)
                {
                    long r = a[cp++];
                    if (row.Shared2[r] != c)
                    {
                        a[row.Shared1[r]++] = c;
                        row.Shared2[r] = c;
                    }
                }
            }
        }
        else
        {
            // if cols not jumbled, we don't need the mark (this is faster)
            for (long c = 0; c < nCol; c++)
            {
                long cp = p[c];
                long cpEnd = p[c + 1];
                while (cp < cpEnd)
                {
                    a[row.Shared1[a[cp++]]++] = c;
                }
            }
        }

        // === Clear the row marks and set row degrees ===
        for (long r = 0; r < nRow; r++)
        {
            row.Shared2[r] = 0; // mark
            row.Shared1[r] = row.Length[r]; // degree
        }

        // === See if we need to re-create columns ===
        if (stats[Status] == 1)
        {
            // === Compute col pointers ===
            col.Start[0] = 0;
            p[0] = col.Start[0];
            for (long c = 1; c < nCol; c++)
            {
                // note that the lengths here are for pruned columns, i.e. no duplicate row
                // indices will exist for these columns
                col.Start[c] = col.Start[c - 1] + col.Length[c - 1];
                p[c] = col.Start[c];
            }

            // === Re-create col form ===
            for (long r = 0; r < nRow; r++)
            {
                long rp = row.Start[r];
                long rpEnd = rp + row.Length[r];
                while (rp < rpEnd)
                {
                    a[p[a[rp++]]++] = r;
                }
            }
        }
    }

    /// <summary>init_scoring: kill dense and empty rows and columns, score and list the rest.</summary>
    private static void InitScoring(long nRow, long nCol, Rows row, Cols col, long[] a, long[] head,
        double denseRowKnob, double denseColKnob, out long pNRow2, out long pNCol2, out long pMaxDeg)
    {
        long denseRowCount;
        long denseColCount;

        // === Extract knobs ===
        if (denseRowKnob < 0)
        {
            // only remove completely dense rows
            denseRowCount = nCol - 1;
        }
        else
        {
            denseRowCount = DenseDegree(denseRowKnob, nCol);
        }

        if (denseColKnob < 0)
        {
            // only remove completely dense columns
            denseColCount = nRow - 1;
        }
        else
        {
            denseColCount = DenseDegree(denseColKnob, Math.Min(nRow, nCol));
        }

        long maxDeg = 0;
        long nCol2 = nCol;
        long nRow2 = nRow;

        // === Kill empty columns ===
        // Put the empty columns at the end in their natural order, so that LU factorization can
        // pivot on them, if they're not empty columns.
        for (long c = nCol - 1; c >= 0; c--)
        {
            if (col.Length[c] == 0)
            {
                // this is a empty column, kill and order it last
                col.Shared2[c] = --nCol2; // order
                col.KillPrincipal(c);
            }
        }

        // === Kill dense columns ===
        // Put the dense columns at the end, in their natural order
        for (long c = nCol - 1; c >= 0; c--)
        {
            // skip any dead columns
            if (col.IsDead(c))
            {
                continue;
            }

            long deg = col.Length[c];
            if (deg > denseColCount)
            {
                // this is a dense column, kill and order it last
                col.Shared2[c] = --nCol2;
                // decrement the row degrees
                long cp = col.Start[c];
                long cpEnd = cp + col.Length[c];
                while (cp < cpEnd)
                {
                    row.Shared1[a[cp++]]--;
                }

                col.KillPrincipal(c);
            }
        }

        // === Kill dense and empty rows ===
        for (long r = 0; r < nRow; r++)
        {
            long deg = row.Shared1[r];
            if (deg > denseRowCount || deg == 0)
            {
                // kill a dense or empty row
                row.Kill(r);
                --nRow2;
            }
            else
            {
                // keep track of max degree of remaining rows
                maxDeg = Math.Max(maxDeg, deg);
            }
        }

        // === Compute initial column scores ===
        // At this point the row degrees are accurate. They reflect the number of "live"
        // (non-dense) columns in each row. No empty rows exist. Some "live" columns may contain
        // only dead rows, however. These are pruned in the code below.

        // now find the initial matlab score for each column
        for (long c = nCol - 1; c >= 0; c--)
        {
            // skip dead column
            if (col.IsDead(c))
            {
                continue;
            }

            long score = 0;
            long cp = col.Start[c];
            long newCp = cp;
            long cpEnd = cp + col.Length[c];
            while (cp < cpEnd)
            {
                // get a row
                long r = a[cp++];
                // skip if dead
                if (row.IsDead(r))
                {
                    continue;
                }

                // compact the column
                a[newCp++] = r;
                // add row's external degree
                score += row.Shared1[r] - 1;
                // guard against integer overflow
                score = Math.Min(score, nCol);
            }

            // determine pruned column length
            long colLength = newCp - col.Start[c];
            if (colLength == 0)
            {
                // a newly-made null column (all rows in this col are "dense" and have already
                // been killed)
                col.Shared2[c] = --nCol2;
                col.KillPrincipal(c);
            }
            else
            {
                // set column length and set score
                col.Length[c] = colLength;
                col.Shared2[c] = score;
            }
        }

        // At this point, all empty rows and columns are dead. All live columns are "clean"
        // (containing no dead rows) and simplicial (no supercolumns yet). Rows may contain dead
        // columns, but all live rows contain at least one live column.

        // === Initialize degree lists ===

        // clear the hash buckets
        for (long c = 0; c <= nCol; c++)
        {
            head[c] = Empty;
        }

        long minScore = nCol;
        // place in reverse order, so low column indices are at the front of the lists. This is
        // to encourage natural tie-breaking
        for (long c = nCol - 1; c >= 0; c--)
        {
            // only add principal columns to degree lists
            if (col.IsAlive(c))
            {
                // === Add columns score to DList ===
                long score = col.Shared2[c];

                // now add this column to dList at proper score location
                long nextCol = head[score];
                col.Shared3[c] = Empty; // prev
                col.Shared4[c] = nextCol; // degree_next

                // if there already was a column with the same score, set its previous pointer to
                // this new column
                if (nextCol != Empty)
                {
                    col.Shared3[nextCol] = c;
                }

                head[score] = c;

                // see if this score is less than current min
                minScore = Math.Min(minScore, score);
            }
        }

        // === Return number of remaining columns, and max row degree ===
        pNCol2 = nCol2;
        pNRow2 = nRow2;
        pMaxDeg = maxDeg;
    }

    /// <summary>find_ordering: order the principal columns; answers the garbage collections made.</summary>
    private static long FindOrdering(long nRow, long nCol, long alen, Rows row, Cols col, long[] a, long[] head,
        long nCol2, long maxDeg, long pfree, bool aggressive)
    {
        // === Initialization and clear mark ===
        long maxMark = long.MaxValue - nCol;
        long tagMark = ClearMark(0, maxMark, nRow, row);
        long minScore = 0;
        long ngarbage = 0;

        // === Order the columns ===
        for (long k = 0; k < nCol2; /* 'k' is incremented below */)
        {
            // === Select pivot column, and order it ===

            // get pivot column from head of minimum degree list
            while (head[minScore] == Empty && minScore < nCol)
            {
                minScore++;
            }

            long pivotCol = head[minScore];
            long nextCol = col.Shared4[pivotCol];
            head[minScore] = nextCol;
            if (nextCol != Empty)
            {
                col.Shared3[nextCol] = Empty;
            }

            // remember score for defrag check
            long pivotColScore = col.Shared2[pivotCol];

            // the pivot column is the kth column in the pivot order
            col.Shared2[pivotCol] = k;

            // increment order count by column thickness
            long pivotColThickness = col.Shared1[pivotCol];
            k += pivotColThickness;

            // === Garbage_collection, if necessary ===
            long neededMemory = Math.Min(pivotColScore, nCol - k);
            if (pfree + neededMemory >= alen)
            {
                pfree = GarbageCollection(nRow, nCol, row, col, a, pfree);
                ngarbage++;
                // garbage collection has wiped out the Row[].shared2.mark array
                tagMark = ClearMark(0, maxMark, nRow, row);
            }

            // === Compute pivot row pattern ===

            // get starting location for this new merged row
            long pivotRowStart = pfree;

            // initialize new row counts to zero
            long pivotRowDegree = 0;

            // tag pivot column as having been visited so it isn't included in merged pivot row
            col.Shared1[pivotCol] = -pivotColThickness;

            // pivot row is the union of all rows in the pivot column pattern
            long cp = col.Start[pivotCol];
            long cpEnd = cp + col.Length[pivotCol];
            while (cp < cpEnd)
            {
                // get a row
                long r = a[cp++];
                // skip if row is dead
                if (row.IsAlive(r))
                {
                    long rp = row.Start[r];
                    long rpEnd = rp + row.Length[r];
                    while (rp < rpEnd)
                    {
                        // get a column
                        long c = a[rp++];
                        // add the column, if alive and untagged
                        long colThickness = col.Shared1[c];
                        if (colThickness > 0 && col.IsAlive(c))
                        {
                            // tag column in pivot row
                            col.Shared1[c] = -colThickness;
                            // place column in pivot row
                            a[pfree++] = c;
                            pivotRowDegree += colThickness;
                        }
                    }
                }
            }

            // clear tag on pivot column
            col.Shared1[pivotCol] = pivotColThickness;
            maxDeg = Math.Max(maxDeg, pivotRowDegree);

            // === Kill all rows used to construct pivot row ===

            // also kill pivot row, temporarily
            cp = col.Start[pivotCol];
            cpEnd = cp + col.Length[pivotCol];
            while (cp < cpEnd)
            {
                // may be killing an already dead row
                long r = a[cp++];
                row.Kill(r);
            }

            // === Select a row index to use as the new pivot row ===
            long pivotRowLength = pfree - pivotRowStart;
            long pivotRow;
            if (pivotRowLength > 0)
            {
                // pick the "pivot" row arbitrarily (first row in col)
                pivotRow = a[col.Start[pivotCol]];
            }
            else
            {
                // there is no pivot row, since it is of zero length
                pivotRow = Empty;
            }

            // === Approximate degree computation ===

            // === Compute set differences ===

            // pivot row is currently dead - it will be revived later.

            // for each column in pivot row
            long rp2 = pivotRowStart;
            long rp2End = rp2 + pivotRowLength;
            while (rp2 < rp2End)
            {
                long c = a[rp2++];

                // clear tags used to construct pivot row pattern
                long colThickness = -col.Shared1[c];
                col.Shared1[c] = colThickness;

                // === Remove column from degree list ===
                long curScore = col.Shared2[c];
                long prevCol = col.Shared3[c];
                nextCol = col.Shared4[c];
                if (prevCol == Empty)
                {
                    head[curScore] = nextCol;
                }
                else
                {
                    col.Shared4[prevCol] = nextCol;
                }

                if (nextCol != Empty)
                {
                    col.Shared3[nextCol] = prevCol;
                }

                // === Scan the column ===
                cp = col.Start[c];
                cpEnd = cp + col.Length[c];
                while (cp < cpEnd)
                {
                    // get a row
                    long r = a[cp++];
                    long rowMark = row.Shared2[r];
                    // skip if dead
                    if (IsMarkedDead(rowMark))
                    {
                        continue;
                    }

                    long setDifference = rowMark - tagMark;
                    // check if the row has been seen yet
                    if (setDifference < 0)
                    {
                        setDifference = row.Shared1[r];
                    }

                    // subtract column thickness from this row's set difference
                    setDifference -= colThickness;
                    // absorb this row if the set difference becomes zero
                    if (setDifference == 0 && aggressive)
                    {
                        row.Kill(r);
                    }
                    else
                    {
                        // save the new mark
                        row.Shared2[r] = setDifference + tagMark;
                    }
                }
            }

            // === Add up set differences for each column ===

            // for each column in pivot row
            rp2 = pivotRowStart;
            rp2End = rp2 + pivotRowLength;
            while (rp2 < rp2End)
            {
                // get a column
                long c = a[rp2++];
                ulong hash = 0;
                long curScore = 0;
                cp = col.Start[c];
                // compact the column
                long newCp = cp;
                cpEnd = cp + col.Length[c];

                while (cp < cpEnd)
                {
                    // get a row
                    long r = a[cp++];
                    long rowMark = row.Shared2[r];
                    // skip if dead
                    if (IsMarkedDead(rowMark))
                    {
                        continue;
                    }

                    // compact the column
                    a[newCp++] = r;
                    // compute hash function
                    hash += (ulong)r;
                    // add set difference
                    curScore += rowMark - tagMark;
                    // integer overflow...
                    curScore = Math.Min(curScore, nCol);
                }

                // recompute the column's length
                col.Length[c] = newCp - col.Start[c];

                // === Further mass elimination ===
                if (col.Length[c] == 0)
                {
                    // nothing left but the pivot row in this column
                    col.KillPrincipal(c);
                    pivotRowDegree -= col.Shared1[c];
                    // order it
                    col.Shared2[c] = k;
                    // increment order count by column thickness
                    k += col.Shared1[c];
                }
                else
                {
                    // === Prepare for supercolumn detection ===

                    // save score so far
                    col.Shared2[c] = curScore;

                    // add column to hash table, for supercolumn detection
                    hash %= (ulong)(nCol + 1);

                    long headColumn = head[(long)hash];
                    long firstCol;
                    if (headColumn > Empty)
                    {
                        // degree list "hash" is non-empty, use prev (shared3) of first column in
                        // degree list as head of hash bucket
                        firstCol = col.Shared3[headColumn];
                        col.Shared3[headColumn] = c;
                    }
                    else
                    {
                        // degree list "hash" is empty, use head as hash bucket
                        firstCol = -(headColumn + 2);
                        head[(long)hash] = -(c + 2);
                    }

                    col.Shared4[c] = firstCol; // hash_next

                    // save hash function in Col [col].shared3.hash
                    col.Shared3[c] = (long)hash;
                }
            }

            // The approximate external column degree is now computed.

            // === Supercolumn detection ===
            DetectSuperCols(col, a, head, pivotRowStart, pivotRowLength);

            // === Kill the pivotal column ===
            col.KillPrincipal(pivotCol);

            // === Clear mark ===
            tagMark = ClearMark(tagMark + maxDeg + 1, maxMark, nRow, row);

            // === Finalize the new pivot row, and column scores ===

            // for each column in pivot row
            rp2 = pivotRowStart;
            // compact the pivot row
            long newRp = rp2;
            rp2End = rp2 + pivotRowLength;
            while (rp2 < rp2End)
            {
                long c = a[rp2++];
                // skip dead columns
                if (col.IsDead(c))
                {
                    continue;
                }

                a[newRp++] = c;
                // add new pivot row to column
                a[col.Start[c] + col.Length[c]++] = pivotRow;

                // retrieve score so far and add on pivot row's degree. (we wait until here for
                // this in case the pivot row's degree was reduced due to mass elimination).
                long curScore = col.Shared2[c] + pivotRowDegree;

                // calculate the max possible score as the number of external columns minus the
                // 'k' value minus the columns thickness
                long maxScore = nCol - k - col.Shared1[c];

                // make the score the external degree of the union-of-rows
                curScore -= col.Shared1[c];

                // make sure score is less or equal than the max score
                curScore = Math.Min(curScore, maxScore);

                // store updated score
                col.Shared2[c] = curScore;

                // === Place column back in degree list ===
                nextCol = head[curScore];
                col.Shared4[c] = nextCol;
                col.Shared3[c] = Empty;
                if (nextCol != Empty)
                {
                    col.Shared3[nextCol] = c;
                }

                head[curScore] = c;

                // see if this score is less than current min
                minScore = Math.Min(minScore, curScore);
            }

            // === Resurrect the new pivot row ===
            if (pivotRowDegree > 0)
            {
                // update pivot row length to reflect any cols that were killed during super-col
                // detection and mass elimination
                row.Start[pivotRow] = pivotRowStart;
                row.Length[pivotRow] = newRp - pivotRowStart;
                row.Shared1[pivotRow] = pivotRowDegree;
                row.Shared2[pivotRow] = 0;
                // pivot row is no longer dead
            }
        }

        // === All principal columns have now been ordered ===
        return ngarbage;
    }

    /// <summary>order_children: number the non-principal columns after their supercolumn's.</summary>
    private static void OrderChildren(long nCol, Cols col, long[] p)
    {
        for (long i = 0; i < nCol; i++)
        {
            // find an un-ordered non-principal column
            if (!col.IsDeadPrincipal(i) && col.Shared2[i] == Empty)
            {
                long parent = i;
                // once found, find its principal parent
                do
                {
                    parent = col.Shared1[parent];
                }
                while (!col.IsDeadPrincipal(parent));

                // now, order all un-ordered non-principal columns along path to this parent.
                // collapse tree at the same time
                long c = i;
                // get order of parent
                long order = col.Shared2[parent];

                do
                {
                    // order this column
                    col.Shared2[c] = order++;
                    // collaps tree
                    col.Shared1[c] = parent;

                    // get immediate parent of this column
                    c = col.Shared1[c];

                    // continue until we hit an ordered column. There are guarranteed not to be
                    // anymore unordered columns above an ordered column
                }
                while (col.Shared2[c] == Empty);

                // re-order the super_col parent to largest order for this group
                col.Shared2[parent] = order;
            }
        }

        // === Generate the permutation ===
        for (long c = 0; c < nCol; c++)
        {
            p[col.Shared2[c]] = c;
        }
    }

    /// <summary>detect_super_cols: merge the columns of the pivot row whose patterns are identical.</summary>
    private static void DetectSuperCols(Cols col, long[] a, long[] head, long rowStart, long rowLength)
    {
        long rp = rowStart;
        long rpEnd = rp + rowLength;
        while (rp < rpEnd)
        {
            long c0 = a[rp++];
            if (col.IsDead(c0))
            {
                continue;
            }

            // get hash number for this column
            long hash = col.Shared3[c0];

            // === Get the first column in this hash bucket ===
            long headColumn = head[hash];
            long firstCol;
            if (headColumn > Empty)
            {
                firstCol = col.Shared3[headColumn];
            }
            else
            {
                firstCol = -(headColumn + 2);
            }

            // === Consider each column in the hash bucket ===
            for (long superC = firstCol; superC != Empty; superC = col.Shared4[superC])
            {
                long length = col.Length[superC];

                // prev_c is the column preceding column c in the hash bucket
                long prevC = superC;

                // === Compare super_c with all columns after it ===
                for (long c = col.Shared4[superC]; c != Empty; c = col.Shared4[c])
                {
                    // not identical if lengths or scores are different
                    if (col.Length[c] != length || col.Shared2[c] != col.Shared2[superC])
                    {
                        prevC = c;
                        continue;
                    }

                    // compare the two columns
                    long cp1 = col.Start[superC];
                    long cp2 = col.Start[c];

                    long i;
                    for (i = 0; i < length; i++)
                    {
                        // the columns are "clean" (no dead rows); row indices will same order for
                        // both supercols, no gather scatter nessasary
                        if (a[cp1++] != a[cp2++])
                        {
                            break;
                        }
                    }

                    // the two columns are different if the for-loop "broke"
                    if (i != length)
                    {
                        prevC = c;
                        continue;
                    }

                    // === Got it! two columns are identical ===
                    col.Shared1[superC] += col.Shared1[c]; // thickness
                    col.Shared1[c] = superC; // parent
                    col.KillNonPrincipal(c);
                    // order c later, in order_children()
                    col.Shared2[c] = Empty;
                    // remove c from hash bucket
                    col.Shared4[prevC] = col.Shared4[c];
                }
            }

            // === Empty this hash bucket ===
            if (headColumn > Empty)
            {
                // corresponding degree list "hash" is not empty
                col.Shared3[headColumn] = Empty;
            }
            else
            {
                // corresponding degree list "hash" is empty
                head[hash] = Empty;
            }
        }
    }

    /// <summary>garbage_collection: compact the columns, then the rows; answers the new pfree.</summary>
    private static long GarbageCollection(long nRow, long nCol, Rows row, Cols col, long[] a, long pfree)
    {
        // === Defragment the columns ===
        long pdest = 0;
        for (long c = 0; c < nCol; c++)
        {
            if (col.IsAlive(c))
            {
                long psrc = col.Start[c];

                // move and compact the column
                col.Start[c] = pdest;
                long length = col.Length[c];
                for (long j = 0; j < length; j++)
                {
                    long r = a[psrc++];
                    if (row.IsAlive(r))
                    {
                        a[pdest++] = r;
                    }
                }

                col.Length[c] = pdest - col.Start[c];
            }
        }

        // === Prepare to defragment the rows ===
        for (long r = 0; r < nRow; r++)
        {
            if (row.IsDead(r) || row.Length[r] == 0)
            {
                // This row is already dead, or is of zero length. Cannot compact a row of zero
                // length, so kill it.
                row.Kill(r);
            }
            else
            {
                // save first column index in Row [r].shared2.first_column
                long psrc = row.Start[r];
                row.Shared2[r] = a[psrc];
                // flag the start of the row with the one's complement of row
                a[psrc] = OnesComplement(r);
            }
        }

        // === Defragment the rows ===
        long src = pdest;
        while (src < pfree)
        {
            // find a negative number ... the start of a row
            if (a[src++] < 0)
            {
                src--;
                // get the row index
                long r = OnesComplement(a[src]);
                // restore first column index
                a[src] = row.Shared2[r];
                // move and compact the row
                row.Start[r] = pdest;
                long length = row.Length[r];
                for (long j = 0; j < length; j++)
                {
                    long c = a[src++];
                    if (col.IsAlive(c))
                    {
                        a[pdest++] = c;
                    }
                }

                row.Length[r] = pdest - row.Start[r];
            }
        }

        // === Return the new value of pfree ===
        return pdest;
    }

    /// <summary>clear_mark: reset the alive rows' marks when the tag would pass its ceiling.</summary>
    private static long ClearMark(long tagMark, long maxMark, long nRow, Rows row)
    {
        if (tagMark <= 0 || tagMark >= maxMark)
        {
            for (long r = 0; r < nRow; r++)
            {
                if (row.IsAlive(r))
                {
                    row.Shared2[r] = 0;
                }
            }

            tagMark = 1;
        }

        return tagMark;
    }
}
