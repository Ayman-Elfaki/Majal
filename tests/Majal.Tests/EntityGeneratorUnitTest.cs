using Majal.Generators.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Majal.Tests;

public class EntityGeneratorUnitTest
{
    private const string EntitiesNamespace = DomainEntityGenerator.AttributeNamespace;

    [Fact]
    public void GeneratesBasicEntity()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity<int>]
             partial class BasicEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var diagnostics = runResult.Diagnostics;
        
        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("BasicEntity.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        string[] markers =
        [
            $"global::{EntitiesNamespace}.IEntity<int>"
        ];

        var classDefinition = $"partial class BasicEntity : {string.Join(", ", markers)}";

        Assert.True(generated != null, $"Generation failed. Diagnostics: {string.Join("\n", diagnostics)}");
        Assert.Contains(classDefinition, generated);
        Assert.Contains("public int Id { get; protected init; } = default!;", generated);
    }

    
    [Fact]
    public void GeneratesEntityWithCustomIdType()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity<string>]
             partial class StringIdEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        string[] markers =
        [
            $"global::{EntitiesNamespace}.IEntity<string>",
        ];

        var classDefinition = $"partial class StringIdEntity : {string.Join(", ", markers)}";

        Assert.NotNull(generated);
        Assert.Contains(classDefinition, generated);
        Assert.Contains("public string Id { get; protected init; } = default!;", generated);
    }

    [Fact]
    public void GeneratesEntityWithNamespace()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              namespace MyApp.Domain
              {
                  [Entity<int>]
                  partial class DomainEntity;
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("namespace MyApp.Domain;", generated);
    }

    [Fact]
    public void GeneratesEntityWithGuidId()
    {
        const string source =
            $"""
             using {EntitiesNamespace};
             using System;

             [Entity<Guid>]
             partial class GuidEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains($"global::{EntitiesNamespace}.IEntity<global::System.Guid>", generated);
        Assert.Contains("public global::System.Guid Id { get; protected init; } = global::System.Guid.CreateVersion7();", generated);
    }

    [Fact]
    public void GeneratesEntityWithEqualsOverride()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity<int>]
             partial class EqualsEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("public bool Equals(EqualsEntity? other)", generated);
        Assert.Contains("public override bool Equals(object? obj) => obj is EqualsEntity other && Equals(other);", generated);
        Assert.Contains("if (ReferenceEquals(this, other)) return true;", generated);
        Assert.Contains("return global::System.Collections.Generic.EqualityComparer<int>.Default.Equals(Id, other.Id);", generated);
    }

    [Fact]
    public void GeneratesEntityWithEqualityOperators()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity<int>]
             partial class OperatorEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("public static bool operator ==(OperatorEntity? a, OperatorEntity? b)", generated);
        Assert.Contains("public static bool operator !=(OperatorEntity? a, OperatorEntity? b)", generated);
    }

    [Fact]
    public void GeneratesEntityWithGetHashCode()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity<int>]
             partial class HashEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("public override int GetHashCode()", generated);
    }

    [Fact]
    public void GeneratesEntityWithCompareTo()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity<int>]
             partial class CompareEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("public int CompareTo(CompareEntity? other)", generated);
        Assert.Contains("public int CompareTo(object? other)", generated);
    }

    [Fact]
    public void GeneratesEntityWithProtectedConstructor()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity<int>]
             partial class NoCtorEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("protected NoCtorEntity()", generated);
    }

    [Fact]
    public void GeneratesEntityWithoutProtectedConstructorWhenUserDefinesOne()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [Entity<int>]
              partial class CtorEntity
              {
                  public CtorEntity(string name) { }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.DoesNotContain("protected CtorEntity()", generated);
    }

    [Fact]
    public void GeneratesAutoGeneratedHeader()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity<int>]
             partial class HeaderEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("// <auto-generated />", generated);
    }

    [Fact]
    public void GeneratesNullableEnable()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity<int>]
             partial class NullableEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("#nullable enable", generated);
    }

    [Fact]
    public void GeneratesEntityWithExistingIdProperty()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [Entity<int>]
              partial class ExistingIdEntity
              {
                  public int Id { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        // Should not generate a duplicate Id property
        Assert.DoesNotContain("public int Id { get; protected init; }", generated);
    }

    [Fact]
    public void GeneratesEntityWithDefaultIdFromOptions()
    {
        const string source =
            $"""
             using {EntitiesNamespace};
             using System;

             [assembly: EntityOptions(DefaultIdType = typeof(Guid))]

             [Entity]
             partial class OptionsEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains($"global::{EntitiesNamespace}.IEntity<global::System.Guid>", generated);
        Assert.Contains("public global::System.Guid Id { get; protected init; } = global::System.Guid.CreateVersion7();", generated);
    }

    [Fact]
    public void GeneratesEntityWithGenericIdOverridesOptions()
    {
        const string source =
            $"""
             using {EntitiesNamespace};
             using System;

             [assembly: EntityOptions(DefaultIdType = typeof(Guid))]

             [Entity<string>]
             partial class OverrideEntity;
             """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        // Generic attribute should win over options
        Assert.Contains($"global::{EntitiesNamespace}.IEntity<string>", generated);
        Assert.Contains("public string Id { get; protected init; } = default!;", generated);
    }

    [Fact]
    public void GeneratesGenericEntity()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [Entity<int>]
              partial class GenericEntity<T>;
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("GenericEntity_1.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("partial class GenericEntity<T>", generated);
        Assert.Contains("protected", generated);
        Assert.Contains("public bool Equals(GenericEntity<T>? other)", generated);
        Assert.Contains("public override bool Equals(object? obj) => obj is GenericEntity<T> other && Equals(other);", generated);
    }

    [Fact]
    public void GeneratesForeignKeyForNavigationProperty()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};
              using System;

              [Entity<Guid>]
              partial class Author;

              [Entity<int>]
              partial class Book
              {
                  public Author Author { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Book.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("public global::System.Guid AuthorId { get; set; }", generated);
    }

    [Fact]
    public void GeneratesNullableForeignKeyForNullableNavigationProperty()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};
              using System;

              [Entity<Guid>]
              partial class Author;

              [Entity<int>]
              partial class Book
              {
                  public Author? Author { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Book.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("public global::System.Guid? AuthorId { get; set; }", generated);
    }

    [Fact]
    public void GeneratesForeignKeyWithTargetDefaultIdType()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [Entity]
              partial class Category;

              [Entity]
              partial class Product
              {
                  public Category Category { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Product.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("public global::System.Guid CategoryId { get; set; }", generated);
    }

    [Fact]
    public void GeneratesForeignKeyWithAssemblyDefaultIdType()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};
              using System;

              [assembly: EntityOptions(DefaultIdType = typeof(Guid))]

              [Entity]
              partial class Category;

              [Entity]
              partial class Product
              {
                  public Category Category { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Product.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("public global::System.Guid CategoryId { get; set; }", generated);
    }

    [Fact]
    public void SkipsForeignKeyWhenPropertyAlreadyExists()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [Entity]
              partial class Author;

              [Entity]
              partial class Book
              {
                  public int AuthorId { get; set; }
                  public Author Author { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Book.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        // It should NOT contain a duplicate AuthorId definition
        Assert.DoesNotContain("public global::System.Guid AuthorId { get; set; }", generated);
    }

    [Fact]
    public void SkipsForeignKeyForCollectionNavigation()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};
              using System.Collections.Generic;

              [Entity]
              partial class OrderLine;

              [Entity]
              partial class Order
              {
                  public List<OrderLine> Lines { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Order.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.DoesNotContain("LinesId", generated);
    }

    [Fact]
    public void DisablesForeignKeyGenerationAtEntityLevel()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [Entity]
              partial class Author;

              [Entity(GenerateForeignKeys = false)]
              partial class Book
              {
                  public Author Author { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Book.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.DoesNotContain("AuthorId", generated);
    }

    [Fact]
    public void DisablesForeignKeyGenerationAtAssemblyLevel()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [assembly: EntityOptions(GenerateForeignKeys = false)]

              [Entity]
              partial class Author;

              [Entity]
              partial class Book
              {
                  public Author Author { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Book.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.DoesNotContain("AuthorId", generated);
    }

    [Fact]
    public void EntityLevelOverridesAssemblyLevelDisabled()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [assembly: EntityOptions(GenerateForeignKeys = false)]

              [Entity]
              partial class Author;

              [Entity(GenerateForeignKeys = true)]
              partial class Book
              {
                  public Author Author { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Book.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.Contains("public global::System.Guid AuthorId { get; set; }", generated);
    }

    [Fact]
    public void SkipsForeignKeyForNonEntityProperties()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};
              using System;

              public class RegularClass
              {
                  public string Value { get; set; }
              }

              [Entity]
              partial class Book
              {
                  public string Title { get; set; }
                  public DateTime PublishedAt { get; set; }
                  public RegularClass NonEntity { get; set; }
              }
              """;

        var compilation = CreateCompilation(source);
        var generator = new DomainEntityGenerator();

        var driver = CSharpGeneratorDriver.Create(generator);
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        var runResult = result.GetRunResult();
        var generated = runResult.GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains("Book.Majal.g.cs", StringComparison.OrdinalIgnoreCase))
            ?.ToString();

        Assert.NotNull(generated);
        Assert.DoesNotContain("TitleId", generated);
        Assert.DoesNotContain("PublishedAtId", generated);
        Assert.DoesNotContain("NonEntityId", generated);
    }

    [Fact]
    public void GeneratesForeignKeyForNavigationToDerivedType()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};
              using System;

              [Entity<Guid>]
              partial class Product;

              partial class Book : Product;

              [Entity]
              partial class OrderLine
              {
                  public Book Book { get; set; }
                  public Book? OptionalBook { get; set; }
              }
              """;

        var generated = GetGenerated(source, "OrderLine.Majal.g.cs");

        Assert.NotNull(generated);
        Assert.Contains("public global::System.Guid BookId { get; set; }", generated);
        Assert.Contains("public global::System.Guid? OptionalBookId { get; set; }", generated);
    }

    [Fact]
    public void GeneratesForeignKeyForNavigationToDerivedTypeWithDefaultIdType()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};
              using System;

              [assembly: EntityOptions(DefaultIdType = typeof(long))]

              [Entity]
              partial class Product;

              partial class Book : Product;

              [Entity]
              partial class OrderLine
              {
                  public Book Book { get; set; }
              }
              """;

        var generated = GetGenerated(source, "OrderLine.Majal.g.cs");

        Assert.NotNull(generated);
        Assert.Contains("public long BookId { get; set; }", generated);
    }

    [Fact]
    public void GeneratesForeignKeysOnDerivedClass()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};
              using System;

              [Entity<Guid>]
              partial class Author;

              [Entity<int>]
              partial class Product;

              partial class Book : Product
              {
                  public Author Author { get; set; }
              }
              """;

        var generated = GetGenerated(source, "Book.Majal.g.cs");

        Assert.NotNull(generated);
        Assert.Contains("partial class Book", generated);
        Assert.Contains("public global::System.Guid AuthorId { get; set; }", generated);
        Assert.DoesNotContain("IEntity", generated);
        Assert.DoesNotContain("Equals", generated);
    }

    [Fact]
    public void DerivedClassDoesNotDuplicateInheritedForeignKey()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [Entity<int>]
              partial class Author;

              [Entity<int>]
              partial class Product
              {
                  public int AuthorId { get; set; }
              }

              partial class Book : Product
              {
                  public Author Author { get; set; }
              }
              """;

        var generated = GetGenerated(source, "Book.Majal.g.cs");

        Assert.Null(generated);
    }

    [Fact]
    public void DerivedClassRespectsGenerateForeignKeysFalse()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [Entity<int>]
              partial class Author;

              [Entity<int>(GenerateForeignKeys = false)]
              partial class Product;

              partial class Book : Product
              {
                  public Author Author { get; set; }
              }
              """;

        Assert.Null(GetGenerated(source, "Book.Majal.g.cs"));
    }

    [Fact]
    public void SkipsNonPartialDerivedClass()
    {
        const string source =
            $$"""
              using {{EntitiesNamespace}};

              [Entity<int>]
              partial class Author;

              [Entity<int>]
              partial class Product;

              public class Book : Product
              {
                  public Author Author { get; set; }
              }
              """;

        Assert.Null(GetGenerated(source, "Book.Majal.g.cs"));
    }

    private static string? GetGenerated(string source, string fileName)
    {
        var compilation = CreateCompilation(source);
        var driver = CSharpGeneratorDriver.Create(new DomainEntityGenerator());
        var result = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);

        return result.GetRunResult().GeneratedTrees
            .FirstOrDefault(t => t.FilePath.Contains(fileName, StringComparison.OrdinalIgnoreCase))
            ?.ToString();
    }

    [Fact]
    public void DefaultId_IsATimeOrderedGuidAssignedInCode()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity]
             partial class DefaultIdEntity;
             """;

        var driver = CSharpGeneratorDriver.Create(new DomainEntityGenerator());
        var generated = driver.RunGenerators(CreateCompilation(source), TestContext.Current.CancellationToken)
            .GetRunResult().GeneratedTrees.Single().ToString();

        Assert.Contains("public global::System.Guid Id { get; protected init; } = global::System.Guid.CreateVersion7();", generated);
        Assert.Contains("if (other.GetType() != GetType()) return false;", generated);
    }

    [Fact]
    public void SealedEntity_UsesPrivateAccessors()
    {
        const string source =
            $"""
             using {EntitiesNamespace};

             [Entity]
             public sealed partial class SealedEntity;
             """;

        var driver = CSharpGeneratorDriver.Create(new DomainEntityGenerator());
        var generated = driver.RunGenerators(CreateCompilation(source), TestContext.Current.CancellationToken)
            .GetRunResult().GeneratedTrees.Single().ToString();

        Assert.Contains("private SealedEntity()", generated);
        Assert.Contains("{ get; private init; }", generated);
        Assert.DoesNotContain("protected", generated);
    }

    [Fact]
    public void ScopeKey_ImplementsIScopedThroughTheMarkedProperty()
    {
        const string source =
            $$"""
             using System;
             using {{EntitiesNamespace}};

             [Entity]
             partial class Ticket
             {
                 [ScopeKey]
                 public Guid? BranchId { get; private init; }
             }
             """;

        var driver = CSharpGeneratorDriver.Create(new DomainEntityGenerator(), new Majal.Generators.Scopes.ScopeKeyGenerator());
        driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(source), out var output, out _,
            TestContext.Current.CancellationToken);

        var generated = output.SyntaxTrees.Single(t => t.FilePath.EndsWith("ScopeKey.g.cs", StringComparison.Ordinal)).ToString();
        Assert.Contains("partial class Ticket : global::Majal.IScoped<global::System.Guid?>", generated);
        Assert.Contains("global::Majal.IScoped<global::System.Guid?>.ScopeKey => BranchId;", generated);
        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS5001"));
    }

    private static CSharpCompilation CreateCompilation(string source)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source);

        PortableExecutableReference[] references =
        [
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(List<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(DomainEntityGenerator).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(EntityAttribute<>).Assembly.Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("netstandard").Location),
            MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location),
        ];

        return CSharpCompilation.Create("Test", [syntaxTree], references);
    }
}