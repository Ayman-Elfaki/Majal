using System.Collections.Immutable;
using Majal.Common.Abstractions;
using Majal.Generators.Dtos.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Generators.Dtos.Binding;

/// <summary>A generated file, as the bind step hands it to the output.</summary>
internal sealed record GeneratedFile(string HintName, string Source);

/// <summary>Every DTO file of the compilation, and every diagnostic.</summary>
internal sealed record BindResult(EquatableList<GeneratedFile> Files, EquatableList<DiagnosticInfo> Diagnostics);

/// <summary>
/// The bind step: turns every declaration and the plans they reach into DTOs. Pure: it sees no symbols, so the same
/// declarations always give the same files. It resolves each nested type to a DTO (one named with
/// <c>DtoMember.Dto</c>, a declared one, or one it generates), applies each declaration's configuration to that DTO
/// only, finds cycles, and works out which arguments <c>ToEntity</c> must take.
/// </summary>
internal sealed class DtoBinder
{
    private readonly Dictionary<string, SourcePlan> _plans = new(StringComparer.Ordinal);
    private readonly List<DtoNode> _declared = [];
    private readonly Dictionary<string, DtoNode> _implicit = new(StringComparer.Ordinal);
    private readonly List<DtoNode> _implicitOrder = [];
    private readonly Queue<DtoNode> _queue = new();
    private readonly List<DiagnosticInfo> _diagnostics = [];

    public static BindResult Bind(ImmutableArray<DtoUnit> units, CancellationToken ct)
    {
        var binder = new DtoBinder();
        foreach (var unit in units)
        {
            binder._diagnostics.AddRange(unit.Diagnostics);
            foreach (var plan in unit.Plans) binder._plans[plan.Key] = plan;
        }

        foreach (var declaration in units.Select(u => u.Declaration).OfType<DtoDeclaration>())
            binder.Declare(declaration);

        while (binder._queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var node = binder._queue.Dequeue();
            if (node.IsBuilt) continue;
            binder.Build(node);
        }

        binder.FindCycles();
        var reverse = new ReversePlanner();

        var files = new List<GeneratedFile>();
        foreach (var node in binder._declared.Concat(binder._implicitOrder))
        {
            ct.ThrowIfCancellationRequested();
            if (node.Source.IsPolymorphic && node.Failed) continue;
            files.Add(new GeneratedFile($"{HintOf(node)}.Dto", DtoWriter.Write(node, reverse)));
        }

        foreach (var node in binder.AllNodes())
        {
            binder._diagnostics.AddRange(node.Diagnostics);
            if (node.Directions.HasFlag(MapDirection.ToEntity) && reverse.Parameters(node) is { Count: > 0 } extra &&
                !node.IsPolymorphic)
            {
                binder._diagnostics.Add(At(DtoDiagnostics.ToEntityParameters, node.Owner,
                    node.Name, node.ToName, string.Join(", ", extra.Select(p => p.Name))));
            }
        }

        return new BindResult(new EquatableList<GeneratedFile>(files),
            new EquatableList<DiagnosticInfo>(binder._diagnostics.Distinct()));
    }

    private static string HintOf(DtoNode node) =>
        node.Role == DtoRole.Declared ? node.Owner.Shape.HintName : node.Placement!.HintFor(node.Name);

    private IEnumerable<DtoNode> AllNodes()
    {
        IEnumerable<DtoNode> WithDerived(DtoNode node) => new[] { node }.Concat(node.DerivedDtos.SelectMany(WithDerived));
        return _declared.Concat(_implicitOrder).SelectMany(WithDerived);
    }

    private void Declare(DtoDeclaration declaration)
    {
        if (!_plans.TryGetValue(declaration.SourceKey, out var source)) return;

        var scope = new Scope(declaration.Settings, declaration.Flatten, declaration.IgnoredTypes,
            declaration.Ignored, declaration);

        var node = new DtoNode(DtoRole.Declared, declaration.Shape.Name, source, scope, declaration)
        {
            Self = declaration.Shape.NameWithTypeParameters,
            Reference = declaration.Shape.FullyQualifiedName,
            Keyword = declaration.Shape.Keyword,
            Accessibility = declaration.Accessibility,
            Placement = Placement.Beside(declaration.Shape),
            ChildPlacement = declaration.Settings.NestedDtos == NestedDtoMode.PerRoot
                ? Placement.Inside(declaration.Shape)
                : Placement.Beside(declaration.Shape),
            Directions = declaration.Settings.Directions
        };

        _declared.Add(node);
        _queue.Enqueue(node);
    }

    private void Build(DtoNode node)
    {
        node.Reset();
        node.IsBuilt = true;

        if (node.Source.IsPolymorphic) BuildPolymorphic(node);
        else BuildConcrete(node);

        if (node.Role == DtoRole.Declared) CheckConfiguration(node);
    }

    /// <summary>Reports MJ107 for <c>[DtoIgnore]</c> and <c>[DtoMember]</c> names that match nothing the DTO could carry.</summary>
    private void CheckConfiguration(DtoNode node)
    {
        if (node.Scope.Own is not { } own) return;

        var sources = new List<SourcePlan> { node.Source };
        sources.AddRange(node.Source.Derived.Select(k => _plans.TryGetValue(k, out var d) ? d : null).OfType<SourcePlan>());

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
        {
            foreach (var parameter in source.Parameters) known.Add(Pascal(parameter.Name));
            foreach (var member in source.Members) known.Add(member.Name);
        }

        foreach (var property in node.Properties.Concat(node.DerivedDtos.SelectMany(d => d.Properties)))
            known.Add(property.Name);
        foreach (var declared in own.DeclaredProperties) known.Add(declared.Name);

        foreach (var ignored in own.Ignored)
        {
            var head = ignored.Split('.')[0];
            if (!known.Contains(head))
            {
                Report(node, DtoDiagnostics.UnknownConfigurationMember, "DtoIgnore", own.Shape.Name, ignored,
                    $"isn't a member of '{node.Source.Name}'");
            }
        }

        foreach (var memberOverride in own.Overrides.Where(o => !known.Contains(o.Name)))
        {
            Report(node, DtoDiagnostics.UnknownConfigurationMember, "DtoMember", own.Shape.Name, memberOverride.Name,
                $"isn't a member of '{node.Source.Name}' or a property of the DTO");
        }
    }

    private void BuildPolymorphic(DtoNode node)
    {
        if (node.Keyword.EndsWith("struct", StringComparison.Ordinal))
        {
            node.Failed = true;
            Report(node, DtoDiagnostics.PolymorphicStructNotSupported, node.Name, node.Source.Name);
            return;
        }

        foreach (var key in node.Source.Derived)
        {
            if (!_plans.TryGetValue(key, out var derived)) continue;

            var name = node.Scope.Settings.Prefix + derived.Name + node.Scope.Settings.Suffix;
            var child = new DtoNode(DtoRole.Derived, name, derived, node.Scope, node.Owner)
            {
                Reference = $"{node.Reference}.{name}",
                Keyword = node.Keyword.StartsWith("record", StringComparison.Ordinal) ? "record" : "class",
                ChildPlacement = node.ChildPlacement,
                Base = node,
                Directions = node.Directions
            };

            BuildConcrete(child);
            node.DerivedDtos.Add(child);
        }

        if (node.DerivedDtos.Count == 0) return;

        // Properties every derived DTO has, with the same type, move to the base DTO.
        var first = node.DerivedDtos[0];
        foreach (var property in first.Properties.Where(p => p.Emit))
        {
            var matches = node.DerivedDtos.Select(d => d.Properties.FirstOrDefault(p =>
                p.Emit && p.Name == property.Name && p.Type == property.Type)).ToList();
            if (matches.Any(m => m is null)) continue;

            foreach (var match in matches) match!.Emit = false;
            var sharedMaxLength = matches.All(m => m!.MaxLength == property.MaxLength) ? property.MaxLength : null;
            node.Properties.Add(new PropertyMap(property.Name, property.Type, property.IsNullable, property.Doc, sharedMaxLength));
        }

        if (node.Scope.Own is { } own && node.Role == DtoRole.Declared)
        {
            foreach (var property in node.Properties)
            {
                if (own.DeclaredProperties.Any(d => d.Name == property.Name)) property.Emit = false;
            }

            foreach (var include in own.Includes.Where(i => node.DerivedDtos.All(d => d.MissingIncludes.Contains(i))))
            {
                Report(node, DtoDiagnostics.UnknownConfigurationMember, "DtoInclude", own.Shape.Name, include,
                    $"isn't a readable member of any type derived from '{node.Source.Name}'");
            }
        }
    }

    private void BuildConcrete(DtoNode node)
    {
        var source = node.Source;
        if (!source.HasFactory)
        {
            node.Failed = true;
            if (node.Role != DtoRole.Implicit)
            {
                Report(node, DtoDiagnostics.NoFactoryMethod, Short(source.TypeName), source.FactoryName,
                    node.Owner.Shape.Name);
            }

            return;
        }

        var ignored = new HashSet<string>(node.Scope.Ignored.Where(i => !i.Contains('.')).Concat(source.Ignored),
            StringComparer.OrdinalIgnoreCase);
        var own = node.Scope.Own;

        foreach (var parameter in source.Parameters)
        {
            var name = Pascal(parameter.Name);
            var shape = parameter.Shape;

            if (source.LocaleType is not null && string.Equals(parameter.Name, "locale", StringComparison.OrdinalIgnoreCase))
            {
                AddLocaleArgument(node, parameter);
                continue;
            }

            if (ignored.Contains(parameter.Name) || ignored.Contains(name) ||
                node.Scope.IgnoredTypes.Contains(shape.TypeName))
            {
                node.Arguments.Add(new ReverseArg(parameter, ArgKind.Parameter));
                continue;
            }

            var memberOverride = own?.Overrides.FirstOrDefault(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));
            if (memberOverride is null && shape.Kind == ShapeKind.Reference)
            {
                var idName = IdPropertyName(name, shape.IsCollection);
                memberOverride = own?.Overrides.FirstOrDefault(o => string.Equals(o.Name, idName, StringComparison.OrdinalIgnoreCase));
            }

            switch (shape.Kind)
            {
                case ShapeKind.Scalar or ShapeKind.Wrapped:
                    AddValue(node, parameter, name, memberOverride);
                    break;

                case ShapeKind.Reference:
                    AddId(node, parameter, shape, shape.Underlying!, shape.UnderlyingIsValueType, memberOverride);
                    break;

                case ShapeKind.Nested when _plans.TryGetValue(shape.Target!, out var target):
                    if (memberOverride is { AsId: true })
                    {
                        AddId(node, parameter, shape, target.IdType ?? shape.Underlying ?? "global::System.Guid",
                            shape.UnderlyingIsValueType, memberOverride);
                    }
                    else if (!shape.IsCollection && node.Scope.Flatten.FirstOrDefault(f => f.TypeName == target.TypeName) is { } rule &&
                             target.HasFactory)
                    {
                        AddFlattened(node, parameter, name, target, rule, ignored);
                    }
                    else if (!target.HasFactory && !target.IsPolymorphic)
                    {
                        Unsupported(node, parameter, $"'{target.Name}' has no static '{target.FactoryName}' method");
                    }
                    else
                    {
                        AddNested(node, parameter, name, target, memberOverride);
                    }

                    break;

                default:
                    Unsupported(node, parameter, "it isn't a scalar, a value object, an entity or an aggregate");
                    break;
            }
        }

        if (source.LocaleType is { } locale && node.Properties.All(p => p.Name != "Locale"))
        {
            node.Properties.Add(new PropertyMap("Locale", locale, false, null)
            {
                Forward = Forward(node, "Locale", (access, shape) => Read(access, shape, null, locale))
            });
        }

        if (own is not null) AddOwnMembers(node, own);
    }

    private void AddLocaleArgument(DtoNode node, ParamPlan parameter)
    {
        var expression = parameter.Shape.TypeName == node.Source.LocaleType || parameter.Shape.TypeName != "string"
            ? "this.Locale"
            : "this.Locale.ToString()";
        node.Arguments.Add(new ReverseArg(parameter, ArgKind.Expression) { Expression = expression });
    }

    private void AddValue(DtoNode node, ParamPlan parameter, string name, MemberOverride? memberOverride)
    {
        var shape = parameter.Shape;
        var element = shape.Kind == ShapeKind.Wrapped ? shape.Underlying! : shape.TypeName;
        var nullable = shape.IsNullable || memberOverride is { Nullable: true };
        var property = new PropertyMap(name, TypeOf(element, shape.IsCollection, nullable), nullable, parameter.Doc, shape.IsCollection ? null : parameter.MaxLength);
        property.Forward = Forward(node, name, (access, member) => Read(access, member, null, element));
        node.Properties.Add(property);

        var access = $"this.{name}";
        var forced = nullable && !shape.IsNullable;
        string expression;
        if (shape.Kind == ShapeKind.Wrapped)
        {
            var factory = shape.Factory ?? "Create";
            var value = forced ? NotNull(access, shape.UnderlyingIsValueType) : access;
            expression = Collection(shape, access, nullable, forced,
                x => $"{shape.TypeName}.{factory}({x})",
                () => shape.IsNullable
                    ? $"{access} == null ? null : ({shape.TypeName}?){shape.TypeName}.{factory}({(shape.UnderlyingIsValueType ? access + ".Value" : access)})"
                    : $"{shape.TypeName}.{factory}({value})");
        }
        else
        {
            expression = Collection(shape, access, nullable, forced, null,
                () => forced ? NotNull(access, shape.IsValueType) : access);
        }

        node.Arguments.Add(new ReverseArg(parameter, ArgKind.Expression) { Expression = expression, Property = name });
    }

    private void AddId(DtoNode node, ParamPlan parameter, ValueShape shape, string idType, bool idIsValueType,
        MemberOverride? memberOverride)
    {
        var name = Pascal(parameter.Name);
        var propertyName = IdPropertyName(name, shape.IsCollection);
        var idOverride = node.Scope.Own?.Overrides.FirstOrDefault(o => string.Equals(o.Name, propertyName, StringComparison.OrdinalIgnoreCase)) ?? memberOverride;
        var nullable = shape.IsNullable || idOverride is { Nullable: true };
        var property = new PropertyMap(propertyName, TypeOf(idType, shape.IsCollection, nullable), nullable, parameter.Doc);

        // CustomerId reads source.CustomerId when the source has it, else source.Customer.Id.
        property.Forward = ForwardOf(node, propertyName, (access, member) => Read(access, member, null, idType)) ??
                           ForwardOf(node, name, (access, member) => Read(access, member, "Id", idType));
        if (property.Forward is null)
        {
            Unmapped(node, propertyName);
            property.Forward = ValueMap.Default;
        }

        node.Properties.Add(property);
        node.Arguments.Add(new ReverseArg(parameter, ArgKind.Parameter));
    }

    private void AddFlattened(DtoNode node, ParamPlan parameter, string name, SourcePlan valueObject, FlattenRule rule,
        HashSet<string> ignored)
    {
        var member = Match(node.Source.Members, name, node.Scope.Settings.NameMatching);
        var arguments = new List<string>();
        var nonNullChecks = new List<string>();
        var allNullChecks = new List<string>();
        var complete = true;

        foreach (var part in valueObject.Parameters)
        {
            var partName = rule.IsReversed ? Pascal(part.Name) + name : name + Pascal(part.Name);
            if (part.Shape.Kind is not (ShapeKind.Scalar or ShapeKind.Wrapped) || ignored.Contains(partName))
            {
                complete = false;
                continue;
            }

            var shape = part.Shape;
            var nullable = shape.IsNullable || parameter.Shape.IsNullable;
            var element = shape.Kind == ShapeKind.Wrapped ? shape.Underlying! : shape.TypeName;
            var property = new PropertyMap(partName, TypeOf(element, shape.IsCollection, nullable), nullable,
                part.Doc ?? parameter.Doc, part.MaxLength);

            property.Forward = ForwardOf(node, partName, (access, m) => Read(access, m, null, element));
            if (property.Forward is null &&
                member is { } vo && Match(valueObject.Members, Pascal(part.Name), node.Scope.Settings.NameMatching) is { } inner)
            {
                var path = vo.Shape is { IsNullable: true, IsValueType: true } ? $"{vo.Name}.Value.{inner.Name}" : $"{vo.Name}.{inner.Name}";
                var read = Read(path, inner.Shape, null, element);
                property.Forward = vo.Shape.IsNullable
                    ? new ValueMap
                    {
                        Kind = read.Kind, Access = read.Access, Accessor = read.Accessor, IsCollection = read.IsCollection,
                        IsNullable = read.IsNullable, IsNullableValueType = read.IsNullableValueType,
                        Guards = new EquatableList<string>([vo.Name]),
                        ResultType = TypeOf(element, read.IsCollection, nullable: false)
                    }
                    : read;
            }

            if (property.Forward is null)
            {
                Unmapped(node, partName);
                property.Forward = ValueMap.Default;
            }

            node.Properties.Add(property);
            var access = $"this.{partName}";
            allNullChecks.Add($"{access} == null");
            if (parameter.Shape.IsNullable && !shape.IsNullable)
                nonNullChecks.Add($"{access} == null");

            var factory = shape.Factory ?? "Create";
            string partArg;
            if (shape.IsCollection)
            {
                var collectionAccess = parameter.Shape.IsNullable && !shape.IsNullable ? $"{access}!" : access;
                partArg = Collection(shape, collectionAccess, shape.IsNullable, forced: false,
                    shape.Kind == ShapeKind.Wrapped ? x => $"{shape.TypeName}.{factory}({x})" : null,
                    () => "");
            }
            else if (shape.Kind == ShapeKind.Wrapped)
            {
                if (shape.IsNullable)
                {
                    var unwrapped = shape.UnderlyingIsValueType ? $"{access}.Value" : access;
                    partArg = $"{access} == null ? null : ({shape.TypeName}?){shape.TypeName}.{factory}({unwrapped})";
                }
                else
                {
                    var value = parameter.Shape.IsNullable ? NotNull(access, shape.UnderlyingIsValueType) : access;
                    partArg = $"{shape.TypeName}.{factory}({value})";
                }
            }
            else
            {
                partArg = parameter.Shape.IsNullable && !shape.IsNullable ? NotNull(access, shape.IsValueType) : access;
            }

            arguments.Add($"{Escape(part.Name)}: {partArg}");
        }

        string reverseExpression;
        var call = $"{valueObject.TypeName}.{valueObject.FactoryName}({string.Join(", ", arguments)})";
        if (parameter.Shape.IsNullable)
        {
            var guard = nonNullChecks.Count > 0 ? string.Join(" || ", nonNullChecks) : string.Join(" && ", allNullChecks);
            reverseExpression = $"{guard} ? ({valueObject.TypeName}?)null : {call}";
        }
        else
        {
            reverseExpression = call;
        }

        node.Arguments.Add(complete
            ? new ReverseArg(parameter, ArgKind.Expression)
            {
                Expression = reverseExpression
            }
            : new ReverseArg(parameter, ArgKind.Parameter));
    }

    private void AddNested(DtoNode node, ParamPlan parameter, string name, SourcePlan target, MemberOverride? memberOverride)
    {
        var shape = parameter.Shape;
        var childIgnores = node.Scope.Ignored
            .Where(i => i.Contains('.'))
            .Select(i => (Head: i.Substring(0, i.IndexOf('.')), Tail: i.Substring(i.IndexOf('.') + 1)))
            .Where(i => string.Equals(i.Head, name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(i.Head, target.Name, StringComparison.OrdinalIgnoreCase))
            .Select(i => i.Tail)
            .ToList();

        // A name collision (MJ104) leaves the member out, so the error isn't followed by uncompilable code.
        if (Resolve(node, name, target, memberOverride, childIgnores) is not { } child)
        {
            node.Arguments.Add(new ReverseArg(parameter, ArgKind.Parameter));
            return;
        }

        var nullable = shape.IsNullable || memberOverride is { Nullable: true };
        var property = new PropertyMap(name, TypeOf(child.Reference, shape.IsCollection, nullable), nullable, parameter.Doc);

        property.Forward = Forward(node, name, (access, member) => new ValueMap
        {
            Kind = MapKind.Nested,
            Access = access,
            Dto = child,
            IsNullable = member.IsNullable,
            IsNullableValueType = member is { IsNullable: true, IsValueType: true, IsCollection: false },
            IsCollection = member.IsCollection,
            ResultType = child.Reference
        });

        node.Properties.Add(property);
        node.Arguments.Add(new ReverseArg(parameter, ArgKind.Nested) { Child = child, Property = name, IsNullable = nullable });
    }

    private void Unsupported(DtoNode node, ParamPlan parameter, string reason)
    {
        Report(node, DtoDiagnostics.UnsupportedParameter, parameter.Name, Short(node.Source.TypeName),
            node.Source.FactoryName, Short(parameter.ParameterType), reason, node.Name);
        node.Arguments.Add(new ReverseArg(parameter, ArgKind.Parameter));
    }

    /// <summary><c>[DtoInclude]</c> members and properties the user declared on the DTO.</summary>
    private void AddOwnMembers(DtoNode node, DtoDeclaration own)
    {
        if (own.Settings.ExpectedVersion && node.Role == DtoRole.Declared && node.Base is null &&
            node.Properties.All(p => p.Name != ExpectedVersion) &&
            own.DeclaredProperties.All(d => d.Name != ExpectedVersion) &&
            Match(node.Source.Members, "Version", NameMatchingStrategy.Exact) is { Shape.TypeName: "uint" } version)
        {
            node.Properties.Add(new PropertyMap(ExpectedVersion, "uint?", true,
                "/// <summary>The version that was read; send it back with an edit, so a save fails when someone else saved first.</summary>")
            {
                Forward = Read(version.Name, version.Shape, null, "uint?")
            });
            node.ExpectsVersion = true;
        }

        foreach (var include in own.Includes)
        {
            if (node.Properties.Any(p => string.Equals(p.Name, include, StringComparison.OrdinalIgnoreCase)) ||
                own.DeclaredProperties.Any(d => string.Equals(d.Name, include, StringComparison.OrdinalIgnoreCase)))
                continue;

            if (Match(node.Source.Members, include, NameMatchingStrategy.IgnoreCase) is not { } member)
            {
                node.MissingIncludes.Add(include);
                if (node.Role == DtoRole.Declared)
                {
                    Report(node, DtoDiagnostics.UnknownConfigurationMember, "DtoInclude", own.Shape.Name, include,
                        $"isn't a readable member of '{node.Source.Name}'");
                }

                continue;
            }

            var shape = member.Shape;
            var (element, accessor) = shape.Kind switch
            {
                ShapeKind.Wrapped => (shape.Underlying!, (string?)null),
                ShapeKind.Reference => (shape.Underlying!, "Id"),
                ShapeKind.Scalar => (shape.TypeName, null),
                _ => ((string?)null, (string?)null)
            };

            if (element is null)
            {
                Report(node, DtoDiagnostics.UnknownConfigurationMember, "DtoInclude", own.Shape.Name, include,
                    "is an entity or a type a DTO can't carry; map it with a factory parameter instead");
                continue;
            }

            node.Properties.Add(new PropertyMap(member.Name, TypeOf(element, shape.IsCollection, shape.IsNullable),
                shape.IsNullable, null, member.MaxLength)
            {
                Forward = Read(member.Name, shape, accessor, element)
            });
        }

        foreach (var declared in own.DeclaredProperties)
        {
            if (node.Properties.FirstOrDefault(p => p.Name == declared.Name) is { } existing)
            {
                existing.Emit = false;
                continue;
            }

            var element = declared.Shape.Kind == ShapeKind.Wrapped ? declared.Shape.Underlying! : declared.Shape.TypeName;
            if (ForwardOf(node, declared.Name, (access, member) => Read(access, member, null, element)) is not { } forward)
                continue;

            node.Properties.Add(new PropertyMap(declared.Name, "", declared.Shape.IsNullable, null)
            {
                Emit = false,
                Forward = forward
            });
        }
    }

    /// <summary>
    /// The DTO for a nested type: one named with <c>DtoMember.Dto</c>, else the one declared DTO that maps the type and
    /// generates what <paramref name="parent"/> needs, else one generated next to <paramref name="parent"/>.
    /// </summary>
    private DtoNode? Resolve(DtoNode parent, string property, SourcePlan target, MemberOverride? memberOverride,
        List<string> ignores)
    {
        var settings = parent.Scope.Settings;
        var needs = parent.Directions & MapDirection.TwoWay;

        if (memberOverride?.Dto is { } named)
        {
            if (_declared.FirstOrDefault(d => d.Reference == named) is { } chosen)
            {
                if (chosen.Source.TypeName != target.TypeName)
                {
                    Report(parent, DtoDiagnostics.UnknownConfigurationMember, "DtoMember", parent.Owner.Shape.Name, named,
                        $"maps '{Short(chosen.Source.TypeName)}', not '{target.Name}'");
                    return null;
                }

                if ((chosen.Directions & needs) != needs)
                {
                    Report(parent, DtoDiagnostics.UnknownConfigurationMember, "DtoMember", parent.Owner.Shape.Name, named,
                        $"doesn't generate {needs}");
                    return null;
                }

                return chosen;
            }

            Report(parent, DtoDiagnostics.UnknownConfigurationMember, "DtoMember", parent.Owner.Shape.Name, named,
                "isn't a [DtoFor] DTO");
        }

        if (settings.NestedDtos == NestedDtoMode.Shared)
        {
            var candidates = _declared
                .Where(d => d.Source.Key == target.Key && d.Owner.Shape.Name == d.Owner.Shape.NameWithTypeParameters &&
                            (d.Directions & needs) == needs)
                .ToList();

            if (candidates.Count == 1) return candidates[0];

            // A DTO that refers to its own source type (Node.Parent) uses itself.
            var self = candidates.FirstOrDefault(c => c.Owner == parent.Owner);
            if (self is not null) return self;

            if (candidates.Count > 1)
            {
                Report(parent, DtoDiagnostics.AmbiguousNestedDto, target.Name,
                    string.Join(", ", candidates.Select(c => c.Owner.Shape.Name)), parent.Name, property);
            }
        }

        var scope = parent.Scope with { Ignored = new EquatableList<string>(ignores), Own = null };
        var placement = parent.ChildPlacement;
        var name = settings.Prefix + target.Name + settings.Suffix;
        var id = $"{placement.Id}/{name}";
        var signature = $"{target.Key}|{scope.Signature}";

        if (_declared.FirstOrDefault(d => d.Placement!.Id == placement.Id && d.Name == name) is { } clash)
        {
            if (clash.Source.Key == target.Key) return clash;
            Report(parent, DtoDiagnostics.NestedDtoCollision, name, parent.Owner.Shape.Name, Full(clash.Source.TypeName),
                Full(target.TypeName));
            return null;
        }

        if (_implicit.TryGetValue(id, out var existing))
        {
            if (existing.Signature != signature)
            {
                Report(parent, DtoDiagnostics.NestedDtoCollision, name, parent.Owner.Shape.Name,
                    Full(existing.Source.TypeName), Full(target.TypeName));
                return null;
            }

            if ((existing.Directions & needs) != needs)
            {
                existing.Directions |= needs;
                existing.IsBuilt = false;
                _queue.Enqueue(existing);
            }

            if (Rank(parent.Owner.Accessibility) > Rank(existing.Accessibility))
                existing.Accessibility = parent.Owner.Accessibility;

            return existing;
        }

        var node = new DtoNode(DtoRole.Implicit, name, target, scope, parent.Owner)
        {
            Reference = placement.ReferenceTo(name),
            Keyword = parent.Keyword.StartsWith("record", StringComparison.Ordinal) ? "record" : "class",
            Accessibility = parent.Owner.Accessibility,
            Placement = placement,
            ChildPlacement = placement,
            Signature = signature,
            Directions = needs
        };

        _implicit[id] = node;
        _implicitOrder.Add(node);
        _queue.Enqueue(node);
        return node;
    }

    /// <summary>
    /// Nested DTOs are read with <c>FromEntity</c> and inlined into <c>Projection</c>, so a cycle has no end. The member
    /// that closes one is reported (MJ103) and left at its default.
    /// </summary>
    private void FindCycles()
    {
        var done = new HashSet<DtoNode>();
        var visiting = new HashSet<DtoNode>();
        var path = new List<(DtoNode Node, string Property)>();

        void Visit(DtoNode node)
        {
            if (done.Contains(node) || !visiting.Add(node)) return;

            foreach (var derived in node.DerivedDtos) Visit(derived);

            foreach (var property in node.Properties)
            {
                if (property.Forward is not { Kind: MapKind.Nested, Dto: { } child } map) continue;

                var target = child;
                var start = path.FindIndex(p => p.Node == target);
                if (target == node || start >= 0 || visiting.Contains(target))
                {
                    var cycle = path.Skip(start < 0 ? path.Count : start).Select(p => $"{p.Node.Name}.{p.Property}")
                        .Append($"{node.Name}.{property.Name}")
                        .Append(target.Name);
                    map.Kind = MapKind.Default;
                    Report(node, DtoDiagnostics.Cycle, node.Name, property.Name, string.Join(" → ", cycle));
                    continue;
                }

                path.Add((node, property.Name));
                Visit(child);
                foreach (var derived in child.DerivedDtos)
                {
                    if (path.Any(p => p.Node == derived) || visiting.Contains(derived)) continue;
                    Visit(derived);
                }

                path.RemoveAt(path.Count - 1);
            }

            visiting.Remove(node);
            done.Add(node);
        }

        foreach (var node in AllNodes().Where(n => n.Forward)) Visit(node);
    }

    /// <summary>
    /// How a DTO property is read: from the member <c>MapFrom</c> names, with the <c>Using</c> converter, or from the
    /// source member with the same name. Reports MJ105 when nothing matches.
    /// </summary>
    private ValueMap Forward(DtoNode node, string property, Func<string, ValueShape, ValueMap> read)
    {
        if (ForwardOf(node, property, read) is { } map) return map;

        Unmapped(node, property);
        return ValueMap.Default;
    }

    private ValueMap? ForwardOf(DtoNode node, string property, Func<string, ValueShape, ValueMap> read)
    {
        var own = node.Scope.Own;
        var memberOverride = own?.Overrides.FirstOrDefault(o => string.Equals(o.Name, property, StringComparison.OrdinalIgnoreCase));
        var path = memberOverride?.MapFrom is null
            ? null
            : own!.Paths.FirstOrDefault(p => p.SourceKey == node.Source.Key &&
                                             string.Equals(p.Property, property, StringComparison.OrdinalIgnoreCase));
        var member = path is null ? Match(node.Source.Members, property, node.Scope.Settings.NameMatching) : null;

        if (memberOverride?.Using is { } converter)
            return new ValueMap { Kind = MapKind.Convert, Converter = converter, Access = path?.Access ?? member?.Name ?? "" };

        if (path is not null)
        {
            var mapped = read(path.Access, path.Shape);
            if (path.Guards is { Count: > 0 }) mapped.Guards = path.Guards;
            return mapped;
        }
        return member is null ? null : read(member.Name, member.Shape);
    }

    /// <summary>Reads a member as a DTO value: as is, through a value object's value, or through <paramref name="accessor"/>.</summary>
    private const string ExpectedVersion = "ExpectedVersion";

    private static ValueMap Read(string access, ValueShape member, string? accessor, string resultType)
    {
        accessor ??= member.Kind switch
        {
            ShapeKind.Wrapped => member.Accessor ?? "Value",
            ShapeKind.Reference => "Id",
            _ => null
        };

        return new ValueMap
        {
            Kind = accessor is null ? MapKind.Direct : MapKind.Member,
            Access = access,
            Accessor = accessor,
            IsNullable = member.IsNullable,
            IsNullableValueType = member is { IsNullable: true, IsValueType: true, IsCollection: false },
            IsCollection = member.IsCollection,
            ResultType = resultType
        };
    }

    private static SourceMember? Match(IEnumerable<SourceMember> members, string name, NameMatchingStrategy strategy)
    {
        static string Flexible(string s) => s.Replace("_", "");

        return strategy switch
        {
            NameMatchingStrategy.IgnoreCase => members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)),
            NameMatchingStrategy.Flexible => members.FirstOrDefault(m =>
                string.Equals(Flexible(m.Name), Flexible(name), StringComparison.OrdinalIgnoreCase)),
            _ => members.FirstOrDefault(m => m.Name == name)
        };
    }

    private void Unmapped(DtoNode node, string property)
    {
        if (!node.Forward) return;
        Report(node, DtoDiagnostics.UnmappedProperty, node.Name, property, node.Source.Name);
    }

    private void Report(DtoNode node, DiagnosticDescriptor descriptor, params string[] arguments)
    {
        var diagnostic = At(descriptor, node.Owner, arguments);
        // A node is rebuilt (and its diagnostics cleared) when another DTO widens its directions, so this only
        // dedupes within the node; Bind dedupes across nodes.
        if (!node.Diagnostics.Contains(diagnostic)) node.Diagnostics.Add(diagnostic);
    }

    private static DiagnosticInfo At(DiagnosticDescriptor descriptor, DtoDeclaration owner, params string[] arguments) =>
        new(descriptor, owner.Location, new EquatableList<string>(arguments));

    /// <summary>The expression for a DTO collection property passed back to a factory parameter.</summary>
    private static string Collection(ValueShape shape, string access, bool nullable, bool forced, Func<string, string>? element,
        Func<string> single)
    {
        if (!shape.IsCollection) return single();

        var sourceAccess = forced ? $"{access}!" : access;
        var items = element is null ? sourceAccess : $"{Linq}.Select({sourceAccess}, x => {element("x")})";
        var converted = shape.Collection switch
        {
            CollectionKind.Array => $"{Linq}.ToArray({items})",
            CollectionKind.List => $"{Linq}.ToList({items})",
            CollectionKind.ReadOnlyList when element is not null => $"{Linq}.ToList({items})",
            CollectionKind.Set => $"{Linq}.ToHashSet({items})",
            _ => items
        };

        return nullable && !forced ? $"{access} == null ? null : {converted}" : converted;
    }

    private static string IdPropertyName(string name, bool isCollection) =>
        isCollection ? $"{(name.EndsWith("s", StringComparison.Ordinal) ? name.Substring(0, name.Length - 1) : name)}Ids" : $"{name}Id";

    private static string NotNull(string access, bool isValueType) =>
        isValueType ? $"{access}.GetValueOrDefault()" : $"{access}!";

    public const string Linq = "global::System.Linq.Enumerable";
    public const string ReadOnlyList = "global::System.Collections.Generic.IReadOnlyList";

    public static string TypeOf(string element, bool collection, bool nullable)
    {
        var type = collection ? $"{ReadOnlyList}<{element}>" : element;
        return nullable && !type.EndsWith("?", StringComparison.Ordinal) ? type + "?" : type;
    }

    public static string Pascal(string name) =>
        string.IsNullOrEmpty(name) ? name : char.ToUpperInvariant(name[0]) + name.Substring(1);

    public static string Escape(string name) =>
        SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    private static string Short(string typeName)
    {
        var name = typeName.StartsWith("global::", StringComparison.Ordinal) ? typeName.Substring(8) : typeName;
        var generic = name.IndexOf('<');
        var head = generic < 0 ? name : name.Substring(0, generic);
        var dot = head.LastIndexOf('.');
        return dot < 0 ? name : name.Substring(dot + 1);
    }

    private static string Full(string typeName) =>
        typeName.StartsWith("global::", StringComparison.Ordinal) ? typeName.Substring(8) : typeName;

    private static int Rank(string accessibility) => accessibility switch
    {
        "public" => 4,
        "protected internal" => 3,
        "internal" => 2,
        "protected" => 1,
        _ => 0
    };
}
