using EShop.Modules.Customers.Entities;
using EShop.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Wolverine.Http;

namespace EShop.Modules.Customers.Endpoints;

/// <summary>
/// Lists registered customers. An optional <c>search</c> matches the name or email through <see cref="LikePattern"/>,
/// so <c>%</c> and <c>_</c> in it match literally.
/// </summary>
public static class ListCustomersQuery
{
    public sealed record CustomerDto(string Name, string Email)
    {
        public static CustomerDto FromEntity(Customer customer) => new((string)customer.Name, (string)customer.Email);
    }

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
