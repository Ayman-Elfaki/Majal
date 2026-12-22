using Majal.Common.Abstractions;
using Microsoft.CodeAnalysis;

namespace Majal.Generators;

/// <summary>Generates the runner of every <c>[Feature]</c>: it reads the request, loads aggregates and saves the decision.</summary>
[Generator]
public sealed class FeatureGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.Emit(context.Read("Majal.FeatureAttribute", FeatureModel.Extract), m => $"{m.Shape.HintName}.Slice", m => new FeatureTemplate(m).TransformText());
}

internal sealed class FeatureTemplate(FeatureModel model) : BaseTemplate
{
    private readonly string _feature = model.Shape.FullyQualifiedName;

    public override string TransformText()
    {
        WriteFileHeader();
        // The handler's service types are written as in the source, so they need its usings.
        foreach (var directive in model.Usings) WriteLine(directive);
        if (model.Usings.Count > 0) WriteLine("");
        if (model.Shape.Namespace is { } ns) WriteLine($"namespace {ns};");
        WriteLine("");
        using (Block($"partial class {model.Shape.Name}"))
        {
            var kind = model.Endpoint is null ? $"SubscriberSlice<{model.InputType}>" : $"EndpointSlice<{model.InputType}>";
            WriteLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
            using (Block($"public sealed class Slice : global::Majal.{kind}"))
            {
                WriteLine($"public override string Name => {Names.Literal(model.Shape.Name)};");
                WriteLine("");
                if (model.Endpoint is { } endpoint) WriteEndpoint(endpoint);
                WriteHandle();
            }
        }

        return ToString();
    }

    private void WriteEndpoint(EndpointModel endpoint)
    {
        WriteLine($"public override string Method => {Names.Literal(endpoint.Method)};");
        WriteLine("");
        WriteLine($"public override string Route => {Names.Literal(endpoint.Route)};");
        WriteLine("");
        if (endpoint.IsPublic)
        {
            WriteLine("protected override bool IsPublic => true;");
            WriteLine("");
        }
        else
        {
            WriteLine($"protected override bool Allows(global::Majal.SliceContext context) => {(endpoint.Policies.Count == 0 ? "false" : string.Join(" && ", endpoint.Policies.Select(p => $"context.Allows<{p}>()")))};");
            WriteLine("");
        }

        if (model.Validator is { } validator)
        {
            WriteLine($"protected override global::System.Collections.Generic.IEnumerable<global::Majal.Invalid> Validate({model.InputType} request) => {_feature}.{validator}(request);");
            WriteLine("");
        }

        WriteReader($"protected override {model.InputType}? Read(global::Majal.FieldReader input)", model.InputType, endpoint.Fields);
        foreach (var composite in endpoint.Fields.SelectMany(f => f.Type.Flatten()).Where(t => t.Kind == ValueKind.Composite)
                     .Select(t => t with { IsNullable = false }).Distinct())
        {
            WriteReader($"private static {composite.Name}? {ReaderOf(composite)}(global::Majal.FieldReader input)", composite.Name, composite.Members);
        }
    }

    private void WriteReader(string signature, string type, EquatableList<MemberFacts> fields)
    {
        using (Block(signature))
        {
            foreach (var field in fields) WriteLine($"var f{field.Name} = {Read(field)};");
            var required = fields.Where(f => f.IsRequired).Select(f => $"f{f.Name}.HasValue").ToList();
            var arguments = fields.Select(f => f.IsRequired ? $"f{f.Name}.Value" : $"f{f.Name}.HasValue ? f{f.Name}.Value : {f.Default ?? "null"}");
            WriteLine($"return {(required.Count == 0 ? "" : string.Join(" && ", required) + " ? ")}new {type}({string.Join(", ", arguments)}){(required.Count == 0 ? "" : " : null")};");
        }

        WriteLine("");
    }

    private static string Read(MemberFacts field)
    {
        var arguments = $"{Names.Literal(Names.Camel(field.Name))}, required: {(field.IsRequired ? "true" : "false")}";
        var type = field.Type;
        return type.Kind switch
        {
            ValueKind.ValueObject => $"input.ValueObject<{type.Name}, {type.Primitive}>({arguments})",
            ValueKind.Composite => $"input.Object<{type.Name}>({arguments}, {ReaderOf(type)})",
            ValueKind.ValueList or ValueKind.NonEmptyList => $"input.{(type.Kind == ValueKind.ValueList ? "List" : "NonEmptyList")}<{type.Element!.Name}>({arguments}, static (reader, json, path) => {Item(type.Element)})",
            _ => $"input.Scalar<{type.Name}>({arguments})",
        };
    }

    private static string Item(TypeFacts type) => type.Kind switch
    {
        ValueKind.ValueObject => $"reader.ToValueObject<{type.Name}, {type.Primitive}>(json, path)",
        ValueKind.Composite => $"reader.ToObject<{type.Name}>(json, path, {ReaderOf(type)})",
        _ => $"reader.Convert<{type.Name}>(json, path)",
    };

    private static string ReaderOf(TypeFacts composite) => "Read_" + composite.Name.Replace("global::", "").Replace('.', '_');

    private void WriteHandle()
    {
        var isAsync = model.Result.IsAsync || model.Arguments.Any(a => a.Kind == ArgumentKind.Load);
        using (Block($"protected override {(isAsync ? "async " : "")}global::System.Threading.Tasks.Task<global::Majal.SliceResult> HandleAsync({model.InputType} input, global::Majal.SliceContext context, global::System.Threading.CancellationToken cancellationToken)"))
        {
            foreach (var argument in model.Arguments.Where(a => a.Kind == ArgumentKind.Load))
            {
                var load = argument.Load!;
                var version = load.VersionMember is null ? "null" : $"input.{Names.Member(load.VersionMember)}";
                var state = load.State is null ? "null" : Names.Literal(load.State);
                WriteLines($$"""
                    var load_{{argument.Name}} = await context.LoadAsync<{{load.Aggregate}}, {{load.IdType}}, {{argument.Type}}>(input.{{Names.Member(load.IdMember)}}, {{version}}, {{Names.Literal(load.Name)}}, {{state}}, cancellationToken);
                    if (!load_{{argument.Name}}.IsAccepted(out var loaded_{{argument.Name}}, out var refusal_{{argument.Name}})) return refusal_{{argument.Name}};
                    """);
            }

            var arguments = string.Join(", ", model.Arguments.Select(a => a.Kind switch
            {
                ArgumentKind.Input => "input",
                ArgumentKind.Load => $"loaded_{a.Name}",
                ArgumentKind.Cancellation => "cancellationToken",
                _ => $"context.Service<{a.Type}>()",
            }));
            var call = $"{(model.Result.IsAsync ? "await " : "")}{_feature}.{model.Handler}({arguments})";
            string Return(string value) => isAsync ? $"return {value};" : $"return global::System.Threading.Tasks.Task.FromResult<global::Majal.SliceResult>({value});";
            switch (model.Result.Kind)
            {
                case ResultKind.Nothing:
                    WriteLine($"{call};");
                    WriteLine(Return("new global::Majal.Completed(null)"));
                    break;
                case ResultKind.Value:
                    WriteLine($"object? result = {call};");
                    WriteLine(Return("result is null ? new global::Majal.Refused(\"not_found\", \"There is no such thing.\", global::Majal.RefusalKind.NotFound) : new global::Majal.Completed(result)"));
                    break;
                default:
                    WriteLine($"var decision = context.Save<{model.Result.Aggregate}, {model.Result.IdType}, {model.Result.State}>({call});");
                    WriteLine($"if (!decision.IsAccepted(out var {(model.Responder is null && !model.Creates ? "_" : "saved")}, out var refusal)) {Return("refusal")}");
                    var body = model.Responder is { } responder ? $"{_feature}.{responder}(saved)" : model.Creates ? "new global::Majal.CreatedId(saved.Id)" : "null";
                    WriteLine(Return($"new global::Majal.Completed({body}{(model.Creates ? ", Created: true" : "")})"));
                    break;
            }
        }
    }
}
