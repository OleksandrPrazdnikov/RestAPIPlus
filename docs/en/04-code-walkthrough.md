# 4. Code walkthrough

The repository contains a working skeleton of the target back end: .NET 10, ASP.NET Core minimal APIs, 11 automated tests. It builds with analyzers enabled and warnings treated as errors.

## Solution structure

![Solution structure](images/solution-structure.svg)

*Figure 7. Projects and the references allowed between them. Modules depend only on `Shop.Contracts`, so the compiler itself stops one module from using another module's classes.*

| Project | What it contains |
|---------|------------------|
| `src/Shop.BuildingBlocks` | `IModule` (how a module plugs into the host), `IEventBus` and the in-process implementation, role names, mapping of domain errors to HTTP problem details |
| `src/Shop.Contracts` | everything modules may know about each other: integration events and the `IProductCatalog` query contract |
| `src/Modules/Shop.Catalog` | products and prices |
| `src/Modules/Shop.Ordering` | the `Order` aggregate, placing, confirming and rejecting orders |
| `src/Modules/Shop.Warehouse` | stock, reservations, shipments, courier endpoints |
| `src/Modules/Shop.Reporting` | sales read model built from events |
| `src/Shop.Api` | the host: JWT authentication, role policies, rate limiting, OpenAPI, health check |
| `tests/Shop.Tests` | unit tests for `Order` and end-to-end API tests |

## Key design decisions in the code

### A module is a plug-in

Each module implements two methods: register its services, map its endpoints. The host simply loops over the modules:

```csharp
IModule[] modules = [new CatalogModule(), new OrderingModule(), new WarehouseModule(), new ReportingModule()];

foreach (var module in modules)
{
    module.Register(builder.Services);
}
```

Everything inside a module is `internal`. Other projects can see only the module class itself.

### Business rules live in the domain object

`Order` exposes intent-revealing methods (`MarkReserved`, `Confirm`, `Cancel`, `MarkDelivered`) instead of a settable `Status`. An invalid transition throws a `DomainException`, which the host turns into `409 Conflict`:

```csharp
public void Confirm() => Transition(OrderStatus.Reserved, OrderStatus.Confirmed);

private void Transition(OrderStatus expected, OrderStatus next)
{
    if (Status != expected)
    {
        throw new DomainException($"Order must be {expected} to become {next}, but it is {Status}.");
    }

    Status = next;
}
```

### Modules talk through events

Ordering publishes an event and does not know who listens:

```csharp
await bus.PublishAsync(new OrderPlaced(order.Id, order.CustomerId, lines, order.Total), cancellationToken);
```

Warehouse subscribes by implementing `IIntegrationEventConsumer<OrderPlaced>`. Today `InProcessEventBus` calls the consumers directly in the same process. When a module is extracted, only the `IEventBus` implementation changes (Figure 4 in [the target architecture](02-target-architecture.md)).

### Security by role, ownership checks inside

Every endpoint group requires one role, matching the clients from the task diagram:

| Client | Role | Endpoints |
|--------|------|-----------|
| Online Shop, Customers App | `customer` | `GET /api/catalog/products` (anonymous), `POST /api/orders`, `GET /api/orders`, `GET /api/orders/{id}` |
| BackOffice | `backoffice` | `GET /api/backoffice/orders?status=`, `POST /api/backoffice/orders/{id}/confirm`, `.../reject`, `POST /api/catalog/products` |
| Warehouse App | `warehouse` | `GET /api/warehouse/stock`, `POST /api/warehouse/stock/{productId}/receipts`, `GET /api/warehouse/shipments` |
| Couriers App | `courier` | `GET /api/courier/shipments`, `POST /api/courier/shipments/{id}/pickup`, `.../deliver` |
| 3rd-party reporting | `reporting` | `GET /api/reports/sales?from=&to=` |

On top of roles, the code checks ownership: a customer sees only their own orders, and only the courier who picked up a shipment can deliver it.

### Errors are predictable

Domain errors become RFC 7807 problem details: validation problems return `400`, broken business rules return `409`, unknown ids return `404`. The client never gets a stack trace or an unexplained `500`.

## Running it

Run the tests:

```bash
dotnet test
```

Start the API on `http://localhost:5080`:

```bash
dotnet run --project src/Shop.Api --launch-profile http
```

Create a local token for a role (repeat with `courier`, `backoffice`, `warehouse`, `reporting`):

```bash
dotnet user-jwts create --project src/Shop.Api --name alice --role customer --audience http://localhost:5080
```

Ready-made requests are in `src/Shop.Api/Shop.Api.http`, and the OpenAPI description is at `http://localhost:5080/openapi/v1.json` in development. In production the identity provider address is set in `appsettings.Production.json` (`Authentication:Schemes:Bearer:Authority`).

## What the tests prove

| Test | What it checks |
|------|----------------|
| `Order_goes_from_online_shop_through_back_office_and_warehouse_to_courier` | the whole flow from Figure 5, including stock numbers and the sales report |
| `Order_is_cancelled_when_stock_is_insufficient` | no overselling, stock stays untouched |
| `Rejected_order_releases_reserved_stock` | rejection gives the reservation back |
| `Confirming_twice_returns_conflict` | status rules are enforced through the API |
| `Invalid_order_is_rejected_with_bad_request` | input validation |
| `Clients_only_reach_endpoints_of_their_role` | 401 / 403 for every client type |
| `Customer_cannot_read_foreign_order` | ownership check |
| `OrderTests` (4 unit tests) | `Order` transitions without HTTP |

## What is deliberately simplified

* Warehouse, Catalog and Reporting keep their data in memory; Ordering uses an embedded LiteDB file (needed for the [transactional outbox](07-outbox.md)). In a real system each module gets its own EF Core `DbContext` and its own SQL schema or database.
* The event bus is synchronous and in-process by default. Setting `Messaging:Transport` to `AzureServiceBus` sends the same events through an Azure Service Bus topic ([6. Message broker](06-messaging.md)). Ordering writes its events through a [transactional outbox](07-outbox.md). The handlers are already idempotent for at-least-once delivery.

---

Previous: [3. Order flow](03-order-flow.md) · Next: [5. Migration plan and improvements](05-migration-and-improvements.md)
