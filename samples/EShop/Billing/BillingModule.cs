using EShop.Sales;

namespace EShop.Billing;

/// <summary>How the money for an order gets here. Sales does not know about it.</summary>
[Module("billing"), DependsOn<SalesModule>]
public sealed partial class BillingModule;
