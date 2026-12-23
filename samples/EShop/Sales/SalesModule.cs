using EShop.Catalog;

namespace EShop.Sales;

/// <summary>What customers want from the shop, up to the moment it is paid.</summary>
[Module("sales"), DependsOn<CatalogModule>]
public sealed partial class SalesModule;
