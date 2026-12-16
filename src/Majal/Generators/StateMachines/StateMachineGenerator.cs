using System.Collections.Immutable;
using System.Text;
using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majal.Generators.StateMachines;

/// <summary>
/// Generates the transition rules of <see cref="StateMachineAttribute"/> enums from the
/// <see cref="TransitionsToAttribute"/>s on their members.
/// </summary>
[Generator]
public sealed class StateMachineGenerator : BaseGenerator<StateMachineGenerator.StateMachineData>
{
    public readonly record struct Transition(string From, EquatableList<string> To);

    public readonly record struct StateMachineData(
        string EnumType,
        string DisplayName,
        string ClassName,
        string Namespace,
        bool IsPublic,
        string ErrorCode,
        EquatableList<Transition> Transitions);

    public const string AttributeNamespace = "Majal";
    public const string AttributeName = nameof(StateMachineAttribute);
    public const string TransitionsAttributeName = nameof(TransitionsToAttribute);

    private const string FilenameSuffix = ".Transitions.g.cs";

    protected override string AttributeFullName => $"{AttributeNamespace}.{AttributeName}";

    protected override bool Filter(SyntaxNode node, CancellationToken token) => node is EnumDeclarationSyntax;

    protected override void Generate(SourceProductionContext context, StateMachineData data) =>
        context.AddSource($"{data.ClassName}{FilenameSuffix}",
            SourceText.From(new StateMachineTemplate(data).TransformText(), Encoding.UTF8));

    protected override StateMachineData? Transform(GeneratorAttributeSyntaxContext context, CancellationToken ct)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { TypeKind: TypeKind.Enum } symbol) return null;

        var transitions = new List<Transition>();
        foreach (var member in symbol.GetMembers().OfType<IFieldSymbol>())
        {
            if (!member.HasConstantValue) continue;

            var targets = new List<string>();
            foreach (var attribute in member.GetAttributes())
            {
                if (attribute.AttributeClass is not { Name: TransitionsAttributeName } attributeClass ||
                    attributeClass.ContainingNamespace.ToDisplayString() != AttributeNamespace) continue;

                foreach (var argument in attribute.ConstructorArguments)
                foreach (var state in argument.Kind == TypedConstantKind.Array ? argument.Values : ImmutableArray.Create(argument))
                {
                    var name = MemberName(symbol, state);
                    if (name is not null && !targets.Contains(name)) targets.Add(name);
                }
            }

            transitions.Add(new Transition(member.Name, new EquatableList<string>(targets)));
        }

        var containers = new List<string>();
        for (var type = symbol.ContainingType; type is not null; type = type.ContainingType)
            containers.Insert(0, type.Name);

        return new StateMachineData(
            EnumType: symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            DisplayName: symbol.Name,
            ClassName: $"{string.Concat(containers)}{symbol.Name}Transitions",
            Namespace: symbol.GetNamespace(),
            IsPublic: IsPublic(symbol),
            ErrorCode: $"invalid_{SnakeCase(symbol.Name)}_transition",
            Transitions: new EquatableList<Transition>(transitions));
    }

    /// <summary>The name of the enum member <paramref name="state"/> names, or null when it is not one of <paramref name="enumType"/>.</summary>
    internal static string? MemberName(INamedTypeSymbol enumType, TypedConstant state)
    {
        if (state.Kind != TypedConstantKind.Enum ||
            !SymbolEqualityComparer.Default.Equals(state.Type, enumType)) return null;

        return enumType.GetMembers().OfType<IFieldSymbol>()
            .FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, state.Value))?.Name;
    }

    private static bool IsPublic(INamedTypeSymbol symbol)
    {
        for (ISymbol? type = symbol; type is INamedTypeSymbol; type = type.ContainingType)
            if (type.DeclaredAccessibility != Accessibility.Public) return false;

        return true;
    }

    private static string SnakeCase(string name)
    {
        var builder = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c) && i > 0 && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
                builder.Append('_');
            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }
}
