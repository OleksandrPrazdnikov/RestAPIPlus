# Catalog Service: business logic, data access and REST API

Clean Architecture, one assembly per layer. Dependencies point inwards only; the compiler enforces it because a project cannot use a type from a project it does not reference.

```
CatalogService.Api                    REST API host: controllers, versioning, OpenAPI
        |  references
CatalogService.Infrastructure  (DAL)  EF Core + SQL Server, repositories, migrations
        |  references
CatalogService.Application     (BLL)  services, use-case rules, ports (repository interfaces)
        |  references
CatalogService.Domain                 entities and their invariants
```

| Project | Contains | Knows about |
|---------|----------|-------------|
| `CatalogService.Domain` | `Category`, `Product`, validation rules, `CatalogException` / `ValidationFailedException` | nothing |
| `CatalogService.Application` | `ICategoryService`, `IProductService`, their implementations, `ICategoryRepository` / `IProductRepository` (ports), `NotFoundException`, `ConflictException`, `AddCatalogApplication()` | Domain |
| `CatalogService.Infrastructure` | `CatalogDbContext`, entity configurations, repositories, `InitialCreate` migration, `AddCatalogInfrastructure(connectionString)` | Application, EF Core, SQL Server |
| `CatalogService.Api` | Controllers, request/response contracts, hypermedia links, ETag / If-Match handling, the mapping of exceptions to HTTP codes | Application, Infrastructure (only to compose them in DI), `ApiCommon` |
| `ApiCommon` (`src/ApiCommon`) | What every service API shares: controllers + JSON setup, URL-segment versioning, problem details handler driven by a per-service exception mapping, one OpenAPI document per version, `/scalar`, and the OpenAPI fixes below | ASP.NET Core only; no service knows another |

## Model and rules

**Category**: `Name` (required, plain text, max 50), `Image` (optional http/https URL), `ParentId` (optional).
**Product**: `Name` (required, max 50), `Description` (optional, may contain HTML), `Image` (optional URL), `CategoryId` (required, exactly one category), `Price` (required, money: `decimal(18,2)`, not negative), `Amount` (required, positive int).

Both services offer `Get` / `List` / `Add` / `Update` / `Delete`. Where each rule lives:

| Rule | Enforced in |
|------|-------------|
| Field formats and limits (name, URL, price, amount) | Domain entities; the database repeats them (`nvarchar(50)`, `CHECK`, `NOT NULL`) as a last line of defence |
| Parent / category must exist, no category loops, a category with subcategories cannot be deleted | Application services; foreign keys use `ON DELETE RESTRICT` so the database agrees |
| Deleting a category deletes its products | `ICategoryRepository.DeleteWithProductsAsync`: both deletes run in one transaction, so a failed category delete restores the products |
| Paging (`page` >= 1, `pageSize` 1..100) | Application services, so every host gets the same limits |
| Update/Delete of a missing id | `NotFoundException`. `Get` returns `null` instead, since "not there" is a normal answer to a query |

Errors derive from `CatalogException`, so a host maps them in one place: `ValidationFailedException` to 400, `NotFoundException` to 404, `ConflictException` to 409. `CatalogService.Api` does it in `CatalogExceptionHandler`.

Design decisions worth knowing:

* Categories and products reference each other by id, not by navigation properties. They are separate aggregates, so loading a product never drags a category tree with it. A caller who needs names composes them from two calls, or a dedicated read model is added (see below).
* Entities have private setters and change only through constructors / `Update`, which validate everything before assigning anything, so a rejected change never leaves a half-modified entity behind.
* A repository write commits immediately. This is enough while every operation touches one aggregate; a unit of work is the extension point once an operation spans several.
* `Description` is stored as given. Whoever renders it must sanitize the HTML.

## REST API

```bash
./scripts/start-dependencies.ps1                             # SQL Server, broker and Keycloak in containers (PowerShell 7)
dotnet run --project src/CatalogService/CatalogService.Api
```

The connection string is `ConnectionStrings:Catalog` (the `catalog-sql` container; the password comes from user-secrets). In Development the service creates the database and applies the migrations on start. Details: [docs/en/11-containerized-dependencies.md](../../docs/en/11-containerized-dependencies.md). To run the service in a container with everything it needs: [docs/en/12-containerized-services.md](../../docs/en/12-containerized-services.md). The API listens on `http://localhost:5090`; requests are in `CatalogService.Api/CatalogService.Api.http`.

| Operation | Request | Success | Errors |
|-----------|---------|---------|--------|
| List categories | `GET /api/v1/categories` (v2: `?page=&pageSize=`, paginated) | 200 | 400 (bad paging, v2) |
| Get category | `GET /api/v1/categories/{id}` | 200 with links | 404 |
| Add category | `POST /api/v1/categories` | 201 + `Location` | 400 |
| Update category | `PUT /api/v1/categories/{id}` (optional `If-Match`) | 200 + `ETag` | 400, 404, 409 (loop, lost race), 412 (stale `If-Match`) |
| Delete category with its products | `DELETE /api/v1/categories/{id}` (optional `If-Match`) | 204 | 404, 409 (has subcategories), 412 |
| List products | `GET /api/v1/products?categoryId=&page=&pageSize=` | 200 + page links | 400 (bad paging) |
| Get product | `GET /api/v1/products/{id}` | 200 with links | 404 |
| Add product | `POST /api/v1/products` | 201 + `Location` | 400 (invalid data, unknown category) |
| Update product | `PUT /api/v1/products/{id}` (optional `If-Match`) | 200 + `ETag` | 400, 404, 409 (lost race), 412 |
| Delete product | `DELETE /api/v1/products/{id}` (optional `If-Match`) | 204 | 404, 412 |

**Richardson maturity model.** Level 2 everywhere: resources have their own URIs (`/categories/{id}`), the HTTP verb carries the action (`GET` is safe, `PUT` and `DELETE` are idempotent), status codes carry the outcome (201 + `Location`, 204, 400, 404, 409) and errors are RFC 9457 problem details. Level 3 (hypermedia) on a few endpoints: `GET /api/v{n}` (entry point), `GET` of one category or product (links `self`, `update`, `delete`, `category` / `parent` / `products`) and `GET /api/v{n}/products` (links `self`, `first`, `prev`, `next`, `last`, `create`, and `self` on every item). A link is `{ "rel", "href", "method" }`; hrefs keep the API version the client started with.

**Optimistic concurrency (ETag / If-Match).** `Category` and `Product` carry a `Version` that starts at 0 and grows with every successful update. `GET` of one category or product, `POST` and `PUT` return it as the `ETag` header (`"3"`). Send it back as `If-Match` on `PUT` or `DELETE` and the change is applied only if nobody changed the resource since you read it, otherwise the answer is `412 Precondition Failed` and nothing is written. Without `If-Match` (or with `*`) the call replaces whatever is stored, as before. Independently of the header, the version is an EF Core concurrency token, so two requests that race between reading and writing cannot both win: the loser gets `409 Conflict`. A value in `If-Match` that is not one of our versions never matches (412).

**Versioning and OpenAPI.** The version is a URL segment (`/api/v1/...`). Version 2 differs from version 1 in one place: the list of categories is paginated and returns links to neighbouring pages, in v1 it is a plain array. Each version has its own OpenAPI document, `/openapi/v1.json` and `/openapi/v2.json`, listing only the operations of that version; `/scalar` renders both.

**Self-documenting.** Controllers and contracts have XML documentation; `GenerateDocumentationFile` is on and the generator turns the comments into summaries, remarks and descriptions. The documents are also written **during every build** of `CatalogService.Api` (`Microsoft.Extensions.ApiDescription.Server`) to `src/CatalogService/CatalogService.Api/openapi/` (git-ignored; `CatalogService.Api.json` is v1, `CatalogService.Api_v2.json` is v2). `ApiCommon` post-processes them: limits declared on record constructor parameters (`[StringLength(50)]`, `[Range(1, ...)]`), which the generator ignores, appear as `maxLength` / `minimum` / `maximum`, the useless `text/plain` and `text/json` media types are removed, and error responses are `application/problem+json`. The `.AddOpenApi(...)` call stays in each API's `Program.cs` on purpose: the XML comments generator only sees call sites in the project it compiles. A new version is a new `[ApiVersion]` on the controllers and, for actions that change, `[MapToApiVersion]`; documents follow automatically.

## Using it

```csharp
services.AddCatalogApplication();
services.AddCatalogInfrastructure("Data Source=(localdb)\\MSSQLLocalDB;Initial Catalog=CatalogService;Integrated Security=True;");

// per request / scope:
var categories = scope.ServiceProvider.GetRequiredService<ICategoryService>();
var phones = await categories.AddAsync(new CategoryRequest("Phones", ParentId: 1), ct);
```

In Development the API applies the migrations itself. To create or update the database by hand, run from `src/CatalogService/CatalogService.Infrastructure` (the connection can be overridden with `CATALOG_CONNECTION_STRING`; default is LocalDB):

```bash
dotnet ef database update
dotnet ef migrations add <Name> --output-dir Persistence/Migrations   # after changing the model
```

A SQL Server database file works as well, put `AttachDbFilename=...` into the connection string.

## Integration events

Changing a product (name, description, image, category, price or amount) publishes `ProductUpdated` (project `CatalogService.Contracts`) for other services, today the Cart Service. `Product.Update` raises a `ProductChanged` domain event when a value really changes; `CatalogDbContext` turns it into a row of the `OutboxMessages` table in the same transaction as the product (migration `AddOutbox`), the row is published right after the commit and retried by a background relay while the broker is unreachable. `Messaging:Transport` = `AzureServiceBus` sends the events to the `catalog-events` topic (set in `appsettings.Development.json`); `InProcess` keeps the service runnable without a broker. Details: [docs/en/08-catalog-cart-integration.md](../../docs/en/08-catalog-cart-integration.md).

## Testability (NFR)

```bash
dotnet test tests/CatalogService.UnitTests
dotnet test tests/CatalogService.IntegrationTests
```

* **Unit tests** (`tests/CatalogService.UnitTests`, no database, milliseconds). Entity invariants are tested directly. Services are tested with NSubstitute doubles for the repository ports, which is possible only because the Application layer depends on interfaces it owns: loop detection in the category tree, delete protection, unknown references, "a rejected update changes nothing".
* **API tests.** Unit tests cover link building (`ApiLinksTests`). `Api/CatalogApiTests` in the integration project host the real API in memory through `WebApplicationFactory` on top of the throw-away database and check status codes, `Location`, problem details, filtering and paging, links, cascade delete and the per-version OpenAPI documents.
* **Integration tests** (`tests/CatalogService.IntegrationTests`, real SQL Server). A fixture creates a uniquely named database through the real migrations and drops it afterwards, so the migrations are tested too. They cover repository round trips (HTML description, money, optional URL), ordering, foreign keys and check constraints (including a raw `INSERT` that bypasses the domain), and one end-to-end flow where services and repositories are composed through DI.
* The integration tests need SQL Server LocalDB. Set `CATALOG_TEST_SERVER` to a connection string without a database to use another server.

## Extensibility (NFR)

| To change... | Touch only... | Cost |
|--------------|---------------|------|
| Database engine (PostgreSQL, SQLite) | `CatalogService.Infrastructure`: provider package, `UseXxx` call, regenerate migrations; the `[Price] >= 0` check expressions may need dialect tweaks | Small; Domain and Application stay untouched |
| Storage technology (Dapper, document DB, remote API) | A new implementation of `ICategoryRepository` / `IProductRepository` | Small; the ports are the only contract |
| A new field on Category or Product | Entity (+ rule in `Rules`), request record, configuration, new migration | Small; one place per layer |
| A new business rule (e.g. unique category name among siblings, stock limits) | Application service, plus a unique index in the configuration if the database should back it up | Small |
| More filters or search in `List` (paging by category is done) | Add parameters to the service and repository interfaces and a query in the repository | Medium; contract change but local |
| Read models with joins (product with category name, category tree) | A query interface in Application, implemented in Infrastructure with `AsNoTracking` projections, so the write model stays small | Medium |
| A transaction over several aggregates | Introduce `IUnitOfWork` in Application, move `SaveChanges` out of repositories | Medium |
| Another entry point (gRPC, message consumer) | A new host project that calls `AddCatalogApplication()` / `AddCatalogInfrastructure()` and maps `CatalogException` subtypes to its protocol (the REST host `CatalogService.Api` is exactly that) | Small; no BLL/DAL change |
| A new API version | `[ApiVersion]` / `[MapToApiVersion]` on the controllers; the BLL stays shared | Small |
| Cross-cutting behaviour (logging, caching, auditing, authorization) | Decorators over `ICategoryService` / `IProductService` or the repositories, registered in DI | Small; no existing code is modified |
| Domain events (e.g. publish "product price changed") | Raise from entities / services, dispatch in Infrastructure | Medium |
