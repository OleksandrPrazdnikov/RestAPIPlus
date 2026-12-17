# Cart Service: REST API for shopping carts

Same Clean Architecture as the Catalog Service, one assembly per layer. Dependencies point inwards only.

```
CartService.Api                REST host: controllers, contracts; versioning and OpenAPI come from ApiCommon
CartService.Infrastructure     MongoDB repository
        |  references
CartService.Application        use cases (ICartService), ICartRepository (port)
        |  references
CartService.Domain             Cart, CartItem and their invariants
```

## Running

```bash
./scripts/start-dependencies.ps1                       # MongoDB, broker and Keycloak in containers (PowerShell 7)
dotnet run --project src/CartService/CartService.Api   # http://localhost:5100
```

The cart store is MongoDB, `ConnectionStrings:Cart` (default: database `CartService` in the `cart-mongo` container, created on first write). The server has to be a replica set, one node is enough. Cart keys are case sensitive and are kept exactly as sent. Details: [docs/en/11-containerized-dependencies.md](../../docs/en/11-containerized-dependencies.md). To run the service in a container with everything it needs: [docs/en/12-containerized-services.md](../../docs/en/12-containerized-services.md).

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
* Adding an item whose id is already in the cart does not fail: the quantities are summed, the name and price of the new request replace the stored ones, and so does the image unless the request has none (a repeated "add one more" without a picture keeps the picture).
* Concurrent requests never overwrite each other: a change to a cart is one atomic read-modify-write (`ICartRepository.UpdateAsync`), so 40 parallel "add one" requests give a quantity of 40.
* Deleting the last item leaves an empty cart: v1 returns `"items": []`, v2 returns `[]`.
* **Optional price integrity.** By default the cart trusts the name, price and image sent by the client, as the task describes the item model. Set `Catalog:BaseUrl` (for example `http://localhost:5090`) and the cart asks the Catalog Service (`GET /api/v1/products/{id}`) for every item it adds: name, price and image come from the catalog, the values in the request are ignored, a product the catalog does not know gives 400, and a catalog that cannot be reached gives 503. The request is validated first, so a malformed one never costs a catalog call.
* Errors are RFC 9457 problem details (`application/problem+json`).
* Item rules: `id` positive, `name` required and at most 50 characters, `price` from 0 with at most two decimals, `quantity` positive, `image` an absolute http or https URL. The key is required and at most 100 characters.

## Self-documented API

* Every controller action has XML documentation (`summary`, `remarks`, `param`, `response`); contracts document each property. `GenerateDocumentationFile` is on, and the OpenAPI generator turns the comments into operation summaries, parameter and response descriptions.
* **The documents are generated during the build.** `Microsoft.Extensions.ApiDescription.Server` starts the application at the end of every build of `CartService.Api` and writes one OpenAPI document per API version to `src/CartService/CartService.Api/openapi/` (`CartService.Api.json` is v1, `CartService.Api_v2.json` is v2). The folder is git-ignored. The same documents are served at runtime from `/openapi/v1.json` and `/openapi/v2.json`.
* Versioning, the problem details handler and the OpenAPI setup are shared with the Catalog Service in `src/ApiCommon`; `ApiCommon` also copies the limits declared on record constructor parameters (`maxLength`, `minimum`, `maximum`) into the schemas, drops `text/plain` / `text/json` and marks error responses `application/problem+json`. The `.AddOpenApi(...)` call stays in `Program.cs` because the XML comments generator only sees call sites in the project it compiles.
* Because the generator loads the app's `Microsoft.OpenApi`, `ApiCommon` pins that package to the version the tool ships with; change both together when upgrading.

## Extensibility (versioning)

A new version is a new `[ApiVersion]` on the controller plus `[MapToApiVersion]` on the actions that differ; the application layer is shared. v2 is exactly that: it differs from v1 in one action, `GetCartItems`, and everything else is served from the same code. Each version gets its own OpenAPI document and its own page in `/scalar` automatically. Other extension points:

| To change... | Touch only... |
|--------------|---------------|
| Storage (Redis, SQL) | A new `ICartRepository` implementation and the registration in `CartService.Infrastructure` |
| Cart rules (limits, pricing) | `CartService.Domain` (`Rules`, `Cart`, `CartItem`) |
| A new use case | `ICartService` and its implementation; a new action in the controller |
| Cross-cutting behaviour (logging, caching, auth) | Decorators over `ICartService` or `ICartRepository`, registered in DI, or ASP.NET Core middleware in `CartService.Api` |

## Catalog changes

The service listens to `ProductUpdated` events of the Catalog Service (subscription `cart-service` of the `catalog-events` topic, `Messaging:Transport` = `AzureServiceBus`). Every cart that holds the product gets its new name, price and image; the quantity stays. The last applied product version is stored with the carts in one MongoDB transaction, so a duplicate or late event changes nothing. A failing message is retried with back-off and dead-lettered after 5 deliveries. Details: [docs/en/08-catalog-cart-integration.md](../../docs/en/08-catalog-cart-integration.md).

## Testability

```bash
dotnet test tests/CartService.UnitTests
dotnet test tests/CartService.IntegrationTests
```

* **Unit tests** (no I/O, milliseconds): domain invariants and merge rules (`Cart`, `CartItem`) and the use cases against in-memory fakes of `ICartRepository` and `ICatalogClient`, which works because the Application layer owns those interfaces.
* **Integration tests** use a real MongoDB, the `cart-mongo` container or the server in `CART_TEST_SERVER`, with a database per test: the repository round trip (decimal, URL, key case, persistence across reconnecting), 200 concurrent updates of one cart, the service on top of it, the catalog integration against a stubbed Catalog Service (forged price replaced, unknown product, catalog down), and the whole HTTP API in memory through `WebApplicationFactory`: status codes, problem details, v1 against v2, the shared store and the OpenAPI documents including the text taken from the XML comments.

## Known limits

* The atomic update is a compare-and-swap on the `Revision` of the cart document, so several instances can share the database. Many writers of the same cart retry until they win; there is no fairness between them.
* The catalog is called synchronously on every add, with a 5 second timeout and no retries or caching. Add a resilience handler or a short-lived cache if the catalog becomes a bottleneck.
* There is no authentication; the key is the only thing that identifies a cart.
