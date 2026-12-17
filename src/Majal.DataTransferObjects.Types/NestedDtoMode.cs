namespace Majal;

/// <summary>Where the generator puts nested DTOs that nobody declared with <c>[DtoFor]</c>.</summary>
public enum NestedDtoMode
{
    /// <summary>
    /// One DTO per nested type, next to the root DTO (same namespace and containing types), shared by every root DTO
    /// there: <c>OrderLineDto</c>.
    /// </summary>
    Shared,

    /// <summary>
    /// A private copy inside each root DTO, named after it: <c>OrderDto.OrderDtoOrderLineDto</c>. The layout before
    /// shared nested DTOs; kept for migration.
    /// </summary>
    PerRoot
}
