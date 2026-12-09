using JGraph.Data;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// V6 (ADR 0167): composite writes store back. A write whose path passes through a <em>computed</em>
/// level — a table's variable or its <c>Properties</c>, a graphics property, a <c>datetime</c>'s
/// component or property, a dictionary's cell value under braces: where the value read out is
/// built for the read and is not the storage — is get, modify, set: the level's value is read into
/// a scratch slot, the rest of the path is written into the slot by the ordinary roads (so M3, M10,
/// M14 and M16 apply to it as to any variable), and the slot is put back through the level's
/// setter, once; a holder the setter rebuilt is then stored back where it was read from — a
/// variable, a field, a cell element — by <see cref="StoreBack"/>, and a holder that is a
/// reference (a graphics handle) needs no storing.
/// </summary>
/// <remarks>
/// The walk down to the level reads only what a peek can see without running anything: a bound
/// name, a literal field of a scalar struct, a cell slot named by a number already in hand. A path
/// it cannot see along is left to the roads that were there before.
/// </remarks>
internal sealed partial class Interpreter
{
    /// <summary>No script can spell this, so nothing can collide with it.</summary>
    private const string LevelSlot = "level";

    /// <summary>
    /// Runs the write when its path passes through a computed level, and says whether it did.
    /// <paramref name="target"/> has had its parts evaluated already when any could run script
    /// code, so the peeks below evaluate nothing twice (M15).
    /// </summary>
    private bool TryWriteThroughComputedLevel(
        Expr target, AssignExpr assign, JgsValue rhs, bool owned, JgsEnvironment env, out JgsValue result)
    {
        result = rhs;

        // The common write — x(i) = v, s.f = v on something that is not a table — leaves at once.
        Expr? inner = InnerOf(target);
        if (inner is VariableExpr direct)
        {
            if (!LookUp(direct.Name, env, out JgsValue bound) || !IsComputedHolder(bound, target, target))
            {
                return false;
            }
        }

        var chain = new List<Expr>();
        for (Expr? node = target; node is not null; node = InnerOf(node))
        {
            chain.Add(node);
        }

        chain.Reverse();
        if (chain[0] is not VariableExpr root)
        {
            return false;
        }

        // A level that does not exist yet is created by get, modify, set as well (below); a name
        // never bound is the first such level. A cleared global keeps the roads it has (#158).
        bool creates = Dialect.IsMatlab && assign.Op == TokenType.Assign;
        if (!LookUp(root.Name, env, out JgsValue? held))
        {
            if (!creates || env.IsGlobal(root.Name))
            {
                return false;
            }

            held = null;
        }

        for (int k = 0; k + 1 < chain.Count; k++)
        {
            Expr step = chain[k + 1];
            if (held is null || creates)
            {
                if (chain.Count - (k + 2) == 0 && (held is null || !IsComputedHolder(held, step, target)))
                {
                    return false; // a last step on whatever is there is the ordinary roads'
                }

                if (held is null || !IsComputedHolder(held, step, target))
                {
                    switch (ClassifyLevel(held, chain, k + 1, env, out JgsValue? next, out JgsValue? start, out Expr? backTo))
                    {
                        case LevelKind.Continue:
                            held = next;
                            continue;
                        case LevelKind.Create:
                            result = WriteThroughAbsentLevel(chain, k + 1, held, start, target, assign, rhs, env, backTo);
                            return true;
                        default:
                            return false;
                    }
                }
            }

            if (IsComputedHolder(held!, step, target))
            {
                if (step is BraceIndexExpr brace)
                {
                    result = held!.Type == JgsType.Table
                        ? WriteTableBrace(chain[k], held.AsTable, brace, assign, rhs, env)
                        : WriteDictionaryBrace(chain[k], held, brace, target, assign, rhs, env);
                    return true;
                }

                // T(rows, vars) = rhs, T(rows, :) = [], T(:, vars) = [] (V6, #117): the paren is
                // the whole target, and the holder is a table.
                if (step is CallExpr or IndexExpr)
                {
                    IReadOnlyList<Expr> subscripts = step is CallExpr call ? call.Arguments : ((IndexExpr)step).Indices;
                    result = WriteTableParen(chain[k], held!.AsTable, subscripts, step, assign, rhs, env);
                    return true;
                }

                // A whole-value set binds the right-hand side (M2); a partial one hands it to the
                // ordinary roads, which bind what they store.
                JgsValue given = ReferenceEquals(step, target) && !owned && assign.Op == TokenType.Assign
                    ? CopyForBinding(rhs)
                    : rhs;
                result = WriteThroughLevel(chain[k], held!, (MemberExpr)step, target, assign, given, env);
                return true;
            }

            if (k + 2 >= chain.Count || !TryPeekStep(held!, step, out JgsValue peeked))
            {
                return false;
            }

            held = peeked;
        }

        return false;
    }

    // ---- levels that do not exist yet (V6, #82, #83) -------------------------------------------------

    private enum LevelKind
    {
        /// <summary>The ordinary roads take it from here.</summary>
        Ordinary,

        /// <summary>The level exists and the walk goes on through it.</summary>
        Continue,

        /// <summary>The level does not exist, and the ordinary roads cannot create it: get, modify, set.</summary>
        Create,
    }

    /// <summary>
    /// What the walk finds at <c>chain[level]</c> on <paramref name="held"/> (null: nothing there).
    /// The ordinary roads already create a field path with an optional final paren
    /// (<c>s.a.b(3) = 9</c>), a cell slot with a final paren (<c>c{3}(2) = 9</c>) and a struct
    /// array's element with one field (<c>s(3).f = 9</c>); everything past that - <c>x.y(3).z</c>,
    /// <c>c{3}.f</c>, <c>s.c{2}(3)</c>, <c>c{2}.a(2).b</c> - is created here, one level at a time.
    /// </summary>
    private LevelKind ClassifyLevel(
        JgsValue? held, List<Expr> chain, int level, JgsEnvironment env, out JgsValue? next, out JgsValue? start, out Expr? backTo)
    {
        next = null;
        start = null;
        backTo = null;
        Expr step = chain[level];
        int rest = chain.Count - (level + 1);
        bool nothing = held is null
            || (held.Type == JgsType.Array && held.ArrayLength == 0 && !held.IsStringArray && !held.IsTime);
        bool plainStruct = held is { Type: JgsType.Struct, ClassName: null };

        switch (step)
        {
            case MemberExpr { Field: { } field }:
                if (plainStruct && !held!.IsStructArray && held.AsStruct.TryGetValue(field, out JgsValue? child))
                {
                    next = child;
                    return LevelKind.Continue;
                }

                // o.p(6).f = 9: the walk goes on through an object's property (V6), so a level
                // past it is created here and stored back through the property's setter.
                if (held is { Type: JgsType.Object, IsObjectArray: false } && held.AsObject.Fields.TryGetValue(field, out JgsValue? property))
                {
                    RequirePassThrough(held, field, step); // U6
                    next = property;
                    return LevelKind.Continue;
                }

                // x = {}; x.a{2} = 1 starts a struct as [] does (open item 347, ADR 0384; probe p8d3 e14).
                if (nothing || (plainStruct && !held!.IsStructArray) || (held is not null && IsEmptyDotHolder(held)))
                {
                    return OrdinaryRoadsCreate(chain, level + 1) ? LevelKind.Ordinary : LevelKind.Create;
                }

                return LevelKind.Ordinary;

            case BraceIndexExpr brace:
                if (!nothing && held!.Type != JgsType.Cell)
                {
                    return LevelKind.Ordinary;
                }

                // A slot holding an empty cell or char under a field write is created as [] is (open
                // item 320, measured: c = {{}}; c{1}.f = 1 makes a struct).
                if (!nothing && TryPeekStep(held!, step, out JgsValue slot)
                    && !(slot.Type == JgsType.Array && slot.ArrayLength == 0 && !slot.IsStringArray)
                    && !(rest > 0 && chain[level + 1] is MemberExpr && IsEmptyDotHolder(slot)))
                {
                    next = slot;
                    return LevelKind.Continue;
                }

                // p{c}.Layout.Row = 1 (open item 383, ADR 0417): a slot named by inert subscripts - a
                // variable, an expression of them, several of them - is read now, as a literal is
                // above; it was taken for a new slot and the value it held was replaced by a struct.
                if (!nothing && Dialect.IsMatlab && InertCellSlot(held!, brace, env, out bool whole383) is { } named383
                    && !(named383.Type == JgsType.Array && named383.ArrayLength == 0 && !named383.IsStringArray)
                    && !(rest > 0 && chain[level + 1] is MemberExpr && IsEmptyDotHolder(named383)))
                {
                    // p{c, k}.A.B = v, p{mask}.A.B = v: the ordinary roads write through one number
                    // only, so otherwise the slot's value is read into the scratch slot, written there,
                    // and put back whole.
                    if (whole383)
                    {
                        start = CopyForBinding(named383);
                        return LevelKind.Create;
                    }

                    next = named383;
                    return LevelKind.Continue;
                }

                // c{end}(end).p = 1 (open item 127): an end in the brace is the cell's own, and the
                // slot it names is read as a literal one would be.
                if (!nothing && Dialect.IsMatlab && brace.Indices.Count == 1 && MentionsEnd(brace.Indices[0])
                    && EvaluateIndexArgument(brace.Indices[0], held!.AsCell.Length, env) is { Type: JgsType.Number } named
                    && named.AsNumber == Math.Floor(named.AsNumber)
                    && (int)named.AsNumber - Dialect.IndexBase is int named0 && named0 >= 0 && named0 < held.AsCell.Length
                    && held.AsCell[named0] is var inSlot
                    && !(inSlot.Type == JgsType.Array && inSlot.ArrayLength == 0 && !inSlot.IsStringArray))
                {
                    next = inSlot;
                    return LevelKind.Continue;
                }

                // c{3}(2) = 9 is the ordinary roads' own conjuring, from a name or a field path.
                return rest == 1 && chain[^1] is CallExpr or IndexExpr && brace.Indices.Count == 1
                       && chain[level - 1] is VariableExpr or MemberExpr
                    ? LevelKind.Ordinary
                    : LevelKind.Create;

            case CallExpr or IndexExpr:
            {
                IReadOnlyList<Expr> subscripts = step is CallExpr call ? call.Arguments : ((IndexExpr)step).Indices;

                // ch(1).YData(1) = 42: one handle out of an array of them, on the way to a property (V6).
                if (!nothing && TryPeekHandleElement(held!, subscripts, out JgsValue? handle))
                {
                    next = handle;
                    return LevelKind.Continue;
                }

                // d(2).Year = 2000 (V6, #127): the elements are read out as the time they are, the
                // component is set on that, and the result is written back over the same elements
                // by the ordinary paren road - get, modify, set on a selection.
                if (!nothing && held!.IsTime && rest >= 1 && chain[level + 1] is MemberExpr)
                {
                    start = IndexInto(held, subscripts, step, env);
                    return LevelKind.Create;
                }

                // st.list(2).p = 9, c{1}(2).p = 9, a(2).name(1).p = 0 (open item 127): one element of
                // an array of value objects reached through a field, a cell or another object is read
                // out - or made by the constructor, past the end - the rest of the path is written
                // into it, and the element goes back by the paren road, which grows the array as
                // R2025b does. An array a variable holds keeps its own road for a(2).p = v.
                if (!nothing && Dialect.IsMatlab && rest >= 1 && chain[level + 1] is MemberExpr
                    && held!.Type == JgsType.Object && !held.ObjectClass.IsHandle
                    && (chain[level - 1] is not VariableExpr || rest > 1)
                    && TryValueObjectElement(held, subscripts, step, env, out start, out int? linear))
                {
                    // Several subscripts go back as the one position they named: st.list(1, 2, 2).
                    if (linear is int linearAt && subscripts.Count > 1)
                    {
                        backTo = new CallExpr(chain[level - 1], [new PreEvaluated(JgsValue.Number(linearAt + Dialect.IndexBase)) { Line = step.Line, Column = step.Column }])
                        {
                            Line = step.Line,
                            Column = step.Column,
                        };
                    }

                    return LevelKind.Create;
                }

                if (!nothing && !plainStruct)
                {
                    return LevelKind.Ordinary;
                }

                if (plainStruct && subscripts.Count == 1 && (NamedPosition(subscripts[0]) ?? InertPosition(subscripts[0], held!, env)) is int position
                    && position >= 0 && position < held!.AsStructArray.Length)
                {
                    next = JgsValue.Struct(held.AsStructArray.Elements[position]); // a peek, never written through
                    return LevelKind.Continue;
                }

                // r(1, 1, 2).a = 5 (open item 127): several subscripts name an element of the struct
                // array through its positions, and the ordinary road writes it there.
                if (plainStruct && Dialect.IsMatlab && subscripts.Count > 1
                    && StructPositionWithin(held!, subscripts, step, env) is { } gridAt)
                {
                    next = JgsValue.Struct(held!.AsStructArray.Elements[(int)gridAt.AsNumber]); // a peek, never written through
                    return LevelKind.Continue;
                }

                // s(3).f = 9 grows a named struct array on the ordinary road.
                if (rest == 1 && chain[level + 1] is MemberExpr && subscripts.Count == 1 && chain[level - 1] is VariableExpr)
                {
                    return LevelKind.Ordinary;
                }

                // A new element starts with every field the array has, each holding [].
                start = plainStruct ? JgsValue.Struct(held!.AsStructArray.NewElement()) : null;
                return LevelKind.Create;
            }

            default:
                return LevelKind.Ordinary;
        }
    }

    /// <summary>Whether the steps from <paramref name="from"/> are fields with at most a final paren - what the ordinary roads create.</summary>
    private static bool OrdinaryRoadsCreate(List<Expr> chain, int from)
    {
        for (int i = from; i < chain.Count; i++)
        {
            if (chain[i] is MemberExpr { Field: not null })
            {
                continue;
            }

            if (i == chain.Count - 1 && chain[i] is CallExpr or IndexExpr)
            {
                continue;
            }

            return false;
        }

        return true;
    }

    /// <summary>The 0-based position a subscript names when it is a whole number already in hand, or null.</summary>
    /// <summary>
    /// The position an inert subscript names in a struct array, read now: <c>s(k).a(2) = 9</c> with a
    /// variable <c>k</c> walks into the element <c>k</c> names, where it was taken for a new element and
    /// the field it held was lost (open item 347, ADR 0384). Null when the subscript may run script code
    /// (the target was then pre-evaluated, and <see cref="NamedPosition"/> reads it) or names no one position.
    /// </summary>
    private int? InertPosition(Expr subscript, JgsValue structs, JgsEnvironment env)
    {
        if (!Dialect.IsMatlab || !IsInert(subscript, env)
            || EvaluateIndexArgument(subscript, structs.AsStructArray.Length, env) is not { Type: JgsType.Number } named
            || named.AsNumber != Math.Floor(named.AsNumber))
        {
            return null;
        }

        return (int)named.AsNumber - Dialect.IndexBase;
    }

    private int? NamedPosition(Expr subscript)
    {
        double named = subscript switch
        {
            PreEvaluated { Value.Type: JgsType.Number } ready => ready.Value.AsNumber,
            NumberLiteral literal => literal.Value,
            _ => double.NaN,
        };
        return named == Math.Floor(named) ? (int)named - Dialect.IndexBase : null;
    }

    /// <summary>
    /// Creates <c>chain[level]</c> by get, modify, set: the rest of the path is written into a
    /// scratch slot - which starts from nothing, or from a fresh element of the struct array the
    /// level belongs to - by the ordinary assignment, and the slot is then assigned to the level
    /// itself, which is one step shorter and so ends on a road that exists. Nothing is stored
    /// until the inner write has succeeded (M14).
    /// </summary>
    private JgsValue WriteThroughAbsentLevel(
        List<Expr> chain, int level, JgsValue? holder, JgsValue? start, Expr target, AssignExpr assign, JgsValue rhs,
        JgsEnvironment env, Expr? backTo = null)
    {
        Expr at = chain[level];
        var scratch = new JgsEnvironment(env);
        if (start is not null)
        {
            scratch.Declare(LevelSlot, start);
        }

        var slot = new VariableExpr(LevelSlot) { Line = at.Line, Column = at.Column };
        var inner = new AssignExpr(ReplaceNode(target, at, slot), TokenType.Assign,
            new PreEvaluated(rhs) { Line = assign.Value.Line, Column = assign.Value.Column })
        {
            Line = assign.Line,
            Column = assign.Column,
        };
        JgsValue result = EvaluateAssign(inner, scratch);
        if (!scratch.TryGet(LevelSlot, out JgsValue written))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "This write names a level it did not create.");
        }

        // Every element of a struct array has every field: a field the new element gained is
        // given to the rest before the element goes in, as s(3).w = 1 does on the ordinary road.
        if (at is CallExpr or IndexExpr && holder is { Type: JgsType.Struct } && written.Type == JgsType.Struct
            && !written.IsStructArray)
        {
            JgsStructArray owner = EvaluateForWrite(chain[level - 1], env).WritableStructArray();
            foreach (string field in written.AsStruct.Keys)
            {
                owner.EnsureField(field);
            }
        }

        var outer = new AssignExpr(backTo ?? at, TokenType.Assign, new PreEvaluated(written) { Line = at.Line, Column = at.Column })
        {
            Line = assign.Line,
            Column = assign.Column,
        };
        EvaluateAssign(outer, env);
        return result;
    }

    /// <summary>The expression a path node is a step on, or null at the root.</summary>
    private static Expr? InnerOf(Expr node) => node switch
    {
        MemberExpr member => member.Target,
        BraceIndexExpr brace => brace.Target,
        CallExpr call => call.Callee,
        IndexExpr index => index.Target,
        _ => null,
    };

    /// <summary>
    /// Whether <paramref name="step"/> on <paramref name="holder"/> is a computed level: a table's
    /// dot, or its brace when the brace is the whole target (<c>T{r, v} = x</c>); a graphics
    /// handle's property when the write goes on past it (<c>p.YData(2) = 9</c> — the whole-value
    /// set <c>p.YData = y</c> keeps the road it has); a time value's property or component, whole
    /// or in part (<c>e.Day(2) = 15</c>, <c>c{1}.Format = 'yyyy'</c>); a dictionary's brace
    /// (<c>d{"k"}(1) = 9</c>).
    /// </summary>
    private bool IsComputedHolder(JgsValue holder, Expr step, Expr target)
    {
        if (holder.Type == JgsType.Table)
        {
            // A table's dot; its brace or its paren when that is the whole target (T{r, v} = x,
            // T(r, :) = {…}, T(r, :) = []).
            return step is MemberExpr || (step is BraceIndexExpr or CallExpr or IndexExpr && ReferenceEquals(step, target));
        }

        if (step is BraceIndexExpr)
        {
            return holder.Type == JgsType.Struct && holder.ClassName == JgsBuiltins.DictionaryClassName;
        }

        if (step is not MemberExpr)
        {
            return false;
        }

        if (holder.IsTime)
        {
            return true;
        }

        // A matfile's variable is the file's (V6, #112): m.v = x, m.v(1, 2) = 8 and
        // m.Properties.Writable = true are all get, modify, set on the file or the settings.
        if (JgsBuiltins.IsMatFile(holder))
        {
            return true;
        }

        // A property with an accessor (V6, #27, #28: a get or a set method, or Dependent) and a
        // SetObservable property somebody listens to (#108) are get, modify, set when the write goes
        // on past them (o.p(2) = 9, o.s.v(2) = 5): the value is read by the getter, the slot is put
        // back through the property's setter, which is the one set and the one PreSet and PostSet
        // R2025b raises. The whole-value set o.p = v keeps the road it has, which calls the setter
        // itself. Inside the accessor's own body the property is the storage's, as is an unobserved
        // property without accessors, and the ordinary roads write it as before.
        if (holder.Type == JgsType.Object)
        {
            if (ReferenceEquals(step, target) || step is not MemberExpr { Field: { } field })
            {
                return false;
            }

            JgsClass definition = holder.ObjectClass;
            if (definition.Property(field) is not { } property)
            {
                return false;
            }

            // o.list(2).p = 9 with o.list an array of value objects (open item 121): the array is
            // read into the slot, the element written there by the ordinary road, and the array set
            // back through the property, as R2025b writes it.
            if (!holder.IsObjectArray && holder.AsObject.Fields.TryGetValue(field, out JgsValue? held)
                && held.Type == JgsType.Object && held.IsObjectArray && !held.ObjectClass.IsHandle)
            {
                return true;
            }

            return property.Dependent
                || (definition.TryGetter(field, out _) && !InAccessor(definition.GetterTag(field)))
                || (definition.TrySetter(field, out _) && !InAccessor(definition.SetterTag(field)))
                || (property.Observable && !holder.IsObjectArray && holder.AsObject.HasPropertyListener(field));
        }

        return holder.Type == JgsType.Number && !ReferenceEquals(step, target) && JgsHandleRegistry.TryGet(holder, out _);
    }

    /// <summary>
    /// One handle a subscript names out of an array of handles — or the one handle a number is,
    /// under <c>(1)</c> — when the position is a whole number already in hand.
    /// </summary>
    private bool TryPeekHandleElement(JgsValue held, IReadOnlyList<Expr> subscripts, out JgsValue? handle)
    {
        handle = null;
        if (subscripts.Count != 1 || NamedPosition(subscripts[0]) is not int position || position < 0)
        {
            return false;
        }

        if (IsHandleArrayValue(held) && position < held.ArrayLength)
        {
            handle = held.ElementAt(position);
            return true;
        }

        if (position == 0 && held.Type == JgsType.Number && JgsHandleRegistry.TryGet(held, out _))
        {
            handle = held;
            return true;
        }

        return false;
    }

    /// <summary>
    /// The one value a brace on a cell names when every subscript is inert (it runs no script code,
    /// so reading it here and again on the road that writes evaluates nothing that can tell), or null
    /// when the subscripts may run code, name no slot or name more than one (open item 383, ADR 0417).
    /// </summary>
    private JgsValue? InertCellSlot(JgsValue cell, BraceIndexExpr brace, JgsEnvironment env, out bool whole)
    {
        whole = brace.Indices.Count > 1;
        if (cell.Type != JgsType.Cell || brace.Indices.Count == 0 || !AllInert(brace.Indices, env))
        {
            return null;
        }

        JgsValue[] slots = cell.AsCell;
        if (slots.Length == 0)
        {
            return null;
        }

        // The subscripts are read over the cell's positions, so end, several subscripts and a mask
        // name what they name on any other read.
        var positions = new double[slots.Length];
        for (int i = 0; i < positions.Length; i++)
        {
            positions[i] = i;
        }

        try
        {
            JgsValue grid = slots.Length == 1 ? OneElementArray(JgsValue.Number(0)) : JgsMatrix.FromColumnMajorDims(positions, cell.Dims);
            JgsValue named = IndexInto(grid, brace.Indices, brace, env);
            if (named.Type == JgsType.Array && named.ArrayLength == 1 && !named.IsStringArray)
            {
                named = named.ElementAt(0); // a mask's pick is a 1-by-1 array
                whole = true;
            }

            return named is { Type: JgsType.Number } at
                && at.AsNumber >= 0 && at.AsNumber < slots.Length
                ? slots[(int)at.AsNumber]
                : null;
        }
        catch (JgsRuntimeException)
        {
            return null; // past the end or not a position: a new slot, created below
        }
    }

    /// <summary>What one step reads, where a peek can see it without running anything.</summary>
    private bool TryPeekStep(JgsValue held, Expr step, out JgsValue next)
    {
        next = JgsValue.Null;
        switch (step)
        {
            case MemberExpr { Field: { } field }
                when held.Type == JgsType.Struct && !held.IsStructArray:
                if (held.AsStruct.TryGetValue(field, out JgsValue? found))
                {
                    next = found;
                    return true;
                }

                return false;

            case MemberExpr { Field: { } property } when held.Type == JgsType.Object:
                if (!held.IsObjectArray && held.AsObject.Fields.TryGetValue(property, out JgsValue? holds))
                {
                    next = holds;
                    return true;
                }

                return false;

            case CallExpr { Arguments: var arguments } when TryPeekHandleElement(held, arguments, out JgsValue? ofCall):
                next = ofCall!;
                return true;

            case IndexExpr { Indices: var indices } when TryPeekHandleElement(held, indices, out JgsValue? ofIndex):
                next = ofIndex!;
                return true;

            case BraceIndexExpr { Indices.Count: 1 } brace when held.Type == JgsType.Cell:
            {
                double named = brace.Indices[0] switch
                {
                    PreEvaluated { Value.Type: JgsType.Number } ready => ready.Value.AsNumber,
                    NumberLiteral literal => literal.Value,
                    _ => double.NaN,
                };
                int position = (int)named - Dialect.IndexBase;
                if (named != Math.Floor(named) || position < 0 || position >= held.AsCell.Length)
                {
                    return false;
                }

                next = held.AsCell[position];
                return true;
            }

            default:
                return false;
        }
    }

    /// <summary>
    /// Get, modify, set at one computed level: <paramref name="level"/> on the holder
    /// <paramref name="holderExpr"/> reads as <paramref name="holder"/>.
    /// </summary>
    private JgsValue WriteThroughLevel(
        Expr holderExpr, JgsValue holder, MemberExpr level, Expr target, AssignExpr assign, JgsValue rhs,
        JgsEnvironment env)
    {
        string field = FieldName(level, env);
        field = holder.Type == JgsType.Table ? TableVariableAt(holder.AsTable, field, level, writing: true) : RefuseNumberedField(field, level); // open item 130
        if (holder.Type == JgsType.Object)
        {
            return WriteThroughObjectProperty(holder, field, level, target, assign, rhs, env);
        }

        if (JgsBuiltins.IsMatFile(holder))
        {
            return WriteThroughMatFile(holder, field, level, target, assign, rhs, env);
        }

        if (holder.Type != JgsType.Table)
        {
            return WriteThroughPropertyLevel(holderExpr, holder, field, level, target, assign, rhs, env);
        }

        Table table = holder.AsTable;

        // T.Var = v, T.Properties = p: the level is the whole target.
        if (ReferenceEquals(level, target))
        {
            JgsValue value = assign.Op == TokenType.Assign
                ? rhs
                : ApplyBinary(UnderlyingOp(assign.Op), JgsBuiltins.TableColumnValue(table, field, level.Line, level.Column), rhs, assign);
            Table rewritten = Dialect.IsMatlab && TableDimensionDot(table, field) == 1
                ? WriteTableVariablesWhole(table, value, level, env) // T.Variables = v (open item 128)
                : SetTableMember(table, field, value, whole: true, level);
            StoreBack(holderExpr, JgsValue.Table(rewritten), assign, env);
            return value;
        }

        // A variable the write names for the first time starts from the empty of its kind, as a
        // field does; a name the table answers to is read out as the value it is.
        bool known = field == "Properties" || table.TryGetColumn(field, out _) || table.RowTimes?.Name == field;

        // A write into the row names reads them first; T.Row(1) = [] is R2025b's refusal, not a deletion
        // (open item 373, ADR 0410).
        if (Dialect.IsMatlab && !known && TableDimensionDot(table, field) == 0)
        {
            if (_deletionSyntax == true && target is CallExpr or IndexExpr && ReferenceEquals(InnerOf(target), level))
            {
                throw new JgsRuntimeException(level.Line, level.Column, "MATLAB:table:NestedSubscriptingWithDotRowsDeletion",
                    $"Using '.{field}' with more than one level of subscripting to delete rows of a table is not supported. Use parenthesis subscripting directly on the table instead.");
            }

            JgsValue names = JgsBuiltins.TableRowNamesValue(table);
            JgsValue renamed = WriteIntoSlot(names, level, target, assign, rhs, env, out JgsValue named);
            StoreBack(holderExpr, JgsValue.Table(SetTableMember(table, field, renamed, whole: false, level)), assign, env);
            return named;
        }

        JgsValue current = known
            ? JgsBuiltins.TableColumnValue(table, field, level.Line, level.Column)
            : EmptyOfKind(rhs);

        // A text variable reads out as a cell, so a string written into one of its rows is wrapped
        // the way MATLAB's own string column would take it.
        if (current.Type == JgsType.Cell && rhs.Type == JgsType.String && assign.Op == TokenType.Assign
            && target is CallExpr or IndexExpr && ReferenceEquals(InnerOf(target), level))
        {
            rhs = JgsValue.Cell(new[] { rhs });
        }

        JgsValue written = WriteIntoSlot(current, level, target, assign, rhs, env, out JgsValue result);

        // T.v(2) = [] deletes from the variable only where the rows stay: R2025b refuses a deletion that would
        // change the table's height (open item 366, ADR 0402; probe p10b2 vr43), where the height was refused after.
        if (Dialect.IsMatlab && known && _deletionSyntax == true && field != "Properties" && table.RowCount > 0
            && target is CallExpr or IndexExpr && ReferenceEquals(InnerOf(target), level)
            && written.Type is JgsType.Array or JgsType.Cell or JgsType.String && written.Rows != table.RowCount)
        {
            throw new JgsRuntimeException(level.Line, level.Column, "MATLAB:table:EmptyAssignmentToVariableRows",
                "When deleting elements from a table variable using indexed assignment, the number of rows must not change. Specify the first subscript as a colon (':') and exactly one other subscript that is not a colon.");
        }

        StoreBack(holderExpr, JgsValue.Table(SetTableMember(table, field, written, whole: false, level)), assign, env);
        return result;
    }

    /// <summary>
    /// Get, modify, set at a property level (V6, #95-#99, #126, #132-#135): a graphics handle's
    /// property, read by its getter and written by its setter, the handle being the storage; or a
    /// time value's property or component, whose set rebuilds the value, stored back where it was
    /// read. The getter runs once here, after the subscripts (with their <c>end</c>s) and the
    /// right-hand side have run - <c>get;rhs;get;set</c> - and the setter once, after the inner
    /// write has succeeded (M14).
    /// </summary>
    private JgsValue WriteThroughPropertyLevel(
        Expr holderExpr, JgsValue holder, string field, MemberExpr level, Expr target, AssignExpr assign, JgsValue rhs,
        JgsEnvironment env)
    {
        JgsHandleEntry? handle = holder.IsTime ? null : JgsHandleRegistry.Require(holder, level.Line, level.Column);
        JgsValue result;
        JgsValue written;
        if (ReferenceEquals(level, target))
        {
            // A whole-value set reads nothing (h.Day = 1 on a duration is the setter's refusal, in
            // its words); a compound one reads the value it combines with.
            written = assign.Op == TokenType.Assign
                ? rhs
                : ApplyBinary(UnderlyingOp(assign.Op), PropertyOf(handle, holder, field, level), rhs, assign);
            result = written;
        }
        else
        {
            JgsValue current = PropertyOf(handle, holder, field, level);
            written = WriteIntoSlot(current, level, target, assign, rhs, env, out result);

            // A property that answered a handle (ax.XAxis.Color(1) = 0.5) is a reference: the inner
            // write landed on the object it names, and there is nothing to set.
            if (handle is not null && written.Type == JgsType.Number && current.Type == JgsType.Number
                && written.AsNumber == current.AsNumber && JgsHandleRegistry.TryGet(current, out _))
            {
                return result;
            }

            // ...and so is one that answered several (ax.YAxis(2).Color = c under yyaxis, open item 106),
            // when the write goes on to a property of the one it picks: p.YData(2) = 9 is a write into
            // numbers, however much [1 2 3] looks like figures 1, 2 and 3.
            if (handle is not null && WritesPastSubscript(target, level) && IsHandleArrayValue(current)
                && SameHandles(current, written))
            {
                return result;
            }

            // A scalar property read as a one-by-one goes back as the scalar it is (p.LineWidth(1) = 3).
            if (current.Type is JgsType.Number or JgsType.Bool && written.Type == JgsType.Array && written.ArrayLength == 1
                && !written.IsStringArray)
            {
                written = written.ElementAt(0);
            }
        }

        if (handle is not null)
        {
            JgsGraphicsProperties.Set(handle, field, written, level.Line, level.Column);
            return result;
        }

        StoreBack(holderExpr, JgsBuiltins.SetTimeProperty(holder, field, written, level.Line, level.Column), assign, env);
        return result;
    }

    /// <summary>
    /// Get, modify, set at a property of a user object with an accessor (V6, #27, #28, #147) or an
    /// observable one (#108). The get half is the property's get method where it has one - after
    /// the subscripts (each <c>end</c> a fresh get) and the right-hand side have run, so
    /// <c>o.p(end) = rhs</c> is <c>get;rhs;get;set</c> - whose answer is the slot's own; a property
    /// read from its storage goes into the slot as a share, so the slot's first write copies it
    /// (M3) and the object - and every alias of it, the object being a handle - reads as it was
    /// until the set. The set half is the ordinary property write, which checks the value against
    /// its declaration, runs the set method once (storing a value class's returned object back
    /// where the object was read), and raises the one <c>PreSet</c> and <c>PostSet</c>.
    /// </summary>
    private JgsValue WriteThroughObjectProperty(
        JgsValue holder, string field, MemberExpr level, Expr target, AssignExpr assign, JgsValue rhs, JgsEnvironment env)
    {
        if (holder.IsObjectArray)
        {
            // a.p = v over an array is R2025b's refusal; [a.p] = deal(v) is the road (open item 116).
            throw new JgsRuntimeException(level.Line, level.Column, "MATLAB:index:expected_one_output_for_assignment",
                $"Assigning to {holder.ArrayLength} elements using a simple assignment statement is not supported. Consider using comma-separated list assignment.");
        }

        JgsObject instance = holder.AsObject;
        RequireLive(instance, level.Line, level.Column);
        JgsClass definition = instance.Class;
        if (definition.Property(field) is not { } property)
        {
            throw new JgsRuntimeException(level.Line, level.Column, $"'{definition.Name}' has no property '{field}'.");
        }

        RequireGetAccess(definition, property, field, level); // U6: the get half; the set half checks itself
        JgsValue? current;
        bool minted = false;
        if ((definition.TryGetter(field, out _) && !InAccessor(definition.GetterTag(field))) || property.Dependent)
        {
            current = definition.CallGetter(field, holder, level.Line, level.Column);
            minted = true;
        }
        else if (!instance.Fields.TryGetValue(field, out current))
        {
            throw new JgsRuntimeException(level.Line, level.Column, $"'{definition.Name}' has no property '{field}'.");
        }

        JgsValue written = WriteIntoSlot(current, level, target, assign, rhs, env, out JgsValue result, owned: minted);
        AssignToMember(level, written, env);
        return result;
    }

    /// <summary>
    /// Get, modify, set at a matfile's variable (V6, #112): a read-only file refuses before anything
    /// is read (R2025b's order); the variable is decoded from the file, or starts from the empty of
    /// the right-hand side's kind when the file has none; the ordinary roads write the slot; and
    /// the slot goes back into the file. <c>Properties</c> is the same road onto the settings,
    /// whose slot takes a share so a refused value leaves them as they were.
    /// </summary>
    private JgsValue WriteThroughMatFile(
        JgsValue holder, string field, MemberExpr level, Expr target, AssignExpr assign, JgsValue rhs, JgsEnvironment env)
    {
        JgsValue written;
        JgsValue result;
        if (ReferenceEquals(level, target))
        {
            written = assign.Op == TokenType.Assign
                ? rhs
                : ApplyBinary(UnderlyingOp(assign.Op), JgsBuiltins.GetMatFileMember(holder, field, level.Line, level.Column), rhs, assign);
            result = written;
        }
        else
        {
            JgsBuiltins.RequireMatFileWritable(holder, field, level.Line, level.Column);
            bool settings = field == "Properties";
            JgsValue current = settings || JgsBuiltins.MatFileHasVariable(holder, field, level.Line, level.Column)
                ? JgsBuiltins.GetMatFileMember(holder, field, level.Line, level.Column)
                : EmptyOfKind(rhs);
            written = WriteIntoSlot(current, level, target, assign, rhs, env, out result, owned: !settings);
        }

        JgsBuiltins.WriteMatFileVariable(holder, field, written, level.Line, level.Column);
        return result;
    }

    /// <summary>Whether the write names a property again somewhere past <paramref name="level"/>.</summary>
    private static bool WritesPastSubscript(Expr target, Expr level)
    {
        for (Expr? at = target; at is not null && !ReferenceEquals(at, level); at = InnerOf(at))
        {
            if (at is MemberExpr)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether two arrays of handles name the same objects in the same places.</summary>
    private static bool SameHandles(JgsValue first, JgsValue second)
    {
        if (second.Type != JgsType.Array || second.ArrayLength != first.ArrayLength)
        {
            return false;
        }

        for (int i = 0; i < first.ArrayLength; i++)
        {
            if (second.ElementAt(i).Type != JgsType.Number || first.ElementAt(i).AsNumber != second.ElementAt(i).AsNumber)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The get half of a property level: the graphics getter, or the time value's property.</summary>
    private static JgsValue PropertyOf(JgsHandleEntry? handle, JgsValue holder, string field, MemberExpr level) =>
        handle is not null
            ? JgsGraphicsProperties.Get(handle, field, level.Line, level.Column)
            : JgsBuiltins.GetTimeProperty(holder, field, level.Line, level.Column);

    /// <summary>
    /// The modify half: <paramref name="current"/> goes into the scratch slot, the target is
    /// rewritten with the slot in the level's place, and the ordinary assignment writes into it.
    /// Hands back what the slot holds afterwards; <paramref name="result"/> is the assignment's value.
    /// A value a getter minted is the slot's own; one read out of storage (<paramref name="owned"/>
    /// false) goes in as a share, so the slot's first write copies it (M3) and the storage - and
    /// every alias of it - is left as it was until the set.
    /// </summary>
    private JgsValue WriteIntoSlot(
        JgsValue current, Expr level, Expr target, AssignExpr assign, JgsValue rhs, JgsEnvironment env, out JgsValue result,
        bool owned = true)
    {
        var scratch = new JgsEnvironment(env);
        JgsValue slotValue = owned ? current : JgsValue.Share(current);
        scratch.Declare(LevelSlot, slotValue);
        var slot = new VariableExpr(LevelSlot) { Line = level.Line, Column = level.Column };
        var rewritten = new AssignExpr(ReplaceNode(target, level, slot), assign.Op,
            new PreEvaluated(rhs) { Line = assign.Value.Line, Column = assign.Value.Column })
        {
            Line = assign.Line,
            Column = assign.Column,
        };
        result = EvaluateAssign(rewritten, scratch);
        scratch.TryGet(LevelSlot, out JgsValue written);
        return written;
    }

    /// <summary>
    /// <c>d{key} = v</c> and <c>d{key}(i) = v</c> on a dictionary whose values are cells (V6,
    /// #136): the brace names the cell's content, which is read out, written and put back as the
    /// one-element cell the entry holds; the rebuilt dictionary is stored back where it was read.
    /// A key the dictionary does not have yet is added, as MATLAB adds it.
    /// </summary>
    private JgsValue WriteDictionaryBrace(
        Expr holderExpr, JgsValue holder, BraceIndexExpr brace, Expr target, AssignExpr assign, JgsValue rhs,
        JgsEnvironment env)
    {
        if (brace.Indices.Count != 1)
        {
            throw new JgsRuntimeException(brace.Line, brace.Column,
                "A dictionary is indexed by one key, as d{key}.");
        }

        JgsValue key = Evaluate(brace.Indices[0], env);
        JgsValue current = JgsBuiltins.TryLookup(holder, key, out JgsValue stored)
            ? JgsBuiltins.DictionaryBraceContent(stored, brace.Line, brace.Column)
            : EmptyOfKind(rhs);

        JgsValue result;
        JgsValue written;
        if (ReferenceEquals(brace, target))
        {
            written = assign.Op == TokenType.Assign ? rhs : ApplyBinary(UnderlyingOp(assign.Op), current, rhs, assign);
            result = written;
        }
        else
        {
            written = WriteIntoSlot(current, brace, target, assign, rhs, env, out result, owned: false);
        }

        // M8: a wrapper of its own over the holder's payload, which Put detaches (M7) - the
        // original, and every other name on it, keeps its entries.
        JgsValue rebuilt = JgsValue.Share(holder);
        JgsBuiltins.Put(rebuilt, key,
            JgsBuiltins.RetainedForEntry(JgsValue.Cell(new[] { written }), Dialect.CopyOnAssign), brace.Line, brace.Column);
        StoreBack(holderExpr, rebuilt, assign, env);
        return result;
    }

    /// <summary>The path <paramref name="target"/> with the node <paramref name="old"/> along it replaced.</summary>
    private static Expr ReplaceNode(Expr target, Expr old, Expr replacement)
    {
        if (ReferenceEquals(target, old))
        {
            return replacement;
        }

        return target switch
        {
            MemberExpr member => new MemberExpr(ReplaceNode(member.Target, old, replacement), member.Field, member.FieldName)
            {
                Line = member.Line,
                Column = member.Column,
            },
            BraceIndexExpr brace => new BraceIndexExpr(ReplaceNode(brace.Target, old, replacement), brace.Indices)
            {
                Line = brace.Line,
                Column = brace.Column,
            },
            CallExpr call => new CallExpr(ReplaceNode(call.Callee, old, replacement), call.Arguments)
            {
                Line = call.Line,
                Column = call.Column,
            },
            IndexExpr index => new IndexExpr(ReplaceNode(index.Target, old, replacement), index.Indices)
            {
                Line = index.Line,
                Column = index.Column,
            },
            _ => target,
        };
    }

    /// <summary>
    /// The set half of a table level: <c>Properties</c> through its checks, the row times under
    /// their own name, a variable replaced, added or — <c>T.Var = []</c>, the whole variable set
    /// to the empty double — removed.
    /// </summary>
    private Table SetTableMember(Table table, string field, JgsValue value, bool whole, Node at)
    {
        if (field == "Properties")
        {
            return JgsBuiltins.WithTableProperties(table, value, at.Line, at.Column, Dialect.IsMatlab);
        }

        // T.Row = v writes the row names, as R2025b's tabular/dotAssign.m does (open item 373, ADR 0410).
        if (Dialect.IsMatlab && TableDimensionDot(table, field) == 0)
        {
            return WithRowNamesWritten(table, value, whole, at);
        }

        if (Dialect.IsMatlab && whole && _deletionSyntax == true && table.RowTimes is { } kept && kept.Name == field
            && value.Type == JgsType.Array && value.ArrayLength == 0 && !value.IsStringArray)
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:timetable:CannotRemoveRowTimes",
                "Deleting row times from timetable is not supported.");
        }

        // In the MATLAB dialect only the literal [] deletes, as R2025b reads the statement: T.x = zeros(0) or
        // T.x = e with e = [] is a variable written (the height refused), and the literal on a name the table
        // has no variable for is MATLAB:table:UnrecognizedVarNameDeleting (open item 366, ADR 0402; probe p10b7).
        bool deletes = whole && value.Type == JgsType.Array && value.ArrayLength == 0 && !value.IsStringArray && DeletionSyntaxAllows;
        if (deletes && table.TryGetColumn(field, out TableColumn doomed) && string.Equals(doomed.Name, field, StringComparison.Ordinal))
        {
            return JgsBuiltins.WithoutColumn(table, field);
        }

        if (deletes && Dialect.IsMatlab && _deletionSyntax == true && !(table.RowTimes is { } rowTimes && rowTimes.Name == field)
            && !(table.RowTimes is null && field == (table.DimensionNames?[0] ?? "Row")))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:table:UnrecognizedVarNameDeleting",
                $"Cannot delete '{field}' from the table because it does not exist. Assigning the literal value [] to a variable in a table deletes the variable. To create a new variable in the table with the value [], use T.{field} = zeros(0) or assign first to a temporary workspace variable.");
        }

        // An empty that does not delete has the wrong height before it has the wrong type: t.x = '' on a table of
        // two rows is R2025b's RowDimensionMismatch (probe p10b7 td7).
        if (Dialect.IsMatlab && whole && table.RowCount != 0 && value.Type is JgsType.String && IsEmptyPlain(value))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:table:RowDimensionMismatch",
                "To assign to or create a variable in a table, the number of rows must match the height of the table.");
        }

        TableColumn column = JgsBuiltins.TableColumnFrom("table", field, value, at.Line, at.Column);
        if (table.RowTimes is { } times && times.Name == field)
        {
            if (column.RowCount != table.RowCount)
            {
                throw new JgsRuntimeException(at.Line, at.Column,
                    "The row times must have one element for each row of the timetable.");
            }

            return table.WithRowLabels(table.RowNames, column);
        }

        return JgsBuiltins.WithColumn(table, column, grows: !whole, at.Line, at.Column);
    }

    /// <summary>
    /// <c>T.Row = v</c> in the MATLAB dialect, R2025b's tabular/dotAssign.m: the literal <c>[]</c> removes the row
    /// names; any other value whole is read as a column when it is a vector and must have the table's height
    /// (<c>MATLAB:table:RowDimensionMismatch</c>, a 0-by-0 table excepted) before it is checked as names. A write
    /// into the names (<c>T.Row{1} = 'z'</c>) sets the changed list (open item 373, ADR 0410; probe p11b4).
    /// </summary>
    private Table WithRowNamesWritten(Table table, JgsValue value, bool whole, Node at)
    {
        if (whole)
        {
            if (_deletionSyntax == true && value.Type == JgsType.Array && value.ArrayLength == 0 && !value.IsStringArray)
            {
                return table.WithRowLabels(null, null);
            }

            int[] dims = JgsBuiltins.SizeDims(value);
            bool vector = dims.Length == 2 && (dims[0] == 1 || dims[1] == 1);
            int height = vector ? dims[0] * dims[1] : dims[0];
            if (height != table.RowCount && table.RowCount + table.ColumnCount > 0)
            {
                throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:table:RowDimensionMismatch",
                    "To assign to or create a variable in a table, the number of rows must match the height of the table.");
            }
        }
        else if (value.Type == JgsType.Cell && value.AsCell.Length < table.RowCount)
        {
            // A write into the names that leaves fewer than the rows is lengthened with empties by dotAssign.m,
            // which are no names (t = table([1; 2]); t.Row{1} = 'z'; probe p11b5 cs53).
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:table:InvalidRowNames",
                "The RowNames property must be a string array or a cell array, with each name containing one or more characters.");
        }

        return table.WithRowLabels(JgsBuiltins.MatlabRowNamesWritten(value, table.RowCount, at.Line, at.Column), null);
    }
}
