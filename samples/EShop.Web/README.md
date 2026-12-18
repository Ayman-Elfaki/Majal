# EShop.Web

A [Nuxt UI](https://ui.nuxt.com) front end for the [EShop](../EShop) sample API, calling every endpoint
through [nuxt-api-party](https://nuxt-api-party.byjohann.dev/)'s server-side proxy (so EShop's base URL
never reaches the browser and CORS never applies).

Response types aren't generated from EShop's OpenAPI document -- its Wolverine.Http endpoints return
`Task<IResult>`, so the document only describes request bodies, not responses. Instead, `app/types/eshop.ts`
hand-mirrors EShop's actual JSON shapes.

## Pages

| Page | Demonstrates |
|---|---|
| `/categories` | `[Aggregate]` root with `[Translatable]` translations and keyset paging |
| `/products` | Physical vs. digital product creation, `[Sortable]` reordering, soft-delete |
| `/products/deleted` | `IgnoreQueryFilters(MajalQueryFilters.SoftDeleteOnly)` |
| `/translations` | `IgnoreQueryFilters(MajalQueryFilters.TranslationOnly)` |
| `/customers` | `GET /customers` with `?search=` escaped with `LikePattern`, and an order count kept by an `IDomainEventReaction` |
| `/orders` | Polymorphic `PaymentMethod` DTOs, domain events published with `AfterCommit`, status badges |
| `/orders/{id}` | The `[StateMachine]` order status (buttons from `NextStates`), `AssertVersion` (a stale page gets a 409), and the `[Timeline]` history |

## Setup

Requires the [EShop](../EShop) API running first (`dotnet run --project ../EShop`, default
`http://localhost:9100`). Point this app at a different URL by setting `ESHOP_API_BASE_URL` (see
`.env.example`).

```bash
bun install
bun run dev
```

Opens on `http://localhost:3000`.
