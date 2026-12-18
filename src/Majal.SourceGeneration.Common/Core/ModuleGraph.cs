using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Majal.Common.Abstractions;

/// <summary>Error kind reported while building a <see cref="ModuleGraph"/>.</summary>
public enum ModuleGraphErrorKind
{
    InvalidDeclaration,
    UnknownDependency,
    Cycle
}

/// <summary>A validation problem discovered while reading <c>[Module]</c> declarations.</summary>
public sealed record ModuleGraphError(
    ModuleGraphErrorKind Kind,
    string Message,
    Location? Location);

/// <summary>Metadata for a single module declared via <c>[Module]</c> on a class or assembly.</summary>
public sealed class ModuleInfo
{
    public ModuleInfo(
        string name,
        string @namespace,
        string? schema,
        bool unrestricted,
        ImmutableHashSet<string> internalNamespaces,
        ImmutableHashSet<string> dependsOn,
        Location? location,
        INamedTypeSymbol? classSymbol)
    {
        Name = name;
        Namespace = @namespace;
        Schema = schema;
        Unrestricted = unrestricted;
        InternalNamespaces = internalNamespaces;
        DependsOn = dependsOn;
        Location = location;
        ClassSymbol = classSymbol;
    }

    public string Name { get; }
    public string Namespace { get; }
    public string? Schema { get; }
    public bool Unrestricted { get; }
    public ImmutableHashSet<string> InternalNamespaces { get; }
    public ImmutableHashSet<string> DependsOn { get; }
    public Location? Location { get; }
    public INamedTypeSymbol? ClassSymbol { get; }
}

/// <summary>
/// Reads all <c>[Module]</c> declarations (class-level and assembly-level) in a compilation, validates them, and
/// provides namespace lookup, dependency checks, and deterministic topological ordering.
/// </summary>
public sealed class ModuleGraph
{
    public static readonly ImmutableArray<string> DefaultInternalNamespaces =
        ImmutableArray.Create("Persistence", "Portal", "Public", "Endpoints");

    private static readonly ImmutableHashSet<string> DefaultInternalNamespaceSet =
        DefaultInternalNamespaces.ToImmutableHashSet(StringComparer.Ordinal);

    private readonly ImmutableArray<ModuleInfo> _modulesByNamespaceLength;
    private readonly ImmutableDictionary<string, ModuleInfo> _byName;

    private ModuleGraph(
        ImmutableArray<ModuleInfo> modules,
        ImmutableDictionary<string, ModuleInfo> byName,
        ImmutableArray<ModuleGraphError> errors)
    {
        Modules = modules;
        _byName = byName;
        _modulesByNamespaceLength = modules
            .OrderByDescending(m => m.Namespace.Length)
            .ThenBy(m => m.Namespace, StringComparer.Ordinal)
            .ToImmutableArray();
        Errors = errors;
    }

    public ImmutableArray<ModuleInfo> Modules { get; }
    public ImmutableArray<ModuleGraphError> Errors { get; }

    public static ModuleGraph Create(Compilation compilation)
    {
        var moduleAttr = compilation.GetTypeByMetadataName(KnownAttributes.Module);
        if (moduleAttr is null)
            return new ModuleGraph(ImmutableArray<ModuleInfo>.Empty, ImmutableDictionary<string, ModuleInfo>.Empty, ImmutableArray<ModuleGraphError>.Empty);

        var raw = new List<RawModule>();
        var errors = new List<ModuleGraphError>();
        var classToNames = new Dictionary<INamedTypeSymbol, List<string>>(SymbolEqualityComparer.Default);

        // 1. Assembly-level [assembly: Module(...)]
        foreach (var attr in compilation.Assembly.GetAttributes())
        {
            if (!SymbolEqualityComparer.Default.Equals(attr.AttributeClass, moduleAttr)) continue;

            var location = attr.ApplicationSyntaxReference?.GetSyntax().GetLocation();
            var name = GetConstructorString(attr);
            var ns = GetNamedString(attr, "Namespace");

            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new ModuleGraphError(
                    ModuleGraphErrorKind.InvalidDeclaration,
                    "Assembly-level [Module] must specify a non-empty module name.",
                    location));
                continue;
            }

            if (string.IsNullOrWhiteSpace(ns))
            {
                errors.Add(new ModuleGraphError(
                    ModuleGraphErrorKind.InvalidDeclaration,
                    $"Assembly-level [Module(\"{name}\")] must specify Namespace.",
                    location));
                continue;
            }

            raw.Add(ReadRaw(name!.Trim(), ns!.Trim(), attr, location, classSymbol: null));
        }

        // 2. Class-level [Module] on types declared in this assembly.
        CollectClassModules(compilation.Assembly.GlobalNamespace, moduleAttr, raw, errors, classToNames);

        // 3. Validate duplicates and build lookup.
        var accepted = new List<RawModule>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var seenNamespaces = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in raw)
        {
            if (!seenNames.Add(item.Name))
            {
                errors.Add(new ModuleGraphError(
                    ModuleGraphErrorKind.InvalidDeclaration,
                    $"Duplicate module name '{item.Name}'. Each module must have a unique name.",
                    item.Location));
                continue;
            }

            if (!seenNamespaces.Add(item.Namespace))
            {
                errors.Add(new ModuleGraphError(
                    ModuleGraphErrorKind.InvalidDeclaration,
                    $"Duplicate module namespace '{item.Namespace}' declared by module '{item.Name}'. Each module must own a unique root namespace.",
                    item.Location));
                continue;
            }

            accepted.Add(item);
        }

        // 4. Resolve DependsOn / DependsOnNames and validate.
        var byName = new Dictionary<string, ModuleInfo>(StringComparer.Ordinal);
        var modules = new List<ModuleInfo>(accepted.Count);

        foreach (var item in accepted)
        {
            var deps = new HashSet<string>(StringComparer.Ordinal);

            foreach (var depType in item.DependsOnTypes)
            {
                if (classToNames.TryGetValue(depType, out var targetNames) && targetNames.Count > 0)
                {
                    foreach (var targetName in targetNames)
                        deps.Add(targetName);
                }
                else
                {
                    var inferred = TryReadModuleNamesFromType(depType, moduleAttr);
                    if (inferred.Count > 0)
                    {
                        foreach (var targetName in inferred)
                            deps.Add(targetName);
                    }
                    else
                    {
                        errors.Add(new ModuleGraphError(
                            ModuleGraphErrorKind.InvalidDeclaration,
                            $"Module '{item.Name}' specifies DependsOn type '{depType.Name}', which is not decorated with [Module].",
                            item.Location));
                    }
                }
            }

            foreach (var depName in item.DependsOnNames)
            {
                if (string.IsNullOrWhiteSpace(depName)) continue;
                var trimmed = depName.Trim();
                if (!seenNames.Contains(trimmed))
                {
                    errors.Add(new ModuleGraphError(
                        ModuleGraphErrorKind.UnknownDependency,
                        $"Module '{item.Name}' depends on unknown module '{trimmed}'.",
                        item.Location));
                }
                else
                {
                    deps.Add(trimmed);
                }
            }

            var info = new ModuleInfo(
                item.Name,
                item.Namespace,
                item.Schema,
                item.Unrestricted,
                item.InternalNamespaces,
                deps.ToImmutableHashSet(StringComparer.Ordinal),
                item.Location,
                item.ClassSymbol);

            modules.Add(info);
            byName[info.Name] = info;
        }

        // 5. Detect dependency cycles.
        DetectCycles(modules, byName, errors);

        return new ModuleGraph(
            modules.OrderBy(m => m.Name, StringComparer.Ordinal).ToImmutableArray(),
            byName.ToImmutableDictionary(StringComparer.Ordinal),
            errors.ToImmutableArray());
    }

    public ModuleInfo? FindModuleForName(string? name) =>
        name is not null && _byName.TryGetValue(name, out var info) ? info : null;

    public ModuleInfo? FindModuleForNamespace(string? ns)
    {
        if (string.IsNullOrEmpty(ns)) return null;

        foreach (var module in _modulesByNamespaceLength)
        {
            var root = module.Namespace;
            if (string.Equals(ns, root, StringComparison.Ordinal) ||
                (ns!.Length > root.Length &&
                 ns.StartsWith(root, StringComparison.Ordinal) &&
                 ns[root.Length] == '.'))
            {
                return module;
            }
        }

        return null;
    }

    public bool IsInternalNamespace(ModuleInfo target, string? ns)
    {
        if (target.InternalNamespaces.Count == 0 || string.IsNullOrEmpty(ns)) return false;

        var root = target.Namespace;
        if (ns!.Length <= root.Length ||
            !ns.StartsWith(root, StringComparison.Ordinal) ||
            ns[root.Length] != '.')
        {
            return false;
        }

        var relative = ns.Substring(root.Length + 1);
        var start = 0;
        for (var i = 0; i <= relative.Length; i++)
        {
            if (i != relative.Length && relative[i] != '.') continue;
            var segment = relative.Substring(start, i - start);
            if (target.InternalNamespaces.Contains(segment)) return true;
            start = i + 1;
        }

        return false;
    }

    public bool CanDependOn(ModuleInfo source, ModuleInfo target) =>
        ReferenceEquals(source, target) ||
        string.Equals(source.Name, target.Name, StringComparison.Ordinal) ||
        source.Unrestricted ||
        source.DependsOn.Contains(target.Name);

    public static bool HasModuleInternal(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            foreach (var attr in current.GetAttributes())
            {
                if (attr.AttributeClass is { Name: "ModuleInternalAttribute", ContainingNamespace: { Name: KnownAttributes.Namespace } ns } &&
                    ns.ContainingNamespace.IsGlobalNamespace)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the given module names ordered so every dependency precedes the modules that depend on it, using
    /// ordinal sorting for ties and falling back to ordinal order for any nodes involved in a cycle.
    /// </summary>
    public ImmutableArray<string> TopologicalOrder(IEnumerable<string> moduleNames)
    {
        var requested = new HashSet<string>(moduleNames, StringComparer.Ordinal);
        if (requested.Count <= 1) return requested.ToImmutableArray();

        var inDegree = new Dictionary<string, int>(StringComparer.Ordinal);
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var name in requested)
        {
            inDegree[name] = 0;
            dependents[name] = new List<string>();
        }

        foreach (var name in requested)
        {
            if (!_byName.TryGetValue(name, out var info)) continue;
            foreach (var dep in info.DependsOn)
            {
                if (!requested.Contains(dep) || string.Equals(dep, name, StringComparison.Ordinal)) continue;
                inDegree[name]++;
                dependents[dep].Add(name);
            }
        }

        var ready = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var kv in inDegree)
        {
            if (kv.Value == 0) ready.Add(kv.Key);
        }

        var result = new List<string>(requested.Count);
        while (ready.Count > 0)
        {
            var current = ready.Min!;
            ready.Remove(current);
            result.Add(current);

            foreach (var dependent in dependents[current])
            {
                inDegree[dependent]--;
                if (inDegree[dependent] == 0) ready.Add(dependent);
            }
        }

        if (result.Count < requested.Count)
        {
            foreach (var remaining in requested.Except(result, StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))
                result.Add(remaining);
        }

        return result.ToImmutableArray();
    }

    /// <summary>Infers the default module name from a class name by stripping a trailing <c>Module</c> suffix.</summary>
    public static string InferModuleName(string className)
    {
        const string suffix = "Module";
        return className.Length > suffix.Length && className.EndsWith(suffix, StringComparison.Ordinal)
            ? className.Substring(0, className.Length - suffix.Length)
            : className;
    }

    public static string? GetModuleSchema(AttributeData attr) => GetNamedString(attr, "Schema");

    public static string? GetModuleNamespace(AttributeData attr, INamedTypeSymbol? classSymbol)
    {
        var explicitNs = GetNamedString(attr, "Namespace");
        if (!string.IsNullOrWhiteSpace(explicitNs)) return explicitNs!.Trim();
        if (classSymbol is null || classSymbol.ContainingNamespace.IsGlobalNamespace) return null;
        return classSymbol.ContainingNamespace.ToDisplayString();
    }

    private static void CollectClassModules(
        INamespaceSymbol ns,
        INamedTypeSymbol moduleAttr,
        List<RawModule> raw,
        List<ModuleGraphError> errors,
        Dictionary<INamedTypeSymbol, List<string>> classToNames)
    {
        foreach (var type in ns.GetTypeMembers())
        {
            CollectTypeModules(type, moduleAttr, raw, errors, classToNames);
        }

        foreach (var childNs in ns.GetNamespaceMembers())
        {
            CollectClassModules(childNs, moduleAttr, raw, errors, classToNames);
        }
    }

    private static void CollectTypeModules(
        INamedTypeSymbol type,
        INamedTypeSymbol moduleAttr,
        List<RawModule> raw,
        List<ModuleGraphError> errors,
        Dictionary<INamedTypeSymbol, List<string>> classToNames)
    {
        foreach (var attr in type.GetAttributes())
        {
            if (!SymbolEqualityComparer.Default.Equals(attr.AttributeClass, moduleAttr)) continue;

            var location = attr.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? type.Locations.FirstOrDefault();
            var explicitName = GetConstructorString(attr);
            var name = !string.IsNullOrWhiteSpace(explicitName) ? explicitName!.Trim() : InferModuleName(type.Name);
            var ns = GetModuleNamespace(attr, type);

            if (string.IsNullOrWhiteSpace(ns))
            {
                errors.Add(new ModuleGraphError(
                    ModuleGraphErrorKind.InvalidDeclaration,
                    $"Module '{name}' on '{type.Name}' is in the global namespace and must specify Namespace.",
                    location));
                continue;
            }

            raw.Add(ReadRaw(name, ns!, attr, location, type));

            if (!classToNames.TryGetValue(type, out var names))
            {
                names = new List<string>();
                classToNames[type] = names;
            }

            names.Add(name);
        }

        foreach (var nested in type.GetTypeMembers())
        {
            CollectTypeModules(nested, moduleAttr, raw, errors, classToNames);
        }
    }

    private static List<string> TryReadModuleNamesFromType(INamedTypeSymbol type, INamedTypeSymbol moduleAttr)
    {
        var names = new List<string>();
        foreach (var attr in type.GetAttributes())
        {
            if (!SymbolEqualityComparer.Default.Equals(attr.AttributeClass, moduleAttr)) continue;
            var explicitName = GetConstructorString(attr);
            names.Add(!string.IsNullOrWhiteSpace(explicitName) ? explicitName!.Trim() : InferModuleName(type.Name));
        }

        return names;
    }

    private static RawModule ReadRaw(
        string name,
        string @namespace,
        AttributeData attr,
        Location? location,
        INamedTypeSymbol? classSymbol)
    {
        var schema = GetNamedString(attr, "Schema");
        var unrestricted = GetNamedBool(attr, "Unrestricted");
        var internalNs = GetNamedStringArray(attr, "InternalNamespaces");
        var internalSet = internalNs is null
            ? DefaultInternalNamespaceSet
            : internalNs.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToImmutableHashSet(StringComparer.Ordinal);
        var dependsOnTypes = GetNamedTypeArray(attr, "DependsOn");
        var dependsOnNames = GetNamedStringArray(attr, "DependsOnNames") ?? Array.Empty<string>();

        return new RawModule(
            name,
            @namespace,
            string.IsNullOrWhiteSpace(schema) ? null : schema!.Trim(),
            unrestricted,
            internalSet,
            dependsOnTypes,
            dependsOnNames,
            location,
            classSymbol);
    }

    private static void DetectCycles(
        List<ModuleInfo> modules,
        Dictionary<string, ModuleInfo> byName,
        List<ModuleGraphError> errors)
    {
        // 0 = unvisited, 1 = visiting, 2 = visited
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();
        var reportedCycles = new HashSet<string>(StringComparer.Ordinal);

        foreach (var module in modules.OrderBy(m => m.Name, StringComparer.Ordinal))
        {
            if (state.ContainsKey(module.Name)) continue;
            Visit(module.Name);
        }

        void Visit(string name)
        {
            state[name] = 1;
            stack.Add(name);

            if (byName.TryGetValue(name, out var info))
            {
                foreach (var dep in info.DependsOn.OrderBy(d => d, StringComparer.Ordinal))
                {
                    if (!byName.ContainsKey(dep)) continue;
                    var depState = state.TryGetValue(dep, out var s) ? s : 0;
                    if (depState == 1)
                    {
                        var startIndex = stack.IndexOf(dep);
                        var cycleNodes = stack.Skip(startIndex).ToList();
                        var key = string.Join("->", cycleNodes.OrderBy(n => n, StringComparer.Ordinal));
                        if (reportedCycles.Add(key))
                        {
                            cycleNodes.Add(dep);
                            errors.Add(new ModuleGraphError(
                                ModuleGraphErrorKind.Cycle,
                                $"Cyclic module dependency detected: {string.Join(" -> ", cycleNodes)}.",
                                info.Location));
                        }
                    }
                    else if (depState == 0)
                    {
                        Visit(dep);
                    }
                }
            }

            stack.RemoveAt(stack.Count - 1);
            state[name] = 2;
        }
    }

    private static string? GetConstructorString(AttributeData attr) =>
        attr.ConstructorArguments.Length == 1 && attr.ConstructorArguments[0].Value is string s ? s : null;

    private static string? GetNamedString(AttributeData attr, string name)
    {
        foreach (var arg in attr.NamedArguments)
        {
            if (arg.Key == name && arg.Value.Value is string s) return s;
        }

        return null;
    }

    private static bool GetNamedBool(AttributeData attr, string name)
    {
        foreach (var arg in attr.NamedArguments)
        {
            if (arg.Key == name && arg.Value.Value is bool b) return b;
        }

        return false;
    }

    private static string[]? GetNamedStringArray(AttributeData attr, string name)
    {
        foreach (var arg in attr.NamedArguments)
        {
            if (arg.Key != name) continue;
            if (arg.Value.IsNull || arg.Value.Kind != TypedConstantKind.Array) return null;
            return arg.Value.Values
                .Where(v => v.Value is string)
                .Select(v => (string)v.Value!)
                .ToArray();
        }

        return null;
    }

    private static INamedTypeSymbol[] GetNamedTypeArray(AttributeData attr, string name)
    {
        foreach (var arg in attr.NamedArguments)
        {
            if (arg.Key != name) continue;
            if (arg.Value.IsNull || arg.Value.Kind != TypedConstantKind.Array) return Array.Empty<INamedTypeSymbol>();
            return arg.Value.Values
                .Select(v => v.Value as INamedTypeSymbol)
                .Where(t => t is not null)
                .Cast<INamedTypeSymbol>()
                .ToArray();
        }

        return Array.Empty<INamedTypeSymbol>();
    }

    private sealed class RawModule(
        string name,
        string @namespace,
        string? schema,
        bool unrestricted,
        ImmutableHashSet<string> internalNamespaces,
        INamedTypeSymbol[] dependsOnTypes,
        string[] dependsOnNames,
        Location? location,
        INamedTypeSymbol? classSymbol)
    {
        public string Name { get; } = name;
        public string Namespace { get; } = @namespace;
        public string? Schema { get; } = schema;
        public bool Unrestricted { get; } = unrestricted;
        public ImmutableHashSet<string> InternalNamespaces { get; } = internalNamespaces;
        public INamedTypeSymbol[] DependsOnTypes { get; } = dependsOnTypes;
        public string[] DependsOnNames { get; } = dependsOnNames;
        public Location? Location { get; } = location;
        public INamedTypeSymbol? ClassSymbol { get; } = classSymbol;
    }
}
