namespace JGraph.Scripting.Jgs;

/// <summary>
/// The properties App Designer's run adds to one object (<see cref="JgsHandleEntry.AddedProperties"/>)
/// and their attributes, as R2025b's <c>addprop</c> makes them (open item 304, ADR 0396, probe p304).
/// Every one is <c>Transient</c>: R2025b's adders (<c>AppManagementService.addDynamicProperties</c>,
/// <c>DesktopAppRunner</c>) set it, so none is saved with its figure, and none is copied
/// (<c>NonCopyable</c>). <c>Hidden</c> is the adder's choice: <c>AD_CodeName</c> and
/// <c>RunningAppInstance</c> are visible, so <c>properties(h)</c> and <c>get(h)</c> list them after the
/// class's own, in the order they were added, and <c>findall(..., '-property', name)</c> finds them;
/// <c>RunningInstanceFullFileName</c>, <c>IsRunningInAppDesigner</c> and <c>AppViewCacheFile</c> are
/// hidden, so they are read, written and found by <c>isprop</c> and <c>findprop</c> but neither listed
/// nor found by <c>findall</c>.
/// </summary>
internal static partial class JgsGraphicsProperties
{
    /// <summary>The added properties R2025b's adders make hidden (<c>addDynamicPropertiesToFigure</c>, <c>DesktopAppRunner</c>).</summary>
    private static readonly HashSet<string> HiddenAddedProperties = new(StringComparer.Ordinal)
    {
        JgsBuiltinClasses.RunningInstanceFullFileName, "IsRunningInAppDesigner", "AppViewCacheFile",
    };

    /// <summary>Whether an added property of this name is hidden.</summary>
    internal static bool AddedPropertyIsHidden(string name) => HiddenAddedProperties.Contains(name);

    /// <summary>Whether the object has an added property of exactly this name that is not hidden.</summary>
    internal static bool HasVisibleAddedProperty(JgsHandleEntry entry, string name) =>
        entry.AddedProperties?.ContainsKey(name) == true && !HiddenAddedProperties.Contains(name);

    /// <summary>The object's added properties that are not hidden, in the order they were added: what follows the class's own in a listing.</summary>
    internal static IEnumerable<string> ListedAddedProperties(JgsHandleEntry entry) =>
        entry.AddedProperties is { } added ? added.Keys.Where(static name => !HiddenAddedProperties.Contains(name)) : [];

    /// <summary><c>findprop(h, name)</c> of an added property of exactly that name: its <c>matlab.metadata.DynamicProperty</c>, or null.</summary>
    internal static JgsValue? AddedMetaPropertyOf(JgsHandleEntry entry, string name) =>
        entry.AddedProperties?.ContainsKey(name) == true
            ? JgsBuiltins.DynamicMetaProperty(name, transient: true, hidden: HiddenAddedProperties.Contains(name))
            : null;
}
