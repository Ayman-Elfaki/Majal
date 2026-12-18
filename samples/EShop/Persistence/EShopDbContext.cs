using EShop.Modules.Categories.Entities;
using EShop.Modules.Customers.Entities;
using EShop.Modules.Orders.Entities;
using EShop.Modules.Products.Entities;
using EShop.Modules.Stores.Entities;
using Microsoft.EntityFrameworkCore;

namespace EShop.Persistence;

public sealed class EShopDbContext(
    DbContextOptions<EShopDbContext> options,
    ILocaleProvider<string> localeProvider,
    IDataScope<Guid> dataScope)
    : MajalDbContext<string>(options, localeProvider.GetCurrentLocale()), IScopedDbContext<Guid>
{
    public IDataScope<Guid> Scope { get; } = dataScope;

    public DbSet<Product> Products => Set<Product>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Store> Stores => Set<Store>();

    public DbSet<Announcement> Announcements => Set<Announcement>();

    public DbSet<StoreSetting> StoreSettings => Set<StoreSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(EShopDbContext).Assembly);
    }
}
