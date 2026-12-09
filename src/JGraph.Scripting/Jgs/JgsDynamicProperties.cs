using System.Runtime.CompilerServices;
using System.Text;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// Dynamic properties (open items 380 and 388, ADR 0414, probes pg1 to pg4 of lane 12G): what
/// <c>addprop(h, name)</c> adds to one graphics object, and to one object of a class deriving from
/// <c>dynamicprops</c>, and the <c>matlab.metadata.DynamicProperty</c> handle it answers.
/// </summary>
/// <remarks>
/// <para>
/// The metaproperty is a handle object of a class declared here (as the mixins are, see
/// <see cref="JgsBuiltinClasses"/>): <c>findprop</c> answers that same object, <c>p == q</c> is true,
/// writing <c>p.GetMethod</c> or <c>p.SetMethod</c> changes how the property reads and writes,
/// <c>p.Hidden</c> takes it out of the listings, <c>p.GetAccess</c> and <c>p.SetAccess</c> refuse a
/// read or a write, and <c>delete(p)</c> removes the property. R2025b measured: a GetMethod's answer is
/// what a dot read, <c>get(h, name)</c> and <c>get(h)</c> give, and inside it a read of the property
/// is the stored value; a SetMethod is called with the object and the value, its answer thrown away,
/// and nothing is stored unless it stores; a write inside it calls it again (R2025b's recursion
/// limit); <c>AbortSet</c> skips the SetMethod for an equal value. Deleting the owner deletes the
/// metaproperty.
/// </para>
/// <para>
/// The class has no destructor, which would make every later statement pay for lifetime tracking:
/// a deleted metaproperty is found the next time its owner's added properties are asked
/// (<see cref="Prune(JgsHandleEntry)"/>). The values themselves stay where App Designer's added
/// properties already live, <see cref="JgsHandleEntry.AddedProperties"/>; App Designer's own added
/// properties keep the struct-held metaproperty of ADR 0396, having no handle here.
/// </para>
/// </remarks>
internal static class JgsDynamicProperties
{
    /// <summary>The class <c>addprop</c> answers.</summary>
    internal const string ClassName = JgsBuiltins.DynamicMetaPropertyClassName;

    /// <summary>The name R2025b's messages give the class.</summary>
    private const string ShortName = "DynamicProperty";

    /// <summary>The class a user class derives from to take <c>addprop</c>.</summary>
    internal const string DynamicPropsClass = "dynamicprops";

    /// <summary>The properties of a <c>DynamicProperty</c>, in R2025b's order.</summary>
    private static readonly string[] PropertyOrder =
    [
        "Name", "Description", "DetailedDescription", "GetAccess", "SetAccess", "Dependent", "Constant", "Abstract",
        "Transient", "Hidden", "GetObservable", "SetObservable", "AbortSet", "NonCopyable", "WeakHandle",
        "PartialMatchPriority", "HasDefault", "DefaultValue", "GetMethod", "SetMethod", "Validation", "DefiningClass",
    ];

    /// <summary>The ones a script may not write (R2025b's <c>SetAccess</c> private).</summary>
    private static readonly HashSet<string> ReadOnly = new(StringComparer.Ordinal)
    {
        "Name", "HasDefault", "DefaultValue", "Validation", "DefiningClass",
    };

    /// <summary>The logical attributes, each a scalar R2025b converts to logical.</summary>
    private static readonly HashSet<string> Flags = new(StringComparer.Ordinal)
    {
        "Dependent", "Constant", "Abstract", "Transient", "Hidden", "GetObservable", "SetObservable", "AbortSet",
        "NonCopyable", "WeakHandle",
    };

    /// <summary>Who added a metaproperty, and under what name.</summary>
    private sealed class Added(JgsHandleEntry? graphics, JgsObject? instance, string name)
    {
        public JgsHandleEntry? Graphics { get; } = graphics;

        public JgsObject? Instance { get; } = instance;

        public string Name { get; } = name;
    }

    /// <summary>Each metaproperty's owner.</summary>
    private static readonly ConditionalWeakTable<JgsObject, Added> Owners = new();

    /// <summary>A graphics object's metaproperties, by property name.</summary>
    private static readonly ConditionalWeakTable<JgsHandleEntry, Dictionary<string, JgsObject>> GraphicsMeta = new();

    /// <summary>A <c>dynamicprops</c> object's added properties: their metaproperties and values, by name, in the order added.</summary>
    private static readonly ConditionalWeakTable<JgsObject, InstanceProperties> InstanceMeta = new();

    /// <summary>The added properties of one <c>dynamicprops</c> object.</summary>
    private sealed class InstanceProperties
    {
        public Dictionary<string, JgsObject> Meta { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, JgsValue> Values { get; } = new(StringComparer.Ordinal);

        public List<string> Order { get; } = [];
    }

    /// <summary>Whether any <c>dynamicprops</c> object has been given a property: the interpreter's hooks ask nothing until one has.</summary>
    internal static bool AnyInstanceProperties { get; private set; }

    /// <summary>The properties whose GetMethod is running on this thread: a read of one inside it is the stored value.</summary>
    [ThreadStatic]
    private static HashSet<(object Owner, string Name)>? _reading;

    /// <summary>How deep the SetMethods running on this thread are nested, per property.</summary>
    [ThreadStatic]
    private static Dictionary<(object Owner, string Name), int>? _writing;

    /// <summary>
    /// How deep a SetMethod may call itself before R2025b's recursion refusal. R2025b goes on to its
    /// limit of 500 calls, which a SetMethod writing its own property unconditionally always reaches;
    /// here each level costs a graphics write and two script calls of native stack, and a script run
    /// on a thread's default stack (the parity harness) overflowed at 37, so the refusal comes after
    /// 8 - room for a SetMethod that writes its property again once or twice and stops.
    /// </summary>
    private const int SetterDepth = 8;

    // --- the class --------------------------------------------------------------------------------

    /// <summary>The declaration of <c>matlab.metadata.DynamicProperty</c>: a sealed handle class whose writes are checked by native set methods.</summary>
    internal static ClassdefStmt Declaration()
    {
        var properties = new List<ClassProperty>(PropertyOrder.Length);
        var methods = new List<ClassMethod>();
        foreach (string name in PropertyOrder)
        {
            properties.Add(new ClassProperty(new ArgumentSpec(name, null, null, [], null), Constant: false));
            string captured = name;
            methods.Add(Accessor("set." + name, ["obj", "value"], ["obj"], (args, line, col) => SetMember(captured, args, line, col)));
        }

        // A dynamic property has no default (R2025b: MATLAB:class:NoDefaultPermitted).
        methods.Add(Accessor("get.DefaultValue", ["obj"], ["value"], static (args, line, col) =>
            throw new JgsRuntimeException(line, col, "MATLAB:class:NoDefaultPermitted",
                $"Property {NameOf(args[0].AsObject)} is dynamic and therefore cannot have a default value.")));

        return new ClassdefStmt(ClassName, isHandle: true, properties, methods)
        {
            Dialect = JgsDialect.Matlab,
            Superclasses = ["handle"],
            Sealed = true,
        };
    }

    /// <summary>The declaration of <c>dynamicprops</c>: an abstract handle class whose one method is <c>addprop</c>.</summary>
    internal static ClassdefStmt DynamicPropsDeclaration(Interpreter interpreter) =>
        new(DynamicPropsClass, isHandle: true, [],
            [
                new ClassMethod(new FnStmt("addprop", ["obj", "propname"], [], ["prop"]) { Dialect = JgsDialect.Matlab }, Static: false)
                {
                    Native = new BuiltinFunction("addprop", (args, line, col) => AddToInstance(interpreter, args, line, col)) { KeepsStringArguments = true },
                },
            ])
        {
            Dialect = JgsDialect.Matlab,
            Superclasses = ["handle"],
            Abstract = true,
        };

    private static ClassMethod Accessor(string name, string[] parameters, string[] outputs, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
        new(new FnStmt(name, parameters, [], outputs) { Dialect = JgsDialect.Matlab }, Static: false)
        {
            Native = new BuiltinFunction(name, body) { KeepsStringArguments = true },
        };

    /// <summary>Stores one property of a metaproperty; the one place a value enters one.</summary>
    private static void Store(JgsObject meta, string name, JgsValue value)
    {
        JgsLifetime.Pin(value); // a GetMethod's handle may hold a handle object; the metaproperty keeps it
        meta.Fields[name] = value;
    }

    private static string NameOf(JgsObject meta) =>
        meta.Fields.TryGetValue("Name", out JgsValue? name) ? JgsBuiltins.TextOf(name) : string.Empty;

    private static JgsValue Field(JgsObject meta, string name) => meta.Fields.TryGetValue(name, out JgsValue? held) ? held : JgsValue.Null;

    private static bool Flag(JgsObject meta, string name) =>
        meta.Fields.TryGetValue(name, out JgsValue? held) && held.Type == JgsType.Bool && held.AsNumber != 0;

    private static JgsRuntimeException SettingError(string id, string name, string why, int line, int col) =>
        new(line, col, id, $"Error setting property '{name}' of class '{ShortName}':\n{why}");

    /// <summary><c>p.Name = value</c>: R2025b's checks (pg4), then the store.</summary>
    private static JgsValue SetMember(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        JgsObject meta = args[0].AsObject;
        JgsValue value = args[1];
        if (ReadOnly.Contains(name))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:class:SetProhibited",
                $"Unable to set the '{name}' property of class ''{ShortName}'' because it is read-only.");
        }

        if (name is "GetMethod" or "SetMethod")
        {
            if (value.Type == JgsType.Array && value.ArrayLength == 0 && !value.IsStringArray)
            {
                value = JgsBuiltins.EmptyFunctionHandle(); // p.GetMethod = [] takes the accessor away
            }
            else if (value.Type != JgsType.Function && !JgsBuiltins.IsEmptyFunctionHandle(value))
            {
                throw SettingError("MATLAB:class:RequireClass", name, "Value must be 'function_handle'.", line, col);
            }
        }
        else if (name is "GetAccess" or "SetAccess")
        {
            string word = JgsBuiltins.IsTextScalar(value) ? JgsBuiltins.TextOf(value) : string.Empty;
            if (word is not ("public" or "protected" or "private") && !(name == "SetAccess" && word is "immutable" or "none"))
            {
                throw SettingError("MATLAB:class:InvalidEnumValue", name, $"There is no enumerated value named '{word}'.", line, col);
            }

            value = JgsValue.Str(word);
        }
        else if (Flags.Contains(name))
        {
            if (value.Type is JgsType.Number or JgsType.Bool)
            {
                value = JgsValue.Bool(value.AsNumber != 0);
            }
            else if (value.Type == JgsType.Array && value.ArrayLength == 1 && !value.IsStringArray)
            {
                value = JgsValue.Bool(value.ElementAt(0).AsNumber != 0);
            }
            else
            {
                throw SettingError("MATLAB:class:RequireScalar", name, "Value must be a scalar.", line, col);
            }
        }
        else if (value.IsStringArray && value.ArrayLength == 1)
        {
            value = value.ElementAt(0); // a description given as a string is kept as the char R2025b shows
        }

        Store(meta, name, value);
        return args[0];
    }

    /// <summary>A new metaproperty named <paramref name="name"/>, public both ways, with no accessors, as <c>addprop</c> makes one.</summary>
    private static JgsObject Make(Interpreter interpreter, string name)
    {
        JgsClass definition = interpreter.BuiltinClass(ClassName)
            ?? throw new InvalidOperationException("matlab.metadata.DynamicProperty is not declared.");
        var meta = new JgsObject(definition);
        JgsValue shape = JgsBuiltins.DynamicMetaProperty(name, transient: false, hidden: false);
        foreach (string field in PropertyOrder)
        {
            if (field != "DefaultValue" && shape.AsStruct.TryGetValue(field, out JgsValue? held))
            {
                Store(meta, field, held);
            }
        }

        return meta;
    }

    // --- addprop ------------------------------------------------------------------------------------

    /// <summary>Declares <c>addprop</c>, the function graphics objects take (a <c>dynamicprops</c> class's method answers first).</summary>
    internal static void Register(JgsEnvironment env, Interpreter interpreter) =>
        env.Builtins.Register("addprop", JgsValue.Function(new BuiltinFunction("addprop", (args, line, col) => AddProp(interpreter, args, line, col))
        {
            KeepsStringArguments = true,
        }));

    /// <summary>The property name <c>addprop</c> takes, refused in R2025b's words (pg1).</summary>
    private static string PropertyName(JgsValue value, int line, int col)
    {
        if (!JgsBuiltins.IsTextScalar(value))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:class:RequireString",
                "Invalid input for argument 2 (propname):\nValue must be a character vector or a string scalar.");
        }

        string name = JgsBuiltins.TextOf(value);
        bool valid = name.Length > 0 && char.IsAsciiLetter(name[0]) && name.All(static c => char.IsAsciiLetterOrDigit(c) || c == '_');
        return valid
            ? name
            : throw new JgsRuntimeException(line, col, "MATLAB:ClassUstring:InvalidDynamicPropertyName",
                $"'{name}' is not a valid dynamic property name. Property names must begin with a letter and be composed of letters, numbers, and underscores.");
    }

    private static JgsRuntimeException InUse(string name, int line, int col) =>
        new(line, col, "MATLAB:class:PropertyInUse", $"'{name}' is already defined as a property in the '' class.");

    private static JgsRuntimeException Undefined(JgsValue value, int line, int col) =>
        new(line, col, "MATLAB:UndefinedFunction",
            $"Undefined function 'addprop' for input arguments of type '{JgsBuiltins.ClassOf(value, JgsDialect.Matlab)}'.");

    /// <summary>
    /// <c>p = addprop(h, name)</c> on graphics handles (pg1): each object in turn, a column of
    /// metaproperties for several; a name the object already answers to in exactly that spelling is
    /// R2025b's <c>PropertyInUse</c> (another case is a new name); a deleted object is an invalid handle.
    /// </summary>
    private static JgsValue AddProp(Interpreter interpreter, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count < 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");
        }

        if (args.Count > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
        }

        JgsValue target = args[0];
        if (target.Type == JgsType.Object && target.ObjectClass.IsA(DynamicPropsClass))
        {
            return AddToInstance(interpreter, args, line, col);
        }

        var entries = new List<JgsHandleEntry>();
        if (target.Type is JgsType.Number or JgsType.Array && !target.IsStringArray)
        {
            int count = target.Type == JgsType.Number ? 1 : target.ArrayLength;
            for (int i = 0; i < count; i++)
            {
                JgsValue element = target.Type == JgsType.Number ? target : target.ElementAt(i);
                if (JgsHandleRegistry.TryGetOrRoot(element, out JgsHandleEntry? entry))
                {
                    entries.Add(entry);
                }
                else if (element.Type == JgsType.Number && (JgsHandleRegistry.RetiredClassOf(element) is not null || JgsHandleRegistry.WasHandle(element.AsNumber)))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:class:InvalidHandle", "Invalid or deleted object.");
                }
                else
                {
                    throw Undefined(target, line, col);
                }
            }
        }
        else if (JgsHandleRegistry.TryGet(target, out JgsHandleEntry? component))
        {
            entries.Add(component); // a custom component is a graphics object too
        }
        else
        {
            throw Undefined(target, line, col);
        }

        string name = PropertyName(args[1], line, col);
        var made = new List<JgsValue>(entries.Count);
        foreach (JgsHandleEntry entry in entries)
        {
            made.Add(AddToGraphics(interpreter, entry, name, line, col));
        }

        if (made.Count == 1)
        {
            return made[0];
        }

        JgsValue column = JgsValue.ObjectArray(new JgsObjectArray(made[0].ObjectClass, [.. made.Select(static m => m.AsObject)]), made.Count, 1);
        return column;
    }

    private static JgsValue AddToGraphics(Interpreter interpreter, JgsHandleEntry entry, string name, int line, int col)
    {
        Prune(entry);
        if ((JgsGraphicsProperties.TryFind(entry.Target, name, out GraphicsProperty property)
                && string.Equals(property.Name, name, StringComparison.Ordinal))
            || entry.AddedProperties?.ContainsKey(name) == true)
        {
            throw InUse(name, line, col);
        }

        JgsObject meta = Make(interpreter, name);
        JgsValue value = JgsValue.Object(meta);
        JgsLifetime.Pin(value); // the object holds its metaproperty for as long as it has the property
        Owners.AddOrUpdate(meta, new Added(entry, null, name));
        GraphicsMeta.GetOrCreateValue(entry)[name] = meta;
        entry.AddedProperties ??= new Dictionary<string, JgsValue>(StringComparer.Ordinal);
        entry.AddedProperties[name] = JgsEmpty.Zero();
        if (interpreter.Host is { } host && !GraphicsHooked.TryGetValue(entry, out _))
        {
            GraphicsHooked.AddOrUpdate(entry, new object());
            JgsBuiltins.AddGraphicsDestroyedHook(entry, host, () => DeleteAll(entry)); // the object's going takes its metaproperties
        }

        return value;
    }

    /// <summary>The graphics objects whose deletion already deletes their metaproperties.</summary>
    private static readonly ConditionalWeakTable<JgsHandleEntry, object> GraphicsHooked = new();

    private static void DeleteAll(JgsHandleEntry entry)
    {
        if (GraphicsMeta.TryGetValue(entry, out Dictionary<string, JgsObject>? metas))
        {
            foreach (JgsObject meta in metas.Values)
            {
                meta.MarkDeleted();
            }

            metas.Clear();
        }
    }

    /// <summary>
    /// Removes the properties whose metaproperty a script deleted since this object was last asked
    /// (<c>delete(p)</c>): what every question about an object's added properties begins with.
    /// </summary>
    internal static void Prune(JgsHandleEntry entry)
    {
        if (entry.AddedProperties is null || !GraphicsMeta.TryGetValue(entry, out Dictionary<string, JgsObject>? metas) || metas.Count == 0)
        {
            return;
        }

        List<string>? gone = null;
        foreach ((string name, JgsObject meta) in metas)
        {
            if (meta.Deleted)
            {
                (gone ??= []).Add(name);
            }
        }

        if (gone is null)
        {
            return;
        }

        foreach (string name in gone)
        {
            metas.Remove(name);
            entry.AddedProperties.Remove(name);
        }
    }

    /// <summary>The metaproperty <c>addprop</c> gave this graphics object under exactly this name, or null.</summary>
    internal static JgsValue? MetaOf(JgsHandleEntry entry, string name)
    {
        Prune(entry);
        return GraphicsMeta.TryGetValue(entry, out Dictionary<string, JgsObject>? metas) && metas.TryGetValue(name, out JgsObject? meta)
            ? JgsValue.Object(meta)
            : null;
    }

    private static JgsObject? GraphicsMetaOf(JgsHandleEntry entry, string name) =>
        GraphicsMeta.TryGetValue(entry, out Dictionary<string, JgsObject>? metas) && metas.TryGetValue(name, out JgsObject? meta) && !meta.Deleted
            ? meta
            : null;

    /// <summary>Whether an added property of this graphics object was made hidden through its metaproperty.</summary>
    internal static bool HiddenByMeta(JgsHandleEntry entry, string name) =>
        GraphicsMetaOf(entry, name) is { } meta && (Flag(meta, "Hidden") || JgsBuiltins.TextOf(Field(meta, "GetAccess")) != "public");

    // --- reads and writes ------------------------------------------------------------------------------

    /// <summary>
    /// A read of an added property of a graphics object (<c>h.Foo</c>, <c>get(h, 'Foo')</c>, <c>get(h)</c>):
    /// the stored value, or what its metaproperty's GetMethod answers; refused when its GetAccess is not public.
    /// </summary>
    internal static JgsValue ReadAdded(JgsHandleEntry entry, string name, JgsValue held, int line, int col)
    {
        if (GraphicsMetaOf(entry, name) is not { } meta)
        {
            return held;
        }

        if (JgsBuiltins.TextOf(Field(meta, "GetAccess")) != "public")
        {
            throw new JgsRuntimeException(line, col, "MATLAB:class:GetProhibited",
                $"No public property '{name}' for class ''{JgsGraphicsProperties.ShortClassWord(entry.Target)}''.");
        }

        return Got(meta, entry, JgsHandleRegistry.For(entry.Target), name, held, line, col);
    }

    /// <summary>The GetMethod's answer, or the stored value when there is none or it is running.</summary>
    private static JgsValue Got(JgsObject meta, object owner, JgsValue self, string name, JgsValue held, int line, int col)
    {
        if (Field(meta, "GetMethod") is not { Type: JgsType.Function } getter)
        {
            return held;
        }

        _reading ??= [];
        if (!_reading.Add((owner, name)))
        {
            return held; // inside its own GetMethod a read is the storage (pg2: get_self)
        }

        try
        {
            return getter.AsCallable.Call([self], line, col);
        }
        finally
        {
            _reading.Remove((owner, name));
        }
    }

    /// <summary>
    /// A write of an added property of a graphics object: true when its metaproperty decided it (a
    /// SetMethod ran, an equal value under AbortSet), false to store it as before; refused when its
    /// SetAccess is not public, in R2025b's two sentences.
    /// </summary>
    internal static bool TryWriteAdded(JgsHandleEntry entry, string name, JgsValue value, int line, int col)
    {
        if (GraphicsMetaOf(entry, name) is not { } meta)
        {
            return false;
        }

        string owner = JgsGraphicsProperties.ShortClassWord(entry.Target);
        RefuseWrite(meta, name, owner, line, col);
        JgsValue held = entry.AddedProperties is { } added && added.TryGetValue(name, out JgsValue? stored) ? stored : JgsEmpty.Zero();
        return Set(meta, entry, JgsHandleRegistry.For(entry.Target), name, held, value, line, col);
    }

    private static void RefuseWrite(JgsObject meta, string name, string owner, int line, int col)
    {
        if (JgsBuiltins.TextOf(Field(meta, "SetAccess")) == "public")
        {
            return;
        }

        throw new JgsRuntimeException(line, col, "MATLAB:class:SetProhibited",
            JgsBuiltins.TextOf(Field(meta, "GetAccess")) == "public"
                ? $"Unable to set the '{name}' property of class ''{owner}'' because it is read-only."
                : $"Setting the '{name}' property of class ''{owner}'' is not supported.");
    }

    /// <summary>AbortSet and the SetMethod: true when nothing is left to store.</summary>
    private static bool Set(JgsObject meta, object owner, JgsValue self, string name, JgsValue held, JgsValue value, int line, int col)
    {
        if (Flag(meta, "AbortSet") && JgsBuiltins.IsEqualValues(held, value))
        {
            return true;
        }

        if (Field(meta, "SetMethod") is not { Type: JgsType.Function } setter)
        {
            return false;
        }

        _writing ??= [];
        _writing.TryGetValue((owner, name), out int depth);
        if (depth >= SetterDepth)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:recursionLimit", "Maximum recursion limit of 500 reached.");
        }

        _writing[(owner, name)] = depth + 1;
        try
        {
            JgsCallbacks.Invoke(setter.AsCallable, [self, value], line, col);
        }
        finally
        {
            if (depth == 0)
            {
                _writing.Remove((owner, name));
            }
            else
            {
                _writing[(owner, name)] = depth;
            }
        }

        return true;
    }

    // --- dynamicprops objects -------------------------------------------------------------------------

    /// <summary><c>p = addprop(obj, name)</c> on an object of a class deriving from <c>dynamicprops</c> (pg2, pg3).</summary>
    private static JgsValue AddToInstance(Interpreter interpreter, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count < 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");
        }

        if (args[0].Type != JgsType.Object || args[0].IsObjectArray)
        {
            throw Undefined(args[0], line, col);
        }

        JgsObject instance = args[0].AsObject;
        if (instance.Deleted)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:class:InvalidHandle", "Invalid or deleted object.");
        }

        string name = PropertyName(args[1], line, col);
        InstanceProperties added = InstanceMeta.GetOrCreateValue(instance);
        Prune(added);
        if ((instance.Class.Property(name) is { } declared && declared.Spec.Name == name) || added.Meta.ContainsKey(name))
        {
            throw InUse(name, line, col);
        }

        JgsObject meta = Make(interpreter, name);
        JgsValue value = JgsValue.Object(meta);
        JgsLifetime.Pin(value);
        Owners.AddOrUpdate(meta, new Added(null, instance, name));
        added.Meta[name] = meta;
        added.Values[name] = JgsEmpty.Zero();
        added.Order.Add(name);
        AnyInstanceProperties = true;
        return value;
    }

    /// <summary>A <c>dynamicprops</c> object is being deleted: its metaproperties go with it (pg3).</summary>
    internal static void OwnerDeleted(JgsObject instance)
    {
        if (InstanceMeta.TryGetValue(instance, out InstanceProperties? added))
        {
            foreach (JgsObject meta in added.Meta.Values)
            {
                meta.MarkDeleted();
            }
        }
    }

    private static void Prune(InstanceProperties added)
    {
        for (int i = added.Order.Count - 1; i >= 0; i--)
        {
            string name = added.Order[i];
            if (added.Meta[name].Deleted)
            {
                added.Order.RemoveAt(i);
                added.Meta.Remove(name);
                added.Values.Remove(name);
            }
        }
    }

    private static InstanceProperties? AddedTo(JgsObject instance)
    {
        if (!InstanceMeta.TryGetValue(instance, out InstanceProperties? added))
        {
            return null;
        }

        if (instance.Deleted)
        {
            foreach (JgsObject meta in added.Meta.Values)
            {
                meta.MarkDeleted(); // the object's going takes its metaproperties (pg3)
            }
        }

        Prune(added);
        return added.Order.Count > 0 ? added : null;
    }

    /// <summary>Whether a <c>dynamicprops</c> object has an added property of exactly this name.</summary>
    internal static bool InstanceHas(JgsObject instance, string name) =>
        AnyInstanceProperties && AddedTo(instance) is { } added && added.Meta.ContainsKey(name);

    /// <summary>The object's added properties a listing shows, in the order added: those not hidden and public to read.</summary>
    internal static IEnumerable<string> InstanceListed(JgsObject instance) =>
        AnyInstanceProperties && AddedTo(instance) is { } added
            ? added.Order.Where(name => !Flag(added.Meta[name], "Hidden") && JgsBuiltins.TextOf(Field(added.Meta[name], "GetAccess")) == "public").ToArray()
            : [];

    /// <summary>The object's added property values as a listing shows them, in order.</summary>
    internal static IEnumerable<(string Name, JgsValue Value)> InstanceListedValues(JgsValue target, int line, int col)
    {
        JgsObject instance = target.AsObject;
        foreach (string name in InstanceListed(instance))
        {
            if (TryReadInstance(target, name, line, col, out JgsValue value))
            {
                yield return (name, value);
            }
        }
    }

    /// <summary>The metaproperty <c>addprop</c> gave this object under exactly this name, or null.</summary>
    internal static JgsValue? InstanceMetaOf(JgsObject instance, string name) =>
        AnyInstanceProperties && AddedTo(instance) is { } added && added.Meta.TryGetValue(name, out JgsObject? meta) ? JgsValue.Object(meta) : null;

    /// <summary><c>obj.Foo</c> of an added property: the value or its GetMethod's answer; false when the object has no such property.</summary>
    internal static bool TryReadInstance(JgsValue target, string name, int line, int col, out JgsValue value)
    {
        value = JgsValue.Null;
        JgsObject instance = target.AsObject;
        if (!AnyInstanceProperties || AddedTo(instance) is not { } added || !added.Meta.TryGetValue(name, out JgsObject? meta))
        {
            return false;
        }

        if (JgsBuiltins.TextOf(Field(meta, "GetAccess")) != "public")
        {
            throw new JgsRuntimeException(line, col, "MATLAB:class:GetProhibited",
                $"No public property '{name}' for class ''{instance.Class.Name}''.");
        }

        value = Got(meta, instance, target, name, added.Values[name], line, col);
        return true;
    }

    /// <summary><c>obj.Foo = v</c> of an added property: false when the object has no such property.</summary>
    internal static bool TryWriteInstance(JgsValue target, string name, JgsValue value, int line, int col)
    {
        JgsObject instance = target.AsObject;
        if (!AnyInstanceProperties || AddedTo(instance) is not { } added || !added.Meta.TryGetValue(name, out JgsObject? meta))
        {
            return false;
        }

        RefuseWrite(meta, name, instance.Class.Name, line, col);
        if (!Set(meta, instance, target, name, added.Values[name], value, line, col))
        {
            JgsLifetime.Pin(value); // the object holds it for as long as it likes
            added.Values[name] = JgsValue.Share(value);
        }

        return true;
    }

    // --- display ---------------------------------------------------------------------------------------

    /// <summary>
    /// How a metaproperty displays (pg3): its class's short name and its properties with their names
    /// right-aligned, <c>DefaultValue</c> left out, an empty accessor as <c>[]</c>, an empty metadata
    /// array as its size and class.
    /// </summary>
    internal static string Format(JgsObject meta)
    {
        if (meta.Deleted)
        {
            return "  handle to deleted " + ShortName + "\n";
        }

        string[] shown = [.. PropertyOrder.Where(static n => n != "DefaultValue")];
        int widest = shown.Max(static n => n.Length);
        var sb = new StringBuilder("  ").Append(ShortName).Append(" with properties:\n");
        foreach (string name in shown)
        {
            JgsValue held = Field(meta, name);
            string text = held.Type switch
            {
                JgsType.String => "'" + held.AsString + "'",
                JgsType.Bool => held.AsNumber != 0 ? "1" : "0",
                JgsType.Number => held.AsNumber.ToString("G15", System.Globalization.CultureInfo.InvariantCulture),
                JgsType.Function => JgsBuiltins.SourceTextOf("func2str", held, 0, 0, matlab: true),
                _ when JgsBuiltins.IsEmptyFunctionHandle(held) => "[]",
                JgsType.Struct when held.ClassName is { } cls => $"[{held.Rows}×{held.Cols} {cls}]",
                _ => held.Display(),
            };
            sb.Append('\n').Append(' ', 4 + widest - name.Length).Append(name).Append(": ").Append(text);
        }

        return sb.Append('\n').ToString();
    }
}
