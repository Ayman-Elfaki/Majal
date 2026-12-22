using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Generators;

/// <summary>Tells which data can be stored and read again without a change.</summary>
internal static class Storable
{
    /// <summary>Whether an aggregate can hold it: it can neither be changed behind the aggregate's back nor fail to be stored.</summary>
    public static bool IsStorable(ITypeSymbol type)
    {
        // Where these belong is up to the generator, which cannot do without knowing.
        if (Signatures.IsMajal(type, "EntityList") || Signatures.IsMajal(type, "AppendOnly")) return true;
        return IsStorable(type, [], isMessage: false);
    }

    /// <summary>The data of a message that would not survive waiting as JSON. Entities in it are plain data.</summary>
    public static IEnumerable<IPropertySymbol> Unqueueable(INamedTypeSymbol message)
    {
        var parameters = ParametersOf(message);
        return StoredIn(message).Where(p => !parameters.Any(q => q.Name == p.Name) || !IsStorable(p.Type, [message], isMessage: true));
    }

    private static bool IsStorable(ITypeSymbol type, List<ITypeSymbol> path, bool isMessage)
    {
        if (type is INamedTypeSymbol { TypeArguments: { Length: 1 } items }
            && (Signatures.IsMajal(type, "ValueList") || Signatures.IsMajal(type, "NonEmptyList") || (isMessage && Signatures.IsMajal(type, "EntityList"))))
        {
            type = items[0];
            if (type.NullableAnnotation == NullableAnnotation.Annotated) return false;
        }

        return IsSimple(type) || IsRecordOfValues(type, path, isMessage);
    }

    private static bool IsSimple(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable) type = nullable.TypeArguments[0];
        // The compiler already reports a type that does not exist.
        return type.TypeKind is TypeKind.Error or TypeKind.Enum
               || type.SpecialType is >= SpecialType.System_Boolean and <= SpecialType.System_String or SpecialType.System_DateTime
               || type.ToDisplayString().TrimEnd('?') is "System.Guid" or "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.TimeSpan" or "System.Uri"
               || (type is INamedTypeSymbol named && TypeFacts.PrimitiveOf(named) is not null);
    }

    /// <summary>A positional record of values that are storable themselves. One that contains itself has no end.</summary>
    private static bool IsRecordOfValues(ITypeSymbol type, List<ITypeSymbol> path, bool isMessage)
    {
        if (type is not INamedTypeSymbol { IsRecord: true, IsReferenceType: true } record || FeatureModel.AggregateOf(record) is not null || (!isMessage && record.HasMajalAttribute("EntityAttribute"))
            || path.Contains(record, SymbolEqualityComparer.Default)) return false;
        var parameters = ParametersOf(record);
        var stored = StoredIn(record).ToList();
        return stored.Count > 0 && stored.All(p => p.SetMethod is null or { IsInitOnly: true } && parameters.Any(q => q.Name == p.Name) && IsStorable(p.Type, [.. path, record], isMessage));
    }

    /// <summary>What the constructor takes to read the record again; a property for it may be inherited.</summary>
    private static IReadOnlyList<IParameterSymbol> ParametersOf(INamedTypeSymbol record)
    {
        var stored = StoredIn(record).Select(p => p.Name).ToList();
        return record.InstanceConstructors
            .Where(c => c.DeclaredAccessibility == Accessibility.Public && c.Parameters.All(p => stored.Contains(p.Name)))
            .OrderByDescending(c => c.Parameters.Length).FirstOrDefault()?.Parameters ?? [];
    }

    private static IEnumerable<IPropertySymbol> StoredIn(INamedTypeSymbol record)
    {
        for (var type = record; type is { SpecialType: not SpecialType.System_Object }; type = type.BaseType)
        {
            foreach (var property in type.GetMembers().OfType<IPropertySymbol>().Where(AggregateModel.IsStored)) yield return property;
        }
    }
}
