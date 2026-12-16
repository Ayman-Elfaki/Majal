using EShop.Modules.Orders.Entities;

namespace EShop.Modules.Orders.Events;

/// <summary>Marker base for domain events raised by <see cref="Order"/>.</summary>
public abstract record OrderEvent : IDomainEvent;
