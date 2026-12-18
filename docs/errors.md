# Domain Errors Guide

Majal ships the small error vocabulary a domain needs, in the `Majal` namespace, so that broken rules surface as client
errors with a stable code instead of as server errors.

| Type | Meaning | Usual HTTP status |
| --- | --- | --- |
| `DomainException(message, code)` | A business rule was broken. `Code` is stable and machine-readable; `Details` can carry the specifics. | 422 |
| `ConflictException(message, code)` | The request conflicts with the current state, such as a slot taken concurrently. A `DomainException` with code `conflict`. | 409 |
| `ForbiddenException(message, code)` | The caller may not do this, such as a cashier voiding a paid invoice. A `DomainException` with code `forbidden`; `ScopeViolationException` (code `out_of_scope`) is one. | 403 |
| `NotFoundException.For<T>(id)` | The resource does not exist, or the caller may not see it. | 404 |

## Guard

`Guard` checks invariants inside the domain and throws a `DomainException`. Validators check the shape of a request;
the domain checks its rules with `Guard`, using its own constants rather than repeating numbers.

```csharp
[Entity, Aggregate]
public sealed partial class Coupon
{
    public const int MaxCodeLength = 32;

    public string Code { get; private set; } = string.Empty;
    public decimal Percent { get; private set; }

    public static Coupon Create(string code, decimal percent)
    {
        Guard.Against(percent > 100, "A discount is at most 100%.", "coupon_percent_too_high");

        return new Coupon
        {
            Code = Guard.MaxLength(code, MaxCodeLength, "Code").ToUpperInvariant(),
            Percent = Guard.Positive(percent, "Percent"),
        };
    }
}
```

| Method | Returns | Default code |
| --- | --- | --- |
| `Against(condition, message, code)` | (throws when true) | `domain_rule` |
| `NotBlank(value, name)` | the value, trimmed | `required` |
| `Optional(value)` | the value trimmed, or null when blank | |
| `MaxLength(value, max, name)` | the value, trimmed | `required` when blank, else `too_long` |
| `Defined(enumValue, name)` | the value, when it is a declared member (any combination for `[Flags]`) | `invalid` |
| `Positive` / `NotNegative(number, name)` | the number | `not_positive` / `negative` |
| `NotEmpty(guid, name)` | the id | `required` |
| `Email(value)` | the address, lower-case; the domain needs a dot | `invalid_email` |
| `Slug(value)` | the slug, lower-case | `invalid_slug` |
| `Url(value)` | an absolute http(s) URL, percent-encoded, or null when blank | `invalid_url` |

Every method takes an optional `code` to use instead (for `MaxLength`, only for the length). The generated
`LocalizedText` also throws a `DomainException` (code `required`) for a blank locale, and `MoveTo` one (code
`negative`) for a negative position, and a generated [state machine](state-machines.md) one (code
`invalid_<enum>_transition`) for a move it doesn't declare. On save, a write outside the data scope throws `ScopeViolationException` (code
`out_of_scope`).

## The error code catalog

Front ends translate the codes, so the codes are part of the API. Each project that references Majal gets a generated
`<Assembly>ErrorCodes` class (internal, in the `Majal` namespace; `Hotel.Sales` gives `HotelSalesErrorCodes`) with:

- a constant for every **constant** `code` the project passes to `Guard.*`, `DomainException`, `ConflictException`,
  `ForbiddenException` or a type derived from `DomainException` (including a base constructor call);
- the `invalid_<enum>_transition` code of each `[StateMachine]` enum;
- Majal's own codes (`required`, `too_long`, `not_unique`, `out_of_scope`, ...);
- `All`, every code in ordinal order.

```csharp
Guard.Against(order.Lines.Count == 0, "An order needs a line.", "order_empty");

// generated
internal static class ShopErrorCodes
{
    public const string OrderEmpty = "order_empty";
    ...
    public static readonly IReadOnlyList<string> All = new string[] { ..., "order_empty", ... };
}
```

A test can then check that a front end has a translation for every code:

```csharp
[Fact]
public void EveryErrorCodeIsTranslated()
{
    var en = JsonNode.Parse(File.ReadAllText("../web/i18n/en.json"))!["errorCodes"]!.AsObject();
    Assert.Empty(ShopErrorCodes.All.Where(code => !en.ContainsKey(code)));
}
```

Codes built at run time (`$"{kind}_missing"`) can't be listed; keep them constant where you can.

Two analyzers check the codes:

| Rule | Severity | Reports |
| --- | --- | --- |
| MJ015 | Warning | A code that is not snake_case (`OrderEmpty`, `order-empty`): front ends use it as a translation key. |
| MJ016 | Info | One code passed with different constant messages: a front end translating it shows only one text. |

## Mapping to HTTP

Majal has no web dependency; map the exceptions once in your host. With ASP.NET Core:

```csharp
public sealed class DomainExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        var (status, code) = exception switch
        {
            NotFoundException => (404, "not_found"),
            ConflictException conflict => (409, conflict.Code),
            ForbiddenException forbidden => (403, forbidden.Code),   // ScopeViolationException included
            DomainException rule => (422, rule.Code),
            DbUpdateConcurrencyException => (409, "concurrency"),    // a stale Version, or AssertVersion
            DbUpdateException { InnerException: var inner } when IsUniqueViolation(inner) => (409, "duplicate"),
            _ => (0, null),
        };
        if (status == 0) return false;

        http.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            Exception = exception,
            ProblemDetails = { Status = status, Title = exception.Message, Extensions = { ["code"] = code } },
        });
    }

    // Depends on the provider. SQL Server: SqlException { Number: 2601 or 2627 };
    // SQLite: SqliteException { SqliteExtendedErrorCode: 2067 }.
    private static bool IsUniqueViolation(Exception? inner) =>
        inner is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();
app.UseExceptionHandler();
```

The EShop sample does exactly this (`samples/EShop/Common/Errors`).

## Errors as values (`Outcome<T>`)

Majal offers its errors as values across all target frameworks, for code that would rather inspect or switch on an
outcome than catch. On .NET 11, `Outcome<T>` is a C# 15 `union`; on `netstandard2.0` / .NET 10, it is a matching
`readonly struct` with `Succeeded`, `TryGetValue`, `Match`, and `GetValueOrThrow()`. It sits beside the exceptions;
non-throwing `Guard.Check.*` helpers and generated `TryCreate` / `TryTransitionTo` methods return `Outcome<T>` or
`DomainError?` directly.

```csharp
#if NET11_0_OR_GREATER
public union Outcome<T>(T, DomainError, NotFoundError);
#else
public readonly struct Outcome<T> { ... }
#endif
```

| Type / Helper | Stands for |
| --- | --- |
| `DomainError(Code, Message, Kind)` | A `DomainException`; `Kind` is `Rule`, `Conflict` or `Forbidden`, and `Details` carries over |
| `NotFoundError(Resource, Key)` | A `NotFoundException` |
| `Guard.Check.*` | Non-throwing equivalents of `Guard.*` returning `Outcome<T>` or `DomainError?` |

- `Outcome.Try(() => ...)` and `Outcome.TryAsync(...)` run code that throws Majal's exceptions and return an outcome;
  any other exception still propagates.
- `outcome.GetValueOrThrow()` turns an outcome back into the value or the exception it stands for, and
  `DomainError.ToException()` / `NotFoundError.ToException()` give the exception itself.
- `TryGetAsync(id)` and `TryGetOwnedAsync(owner, id)` return misses as `NotFoundError`.
- On any target framework, use `outcome.TryGetValue(out var value)`, `outcome.Failed`, `outcome.Match(...)`, `outcome.Map(...)`, `outcome.Bind(...)`, `outcome.MapAsync(...)`, `outcome.BindAsync(...)`, `outcome.Tap(...)`, `outcome.GetValueOrDefault(...)`, and `outcome.GetValueOrElse(...)`.
- With `Majal.AspNetCore`, call `outcome.ToHttpResult()` (or `outcome.ToHttpResult(onSuccess)`) to return ProblemDetails matching `MajalExceptionHandler`.

A `switch` over an outcome must name every case, so a new case can't be forgotten:

```csharp
return await db.Orders.Include(o => o.LineItems).TryGetAsync(id, ct) switch
{
    Order order => Results.Ok(OrderDto.FromEntity(order)),
    NotFoundError missing => missing.ToHttpResult(),
    DomainError error => error.ToHttpResult(),
    null => throw new InvalidOperationException(),   // a default outcome
};
```

Or map directly with `ToHttpResult`:

```csharp
return (await db.Orders.Include(o => o.LineItems).TryGetAsync(id, ct))
    .Map(OrderDto.FromEntity)
    .ToHttpResult();
```

To handle thrown exceptions automatically, register `MajalExceptionHandler` in `AddMajal`:

```csharp
builder.Services.AddMajal(majal => majal.AddExceptionHandler(options =>
    options.Map<MyCustomException>(ex => new MajalProblem(StatusCodes.Status400BadRequest, "custom", ex.Message))));
```

The EShop sample's `GET /orders/{id}` works this way.
