namespace JGraph.Scripting.Jgs;

/// <summary>
/// The verbs that ask a value what class it is and what that class can do (M68): <c>isobject</c>,
/// <c>properties</c>, <c>methods</c>, <c>metaclass</c>, and <c>addCause</c>.
/// </summary>
/// <remarks>
/// <para>
/// <c>properties</c> and <c>methods</c> are ordinary builtin names rather than keywords, which is what
/// the <c>classdef</c> parser was careful to preserve: the two words are recognised as block openers
/// only inside a class definition, so they stay available as the names of the two verbs that ask an
/// object what it has.
/// </para>
/// <para>
/// <b>MException stays a tagged struct.</b> The plan for this milestone called for turning it into a
/// real <see cref="JgsType.Object"/>, and re-checking that before doing it showed there was nothing
/// left to gain: <c>class(ME)</c>, <c>isa(ME, 'MException')</c>, every field read, <c>throw</c> and
/// <c>rethrow</c> already answer as an object, and <c>ME.stack</c> became a true struct array the day
/// M65 made struct arrays real. The one thing that answered wrongly was <c>isstruct(ME)</c>, and that
/// is fixed here as a rule about tagged values rather than about MException — which fixes
/// <c>containers.Map</c>, <c>dictionary</c> and the spatial-reference types in the same line.
/// Converting it would have routed the error path — the one that runs when something has already gone
/// wrong — through brand-new machinery to win a single predicate.
/// </para>
/// </remarks>
internal static partial class JgsBuiltins
{
    /// <summary>The class name <c>metaclass</c> answers to.</summary>
    private const string MetaClassName = "meta.class";

    /// <summary>Declares the class-introspection builtins into <paramref name="env"/>.</summary>
    internal static void RegisterClassBuiltins(JgsEnvironment env, Interpreter interpreter)
    {
        void Define(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body) { KeepsStringArguments = true }));

        Define("isobject", (args, line, col) =>
        {
            Arity("isobject", args, 1, line, col);
            if (IsEmptyFunctionHandle(args[0]))
            {
                return JgsValue.Bool(false); // a 0-by-0 handle is no object, as no handle is (open item 379, ADR 0406)
            }

            // A categorical is an object (open item 115), and so are the other classes R2025b writes in
            // MATLAB code: a string, table, timetable, datetime, duration or calendarDuration (stage K9, measured).
            return JgsValue.Bool(IsObjectValue(args[0]) || args[0].IsCategorical
                || BuiltinObjectClasses.Contains(ClassOf(args[0], JgsDialect.Matlab)));
        });

        JgsValue Properties(IReadOnlyList<JgsValue> args, int line, int col)
        {
            Arity("properties", args, 1, line, col);
            JgsValue names = CellColumn(PropertyNames("properties", args[0], interpreter, line, col).Concat(AddedPropertyNames(args[0])));
            if (names.AsCell.Length == 0 && (IsDeviceValue(args[0].AsExternalOrNull()) || IsEnumerationValue(args[0])
                || MatlabValueClassProperties(args[0]) is not null))
            {
                // midicontrols, an enumeration with none, and MATLAB's classes with none (a categorical, a
                // string, a cell): a 0-by-1 cell (probe_midi_controls, k9_enumerations, k12_cpp_shared_library).
                names.Reshape(0, 1);
            }

            return names;
        }

        // Asked for nothing, a graphics handle's names are printed as R2025b prints them (open item 68).
        env.Builtins.Register("properties", JgsValue.Function(new BuiltinFunction("properties", Properties)
        {
            TakesOutputCount = true,
            MultiOutput = (args, wanted, line, col) =>
            {
                if (wanted == 0 && args.Count == 1 && HandleMembers(args[0]) is { } members && interpreter.Host is { } host)
                {
                    string[] added = [.. AddedPropertyNames(args[0])];
                    host.WriteOut(JgsGraphicsProperties.PropertiesListing(added.Length == 0 ? members : members with { Properties = [.. members.Properties, .. added] }));
                    return [];
                }

                return [Properties(args, line, col)];
            },
        }));

        // methods(x) answers the names as a cell column; methods(x, '-full') a .NET type's signatures.
        // Asked for nothing, a .NET type's listing is printed as R2025b prints it (stage 2, ADR 0175);
        // anything else still answers its cell, which the statement binds to ans.
        JgsValue Methods(IReadOnlyList<JgsValue> args, int line, int col)
        {
            ArityRange("methods", args, 1, 2, line, col);
            bool full = MethodsFull(args, line, col);

            // A library, a lib.pointer or a libstruct (ADR 0183): its names, or its -full lines
            // without their inheritance notes; a lib. name that names nothing answers [].
            if (LibListingOf(args[0], interpreter, out bool unknownLib) is { } lib)
            {
                return CellColumn(full ? lib.Lines.Select(static l => l.Text) : lib.Names);
            }

            if (unknownLib)
            {
                return JgsEmpty.Zero();
            }

            // A user class's -full lines, a struct's or a function handle's names, and [] for a
            // name that is no class (open item 14, measured).
            switch (MethodsSubject(args[0]))
            {
                case { Class: { } cls } when full:
                    return CellColumn(ClassMethodsListing.FullLines(cls, notes: false));
                case { BuiltinName: { } measured } when full && ClassMethodsListing.BuiltinFullLines.TryGetValue(measured, out string[]? lines):
                    return CellColumn(lines); // MException's signatures (open item 357, ADR 0391)
                case { Builtin: { } names }:
                    return CellColumn(names);
                case { Unknown: not null }:
                    return JgsEmpty.Zero();
            }

            return full && NetTypeNamed(args[0], interpreter) is { } type
                ? CellColumn(Net.NetMethodsListing.FullLines(type))
                : CellColumn(MethodNames("methods", args[0], interpreter, line, col));
        }

        // What a methods call is about, when it is one the listing of open item 14 covers: a user
        // class (an instance or its name), a built-in class whose names were measured (a struct, a
        // function handle, or either named), or in the MATLAB dialect a name that is nothing at all —
        // not a class, a .NET type, a library or a builtin, so methods('double') keeps its refusal
        // rather than claiming there is no such class.
        (JgsClass? Class, string[]? Builtin, string? BuiltinName, string? Unknown) MethodsSubject(JgsValue value)
        {
            if (value.Type == JgsType.Object)
            {
                return (value.ObjectClass, null, null, null); // one object or an array of them
            }

            if (NamedClass(value, interpreter) is { } named)
            {
                return (named, null, null, null);
            }

            string? builtinName = IsTextScalar(value) ? TextOf(value)
                : value.Type is JgsType.Struct or JgsType.Function ? ClassOf(value, JgsDialect.Matlab)
                : null;
            if (builtinName is not null && ClassMethodsListing.BuiltinClassMethods.TryGetValue(builtinName, out string[]? names)
                && (builtinName != ExceptionClass || JgsRunningDialect.ThreadIsMatlab)) // MException's in MATLAB code (open item 357)
            {
                return (null, names, builtinName, null);
            }

            if (interpreter.Dialect.IsMatlab && IsTextScalar(value) && TextOf(value) is { Length: > 0 } text
                && !text.Contains('.', StringComparison.Ordinal) && interpreter.BuiltinClass(text) is null
                && !env.TryGet(text, out _) && LibListingOf(value, interpreter, out _) is null)
            {
                return (null, null, null, text);
            }

            return (null, null, null, null);
        }

        env.Builtins.Register("methods", JgsValue.Function(new BuiltinFunction("methods", Methods)
        {
            KeepsStringArguments = true,
            TakesOutputCount = true,
            MultiOutput = (args, wanted, line, col) =>
            {
                ArityRange("methods", args, 1, 2, line, col);
                if (wanted == 0 && interpreter.Host is { } libHost)
                {
                    bool full = MethodsFull(args, line, col);
                    if (LibListingOf(args[0], interpreter, out bool unknownLib) is { } lib)
                    {
                        libHost.WriteOut(full
                            ? Native.LibMethodsListing.Full(lib.ClassName, lib.Lines)
                            : Native.LibMethodsListing.Names(lib.ClassName, lib.Own, lib.IsLibrary));
                        return [];
                    }

                    if (unknownLib)
                    {
                        libHost.WriteOut($"\nNo class '{TextOf(args[0])}'.\n\n");
                        return [];
                    }
                }

                if (wanted == 0 && args.Count == 1 && HandleMembers(args[0]) is { } members && interpreter.Host is { } handleHost)
                {
                    handleHost.WriteOut(JgsGraphicsProperties.MethodsListing(members)); // open item 68
                    return [];
                }

                if (wanted == 0 && interpreter.Host is { } listingHost)
                {
                    string? listing = MethodsSubject(args[0]) switch
                    {
                        { Class: { } cls } => MethodsFull(args, line, col) ? ClassMethodsListing.Full(cls) : ClassMethodsListing.Names(cls),
                        { BuiltinName: { } measured } when MethodsFull(args, line, col)
                            && ClassMethodsListing.BuiltinFullLines.TryGetValue(measured, out string[]? fullLines) => ClassMethodsListing.BuiltinFull(measured, fullLines),
                        { Builtin: { } names, BuiltinName: { } className } => ClassMethodsListing.BuiltinNames(className, names),
                        { Unknown: { } name } => ClassMethodsListing.NoClass(name),
                        _ => null,
                    };
                    if (listing is not null)
                    {
                        listingHost.WriteOut(listing);
                        return [];
                    }
                }

                if (wanted == 0 && NetTypeNamed(args[0], interpreter) is { } type && interpreter.Host is { } host)
                {
                    string className = args[0].AsExternalOrNull()?.ClassName ?? Net.NetNames.ClassName(type);
                    host.print(MethodsFull(args, line, col)
                        ? Net.NetMethodsListing.Full(type, className)
                        : Net.NetMethodsListing.Names(type, className));
                    return [];
                }

                return [Methods(args, line, col)];
            },
        }));

        // isprop(obj, name): whether the object declares the property (V6, #28: a Dependent one
        // counts), whether a class-named value or a graphics handle answers to it; false otherwise.
        Define("isprop", (args, line, col) =>
        {
            Arity("isprop", args, 2, line, col);
            string name = TextOf(args[1]);
            JgsValue target = args[0];
            if (target.Type == JgsType.Object)
            {
                // Any property, whoever may read it (U6, measured: isprop of a private one is true);
                // an array answers one flag an element (open item 116).
                bool has = target.ObjectClass.Property(name) is not null;
                if (!target.IsObjectArray)
                {
                    return JgsValue.Bool(has || JgsDynamicProperties.InstanceHas(target.AsObject, name)); // an added one too (ADR 0414)
                }

                var flags = new JgsValue[target.ArrayLength];
                Array.Fill(flags, JgsValue.Bool(has));
                return JgsMatrix.FromElements(flags, target.Rows, target.Cols);
            }

            if (target.Type == JgsType.External && IsDeviceValue(target.AsExternal))
            {
                return JgsValue.Bool(DeviceHasProperty(target.AsExternal, name)); // hidden legacy ones too (probe_sp_object)
            }

            if (target.Type == JgsType.External)
            {
                return JgsValue.Bool(PropertyNames("isprop", target, interpreter, line, col).Contains(name, StringComparer.Ordinal));
            }

            if (target.Type == JgsType.Struct && target.ClassName is not null)
            {
                return JgsValue.Bool(!target.IsStructArray && MetadataPropertyNames(target).Contains(name, StringComparer.Ordinal));
            }

            if (JgsHandleRegistry.TryGet(target, out JgsHandleEntry? handle))
            {
                try
                {
                    _ = GetHandleProperty(handle, name, line, col, dot: true); // whole names only: isprop(ax, 'Pos') is false (open item 86)
                    return JgsValue.Bool(true);
                }
                catch (JgsRuntimeException)
                {
                    return JgsValue.Bool(false);
                }
            }

            return JgsValue.Bool(false);
        });

        // ismethod(obj, name): whether the object's class has a method of that name — a classdef
        // method, or a .NET method, static ones included (R2025b, net_basics; ADR 0174).
        Define("ismethod", (args, line, col) =>
        {
            Arity("ismethod", args, 2, line, col);
            string name = TextOf(args[1]);
            return JgsValue.Bool(args[0].Type switch
            {
                // The methods a listing shows (U6, measured: a private, protected or hidden one is not one).
                JgsType.Object => args[0].ObjectClass.MethodNames.Contains(name, StringComparer.Ordinal),
                JgsType.External when args[0].AsExternal is NetObject net =>
                    Net.NetInvoke.HasMethod(net.Type, name, instance: true),
                JgsType.External when args[0].AsExternal is Devices.DeviceObject device =>
                    device.Class.MethodListing.Contains(name, StringComparer.Ordinal),
                JgsType.Struct when args[0].ClassName == ExceptionClass && JgsRunningDialect.ThreadIsMatlab =>
                    ClassMethodsListing.BuiltinClassMethods[ExceptionClass].Contains(name, StringComparer.Ordinal), // open item 357
                _ => HandleMembers(args[0]) is { } members && members.Methods.Contains(name, StringComparer.Ordinal),
            });
        });

        // findprop(obj, name): the metaproperty of the property of exactly that name, or an empty
        // matlab.metadata.Property — on a graphics handle (open item 91, probe_91b) or an object of a
        // handle class; a deleted handle answers the empty one, as R2025b's does.
        Define("findprop", (args, line, col) => FindProp(args, line, col));

        // addprop(h, name): a property added to one graphics object (open item 380, ADR 0414); a
        // dynamicprops class's own addprop answers its objects first.
        JgsDynamicProperties.Register(env, interpreter);

        // superclasses(obj) or superclasses('Name'): each superclass followed by its own, a column
        // (U6, measured: {'U6Mid'; 'U6Base'; 'handle'}); a value of a built-in class has none.
        // Asked for nothing it prints R2025b's listing instead (open item 27, measured): a blank line,
        // "Superclasses for class X:", a blank line, each name indented four, and a blank line; or
        // "No superclasses for class X." between blank lines.
        env.Builtins.Register("superclasses", JgsValue.Function(new BuiltinFunction("superclasses", (args, line, col) =>
            Superclasses(args, line, col).Column)
        {
            TakesOutputCount = true,
            MultiOutput = (args, wanted, line, col) =>
            {
                (JgsValue column, string[] names, string className) = Superclasses(args, line, col);
                if (wanted == 0 && interpreter.Host is { } host)
                {
                    host.WriteOut(names.Length == 0
                        ? $"\nNo superclasses for class {className}.\n\n"
                        : $"\nSuperclasses for class {className}:\n\n{string.Concat(names.Select(static n => $"    {n}\n"))}\n");
                    return [];
                }

                return [column];
            },
        }));

        (JgsValue Column, string[] Names, string ClassName) Superclasses(IReadOnlyList<JgsValue> args, int line, int col)
        {
            Arity("superclasses", args, 1, line, col);
            JgsClass? asked = args[0].Type == JgsType.Object ? args[0].ObjectClass
                : IsTextScalar(args[0]) ? interpreter.ClassForLoad(TextOf(args[0])) ?? interpreter.BuiltinClass(TextOf(args[0]))
                : null;
            string className = asked?.Name ?? (IsTextScalar(args[0]) ? TextOf(args[0]) : ClassOf(args[0], JgsDialect.Matlab));
            string[] names = asked is null ? [] : [.. asked.SuperclassNames];
            if (asked is null && className == OnOffSwitchStateValue.Name)
            {
                names = ["logical"]; // an enumeration of logical (open item 129)
            }
            JgsValue column = JgsValue.Cell([.. names.Select(JgsValue.Str)]);
            column.Reshape(names.Length, 1);
            return (column, names, className);
        }

        Define("metaclass", (args, line, col) =>
        {
            Arity("metaclass", args, 1, line, col);
            if (args[0].Type == JgsType.Object)
            {
                return MetaClassOf(args[0].ObjectClass);
            }

            if (args[0].AsExternalOrNull() is Devices.DeviceObject device)
            {
                // A device class's declaration as R2025b's metaclass shows one: the properties with their
                // access, the superclasses, the methods (stage K20, for a project's task configuration).
                return MetaClassOfDevice(device, interpreter);
            }

            return MetaClassOfPlainValue(args[0], interpreter, line, col);
        });

        Define("addCause", (args, line, col) =>
        {
            // R2025b's refusals of an MException's addCause (open item 357, ADR 0391, measured).
            if (JgsRunningDialect.ThreadIsMatlab && args.Count > 0 && args[0].ClassName == ExceptionClass)
            {
                if (args.Count != 2)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:class:UndefinedMethod",
                        "No method 'addCause' with matching signature found for class 'MException'.");
                }

                RefuseExceptionArray(args[0], line, col);
                if (args[1].ClassName != ExceptionClass || args[1].IsStructArray)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:class:RequireClass",
                        "Invalid input for argument 2 (rhs2):\nValue must be 'MException scalar'.");
                }
            }

            Arity("addCause", args, 2, line, col);
            (string identifier, string message) = ReadErrorValue("addCause", args[0], line, col);
            if (args[1].ClassName != ExceptionClass)
            {
                throw new JgsRuntimeException(line, col,
                    "Invalid input for argument 2 (rhs2): Value must be 'MException scalar'.");
            }

            // A new exception rather than a write into the old one: MException is a value here, and a
            // script that writes `ME = addCause(ME, cause)` should not also have changed whatever else
            // was holding the original.
            // The causes are entries of the new exception (M2), in the column R2025b keeps them in.
            JgsValue[] causes = [.. ExistingCauses(args[0]).Select(JgsValue.Share), JgsValue.Share(args[1])];
            JgsValue built = MakeException(
                identifier, message, Field(args[0], "stack") is { } stack ? JgsValue.Share(stack) : StackValue([]));
            JgsValue column = JgsValue.Cell(causes);
            column.Reshape(causes.Length, 1);
            built.AsStruct["cause"] = column;
            CopyExceptionMarks(args[0], built); // a caught one's copy is caught, a raised one's raised (open item 357)
            return built;
        });
    }

    /// <summary><c>findprop(obj, name)</c> (open item 91); see its registration.</summary>
    private static JgsValue FindProp(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count < 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");
        }

        Arity("findprop", args, 2, line, col);
        JgsValue obj = args[0];
        bool handleNumbers = obj.Type is JgsType.Number || (obj.Type == JgsType.Array && obj.ArrayLength > 0
            && JgsHandleRegistry.TryGet(obj.ElementAt(0), out _));
        if (handleNumbers && obj.Type == JgsType.Array && obj.ArrayLength != 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:class:RequireScalar", "Invalid input for argument 1 (object):\nValue must be a scalar.");
        }

        string name = StrOf("findprop", args[1], line, col);
        if (obj.Type == JgsType.Object && obj.ObjectClass.IsHandle)
        {
            JgsObject instance = obj.AsObject;
            return !instance.Deleted && instance.Class.Property(name) is { } declared && declared.Spec.Name == name
                ? UserMetaProperty(declared)
                : (instance.Deleted ? null : JgsDynamicProperties.InstanceMetaOf(instance, name)) ?? EmptyMetaProperty(); // addprop's (ADR 0414)
        }

        if (obj.Type is JgsType.Number or JgsType.Array && JgsHandleRegistry.TryGetOrRoot(obj.Type == JgsType.Array ? obj.ElementAt(0) : obj, out JgsHandleEntry? entry))
        {
            return JgsGraphicsProperties.MetaPropertyOf(entry, name)
                ?? JgsGraphicsProperties.AddedMetaPropertyOf(entry, name) // App Designer's AD_CodeName (open item 304, ADR 0396)
                ?? EmptyMetaProperty();
        }

        if (JgsHandleRegistry.RetiredClassOf(obj) is not null)
        {
            return EmptyMetaProperty();
        }

        throw new JgsRuntimeException(line, col, "MATLAB:UndefinedFunction",
            $"Undefined function 'findprop' for input arguments of type '{ClassOf(obj, JgsDialect.Matlab)}'.");
    }

    /// <summary>The 0-by-0 <c>matlab.metadata.Property</c> <c>findprop</c> answers for a name it does not find.</summary>
    private static JgsValue EmptyMetaProperty()
    {
        // It has the fields, so that findprop(h, 'Bogus').Name is a list of nothing, as in R2025b.
        JgsValue empty = JgsValue.StructArray(new JgsStructArray([], MetaPropertyFieldNames), 0, 0);
        empty.SetClassName(MetaPropertyClassName);
        return empty;
    }

    /// <summary>The causes an exception already carries, or none.</summary>
    private static JgsValue[] ExistingCauses(JgsValue exception) =>
        Field(exception, "cause") is { Type: JgsType.Cell } held ? held.AsCell : [];

    /// <summary>One field of a struct-shaped value, or null when it has no such field.</summary>
    private static JgsValue? Field(JgsValue value, string name) =>
        value.Type == JgsType.Struct && value.AsStruct.TryGetValue(name, out JgsValue? held) ? held : null;

    /// <summary>
    /// Whether a value is an object: an instance of a user class, or one of the values that carry a
    /// class name because they stand for a MATLAB object (MException, containers.Map, the spatial
    /// reference types). It is the same question <see cref="IsStructValue"/> answers the other way
    /// round, which is why the two read one property between them.
    /// </summary>
    /// <summary>The built-in classes <c>isobject</c> is true for though JGraph keeps them as values of its own (k9client: roundtrip.table).</summary>
    private static readonly HashSet<string> BuiltinObjectClasses = new(StringComparer.Ordinal)
    {
        "string", "table", "timetable", "datetime", "duration", "calendarDuration",
    };

    internal static bool IsObjectValue(JgsValue value) =>
        value.Type is JgsType.Object or JgsType.External
        || (value.Type == JgsType.Struct && value.ClassName is not null);

    /// <summary>
    /// Whether a value is a plain struct. A struct carrying a class name is not one: it is the
    /// representation an object is kept in, and <c>isstruct</c> saying otherwise is what let
    /// <c>isstruct(MException('a:b', 'x'))</c> answer true (M68). A struct carrying a time tag is not
    /// one either, for the same reason: a <c>calendarDuration</c> keeps its three components in a
    /// struct array because that storage already knows how to be an array, and the tag is what says
    /// the storage is not the type (M82).
    /// </summary>
    internal static bool IsStructValue(JgsValue value) =>
        value.Type == JgsType.Struct && value.ClassName is null && value.TimeTag is null;

    /// <summary>The property names of whatever <paramref name="value"/> is, in declaration order.</summary>
    /// <summary>
    /// The metaclass of a value that is no object of a class here (a double, a cell, an MException): its class's
    /// name, and its methods and properties as the listings name them, each a metamethod or metaproperty (open
    /// item 196, ADR 0353); matlab.metadata.Class is R2025b's name (open item 123). A value with no listing
    /// lists none (R2025b's double has no properties, measured).
    /// </summary>
    internal static JgsValue MetaClassOfPlainValue(JgsValue value, Interpreter interpreter, int line, int col)
    {
        return MetaClassOfValue(
            ClassOf(value, JgsDialect.Matlab),
            ListedOrNone(() => PropertyNames("metaclass", value, interpreter, line, col)),
            ListedOrNone(() => MethodNames("metaclass", value, interpreter, line, col)),
            interpreter);

        static string[] ListedOrNone(Func<IEnumerable<string>> listing)
        {
            try
            {
                return [.. listing()];
            }
            catch (JgsRuntimeException)
            {
                return [];
            }
        }
    }

    /// <summary>
    /// A value of the built-in class <paramref name="name"/>, for <c>?double</c>, <c>?MException</c> and
    /// <c>meta.class.fromName</c> of a class that is no classdef here (open item 318, ADR 0378): R2025b answers
    /// a metaclass for each; this build makes it as <c>metaclass</c> of such a value. Null for any other name.
    /// </summary>
    internal static JgsValue? SampleOfBuiltinClass(string name, Interpreter interpreter) => name switch
    {
        "double" => JgsValue.Number(0),
        "logical" => JgsValue.Bool(false),
        "char" => JgsValue.Str("a"),
        "cell" => JgsValue.Cell([]),
        "struct" => JgsValue.Struct(new Dictionary<string, JgsValue>(StringComparer.Ordinal)),
        "string" => JgsValue.StringScalar(string.Empty),
        "function_handle" => interpreter.Resolver.BuiltinOf("sin"),
        ExceptionClass => MakeException("a:b", "c"),
        _ => JgsNumericClasses.Parse(name) is { } numeric && name != "double"
            ? JgsNumericClasses.Stamp(JgsValue.Number(0), numeric)
            : null,
    };

    private static IEnumerable<string> PropertyNames(
        string builtin, JgsValue value, Interpreter interpreter, int line, int col)
    {
        if (value.Type == JgsType.Object)
        {
            return value.ObjectClass.ListedProperties.Select(static p => p.Spec.Name); // public and not hidden (U6)
        }

        // A .NET object's readable properties and fields (ADR 0174); an assembly's seven lists; a
        // NET.NetException's ExceptionObject ahead of MException's own (measured, net_exceptions).
        switch (value.AsExternalOrNull())
        {
            case NetObject net:
                return Net.NetDisplay.MemberNames(net);
            case NetAssemblyValue:
                return NetAssemblyValue.PropertyNames;
            case NetMetaClass:
                return ["Name"];
            case NetGenericClass:
                return []; // "GenericClass with no properties." (probe4)
            case var lib when IsLibValue(lib):
                return LibPropertyNames(lib!); // Value, DataType; a libstruct's fields (ADR 0182)
            case var device when IsDeviceValue(device):
                return DevicePropertyNames(device!); // a serialport's visible properties (device classes plan)
        }

        if (value.ClassName == Net.NetInvoke.NetExceptionClass)
        {
            return ["ExceptionObject", "identifier", "message", "cause", "stack", "Correction"];
        }

        // properties('MException') lists the public five, as properties(ME) does (R2025b, open item 350).
        if (value.Type == JgsType.String && value.AsString == ExceptionClass && JgsRunningDialect.ThreadIsMatlab
            && !interpreter.Classes.ContainsKey(ExceptionClass))
        {
            return ["identifier", "message", "cause", "stack", "Correction"];
        }

        if (NamedClass(value, interpreter) is { } definition)
        {
            return definition.ListedProperties.Select(static p => p.Spec.Name);
        }

        // After the class a text names, so properties('Circle') is still Circle's.
        if (MatlabValueClassProperties(value) is { } own)
        {
            return own;
        }

        if (IsMatFile(value))
        {
            return MatFilePropertyNames(value, line, col); // Properties, then the file's variables (V6, #112)
        }

        if (value.Type == JgsType.Struct)
        {
            return MetadataPropertyNames(value);
        }

        // A graphics handle's, R2025b's in its order, or this build's own where none were recorded (open item 68).
        if (JgsHandleRegistry.TryGet(value, out JgsHandleEntry? handle))
        {
            return HandleMembers(value)?.Properties ?? JgsGraphicsProperties.NamesOf(handle.Target);
        }

        // A deleted object's handle still lists its class's (open item 91).
        if (HandleMembers(value) is { } retired)
        {
            return retired.Properties;
        }

        throw new JgsRuntimeException(line, col,
            $"{builtin}: a {value.TypeName} has no properties to list.");
    }

    /// <summary>
    /// What R2025b's <c>properties</c> lists for MATLAB's own value classes (stage K12, whose C++
    /// client lists them; measured: a table's variables then Properties and its two dimension names,
    /// none for a categorical, a string or a cell), or null for any other value.
    /// </summary>
    private static IEnumerable<string>? MatlabValueClassProperties(JgsValue value)
    {
        if (value.Type == JgsType.Struct && value.ClassName == MapClassName)
        {
            return ["Count", "KeyType", "ValueType"];
        }

        if (IsCalendarDuration(value))
        {
            return ["Format"];
        }

        if (value.Type == JgsType.Table)
        {
            JGraph.Data.Table table = value.AsTable;
            IReadOnlyList<string> dimensions = table.DimensionNames ?? (table.RowTimes is null ? ["Row", "Variables"] : ["Time", "Variables"]);
            return [.. table.ColumnNames, "Properties", .. dimensions];
        }

        return value.TypeName switch
        {
            "datetime" => ["Format", "TimeZone", "Year", "Month", "Day", "Hour", "Minute", "Second"],
            "duration" => ["Format"],
            "categorical" or "string array" or "string" or "cell" => [],
            _ => null,
        };
    }

    /// <summary>
    /// R2025b's recorded members of the graphics object a handle names, a deleted one's class
    /// included (open item 91), or null.
    /// </summary>
    /// <summary>
    /// The visible properties App Designer's run added to one live graphics object, which
    /// <c>properties(h)</c> lists after the class's own (open item 304, ADR 0396, probe p304); none for
    /// anything else. Its metaclass does not list them.
    /// </summary>
    private static IEnumerable<string> AddedPropertyNames(JgsValue value) =>
        value.Type is JgsType.Number && JgsHandleRegistry.TryGet(value, out JgsHandleEntry? handle)
            ? JgsGraphicsProperties.ListedAddedProperties(handle)
            : value.Type == JgsType.Object && !value.IsObjectArray ? JgsDynamicProperties.InstanceListed(value.AsObject) // addprop's (ADR 0414)
            : [];

    private static JgsGraphicsProperties.MatlabMembers? HandleMembers(JgsValue value) =>
        value.Type is not JgsType.Number ? null
        : JgsHandleRegistry.TryGet(value, out JgsHandleEntry? handle) ? JgsGraphicsProperties.MembersOf(handle.Target)
        : JgsRunningDialect.ThreadIsMatlab ? JgsGraphicsProperties.RetiredMembers(value)
        : null;

    /// <summary>The method names of whatever <paramref name="value"/> is, in declaration order.</summary>
    private static IEnumerable<string> MethodNames(
        string builtin, JgsValue value, Interpreter interpreter, int line, int col)
    {
        if (value.Type == JgsType.Object)
        {
            return value.ObjectClass.MethodNames; // an array's class too (open item 116)
        }

        // A .NET object's, or a .NET type's named as text: methods('JGTest.Members') (ADR 0174).
        if (value.AsExternalOrNull() is NetObject net)
        {
            return Net.NetInvoke.MethodNames(net.Type);
        }

        if (IsLibValue(value.AsExternalOrNull()))
        {
            return LibMethodNames(value.AsExternal); // ADR 0182
        }

        if (IsDeviceValue(value.AsExternalOrNull()))
        {
            return DeviceMethodNames(value.AsExternal); // device classes plan
        }

        if (value.Type == JgsType.String && value.AsString.Contains('.', StringComparison.Ordinal)
            && interpreter.TryNetName(value.AsString, interpreter.CurrentFrame, out Type? type, out string? member) && member is null)
        {
            return Net.NetInvoke.MethodNames(type!);
        }

        if (NamedClass(value, interpreter) is { } definition)
        {
            return definition.MethodNames;
        }

        if (HandleMembers(value) is { } members)
        {
            return members.Methods; // a graphics handle's, R2025b's (open item 68)
        }

        // A plain struct and a function handle answer R2025b's names before this (open item 14); a
        // tagged struct answers none, which lets a script ask about a value it has not looked at yet.
        return value.Type is JgsType.Function or JgsType.Struct
            ? []
            : throw new JgsRuntimeException(line, col,
                $"{builtin}: a {value.TypeName} has no methods to list.");
    }

    /// <summary>Whether a <c>methods</c> call asked for <c>-full</c>; any other option is refused.</summary>
    private static bool MethodsFull(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count == 2 && TextOf(args[1]) != "-full")
        {
            throw new JgsRuntimeException(line, col, $"methods: '{TextOf(args[1])}' is not an option; only '-full' is.");
        }

        return args.Count == 2;
    }

    /// <summary>The .NET type a value is, or names by text (<c>'JGTest.Members'</c>); null for anything else.</summary>
    private static Type? NetTypeNamed(JgsValue value, Interpreter interpreter)
    {
        if (value.AsExternalOrNull() is NetObject net)
        {
            return net.NullableOf is null ? net.Type : null;
        }

        // A command's word arrives as a string scalar (methods JGTest.Access, enumeration JGTest.Color).
        string? text = value.Type == JgsType.String ? value.AsString
            : value.IsStringArray && value.ArrayLength == 1 ? TextOf(value) : null;
        return text is not null && text.Contains('.', StringComparison.Ordinal)
            && interpreter.TryNetName(text, interpreter.CurrentFrame, out Type? type, out string? member) && member is null
            ? type
            : null;
    }

    /// <summary>
    /// The class a value <em>names</em>: <c>properties('Circle')</c> asks about the class rather than
    /// about the char row. Null when the value is not the name of a loaded class.
    /// </summary>
    private static JgsClass? NamedClass(JgsValue value, Interpreter interpreter) =>
        value.Type != JgsType.String ? null
        : interpreter.Classes.TryGetValue(value.AsString, out JgsClass? definition) ? definition
        : interpreter.ClassForLoad(value.AsString) // the first mention of the class loads its file (U6)
            ?? interpreter.ImportedClass(value.AsString, interpreter.CurrentFrame); // the short name an import gives (P3)

    /// <summary>A cell column of names — the shape MATLAB's <c>properties</c> and <c>methods</c> answer.</summary>
    private static JgsValue CellColumn(IEnumerable<string> names)
    {
        JgsValue[] cells = [.. names.Select(JgsValue.Str)];
        JgsValue column = JgsValue.Cell(cells);
        column.Reshape(cells.Length, cells.Length == 0 ? 0 : 1);
        return column;
    }
}
