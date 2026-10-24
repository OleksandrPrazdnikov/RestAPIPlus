# Catalog Service: business logic and data access layers

Clean Architecture, one assembly per layer. Dependencies point inwards only; the compiler enforces it because a project cannot use a type from a project it does not reference.

```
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

## Model and rules

**Category**: `Name` (required, plain text, max 50), `Image` (optional http/https URL), `ParentId` (optional).
**Product**: `Name` (required, max 50), `Description` (optional, may contain HTML), `Image` (optional URL), `CategoryId` (required, exactly one category), `Price` (required, money: `decimal(18,2)`, not negative), `Amount` (required, positive int).

Both services offer `Get` / `List` / `Add` / `Update` / `Delete`. Where each rule lives:

| Rule | Enforced in |
|------|-------------|
| Field formats and limits (name, URL, price, amount) | Domain entities; the database repeats them (`nvarchar(50)`, `CHECK`, `NOT NULL`) as a last line of defence |
| Parent / category must exist, no category loops, a category with subcategories or products cannot be deleted | Application services; foreign keys use `ON DELETE RESTRICT` so the database agrees |
| Update/Delete of a missing id | `NotFoundException`. `Get` returns `null` instead, since "not there" is a normal answer to a query |

Errors derive from `CatalogException`, so a host maps them in one place: `ValidationFailedException` to 400, `NotFoundException` to 404, `ConflictException` to 409.

Design decisions worth knowing:

* Categories and products reference each other by id, not by navigation properties. They are separate aggregates, so loading a product never drags a category tree with it. A caller who needs names composes them from two calls, or a dedicated read model is added (see below).
* Entities have private setters and change only through constructors / `Update`, which validate everything before assigning anything, so a rejected change never leaves a half-modified entity behind.
* A repository write commits immediately. This is enough while every operation touches one aggregate; a unit of work is the extension point once an operation spans several.
* `Description` is stored as given. Whoever renders it must sanitize the HTML.

## Using it

```csharp
services.AddCatalogApplication();
services.AddCatalogInfrastructure("Data Source=(localdb)\\MSSQLLocalDB;Initial Catalog=CatalogService;Integrated Security=True;");

// per request / scope:
var categories = scope.ServiceProvider.GetRequiredService<ICategoryService>();
var phones = await categories.AddAsync(new CategoryRequest("Phones", ParentId: 1), ct);
```

Create or update the database from `src/CatalogService/CatalogService.Infrastructure` (the connection can be overridden with `CATALOG_CONNECTION_STRING`; default is LocalDB):

```bash
dotnet ef database update
dotnet ef migrations add <Name> --output-dir Persistence/Migrations   # after changing the model
```

A SQL Server database file works as well, put `AttachDbFilename=...` into the connection string.

## Testability (NFR)

```bash
dotnet test tests/CatalogService.UnitTests
dotnet test tests/CatalogService.IntegrationTests
```

* **Unit tests** (`tests/CatalogService.UnitTests`, no database, milliseconds). Entity invariants are tested directly. Services are tested with NSubstitute doubles for the repository ports, which is possible only because the Application layer depends on interfaces it owns: loop detection in the category tree, delete protection, unknown references, "a rejected update changes nothing".
* **Integration tests** (`tests/CatalogService.IntegrationTests`, real SQL Server). A fixture creates a uniquely named database through the real migrations and drops it afterwards, so the migrations are tested too. They cover repository round trips (HTML description, money, optional URL), ordering, foreign keys and check constraints (including a raw `INSERT` that bypasses the domain), and one end-to-end flow where services and repositories are composed through DI.
* The integration tests need SQL Server LocalDB. Set `CATALOG_TEST_SERVER` to a connection string without a database to use another server.

## Extensibility (NFR)

| To change... | Touch only... | Cost |
|--------------|---------------|------|
| Database engine (PostgreSQL, SQLite) | `CatalogService.Infrastructure`: provider package, `UseXxx` call, regenerate migrations; the `[Price] >= 0` check expressions may need dialect tweaks | Small; Domain and Application stay untouched |
| Storage technology (Dapper, document DB, remote API) | A new implementation of `ICategoryRepository` / `IProductRepository` | Small; the ports are the only contract |
| A new field on Category or Product | Entity (+ rule in `Rules`), request record, configuration, new migration | Small; one place per layer |
| A new business rule (e.g. unique category name among siblings, stock limits) | Application service, plus a unique index in the configuration if the database should back it up | Small |
| Filtering, paging, search in `List` | Add parameters to the service and repository interfaces and a query in the repository | Medium; contract change but local |
| Read models with joins (product with category name, category tree) | A query interface in Application, implemented in Infrastructure with `AsNoTracking` projections, so the write model stays small | Medium |
| A transaction over several aggregates | Introduce `IUnitOfWork` in Application, move `SaveChanges` out of repositories | Medium |
| Another entry point (REST API, gRPC, message consumer) | A new host project that calls `AddCatalogApplication()` / `AddCatalogInfrastructure()` and maps `CatalogException` subtypes to its protocol | Small; no BLL/DAL change |
| Cross-cutting behaviour (logging, caching, auditing, authorization) | Decorators over `ICategoryService` / `IProductService` or the repositories, registered in DI | Small; no existing code is modified |
| Domain events (e.g. publish "product price changed") | Raise from entities / services, dispatch in Infrastructure | Medium |
