<div align="center">
    <img src="assets/logo.svg" alt="Majal Logo" width="200" />
</div>

--- 

<div align="center" style="margin-top: 20px;">

[![stable](https://img.shields.io/nuget/vpre/Majal.svg?label=alpha)](https://www.nuget.org/packages/Majal/)
[![license](https://img.shields.io/github/license/Ayman-Elfaki/Majal.svg)]()

</div>


Majal is an opinionated library for the domain and the application layer of a .NET system: aggregates, features, modules and
workflows, written as plain C# with attributes and completed by source generators.

**Illegal states do not compile.** Each state of an aggregate is a type of its own, with the data and the methods that make
sense in it:

```csharp
[Aggregate]
public closed partial record Order
{
    public OrderId Id { get; private init; }

    public Money Total { get; private init; }

    [Factory]
    public static Decision<Open> Place(Money total) => Start.Open(OrderId.New(), total);

    [State("open")]
    public sealed partial record Open : Order
    {
        [Transition]
        public Decision<Paid> Pay(PaymentId payment, Money amount) => amount == Total
            ? Become.Paid(payment).Raise(new OrderPaid(Id, amount))
            : Refuse("wrong_amount", $"The order costs {Total}.");
    }

    [State("paid")]
    public sealed partial record Paid : Order
    {
        public PaymentId Payment { get; private init; }
    }
}
```

**A feature is one file.** Loading, saving, transactions, events and HTTP status codes are the same for all of them:

```csharp
[Post<IsCashier>("/orders/{id}/pay")]
public static partial class PayOrder
{
    public sealed record Request(OrderId Id, PaymentId Payment, Money Amount);

    private static Decision<Order.Paid> Handle(Request request, Order.Open order) => order.Pay(request.Payment, request.Amount);
}
```

EF Core stores the immutable aggregates and updates only the columns that changed.

> [!NOTE]
> This is an alpha, for .NET 11 and C# 15 only. It is a new design that starts at 0.1. All versions with a higher number are
> older and deprecated, and there is no upgrade from 1.x or 2.x.

## Getting started

```bash
dotnet add package Majal.AspNetCore --prerelease
dotnet add package Majal.EntityFrameworkCore --prerelease
```

Add the EF Core provider of your database, then follow [Your first slice](https://ayman-elfaki.github.io/Majal/getting-started/first-slice).

| Package | |
| --- | --- |
| `Majal.Abstractions` | Attributes, `Decision<T>`, lists and ports |
| `Majal` | Generators, analyzers, the pipeline, modules, background work in memory |
| `Majal.EntityFrameworkCore` | Repositories, the `MajalDbContext`, scopes, paging |
| `Majal.AspNetCore` | Endpoints, problem details, the OpenAPI document |
| `Majal.Wolverine` | Background work that survives a restart |
| `Majal.Testing` | Given, when and then for aggregates, features and workflows |
| `Majal.Generators.Sdk` | For packages that add attributes of their own |

## Documentation

[ayman-elfaki.github.io/Majal](https://ayman-elfaki.github.io/Majal/), or as Markdown in [`docs/content`](docs/content). For AI
assistants there are [`llms.txt`](llms.txt) and [`llms-full.txt`](llms-full.txt).

## Samples

- [`samples/EShop`](samples/EShop): a shop in the modules Catalog, Sales and Billing, with a workflow for its checkout.
  Run it with `dotnet run --project samples/EShop`.
- [`samples/EShop.Tests`](samples/EShop.Tests): its tests, written with `Majal.Testing`.
- [`samples/EShop.Web`](samples/EShop.Web): a Nuxt application for it, typed from its OpenAPI document.
- [`samples/Lookups`](samples/Lookups): a generator that adds an attribute of its own.

## Building

You need the .NET 11 SDK, and Docker for the tests on PostgreSQL.

```bash
dotnet build Majal.slnx
dotnet test Majal.slnx
```

`./scripts/build.ps1` (or `build.sh`) writes the packages to `.artifacts/packages`, and builds and tests the samples against them.

## Contributing

Contributions are welcome! Feel free to open issues or submit pull requests.

## License
This project is licensed under the MIT License.
