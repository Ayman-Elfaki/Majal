using EShop.Billing;
using Microsoft.EntityFrameworkCore;

namespace EShop;

/// <summary>All of the shop: Billing depends on Sales and Sales on Catalog, so they come along.</summary>
[Include<BillingModule>]
public sealed class ShopDb(DbContextOptions<ShopDb> options) : MajalDbContext(options);
