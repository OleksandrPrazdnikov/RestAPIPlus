# 8. Catalog → Cart integration through Azure Service Bus

When a user or an external system changes a product in the **Catalog Service** (name, price, image, ...), every cart in the **Cart Service** that holds the product must show the new values. The two services are separate applications with separate databases (SQL Server and LiteDB), so they talk only through the message broker chosen in [6. Message broker](06-messaging.md): **Azure Service Bus**.

```
Catalog Service                                   Azure Service Bus                       Cart Service
PUT /api/v1/products/7                            topic catalog-events                    hosted listener
  Product.Update  ── raises ProductChanged          │                                       ProductUpdatedConsumer
  SaveChanges     ── Products + OutboxMessages ──►  ├─ subscription cart-service ───────►    ProductChangeHandler
                     in ONE transaction             │   MaxDeliveryCount 5, DLQ              UpdateCartsWithItemAsync
  after commit    ── OutboxDispatcher publishes ──► │                                        (all carts with item 7 +
  every 2 s       ── OutboxRelayService retries     └─ subscription cart-tests (E2E tests)    the product version, atomically)
```

## The pieces

| Requirement | Where it lives |
|-------------|----------------|
| Client of the broker, **publisher** part | `Shop.Messaging.AzureServiceBus.AzureServiceBusEventBus` (`IEventBus`) |
| Client of the broker, **listener** part | `Shop.Messaging.AzureServiceBus.AzureServiceBusConsumer` (hosted service) + `IIntegrationEventConsumer<T>` |
| The message | `CatalogService.Contracts.ProductUpdated`, a small project both services reference; nothing else of the catalog is shared |
| Catalog calls the publisher | `CatalogService.Infrastructure.AddCatalogIntegrationEvents`: outbox in `CatalogDbContext`, `OutboxDispatchInterceptor`, `OutboxDispatcher`, `OutboxRelayService` |
| Cart calls the listener | `CartService.Infrastructure.AddCartIntegrationEvents`: `ProductUpdatedConsumer` → `IProductChangeHandler` → `ICartRepository.UpdateCartsWithItemAsync` |

The broker client is the one built for the Shop API in week 1, reused without changes to its interfaces. One thing was added to it: a back-off before a failed message is abandoned (see below).

### The event

```json
Subject: ProductUpdated            MessageId: <EventId>         ContentType: application/json
{ "productId": 7, "version": 3, "name": "Phone X", "description": null, "image": "https://…/x.png",
  "categoryId": 2, "price": 549.00, "amount": 10, "eventId": "…", "occurredAt": "…" }
```

The event carries the **whole product after the change**, so the cart never has to call the catalog back (it may be down), and `version`, the optimistic-concurrency counter the catalog already had. It is raised only when a value really changed: saving a product unchanged publishes nothing.

## Guaranteed delivery

Each step of the way covers one kind of failure.

| Failure | What happens | Mechanism |
|---------|--------------|-----------|
| The process crashes between saving the product and publishing | Nothing is lost: the event row was committed with the product and is published by the relay after the restart | **Transactional outbox**, table `OutboxMessages` (migration `AddOutbox`) |
| The product update loses a concurrency conflict | Neither the change nor its event is stored | same transaction |
| Service Bus is down or slow | The HTTP request still succeeds; the event waits in the outbox and is retried with exponential back-off (1 s doubling to 5 min, up to 1000 attempts, so days of outage) | `OutboxDispatcher`, `Messaging:Outbox` settings |
| Several changes queued during an outage | Published in the order they were written; a failed message blocks the later ones until it goes through | identity column + dispatcher stops at the first failure |
| The same event is sent twice (crash after send, before `MarkProcessed`) | The broker drops the copy | duplicate detection on `MessageId` = `EventId`, 5-minute window |
| The Cart Service is down | Messages wait in its subscription; it catches up when it starts | durable subscription `cart-service` |
| A handler fails (database locked, disk full) | The listener waits (1 s doubling to 20 s, inside the 1-minute lock) and abandons the message, the broker delivers it again | `Messaging:AzureServiceBus:RetryDelay`, `MaxRetryDelay` |
| A message fails 5 times or can never be read | Moved to the **dead-letter queue** of the subscription with the reason (`MaxDeliveryCountExceeded` or `InvalidIntegrationEvent`), where it waits for a person | `MaxDeliveryCount` = 5 |
| A message is redelivered after it was applied, or an old version arrives after a newer one | Nothing changes in the carts | **idempotent handler**, see below |

### Idempotency and order on the cart side

The Cart Service keeps, next to the carts, the last catalog version it applied per product (`catalog_product_versions` collection). `UpdateCartsWithItemAsync` does, in **one LiteDB transaction**:

1. read the applied version of the product; when the incoming version is not newer, stop (duplicate or late event);
2. find every cart holding the product (multikey index on `Items[*].ItemId`) and replace name, price and image of that line, keeping the quantity;
3. store the new version.

Either all carts and the version are written, or nothing is: a failure in the middle leaves the event unapplied, so its redelivery applies it in full. Because the version decides, the cart ends in the right state even when the broker delivers out of order (a redelivered old event after a newer one), which at-least-once delivery allows.

### "Delayed" messages in practice

* **Publisher side**: messages that could not be published stay `Pending` in `OutboxMessages` with `Attempts`, `NextAttemptAt` and `LastError`; a message that fails `MaxAttempts` times becomes `Poisoned` and needs a person (`SELECT * FROM OutboxMessages WHERE Status = 'Poisoned'`). Processed rows are kept a day for diagnostics, then deleted.
* **Listener side**: unprocessed messages wait in the subscription (TTL 1 hour in the emulator, which is its maximum; use days in Azure) and expired ones go to the dead-letter queue as well (`DeadLetteringOnMessageExpiration`). Dead-lettered messages can be inspected and resubmitted with Service Bus Explorer in the Azure portal.
* With `MaxConcurrentCalls` = 1 the listener handles one message at a time, so during the back-off of a failing message the next ones wait. This keeps changes of a product in order at the cost of throughput; the version check makes it safe to raise the value when needed.

## Configuration

Catalog (`src/CatalogService/CatalogService.Api/appsettings.json`):

```json
"Messaging": {
  "Transport": "InProcess",
  "AzureServiceBus": { "TopicName": "catalog-events", "EnableConsumer": false },
  "Outbox": { "PollingInterval": "00:00:02", "MaxAttempts": 1000, "RetryDelay": "00:00:01", "MaxRetryDelay": "00:05:00" }
}
```

Cart (`src/CartService/CartService.Api/appsettings.json`):

```json
"Messaging": {
  "Transport": "InProcess",
  "AzureServiceBus": {
    "TopicName": "catalog-events", "SubscriptionName": "cart-service",
    "MaxConcurrentCalls": 1, "RetryDelay": "00:00:01", "MaxRetryDelay": "00:00:20"
  }
}
```

With `InProcess` (default) both services run without a broker: the catalog stores and "publishes" its events inside its own process, where nobody listens, and the cart receives nothing. `AzureServiceBus` switches both to the broker; the connection string goes to user-secrets or an environment variable, never to git (in Azure: `FullyQualifiedNamespace` and managed identity, as in [6. Message broker](06-messaging.md#moving-to-azure)).

## Running it locally

1. Start the Service Bus emulator (see [6. Message broker](06-messaging.md#running-locally-with-the-emulator)). [`Config.json`](../../deploy/servicebus-emulator/Config.json) now also creates topic `catalog-events` with subscriptions `cart-service` and `cart-tests`; restart the emulator container if it was already running.
2. Create the outbox table in the catalog database:

   ```powershell
   dotnet ef database update --project src/CatalogService/CatalogService.Infrastructure
   ```

3. Put the emulator connection string into the user-secrets of both services:

   ```powershell
   $sb = "Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;"
   dotnet user-secrets set "Messaging:AzureServiceBus:ConnectionString" $sb --project src/CatalogService/CatalogService.Api
   dotnet user-secrets set "Messaging:AzureServiceBus:ConnectionString" $sb --project src/CartService/CartService.Api
   ```

4. Run both with the `http-servicebus` launch profile (catalog on port 5090, cart on 5100):

   ```powershell
   dotnet run --project src/CatalogService/CatalogService.Api --launch-profile http-servicebus
   dotnet run --project src/CartService/CartService.Api --launch-profile http-servicebus
   ```

5. Add product 7 to a cart (`POST http://localhost:5100/api/v1/carts/alice/items`), change it in the catalog (`PUT http://localhost:5090/api/v1/products/7`), and read the cart again: it shows the new name and price. The catalog log shows `Published ProductUpdated …`, the cart log `Product 7 version N applied to 1 cart(s)`.

## Tests

| Project / class | What it proves | Broker |
|-----------------|----------------|--------|
| `CatalogService.UnitTests` `ProductEventsTests` | an update raises `ProductChanged` only when a value changes, once per save | no |
| `CatalogService.IntegrationTests` `CatalogOutboxTests` | product and event in one SQL Server transaction; published right after the commit; nothing on a lost concurrency conflict; kept and retried while the broker is down; order kept after an outage; poisoned after `MaxAttempts` without blocking later events | no (recording bus) |
| `CatalogService.IntegrationTests` `CatalogApiPublishingTests` | `PUT` through the real API publishes before the response; during an outage the `PUT` succeeds and the background relay publishes once the broker is back | no |
| `CartService.UnitTests` `CartUpdateItemTests`, `ProductChangeHandlerTests` | the line gets new data and keeps its quantity; every cart with the product is updated, others are not; duplicates and late versions are skipped; invalid data changes nothing | no |
| `CartService.IntegrationTests` `ProductChangeRepositoryTests`, `ProductUpdatedListenerTests` | the LiteDB step is atomic (rollback of all carts and of the version), the version survives a restart, the listener registered in the Cart API changes what `GET /carts` returns | no |
| `Shop.Messaging.Tests` `PublishAndConsumeTests` | back-off before abandon, no abandon when the host stops during the back-off, back-off growth | no |
| `CatalogCart.EndToEndTests` | catalog change → outbox → Service Bus → Cart API → cart updated; several quick changes end in the last one; an event the cart can never apply is retried 5 times with back-off and lands in the dead-letter queue | yes, skipped unless `SHOP_SERVICEBUS_CONNECTION_STRING` is set |

```powershell
$env:SHOP_SERVICEBUS_CONNECTION_STRING = "Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;"
dotnet test
```

The catalog tests need SQL Server LocalDB (or `CATALOG_TEST_SERVER`), as before.

## Not done yet

* **Deleted products** stay in carts. A `ProductDeleted` event would follow the same path; what the cart should do with the line (remove it, or mark it unavailable) is a product decision.
* **Dead-letter monitoring**: an alert on the DLQ count of `cart-service` and a resubmit tool.
* **Stock (`amount`)** travels in the event but the cart does not use it yet.

---

Previous: [7. Transactional outbox](07-outbox.md) · Next: [9. Identity management](09-identity.md)
