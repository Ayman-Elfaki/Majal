using EShop.Sales;
using Microsoft.EntityFrameworkCore;

namespace EShop;

[Include<SalesModule>]
public sealed class ShopDb(DbContextOptions<ShopDb> options) : MajalDbContext(options);
