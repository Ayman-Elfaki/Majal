# EShop.Web

A [Nuxt UI](https://ui.nuxt.com) front end for the [EShop](../EShop) sample API. The browser never talks to the API itself:
[nuxt-api-party](https://nuxt-api-party.byjohann.dev/) passes every call through the Nuxt server, so there is no CORS and the
address of the API stays private.

Nothing about the API is written down twice. `schemas/eshop.json` is a copy of its OpenAPI document, from which every path,
request, answer and problem gets its type. The test `ShopDocumentTests` fails when the copy is out of date; run it with
`MAJAL_UPDATE_SNAPSHOTS=1` to write it again, and `bun run typecheck` says what that means for the pages.

## Pages

| Page | For | Shows |
|---|---|---|
| `/` | everybody | Public, searched and paged products; an order of several lines, which is refused when the stock has run out |
| `/orders` | whoever is signed in | A scope: customers see their own orders, and the staff sees all |
| `/orders/{id}` | whoever is signed in | A workflow: paying online goes on in the background, and an order that nobody pays is cancelled |
| `/receipts` | whoever is signed in | A reaction of one module to an event of another |
| `/products` | managers | Child entities, and their history of movements, which is only ever added to |
| `/products/discontinued` | managers | A hidden state |

There is no sign-in. The selection at the top says who you are, and the API believes it.

## Running it

Start the API first; with this profile it comes with a few products:

```bash
dotnet run --project ../EShop
```

Then the web application, on `http://localhost:3000`:

```bash
bun install
bun run dev
```

Set `ESHOP_API_BASE_URL` when the API is elsewhere than on `http://localhost:9100` (see `.env.example`).
