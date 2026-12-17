using EShop.Modules.Customers.Entities;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Customers.Endpoints;

/// <summary>
/// Lists registered customers, reusing <see cref="RegisterCustomerCommand.CustomerDto"/> -- <c>Name</c>
/// and <c>Email</c> are both plain readable value-object properties, so no supplied arguments are needed. An optional
/// <c>search</c> matches the name or email through <see cref="LikePattern"/>, so <c>%</c> and <c>_</c> in it match
/// literally.
/// </summary>
public partial class ListCustomersQuery
{
    [DtoFor<Customer>]
    public partial class CustomerDto;

    [Tags("Customers")]
    [WolverineGet("/customers")]
    public static async Task<IResult> List(string? search, [FromServices] EShopDbContext db, CancellationToken ct)
    {
        var query = db.Customers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = LikePattern.Contains(search);
            query = query.Where(c =>
                EF.Functions.Like((string)c.Name, pattern, LikePattern.Escape) ||
                EF.Functions.Like((string)c.Email, pattern, LikePattern.Escape));
        }

        var customers = await query.ToListAsync(ct);

        var results = customers.Select(c => new
        {
            c.Id,
            c.OrdersPlaced,
            Customer = CustomerDto.FromEntity(c)
        });

        return Results.Ok(results);
    }
}