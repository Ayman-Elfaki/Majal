using EShop.Common.Validators;
using EShop.Modules.Categories.Entities;
using EShop.Modules.Categories.ValueObjects;
using EShop.Persistence;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Wolverine.Http;

namespace EShop.Modules.Categories.Endpoints;

/// <summary>Create a new product category.</summary>
public static class CreateCategoryCommand
{
    public sealed record CategoryTranslationDto(string Description, string Locale) : ITranslatable<string>;

    public sealed record CategoryDto(string Name, IReadOnlyList<CategoryTranslationDto> Translations)
    {
        public Category ToEntity() => Category.Create(
            CategoryName.Create(Name),
            Translations.Select(t => CategoryTranslation.Create(t.Description, t.Locale)));
    }

    public class Validator : AbstractValidator<CategoryDto>
    {
        public Validator()
        {
            RuleFor(c => c.Name).NotEmpty().MaximumLength(CategoryName.MaxLength);

            RuleFor(c => c.Translations).SetValidator(new TranslatableValidator());

            RuleForEach(c => c.Translations).ChildRules(t =>
            {
                t.RuleFor(x => x.Description).NotEmpty();
                t.RuleFor(x => x.Locale).NotEmpty();
            });
        }
    }

    [Tags("Categories")]
    [WolverinePost("/categories")]
    public static async Task<IResult> Create(CategoryDto dtos, [FromServices] EShopDbContext db,
        CancellationToken ct)
    {
        var category = dtos.ToEntity();
        await db.Categories.EnsureUniqueAsync(
            c => c.Name == category.Name,
            except: null,
            message: "A category with this name already exists.",
            code: "duplicate_category_name",
            cancellationToken: ct);
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);

        return Results.Created();
    }
}
