# Cart Service: REST API for shopping carts

Same Clean Architecture as the Catalog Service, one assembly per layer. Dependencies point inwards only.

```
CartService.Api                REST host: controllers, versioning, OpenAPI
CartService.Infrastructure     LiteDB repository
        |  references
CartService.Application        use cases (ICartService), ICartRepository (port)
        |  references
CartService.Domain             Cart, CartItem and their invariants
```

## Running

```bash
dotnet run --project src/CartService/CartService.Api --launch-profile http   # http://localhost:5100
```

The cart store is a LiteDB file, `ConnectionStrings:Cart` (default `Filename=cart.db`, created in the working directory on first write). No database server is needed. The collation is binary, so cart keys are case sensitive and are kept exactly as sent.

Requests: [CartService.Api/CartService.Api.http](CartService.Api/CartService.Api.http). Interactive documentation: `http://localhost:5100/scalar`.

## API

The version is a URL segment, `/api/v1/...` and `/api/v2/...`.

| Operation | Request | Success | Errors |
|-----------|---------|---------|--------|
| Get cart | `GET /api/v1/carts/{key}` returns `{ "key", "items": [...] }` | 200 | 404 no such cart |
| Get cart (v2) | `GET /api/v2/carts/{key}` returns `[...]`, the bare list of items | 200 | 404 no such cart |
| Add item | `POST /api/v{n}/carts/{key}/items`, body `{ id, name, price, quantity, image? }` | 200 with the resulting line | 400 invalid key or item |
| Delete item | `DELETE /api/v{n}/carts/{key}/items/{itemId}` | 200 | 404 no such cart, or the item is not in it |

Behaviour worth knowing:

* Adding to an unknown key creates the cart.
* Adding an item whose id is already in the cart does not fail: the quantities are summed and the name, price and image of the new request replace the stored ones (the last price the client saw wins).
* Deleting the last item leaves an empty cart: v1 returns `"items": []`, v2 returns `[]`.
* Errors are RFC 9457 problem details (`application/problem+json`).
* Item rules: `id` positive, `name` required and at most 50 characters, `price` from 0 with at most two decimals, `quantity` positive, `image` an absolute http or https URL. The key is required and at most 100 characters.

## Self-documented API

* Every controller action has XML documentation (`summary`, `remarks`, `param`, `response`); contracts document each property. `GenerateDocumentationFile` is on, and the OpenAPI generator turns the comments into operation summaries, parameter and response descriptions.
* **The documents are generated during the build.** `Microsoft.Extensions.ApiDescription.Server` starts the application at the end of every build of `CartService.Api` and writes one OpenAPI document per API version to `src/CartService/CartService.Api/openapi/` (`CartService.Api.json` is v1, `CartService.Api_v2.json` is v2). The folder is git-ignored. The same documents are served at runtime from `/openapi/v1.json` and `/openapi/v2.json`.
* Because the generator loads the app's `Microsoft.OpenApi`, the project pins that package to the version the tool ships with; change both together when upgrading.

## Extensibility (versioning)

A new version is a new `[ApiVersion]` on the controller plus `[MapToApiVersion]` on the actions that differ; the application layer is shared. v2 is exactly that: it differs from v1 in one action, `GetCartItems`, and everything else is served from the same code. Each version gets its own OpenAPI document and its own page in `/scalar` automatically. Other extension points:

| To change... | Touch only... |
|--------------|---------------|
| Storage (Redis, MongoDB, SQL) | A new `ICartRepository` implementation and the registration in `CartService.Infrastructure` |
| Cart rules (limits, pricing) | `CartService.Domain` (`Rules`, `Cart`, `CartItem`) |
| A new use case | `ICartService` and its implementation; a new action in the controller |
| Cross-cutting behaviour (logging, caching, auth) | Decorators over `ICartService` or `ICartRepository`, registered in DI, or ASP.NET Core middleware in `CartService.Api` |

## Testability

```bash
dotnet test tests/CartService.UnitTests
dotnet test tests/CartService.IntegrationTests
```

* **Unit tests** (no I/O, milliseconds): domain invariants and merge rules (`Cart`, `CartItem`) and the use cases against an NSubstitute double of `ICartRepository`, which works because the Application layer owns that interface.
* **Integration tests** use a real LiteDB file in the temp folder: the repository round trip (decimal, URL, key case, persistence across reopening), the service on top of it, and the whole HTTP API in memory through `WebApplicationFactory`: status codes, problem details, v1 against v2, the shared store and the OpenAPI documents including the text taken from the XML comments.

## Known limits

* A cart is read, changed and written back as one document. Two simultaneous writes to the same cart can overwrite each other (the last one wins); an optimistic version field on the cart would close this if it matters.
* LiteDB is an embedded database: one service instance owns the file. Scaling out needs another `ICartRepository`.
* There is no authentication; the key is the only thing that identifies a cart.
