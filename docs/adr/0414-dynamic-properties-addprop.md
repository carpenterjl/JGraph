# ADR 0414 — addprop on a graphics object and a dynamicprops class, and the DynamicProperty handle it answers

## Status

Accepted, 2026-12-08. Open items 380 and 388 (chips wave 12, lane 12G). `addprop` on a figure, an axes, a plotted
line, a uifigure component and an object of a class deriving from `dynamicprops`. The `matlab.metadata.DynamicProperty`
handle it answers, with `GetMethod`, `SetMethod`, `AbortSet`, `Hidden`, `Transient`, `SetObservable` and the two
access words. What is left is listed under Still open.

## Context

Every expectation below was measured in R2025b 25.2 headless (`-noFigureWindows -batch`). Probes `pg1` to `pg4` in
lane 12G's scratch ran one line per case in both engines, and the lines were diffed. Before this work `addprop` was an
undefined function in JGraph: App Designer's plain-text run added its `AD_CodeName`, `RunningAppInstance` and
`RunningInstanceFullFileName` straight into a handle entry's `AddedProperties` (ADRs 0396, 0406), and `findprop` built
a struct-held `matlab.metadata.DynamicProperty` for them each time it was asked. No script could add a property of its
own, and nothing could change how one reads or writes.

What R2025b does:

- **`addprop(h, name)`** answers a 1x1 `matlab.metadata.DynamicProperty`. The property reads `[]` until it is written.
  `h.Foo`, `get(h, 'Foo')`, `set(h, 'Foo', v)`, `get(h)`, `set(h)`, `isprop`, `fieldnames` and `properties` all see
  it. Names are case-sensitive: after `addprop(h, 'Foo')`, `h.foo` is unrecognized, and `addprop(h, 'visible')`
  succeeds even though a figure has `Visible`.
- **Refusals.** A name already in use, whether added or built in, gives `MATLAB:class:PropertyInUse`:
  `'X' is already defined as a property in the '' class.` (the class word is empty). A name that is not a valid
  identifier gives `MATLAB:ClassUstring:InvalidDynamicPropertyName`. A non-text name gives
  `MATLAB:class:RequireString`. A number, struct or plain `handle` object gives `MATLAB:UndefinedFunction`
  (`Undefined function 'addprop' for input arguments of type 'double'.`). A deleted handle gives
  `MATLAB:class:InvalidHandle`. An array of handles gets one property each, and the answer is a column. `[f f]` refuses
  on the second element. `groot` takes a property.
- **The handle.** `findprop(h, 'Foo') == p`. `delete(p)` removes the property from its owner. Deleting the owner
  invalidates `p`. `NonCopyable` is 1 and every other flag is 0. `GetAccess` and `SetAccess` are `'public'` as char.
  `DefiningClass` is a 0x0 `matlab.metadata.Class`. `isa(p, 'handle')`, `isa(p, 'meta.property')` and `isobject(p)` are
  all true. `Name`, `HasDefault`, `Validation` and `DefiningClass` are read-only, and `DefaultValue` refuses with
  `NoDefaultPermitted`. Setting `GetMethod` or `SetMethod` to something that is not a function handle gives
  `MATLAB:class:RequireClass`. A flag set to a non-scalar gives `RequireScalar`, and `Hidden = 2` reads `true`. An
  unknown access word gives `InvalidEnumValue`.
- **`GetMethod`** answers the dot read, `get(h, 'Foo')` and `get(h)`. A read of the property inside the method gives
  the stored value. A method with no output gives `MATLAB:maxlhs`.
- **`SetMethod`** is called with `(obj, v)` on every write. Its result is ignored and nothing is stored. A write of the
  same property inside it recurses until `MATLAB:recursionLimit` (`Maximum recursion limit of 500 reached.`). With
  `AbortSet`, writing an equal value skips the method.
- **`Hidden`** removes the property from `fieldnames` and `get(h)`, but `isprop` stays true.
- **Access.** A non-public `SetAccess` refuses a write. If `GetAccess` is public, the message is
  `Unable to set the 'Bar' property of class ''Line'' because it is read-only.`. Otherwise it is
  `Setting the 'Bar' property of class ''Line'' is not supported.`. A private `GetAccess` refuses a read with
  `MATLAB:class:GetProhibited` (`No public property 'Bar' for class ''Line''.`). The class word is the short class name
  in doubled quotes. For a user class it is that class's name.
- **Display.** Names are right-aligned. `DefaultValue` is left out, `GetMethod: []` is shown when unset, and
  `Validation` is shown as `[0×0 matlab.metadata.Validation]`. The statement echo is a blank line, `p = `, a blank
  line, then the display.
- **A class deriving from `dynamicprops`** has `addprop` among its methods, and `superclasses` gives
  `dynamicprops, handle`. `properties` and `fieldnames` list the class's own properties and then the added ones. A plain
  `handle` class gives `Undefined function 'addprop' for input arguments of type '<Class>'.`.

## Decision

### The handle class (`JgsDynamicProperties.Declaration`)

`matlab.metadata.DynamicProperty` becomes a built-in sealed handle class declared in C#
(`JgsBuiltinClasses.DeclarationOf`), with its 22 properties in R2025b's order. Every property has a native `set.X`
that runs R2025b's checks: read-only names, function handles for the two methods, scalar logical flags, and the access
enumeration. All writes go through the one `Store`. A native `get.DefaultValue` refuses. The class has no destructor,
because a `delete` method would turn on lifetime tracking for every later statement. Deleting the handle is the
built-in handle `delete`. The owner notices a deleted metaproperty lazily: `Prune` runs before every read, write and
listing of an added property.

### Graphics owners (`AddProp`, `AddToGraphics`, `ReadAdded`, `TryWriteAdded`)

The value still lives in the handle entry's `AddedProperties`, so savefig, `findall('-property')` and App Designer's
readers see it unchanged. A side table (`ConditionalWeakTable` from entry to name to metaproperty) holds the handles
`addprop` made. A graphics destroy hook marks them deleted when the owner goes. `JgsGraphicsProperties.Get` and `Set`,
the `get(h)` listing (`AllProperties`), `Answers`, `HasVisibleAddedProperty` and `ListedAddedProperties` each ask the
side table for the accessor, `Hidden`, and the access words. A property App Designer's run added has no handle in the
table. For it, `findprop` still builds ADR 0396's struct form, so the code-name, app-instance and file-name properties
read exactly as before. The refusals' class word is `ShortClassWord`, the class name `MatlabClassWord` gives without
its package.

### User objects (`DynamicPropsDeclaration`, `AddToInstance`, `TryReadInstance`, `TryWriteInstance`)

`dynamicprops` becomes a built-in abstract handle class whose one native method is `addprop`. The added values and
their metaproperties live in a side table keyed by the instance. The interpreter asks that table only when a name is
not a declared property, and only once some object has taken a property (`AnyInstanceProperties`). The hooks are
`ObjectMember`, `TryAssignToObject`, `ReadProperty` and `WriteProperty` in `Interpreter.Objects.cs`. `isprop`,
`fieldnames`, `properties`, `findprop` and the object display include the added names. `FireObjectBeingDestroyed`
deletes the metaproperties with their owner.

### Accessors and recursion (`Got`, `Set`)

A read inside the property's own `GetMethod` and a write inside its own `SetMethod` work as R2025b's do. The read
answers the stored value. The write calls the method again, and per owner and name a depth count ends the recursion
with R2025b's `MATLAB:recursionLimit` and message. The cap is 8 levels, not 500. Each level here costs a graphics write
and two script calls of native stack, and the parity harness's default thread stack overflowed at 37 levels.

### Display and the builtin

`JgsValue.FormatObject` formats the handle as R2025b does (`Format`). The statement echo in `Interpreter.cs` uses
R2025b's blank lines. `addprop` is registered with the class builtins, listed in `EvalBuiltinNames`, catalogued, and
measured by dispatch sweep 12g (an m-file with `tabular` and `tall` methods, `nargout` 1, `exist` 0).

## Consequences

- Scripts can add properties to graphics objects and to `dynamicprops` classes, and can intercept their reads and
  writes. The fixture `oi380_388_dynamic_props` holds 199 rows that match R2025b in both lanes. The test class
  `DynamicPropertiesOi380Tests` covers each road on its own.
- The App Designer run's added properties are unchanged: `oi379_get_method`, `u7_app`, `AppDesignerPlainTextTests` and
  the other App Designer classes pass.
- Lookups of undeclared names on user objects pay one boolean test until the first `addprop` on an object.
- `OwnershipGateTests` allows `JgsDynamicProperties.Store`'s write. The metaproperty is a handle: there is one
  instance, every holder sees its write, and the stored value is a fresh conversion or a checked script value.

## Divergences

- **A SetMethod writing its own property** is refused after 8 levels rather than 500, with R2025b's identifier and
  message. A method that writes its property more than seven times before stopping would succeed in R2025b and is
  refused here. No fixture row differs.

## Still open

- `struct(o)` of a `dynamicprops` object leaves out the added properties. R2025b includes them.
- The generic display of a user object (not of the metaproperty) keeps this build's existing layout, which differs
  from R2025b's.
- `superclasses(p)` (R2025b lists `matlab.metadata.Property`, `MetaData`, `handle` and `Heterogeneous`) and
  `?matlab.metadata.DynamicProperty` are not matched.
- `addlistener(h, 'Foo', 'PostSet', …)` on an added `SetObservable` property works in R2025b. Here it refuses as "not
  an accessible property".
- A compound write into a dynamic property of a user object (`o.Foo(2) = v`) is not routed through the side table.
- savefig and openfig were left untouched: a property added by `addprop` is saved, or not, as an `AddedProperties`
  entry already was, and its metaproperty's methods and attributes are not saved. Neither engine's round trip was
  measured.
- `addprop` on a primitive `line()` object waits for lane 12C's line class. The fixture uses `plot`'s line.
