using EShop.Modules.Orders.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EShop.Modules.Orders.Persistence;

internal class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.HasKey(o => o.Id);

        builder.HasMany(o => o.LineItems)
            .WithOne();

        // An aggregate loads as a whole: Order.EnsureInvariants reads its lines on every save, including saves that
        // only change the status, so they must never be missing from a loaded order.
        builder.Navigation(o => o.LineItems).AutoInclude();

        builder.HasOne(o => o.Payment)
            .WithOne()
            .HasForeignKey<PaymentMethod>("OrderId")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
