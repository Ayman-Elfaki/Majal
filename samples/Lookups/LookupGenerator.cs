using Majal.Generators.Sdk;
using Microsoft.CodeAnalysis;

namespace Lookups;

/// <summary>What was read from a <c>[Lookup]</c> class. It holds no symbols, so the compiler can compare and keep it.</summary>
internal sealed record LookupModel(TypeShape Shape, string Route, string ItemType, Contribution Contribution);

/// <summary>
/// Turns <c>[Lookup("/cities")] static partial class Cities</c> with a static <c>All</c> into a public <c>GET /cities</c>. A
/// complete example of an attribute that is not Majal's own.
/// </summary>
[Generator]
public sealed class LookupGenerator : IIncrementalGenerator
{
    private const string Attribute = """
        namespace Lookups;

        /// <summary>Answers GET requests to a route with the static property All of the class.</summary>
        [global::Microsoft.CodeAnalysis.Embedded]
        [global::System.AttributeUsage(global::System.AttributeTargets.Class)]
        internal sealed class LookupAttribute(string route) : global::System.Attribute
        {
            public string Route { get; } = route;
        }
        """;

    private static readonly DiagnosticDescriptor NoList = new("LK001", "Lookup has no list", "'{0}' needs a static property 'All' that is a list", "Lookups", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(output =>
        {
            output.AddEmbeddedAttributeDefinition();
            output.AddSource("LookupAttribute.g.cs", Attribute);
        });
        var lookups = context.Read("Lookups.LookupAttribute", Extract);
        context.Emit(lookups, model => $"{model.Shape.HintName}.Lookup", model => new LookupTemplate(model).TransformText());
        context.Contribute("Lookups", lookups.Where(t => t.Model is not null).Select((t, _) => t.Model!.Contribution));
    }

    private static LookupModel? Extract(INamedTypeSymbol symbol, Diagnostics diagnostics, CancellationToken ct)
    {
        var item = symbol.GetMembers("All").OfType<IPropertySymbol>().Where(p => p.IsStatic)
            .Select(p => p.Type.AllInterfaces.Prepend(p.Type).OfType<INamedTypeSymbol>().FirstOrDefault(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IReadOnlyList_T))
            .FirstOrDefault()?.TypeArguments[0];
        if (item is null)
        {
            diagnostics.Add(NoList, symbol, symbol.Name);
            return null;
        }

        var shape = TypeShape.From(symbol);
        var route = (string)symbol.GetAttributes().First(a => a.AttributeClass?.Name == "LookupAttribute").ConstructorArguments[0].Value!;
        return new LookupModel(shape, route, item.ToFullyQualifiedName(), Contribution.Of(symbol, $"visitor.Endpoint<{shape.FullyQualifiedName}.Slice>();"));
    }
}

internal sealed class LookupTemplate(LookupModel model) : SourceTemplate
{
    public override string TransformText()
    {
        var list = $"global::System.Collections.Generic.IReadOnlyList<{model.ItemType}>";
        using (OpenPartialType(model.Shape))
        {
            WriteLine("public sealed record Request;");
            WriteLine("");
            using (Block("public sealed class Slice : global::Majal.EndpointSlice<Request>"))
            {
                WriteLines($$"""
                    public override string Name => {{Names.Literal(model.Shape.Name)}};

                    public override string Method => "GET";

                    public override string Route => {{Names.Literal(model.Route)}};

                    public override bool IsPublic => true;

                    public override global::System.Type ResponseType => typeof({{list}});

                    protected override Request Read(global::Majal.FieldReader input) => new();

                    protected override global::System.Threading.Tasks.Task<global::Majal.SliceResult> HandleAsync(Request input, global::Majal.SliceContext context, global::System.Threading.CancellationToken cancellationToken) =>
                        global::System.Threading.Tasks.Task.FromResult<global::Majal.SliceResult>(new global::Majal.Completed(({{list}})All));
                    """);
            }
        }

        return ToString();
    }
}
