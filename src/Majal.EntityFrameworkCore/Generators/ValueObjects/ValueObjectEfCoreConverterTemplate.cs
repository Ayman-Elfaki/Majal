using Majal.Common.Abstractions;
using static Majal.EntityFrameworkCore.Common.EfCoreConstants;

namespace Majal.Generators.ValueObjects;

public sealed class ValueObjectEfCoreConverterTemplate : BaseTemplate
{
    public const string EfCoreValueConverterTypeName = "EfCoreValueConverter";

    public ValueObjectEfCoreData Data { get; init; }

    public override string TransformText()
    {
        Clear();
        var self = Data.Shape.NameWithTypeParameters;
        using (OpenPartialType(Data.Shape))
        {
            WriteLines($$"""
                /// <summary>Provides an EF Core <c>ValueConverter</c> for persisting this value object as its primitive type.</summary>
                public sealed class {{EfCoreValueConverterTypeName}}() :
                    {{EfCoreValueConversion}}.ValueConverter<{{self}}, {{Data.GenericType}}>(v => v.Value, v => Create(v))
                {
                }
                """);
        }

        return ToString();
    }
}
