using JGraph.Data;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// A table's row names written whole in the MATLAB dialect - <c>T.Row = v</c>, <c>T.Properties.RowNames = v</c> -
/// checked in the order R2025b's rowNamesDim.validateAndAssignLabels checks them (open item 373, ADR 0410; probe
/// p11b4).
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// The row names <paramref name="value"/> sets on a table of <paramref name="height"/> rows, or <c>null</c> when
    /// it removes them: a cell of character vectors or a string array, each name holding a character that is not
    /// white space and none missing (<c>MATLAB:table:InvalidRowNames</c>); a 0-by-0 one removes the names; the
    /// names trimmed, one for each row (<c>MATLAB:table:IncorrectNumberOfRowNames</c>) and none twice
    /// (<c>MATLAB:table:DuplicateRowNames</c>).
    /// </summary>
    internal static string[]? MatlabRowNamesWritten(JgsValue value, int height, int line, int col)
    {
        static bool IsCharRowName(JgsValue v) => (v.Type == JgsType.String && !v.IsCharMatrix) || IsEmptyCharRow(v);

        string[]? names = value.IsStringArray
            ? [.. Enumerable.Range(0, value.ArrayLength).Select(i => value.ElementAt(i).AsString)]
            : value.Type == JgsType.Cell && Array.TrueForAll(value.AsCell, IsCharRowName)
                ? [.. value.AsCell.Select(static v => IsEmptyCharRow(v) ? string.Empty : v.AsString)]
                : null;
        if (names is null || names.Any(static n => IsMissingText(n) || string.IsNullOrWhiteSpace(n)))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:InvalidRowNames",
                "The RowNames property must be a string array or a cell array, with each name containing one or more characters.");
        }

        if (names.Length == 0 && SizeDims(value) is [0, 0])
        {
            return null;
        }

        names = Array.ConvertAll(names, static n => n.Trim());
        if (names.Length != height)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:table:IncorrectNumberOfRowNames",
                "The RowNames property must contain one name for each row in the table.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (!seen.Add(name))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:table:DuplicateRowNames", $"Duplicate table row name: '{name}'.");
            }
        }

        return names;
    }
}
