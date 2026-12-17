using Majal.Tests.Infrastructure;

namespace Majal.Tests;

/// <summary>
/// Every feature against every way a type can be declared. A valid shape must generate code that compiles and that
/// the declared type actually gets; an unsupported shape must get a Majal diagnostic rather than broken code.
/// </summary>
public sealed class ShapeMatrixTests
{
    /// <param name="Attributes">The attribute list, e.g. <c>[Entity, Aggregate]</c>.</param>
    /// <param name="Body">Members the feature needs from the user.</param>
    /// <param name="Probe">A member access that only compiles if the feature's code landed on the type.</param>
    public sealed record FeatureCase(string Name, string Attributes, string Body, string Probe, bool IsStruct = false)
    {
        public override string ToString() => Name;
    }

    public static readonly FeatureCase[] Features =
    [
        new("Entity", "[Entity]", "", "x.Id"),
        new("Entity<int>", "[Entity<int>]", "", "x.Id"),
        new("Aggregate", "[Entity, Aggregate]", "", "x.Version"),
        new("Auditable", "[Entity, Auditable]", "", "x.CreatedAt"),
        new("SoftDeletable", "[Entity, SoftDeletable]", "", "x.DeletedAt"),
        new("Sortable", "[Entity, Sortable]", "", "x.SortOrder"),
        new("Timeline", "[Entity, Timeline]", "", "x.Timeline"),
        new("Translatable", "[Entity, Translatable]", "", "x.Locale"),
        new("ScopeKey", "[Entity]", "[ScopeKey] public int Tenant { get; private set; }",
            "((global::Majal.IScoped<int>)x).ScopeKey"),
        new("ValueObject", "[ValueObject]",
            "public int Amount { get; init; } private global::System.Collections.Generic.IEnumerable<object?> GetEqualityComponents() { yield return Amount; }",
            "x.CompareTo(x)"),
        new("ValueObject<string>", "[ValueObject<string>]", "", "x.Value", IsStruct: true),
    ];

    /// <summary>
    /// A declaration shape: <c>{0}</c> is the keyword with modifiers, <c>{1}</c> the attributes, <c>{2}</c> the body.
    /// <see cref="Probes"/> are the type names to access the member through.
    /// </summary>
    public sealed record ShapeCase(string Name, string Template, string[] Probes)
    {
        public override string ToString() => Name;
    }

    public static readonly ShapeCase[] Shapes =
    [
        new("public", "namespace N { {1} public {0} T { {2} } }", ["N.T"]),
        new("internal", "namespace N { {1} internal {0} T { {2} } }", ["N.T"]),
        new("no modifier", "namespace N { {1} {0} T { {2} } }", ["N.T"]),
        new("sealed", "namespace N { {1} public sealed {0} T { {2} } }", ["N.T"]),
        new("global namespace", "{1} public {0} T { {2} }", ["T"]),
        new("nested", "namespace N { public static partial class Outer { {1} public {0} T { {2} } } }", ["N.Outer.T"]),
        new("nested in generic", "namespace N { public partial class Outer<TO> { {1} public {0} T { {2} } } }",
            ["N.Outer<int>.T"]),
        new("generic", "namespace N { {1} public {0} T<TArg> where TArg : class { {2} } }", ["N.T<string>"]),
        new("same name in two namespaces",
            "namespace A { {1} public {0} T { {2} } } namespace B { {1} public {0} T { {2} } }", ["A.T", "B.T"]),
        new("namespace that shadows System",
            "namespace N.System { public class Guid; public class String; public class Int32; } namespace N { {1} public {0} T { {2} } }",
            ["N.T"]),
    ];

    public static TheoryData<FeatureCase, ShapeCase> ValidCombinations()
    {
        var data = new TheoryData<FeatureCase, ShapeCase>();
        foreach (var feature in Features)
        foreach (var shape in Shapes)
        {
            // Sealed doesn't apply to structs.
            if (feature.IsStruct && shape.Name == "sealed") continue;
            // Converters are attached with typeof(), which can't name an open generic type (MJ010, tested below).
            if (feature.IsStruct && shape.Name.Contains("generic")) continue;
            data.Add(feature, shape);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ValidCombinations))]
    public void GeneratesCompilingCode_ThatLandsOnTheDeclaredType(FeatureCase feature, ShapeCase shape)
    {
        var keyword = feature.IsStruct ? "partial struct" : "partial class";
        var declaration = shape.Template
            .Replace("{0}", keyword).Replace("{1}", feature.Attributes).Replace("{2}", feature.Body);

        var probes = string.Join("\n", shape.Probes.Select((type, i) =>
            $"internal static class Probe{i} {{ internal static object? Get({type} x) => {feature.Probe}; }}"));

        var result = GeneratorHarness.Run(["using Majal;\n" + declaration, probes]);

        Assert.True(result.GeneratorDiagnostics.IsEmpty && result.CompilationErrors.Count == 0,
            $"{feature} / {shape}:\n{result.Describe()}\n\n{string.Join("\n\n", result.GeneratedTrees)}");
    }

    public static TheoryData<FeatureCase> ClassFeatures() => new(Features.Where(f => !f.IsStruct));

    [Theory]
    [MemberData(nameof(ClassFeatures))]
    public void NonPartialType_IsReported_NotBroken(FeatureCase feature)
    {
        var result = GeneratorHarness.Run($"using Majal; namespace N {{ {feature.Attributes} public class T {{ {feature.Body} }} }}");

        Assert.Empty(result.CompilationErrors);
        Assert.Equal(["MJ008"], result.GeneratorDiagnostics.Select(d => d.Id).Distinct());
    }

    [Theory]
    [MemberData(nameof(ClassFeatures))]
    public void NonPartialContainingType_IsReported_NotBroken(FeatureCase feature)
    {
        var result = GeneratorHarness.Run(
            $"using Majal; namespace N {{ public static class Outer {{ {feature.Attributes} public partial class T {{ {feature.Body} }} }} }}");

        Assert.Empty(result.CompilationErrors);
        Assert.NotEmpty(result.GeneratorDiagnostics);
        Assert.All(result.GeneratorDiagnostics, d =>
        {
            Assert.Equal("MJ008", d.Id);
            Assert.Contains("'Outer'", d.GetMessage());
        });
    }

    [Theory]
    [InlineData("[Entity]", "record")]
    [InlineData("[Entity, Aggregate, Auditable]", "record")]
    [InlineData("[ValueObject]", "record")]
    [InlineData("[ValueObject<string>]", "record struct")]
    public void Record_IsReported_NotBroken(string attributes, string keyword)
    {
        var result = GeneratorHarness.Run($"using Majal; namespace N {{ {attributes} public partial {keyword} T; }}");

        Assert.Empty(result.CompilationErrors);
        Assert.Equal(["MJ009"], result.GeneratorDiagnostics.Select(d => d.Id));
    }

    [Theory]
    [InlineData("namespace N { [ValueObject<string>] public partial struct T<TArg>; }")]
    [InlineData("namespace N { public partial class Outer<TO> { [ValueObject<string>] public partial struct T; } }")]
    public void GenericSingleValueObject_IsReported_NotBroken(string source)
    {
        var result = GeneratorHarness.Run("using Majal;\n" + source);

        Assert.Empty(result.CompilationErrors);
        Assert.Equal(["MJ010"], result.GeneratorDiagnostics.Select(d => d.Id));
    }

    [Theory]
    [InlineData("namespace N { [StateMachine] public enum S { [TransitionsTo(S.B)] A, B } }", "N.S.A.TransitionTo(N.S.B)", "using N;")]
    [InlineData("namespace N { [StateMachine] internal enum S { [TransitionsTo(S.B)] A, B } }", "N.S.A.TransitionTo(N.S.B)", "using N;")]
    [InlineData("[StateMachine] public enum S { [TransitionsTo(S.B)] A, B }", "S.A.TransitionTo(S.B)", "")]
    [InlineData("namespace N { public partial class Outer { [StateMachine] public enum S { [TransitionsTo(S.B)] A, B } } }", "N.Outer.S.A.TransitionTo(N.Outer.S.B)", "using N;")]
    public void StateMachine_GeneratesCompilingTransitions_AcrossEnumShapes(string source, string probe, string usings)
    {
        var result = GeneratorHarness.Run([
            "using Majal;\n" + source,
            $"{usings}\ninternal static class Probe {{ internal static object Call() => {probe}; }}"
        ]);

        Assert.True(result.GeneratorDiagnostics.IsEmpty && result.CompilationErrors.Count == 0, result.Describe());
    }

    public static TheoryData<ShapeCase> AllShapes() => new(Shapes);

    [Theory]
    [MemberData(nameof(AllShapes))]
    public void Encapsulated_GeneratesCompilingCode_ThatLandsOnTheDeclaredType(ShapeCase shape)
    {
        const string body =
            "[Encapsulated] public partial global::System.Collections.Generic.IReadOnlyList<int> Items { get; } " +
            "[Encapsulated] internal partial global::System.Collections.Generic.IReadOnlySet<string> Tags { get; } " +
            "public void Add(int item) { _items.Add(item); _tags.Add(\"x\"); }";
        var declaration = shape.Template.Replace("{0}", "partial class").Replace("{1}", "[Entity]").Replace("{2}", body);
        var probes = string.Join("\n", shape.Probes.Select((type, i) =>
            $"internal static class Probe{i} {{ internal static object? Get({type} x) => x.Items.Count + x.Tags.Count; }}"));

        var result = GeneratorHarness.Run(["using Majal;\n" + declaration, probes]);

        Assert.True(result.GeneratorDiagnostics.IsEmpty && result.CompilationErrors.Count == 0,
            $"Encapsulated / {shape}:\n{result.Describe()}\n\n{string.Join("\n\n", result.GeneratedTrees)}");
    }

    [Theory]
    [InlineData("[Encapsulated] public global::System.Collections.Generic.IReadOnlyList<int> Items { get; } = [];")]
    [InlineData("[Encapsulated] public partial global::System.Collections.Generic.IReadOnlyList<int> Items { get; set; }")]
    [InlineData("[Encapsulated] public partial global::System.Collections.Generic.List<int> Items { get; }")]
    [InlineData("[Encapsulated] public static partial global::System.Collections.Generic.IReadOnlyList<int> Items { get; }")]
    public void Encapsulated_OnAnUnsupportedProperty_IsReported(string member)
    {
        var result = GeneratorHarness.Run($"using Majal; namespace N {{ [Entity] public partial class T {{ {member} }} }}");

        Assert.Contains("MJ020", result.GeneratorDiagnostics.Select(d => d.Id));
        Assert.DoesNotContain(result.GeneratedTrees, t => t.ToString().Contains("partial global::System.Collections.Generic"));
    }

    [Fact]
    public void Encapsulated_InANonPartialContainingType_IsReported()
    {
        var result = GeneratorHarness.Run(
            "using Majal; namespace N { public static class Outer { [Entity] public partial class T { [Encapsulated] public partial global::System.Collections.Generic.IReadOnlyList<int> Items { get; } } } }");

        Assert.Contains(result.GeneratorDiagnostics, d => d.Id == "MJ008" && d.GetMessage().Contains("'Outer'"));
    }
}
