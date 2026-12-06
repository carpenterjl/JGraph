namespace JGraph.Scripting.Jgs;

/// <summary>
/// Open item 366 (ADR 0402): which index writes delete, in the MATLAB dialect. R2025b decides by the
/// statement's text, not by the value: only a literal <c>[]</c> (also <c>([])</c>, <c>[[]]</c>) or
/// <c>''</c> (also <c>['']</c>) on the right of a paren write deletes. <c>x(2) = zeros(0, 0)</c>,
/// <c>int8([])</c>, <c>[[] []]</c>, a variable or a function answering <c>[]</c>, and a <c>deal</c>'s
/// <c>[]</c> are count mismatches (probes p10b1 to p10b3). <c>''</c> deletes from a built-in value only:
/// written into a string array, a datetime, a duration, a calendarDuration, a categorical or a table it
/// is the value it converts to. subsasgn and setfield read the value instead: a 0-by-0 double or char
/// deletes (<see cref="JgsBuiltins"/>' subsasgn writes it back as the literal).
/// </summary>
internal sealed partial class Interpreter
{
    /// <summary>
    /// Whether the plain index write under way deletes by its text: true for a deletion literal, false
    /// for any other right-hand side, null outside such a write (a JGS session, or code that writes by
    /// value), where an empty value is read as it always was. A write the roads rebuild through a slot
    /// (a <see cref="PreEvaluated"/> right-hand side) keeps the statement's answer; a multiple assignment
    /// never deletes (<c>[x(2), y] = deal([], 1)</c> is a count mismatch in R2025b).
    /// </summary>
    private bool? _deletionSyntax;

    /// <summary>Whether the write under way may delete: anything but a MATLAB write whose right side is not a deletion literal.</summary>
    private bool DeletionSyntaxAllows => _deletionSyntax != false;

    /// <summary>
    /// An assignment, with the MATLAB dialect's deletion decided from its text first (open item 366,
    /// ADR 0402); the write itself is <see cref="EvaluateAssignCore"/>.
    /// </summary>
    private JgsValue EvaluateAssign(AssignExpr assign, JgsEnvironment env)
    {
        bool many = _multipleAssignment;
        if (!Dialect.IsMatlab || assign.Op != TokenType.Assign || assign.Target is VariableExpr
            || (assign.Value is PreEvaluated && !many))
        {
            return EvaluateAssignCore(assign, env);
        }

        bool? outer = _deletionSyntax;
        _multipleAssignment = false; // code a write runs (a set method) writes its own statements
        bool deletes = !many && IsDeletionLiteral(assign.Value);
        if (deletes && IsCharDeletionLiteral(assign.Value))
        {
            if (assign.Target is CallExpr or IndexExpr && CharDeletesFrom(assign.Target, env))
            {
                // '' deletes as [] does: the roads see the empty double they have always deleted with.
                assign = new AssignExpr(assign.Target, TokenType.Assign,
                    new ArrayLiteral(System.Array.Empty<Expr>()) { Line = assign.Value.Line, Column = assign.Value.Column })
                {
                    Line = assign.Line,
                    Column = assign.Column,
                };
            }
            else
            {
                deletes = false;
            }
        }

        _deletionSyntax = deletes;
        try
        {
            return EvaluateAssignCore(assign, env);
        }
        finally
        {
            _deletionSyntax = outer;
            _multipleAssignment = many;
        }
    }

    /// <summary>Set while a multiple assignment writes its targets one by one: none of those writes deletes.</summary>
    private bool _multipleAssignment;

    /// <summary>One target of a multiple assignment, written as R2025b writes it: never a deletion (probe p10b2 vr5, p10b3 ob5).</summary>
    private void AssignOneOfMany(AssignExpr assignment, JgsEnvironment env)
    {
        bool outer = _multipleAssignment;
        _multipleAssignment = true;
        try
        {
            EvaluateAssign(assignment, env);
        }
        finally
        {
            _multipleAssignment = outer;
        }
    }

    /// <summary>
    /// An empty written by one subscript into the shapeless 0-by-0 at a position, which is not a deletion:
    /// R2025b's <c>MATLAB:subsassigndimmismatch</c> naming the indices, not the count mismatch (probe p10b1
    /// emp_z00_l2, emp_z10_oor; open item 366, ADR 0402). Null for every other write.
    /// </summary>
    private JgsRuntimeException? EmptyIntoShapeless(JgsValue target, JgsValue rhs, Node at) =>
        Dialect.IsMatlab && target.Type == JgsType.Array && target.Rows == 0 && target.Cols == 0 && target.Dims.Length == 2
        && rhs.Type == JgsType.Array && rhs.ArrayLength == 0 && !rhs.IsStringArray
            ? DimensionMismatch(at)
            : null;

    /// <summary>
    /// <c>x = []; x(2, :) = zeros(0, 0)</c>: a 0-by-0 written by two subscripts into the shapeless 0-by-0, one
    /// naming a position, is R2025b's <c>MATLAB:subsassigndimmismatch</c>; a 1-by-0 there grows the empty
    /// (probe p10b1 emp_z00_r2, emp_z10_r2; open item 366, ADR 0402).
    /// </summary>
    private void RefuseEmptyIntoShapelessGrid(JgsValue target, JgsValue rhs, TokenType op, JgsValue? rowIndex, JgsValue? colIndex, Node at)
    {
        if (Dialect.IsMatlab && op == TokenType.Assign && target.Rows == 0 && target.Cols == 0
            && rhs.Type == JgsType.Array && !rhs.IsStringArray && rhs.Rows == 0 && rhs.Cols == 0 && rhs.Dims.Length == 2
            && (SelectsAny(rowIndex) || SelectsAny(colIndex)))
        {
            throw DimensionMismatch(at);
        }

        static bool SelectsAny(JgsValue? index) => index switch
        {
            null => false,
            { Type: JgsType.Array } when JgsBuiltins.IsLogicalValue(index) => System.Array.Exists(index.BoxedElements(), static e => e.AsNumber != 0),
            { Type: JgsType.Array } => index.ArrayLength > 0,
            _ => true,
        };
    }

    /// <summary>
    /// <c>x(:) = v</c> with no <c>x</c> and a datetime, duration, calendarDuration or categorical <c>v</c>: the
    /// class's own colon write on nothing, which leaves its 0-by-0 for a scalar or empty <c>v</c> and is the
    /// count mismatch for more (probe p10b2 tm1 to tm11; open item 366, ADR 0402). Null for any other value.
    /// </summary>
    private JgsValue? ColonOfObjectOnNothing(Expr container, JgsValue rhs, AssignExpr assign, JgsEnvironment env)
    {
        if (!rhs.IsTime && !rhs.IsCategorical)
        {
            return null;
        }

        long count = 1;
        foreach (int extent in JgsBuiltins.SizeDims(rhs))
        {
            count *= extent;
        }

        if (count > 1)
        {
            throw new JgsRuntimeException(assign.Line, assign.Column, "MATLAB:matrix:singleSubscriptNumelMismatch",
                "Unable to perform assignment because the left and right sides have a different number of elements.");
        }

        JgsValue empty = JgsBuiltins.IsCalendarDuration(rhs)
            ? JgsBuiltins.CalendarValue([], EmptyBracket(), rhs.TimeTag!.Format)
            : KeepTextKind(rhs, EmptyBracket());
        if (container is VariableExpr fresh)
        {
            ScopeOf(fresh.Name, env).Declare(fresh.Name, empty);
        }
        else
        {
            AssignToMember((MemberExpr)container, empty, env);
        }

        return empty;
    }

    /// <summary>
    /// An empty plain value - a number, a logical or a char with no elements - which R2025b writes as a count or
    /// a size, never a deletion, unless the statement's text deletes. Safe on any value (a char's or a scalar's
    /// <see cref="JgsValue.ArrayLength"/> is not).
    /// </summary>
    private static bool IsEmptyPlain(JgsValue value) => value.Type switch
    {
        JgsType.Array => value.ArrayLength == 0 && !value.IsStringArray && !value.IsTime && !value.IsCategorical,
        JgsType.String => value.IsCharMatrix ? value.Rows * value.Cols == 0 : value.AsString.Length == 0,
        _ => false,
    };

    /// <summary>A char row with no characters, the 0-by-0 <c>''</c> (not a char matrix).</summary>
    private static bool IsEmptyCharRow(JgsValue value) =>
        value.Type == JgsType.String && !value.IsCharMatrix && !value.IsStringArray && value.AsString.Length == 0;

    /// <summary>
    /// A <c>''</c> that is not a deletion, written by two subscripts into a number, a logical or the empty: the
    /// 0-by-0 it is, so <c>x(2, :) = Q</c> names R2025b's sizes and <c>x = []; x(:, :) = Q</c> stays 0-by-0
    /// (probe p10b1 num_eq_r2, emp_eq_cc; open item 366, ADR 0402). Any other right-hand side as it came.
    /// </summary>
    private JgsValue EmptyCharAsEmpty(JgsValue target, JgsValue rhs) =>
        Dialect.IsMatlab && _deletionSyntax == false && IsEmptyCharRow(rhs) && target.Type == JgsType.Array && !target.IsStringArray && !target.IsTime
            && !target.IsCategorical && !target.IsCharMatrix
            ? EmptyBracket()
            : rhs;

    /// <summary>The spellings of <c>''</c> that delete: <c>''</c> itself and <c>['']</c>.</summary>
    private static bool IsCharDeletionLiteral(Expr value) =>
        value is StringLiteral { IsChar: true, Value.Length: 0 }
        || (value is ArrayLiteral { Elements: [var only] } && IsCharDeletionLiteral(only));

    /// <summary>
    /// Whether <c>''</c> deletes from what a paren write names: it does from a number, a logical, a char,
    /// a cell, a struct, a sparse matrix and an object array (probe_116), and is the value it converts to in a
    /// string array, a time, a calendarDuration, a categorical or a table (probe p10b3 q1 to q18), and the value
    /// stored in a containers.Map or a dictionary. A container this
    /// cannot read without running code is taken as a built-in one; nothing there at all is the deletion
    /// from nothing it is refused as.
    /// </summary>
    private bool CharDeletesFrom(Expr target, JgsEnvironment env)
    {
        Expr container = target is CallExpr call ? call.Callee : ((IndexExpr)target).Target;
        if (PeekWriteContainer(container, env) is not { } held)
        {
            return true;
        }

        // A containers.Map or a dictionary stores '' under its key (oi_values_leftovers v27).
        return !(held.IsStringArray || held.IsTime || held.IsCategorical || JgsBuiltins.IsCalendarDuration(held)
            || held.Type == JgsType.Table || JgsBuiltins.IsKeyedCollection(held));
    }
}
