using Majal.Generators.Sdk;
using Microsoft.CodeAnalysis;

namespace Majal.Generators;

/// <summary>Generates the runner of every feature: it reads the request, loads aggregates and saves the decision.</summary>
[Generator]
public sealed class FeatureGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        context.Emit(context.Read(Targets.FeatureAttributes, FeatureModel.Extract), m => $"{m.Shape.HintName}.Slice", m => new FeatureTemplate(m).TransformText());
}

internal sealed class FeatureTemplate(FeatureModel model) : SourceTemplate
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
            if (model.Job is { } input)
            {
                WriteLine($"partial record {input.Name} : global::Majal.IJob;");
                WriteLine("");
            }

            var kind = $"{(model.Trigger switch { TriggerKind.On => "Subscriber", TriggerKind.Reacts => "Reaction", TriggerKind.Job => "Job", _ => "Endpoint" })}Slice<{model.InputType}>";
            WriteLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
            using (Block($"public sealed class Slice : global::Majal.{kind}"))
            {
                WriteLine($"public override string Name => {Names.Literal(model.Shape.Name)};");
                WriteLine("");
                if (model.Endpoint is { } endpoint) WriteEndpoint(endpoint);
                if (model.Job is { Cron: { } cron } job)
                {
                    WriteLine($"public override global::Majal.JobSchedule? Schedule => new({Names.Literal(cron)}, {(job.TimeZone is { } zone ? Names.Literal(zone) : "null")}, new {model.InputType}());");
                    WriteLine("");
                }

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
        WriteFacts(endpoint);
        if (endpoint.IsPublic)
        {
            WriteLine("public override bool IsPublic => true;");
            WriteLine("");
        }
        else
        {
            WriteLine($"protected override bool Allows(global::Majal.SliceContext context) => {Allows(endpoint)};");
            WriteLine("");
        }

        if (model.Validator is { } validator)
        {
            WriteLine($"protected override global::System.Collections.Generic.IEnumerable<global::Majal.Invalid> Validate({model.InputType} request) => {_feature}.{validator}(request);");
            WriteLine("");
        }

        WriteReader($"protected override {model.InputType}? Read(global::Majal.FieldReader input)", model.InputType, endpoint.Fields, endpoint.IsPaged ? 3 : 0);
        foreach (var composite in endpoint.Fields.SelectMany(f => f.Type.Flatten()).Where(t => t.Kind == ValueKind.Composite)
                     .Select(t => t with { IsNullable = false }).Distinct())
        {
            WriteReader($"private static {composite.Name}? {ReaderOf(composite)}(global::Majal.FieldReader input)", composite.Name, composite.Members);
        }
    }

    /// <summary>What documentation needs to know about the endpoint.</summary>
    private void WriteFacts(EndpointModel endpoint)
    {
        if (endpoint.Fields.Count > 0)
        {
            var fields = endpoint.Fields.Select(f => $"new({Names.Literal(Names.Camel(f.Name))}, typeof({f.Type.Name}), {(f.IsRequired ? "true" : "false")})");
            WriteLine($"public override global::System.Collections.Generic.IReadOnlyList<global::Majal.SliceField> Fields {{ get; }} = [{string.Join(", ", fields)}];");
            WriteLine("");
        }

        var response = model.Result.Kind == ResultKind.Decision ? model.ResponderType : model.Result.ValueType;
        if (response is not null)
        {
            WriteLine($"public override global::System.Type? ResponseType => typeof({response});");
            WriteLine("");
        }

        if (model.MayCreate && (model.Responder is null ? $"global::Majal.CreatedId<{model.Result.IdType}>" : model.ResponderType) is { } created)
        {
            WriteLine($"public override global::System.Type? CreatedType => typeof({created});");
            WriteLine("");
        }

        if (model.OnlyCreates)
        {
            WriteLine("public override bool OnlyCreates => true;");
            WriteLine("");
        }

        var loads = model.Arguments.Select(a => a.Load).OfType<LoadModel>().ToList();
        if (loads.Any(l => l.CanMiss))
        {
            WriteLine("public override bool CanMiss => true;");
            WriteLine("");
        }

        if (loads.Any(l => l.CanConflict))
        {
            WriteLine("public override bool CanConflict => true;");
            WriteLine("");
        }
    }

    /// <summary>
    /// Policies about an aggregate are asked when it is loaded. One that nothing is loaded for allows nobody, and an optional
    /// load is not enough: leaving out the id would get around the policy.
    /// </summary>
    private string Allows(EndpointModel endpoint)
    {
        var loaded = model.Arguments.Where(a => a.Load is { IsCertain: true }).Select(a => a.Load!.Aggregate).ToList();
        if (endpoint.Policies.Count + endpoint.ResourcePolicies.Count == 0 || endpoint.ResourcePolicies.Any(p => !loaded.Contains(p.Resource))) return "false";
        return endpoint.Policies.Count == 0 ? "true" : string.Join(" && ", endpoint.Policies.Select(p => $"context.Allows<{p}>()"));
    }

    /// <param name="inherited">How many of the fields, the last ones, are properties of a base that has defaults for them.</param>
    private void WriteReader(string signature, string type, EquatableList<MemberFacts> fields, int inherited = 0)
    {
        using (Block(signature))
        {
            foreach (var field in fields) WriteLine($"var f{field.Name} = {Read(field)};");
            var own = fields.Take(fields.Count - inherited).ToList();
            var required = own.Where(f => f.IsRequired).Select(f => $"f{f.Name}.HasValue").ToList();
            var arguments = own.Select(f => f.IsRequired ? $"f{f.Name}.Value" : $"f{f.Name}.HasValue ? f{f.Name}.Value : {f.Default ?? "null"}");
            var made = $"new {type}({string.Join(", ", arguments)})";
            if (inherited == 0) WriteLine($"return {(required.Count == 0 ? "" : string.Join(" && ", required) + " ? ")}{made}{(required.Count == 0 ? "" : " : null")};");
            else
            {
                if (required.Count > 0) WriteLine($"if (!({string.Join(" && ", required)})) return null;");
                WriteLine($"var request = {made};");
                WriteLine($"return request with {{ {string.Join(", ", fields.Skip(own.Count).Select(f => $"{f.Name} = f{f.Name}.HasValue ? f{f.Name}.Value : request.{f.Name}"))} }};");
            }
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
            ValueKind.ValueList or ValueKind.NonEmptyList or ValueKind.EntityList => $"input.{(type.Kind == ValueKind.ValueList ? "List" : type.Kind.ToString())}<{type.Element!.Name}>({arguments}, static (reader, json, path) => {Item(type.Element)})",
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
                var type = argument.Type.TrimEnd('?');
                var rules = model.Endpoint?.ResourcePolicies.Where(p => p.Resource == load.Aggregate).Select(p => $"context.Allows<{p.Name}, {load.Aggregate}>(aggregate)").ToList() ?? [];
                var allows = rules.Count == 0 ? "null" : $"aggregate => {string.Join(" && ", rules)}";
                if (load.Specification is { } specification)
                {
                    var types = $"<{load.Aggregate}, {load.IdType}, {specification.RowType}, {type}>";
                    var isHidden = specification.IsHidden ? "true" : "false";
                    if (specification.Limit is { } limit)
                    {
                        var (method, name) = specification.IsBatch ? ("LoadBatchAsync", "") : ("LoadAllAsync", $"{Names.Literal(load.Name)}, ");
                        WriteLines($$"""
                            var (loaded_{{argument.Name}}, refusal_{{argument.Name}}) = await context.{{method}}{{types}}({{specification.Value}}, {{limit}}, {{name}}{{state}}, {{isHidden}}, {{allows}}, cancellationToken);
                            if (refusal_{{argument.Name}} is not null) return refusal_{{argument.Name}};
                            """);
                        continue;
                    }

                    var values = $"({specification.Value}, {version}, {Names.Literal(load.Name)}, {state}, {isHidden}, {allows}, cancellationToken)";
                    // Not a pattern for the optional one: on a union it would look at what is inside.
                    WriteLines(load.IsOptional
                        ? $$"""
                            var load_{{argument.Name}} = await context.LoadIfAnyAsync{{types}}{{values}};
                            {{type}}? loaded_{{argument.Name}} = null;
                            if (load_{{argument.Name}}.HasValue && !load_{{argument.Name}}.Value.IsAccepted(out loaded_{{argument.Name}}, out var refusal_{{argument.Name}})) return refusal_{{argument.Name}};
                            """
                        : $$"""
                            var load_{{argument.Name}} = await context.LoadAsync{{types}}{{values}};
                            if (!load_{{argument.Name}}.IsAccepted(out var loaded_{{argument.Name}}, out var refusal_{{argument.Name}})) return refusal_{{argument.Name}};
                            """);
                    continue;
                }

                if (!load.IsOptional)
                {
                    WriteLines($$"""
                        var load_{{argument.Name}} = await context.LoadAsync<{{load.Aggregate}}, {{load.IdType}}, {{type}}>(input.{{Names.Member(load.IdMember!)}}, {{version}}, {{Names.Literal(load.Name)}}, {{state}}, {{allows}}, cancellationToken);
                        if (!load_{{argument.Name}}.IsAccepted(out var loaded_{{argument.Name}}, out var refusal_{{argument.Name}})) return refusal_{{argument.Name}};
                        """);
                    continue;
                }

                WriteLine($"{type}? loaded_{argument.Name} = null;");
                using (Block($"if (input.{Names.Member(load.IdMember!)} is {{ }} id_{argument.Name})"))
                {
                    WriteLines($$"""
                        var load_{{argument.Name}} = await context.LoadAsync<{{load.Aggregate}}, {{load.IdType}}, {{type}}>(id_{{argument.Name}}, {{version}}, {{Names.Literal(load.Name)}}, {{state}}, {{allows}}, cancellationToken);
                        if (!load_{{argument.Name}}.IsAccepted(out loaded_{{argument.Name}}, out var refusal_{{argument.Name}})) return refusal_{{argument.Name}};
                        """);
                }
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
                case ResultKind.Refusal:
                    WriteLine($"global::Majal.Refused? result = {call};");
                    WriteLine(Return("result is { } refused ? refused : new global::Majal.Completed(null)"));
                    break;
                case ResultKind.Answer:
                    WriteLine(Return($"global::Majal.SliceContext.Answered({call})"));
                    break;
                default:
                    if (model.Result.IsOptional)
                    {
                        // Not a pattern: on a union it would look at what is inside.
                        WriteLine($"var decided = {call};");
                        WriteLine($"if (!decided.HasValue) {Return("new global::Majal.Completed(null)")}");
                        call = "decided.Value";
                    }

                    WriteLine($"var decision = context.Save<{model.Result.Aggregate}, {model.Result.IdType}, {model.Result.State}>({call});");
                    WriteLine($"if (!decision.IsAccepted(out var saved, out var refusal)) {Return("refusal")}");
                    var body = model.Responder is { } responder ? $", {_feature}.{responder}(saved)" : "";
                    WriteLine(Return($"global::Majal.SliceContext.Saved<{model.Result.Aggregate}, {model.Result.IdType}>(saved{body})"));
                    break;
            }
        }
    }
}
