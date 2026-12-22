using EShop.Billing;
using EShop.Catalog;
using EShop.Sales;
using Microsoft.EntityFrameworkCore;

namespace EShop;

[Include<CatalogModule>, Include<SalesModule>, Include<BillingModule>]
public sealed class ShopDb(DbContextOptions<ShopDb> options) : MajalDbContext(options);
