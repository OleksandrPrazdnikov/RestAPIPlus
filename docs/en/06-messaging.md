# 6. Message broker: Azure Service Bus

The modules exchange integration events (`OrderPlaced`, `StockReserved`, `StockReservationFailed`, `OrderConfirmed`, `OrderCancelled`, `ShipmentDelivered`). Until now they went through an in-process bus. This page describes how the same events go through **Azure Service Bus**, how to run it locally without an Azure subscription, and how to switch between the two.

## Why Azure Service Bus

| Need | How Service Bus covers it |
|------|---------------------------|
| One event, several independent consumers (Warehouse, Reporting, a future notification service) | **Topic** with one **subscription** per consumer |
| No lost events when a consumer is down | Messages wait in the subscription until they are completed |
| Retries for transient errors, a place for poison messages | Lock + abandon, `MaxDeliveryCount`, built-in **dead-letter queue** |
| No duplicates when the publisher retries | **Duplicate detection** by `MessageId` (we use the event id) |
| No secrets in production | Managed identity (`DefaultAzureCredential`) instead of SAS keys |
| Local development without the cloud | Official **Service Bus emulator** in Docker |
| Fits the stack | Managed PaaS on Azure, first-party .NET SDK `Azure.Messaging.ServiceBus` |

RabbitMQ was the main alternative. It is a good broker too, but would need hosting and operations of our own in Azure, while Service Bus is managed and integrates with Entra ID.

## How it fits into the code

```
Shop.BuildingBlocks             IEventBus, IIntegrationEventConsumer<T>, InProcessEventBus (default)
Shop.Messaging.AzureServiceBus  the Service Bus transport behind the same interfaces
  AzureServiceBusEventBus         publisher: IEventBus -> topic "shop-events"
  AzureServiceBusConsumer         hosted consumer: subscription "shop-api" -> module handlers
  IntegrationEventSerializer      event <-> ServiceBusMessage (JSON body, Subject = event name, MessageId = event id)
  IntegrationEventTypeRegistry    event name <-> CLR type, built from Shop.Contracts
  IntegrationEventDispatcher      calls every IIntegrationEventConsumer<T> in a new DI scope
```

The modules did not change: they still depend only on `IEventBus` and `IIntegrationEventConsumer<T>`. `Program.cs` calls `AddShopMessaging(configuration, typeof(OrderPlaced).Assembly)`, which reads `Messaging:Transport`:

* `InProcess` (default): nothing changes, events are dispatched synchronously.
* `AzureServiceBus`: `IEventBus` is replaced with the publisher, and the hosted consumer starts.

### Message format

| Field | Value |
|-------|-------|
| Body | event as JSON (camelCase), for example `{"orderId":"…","customerId":"alice","lines":[…],"total":25.0,"eventId":"…","occurredAt":"…"}` |
| `Subject` | event name, `OrderPlaced` |
| `MessageId` | `EventId`, used by duplicate detection |
| `ContentType` | `application/json` |
| Application properties | `EventType`, `OccurredAt` |

### What happens to a received message

| Case | Action |
|------|--------|
| All handlers succeeded | `Complete` |
| A handler threw | wait `RetryDelay` (doubling per delivery), then `Abandon`: the message is delivered again; after `MaxDeliveryCount` (5) attempts the broker moves it to the dead-letter queue |
| Unknown event type or broken JSON | dead-lettered at once with reason `InvalidIntegrationEvent`, because a retry cannot help |
| Host is stopping | nothing; the lock expires and the message is delivered again |

Delivery is **at least once**. This is safe because every handler is idempotent (see [Order flow](03-order-flow.md#why-events-and-not-direct-calls)).

### What changes for clients

With the in-process bus `POST /api/orders` answers with the final status (`Reserved` or `Cancelled`). With Service Bus the reservation is asynchronous: the answer is `Placed`, and a moment later `GET /api/orders/{id}` shows `Reserved` or `Cancelled`. Clients should poll the order (or later get a push notification).

## Configuration

`src/Shop.Api/appsettings.json`:

```json
"Messaging": {
  "Transport": "InProcess",
  "AzureServiceBus": {
    "TopicName": "shop-events",
    "SubscriptionName": "shop-api",
    "MaxConcurrentCalls": 1
  }
}
```

| Key | Meaning |
|-----|---------|
| `Messaging:Transport` | `InProcess` or `AzureServiceBus` |
| `Messaging:AzureServiceBus:ConnectionString` | SAS connection string. **Only in user-secrets or environment variables**, never in git |
| `Messaging:AzureServiceBus:FullyQualifiedNamespace` | `<name>.servicebus.windows.net`; used when there is no connection string, authenticates with `DefaultAzureCredential` (managed identity in Azure, `az login` or Visual Studio locally) |
| `TopicName`, `SubscriptionName` | entities to use |
| `MaxConcurrentCalls` | parallel handlers; 1 keeps events in order for the in-memory stores |
| `EnableConsumer` | `false` for a host that only publishes |
| `RetryDelay`, `MaxRetryDelay` | back-off before a failed message is abandoned: 1 s doubling up to 20 s by default; keep it below the subscription's lock duration |

Options are validated at start-up: a missing connection setting stops the app with a clear message.

## Running locally with the emulator

Requirements: Docker Desktop or Podman with compose; about 2 GB of free memory for SQL Server, which the emulator uses for storage.

1. Create `.env` (ignored by git) and set a strong password for the emulator's SQL Server:

   ```powershell
   Copy-Item .env.example .env
   ```

2. Start the emulator. It creates the topic `shop-events` with subscriptions `shop-api` and `shop-tests` from [`deploy/servicebus-emulator/Config.json`](../../deploy/servicebus-emulator/Config.json):

   ```powershell
   docker compose up -d servicebus-emulator
   ```

   Ready when `http://localhost:5300/health` returns `"status":"healthy"`.

3. Put the emulator connection string into user-secrets (its key is a public placeholder, but connection strings always live outside git):

   ```powershell
   dotnet user-secrets set "Messaging:AzureServiceBus:ConnectionString" "Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;" --project src/Shop.Api
   ```

4. Run the API with the `http-servicebus` launch profile, which sets `Messaging__Transport=AzureServiceBus`:

   ```powershell
   dotnet run --project src/Shop.Api --launch-profile http-servicebus
   ```

   The log shows `Listening to Service Bus topic shop-events, subscription shop-api`, and every event appears as `Published …` and `Handled …`.

Emulator limits worth knowing: message TTL at most 1 hour, duplicate detection window at most 5 minutes, no management API (entities come only from `Config.json`).

## Tests

| Project | What it checks | Broker needed |
|---------|----------------|---------------|
| `tests/Shop.Messaging.Tests` | registry, serializer round trip, publisher, dispatcher, consumer complete / abandon / dead-letter, DI registration and options validation | no (`ServiceBusModelFactory` and NSubstitute) |
| `tests/Shop.Tests` (`ServiceBusOrderFlowTests`) | the whole order flow through a real broker, subscription `shop-tests` | yes, skipped unless `SHOP_SERVICEBUS_CONNECTION_STRING` is set |

```powershell
$env:SHOP_SERVICEBUS_CONNECTION_STRING = "Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;"
dotnet test tests/Shop.Tests
```

The other tests always use the in-process bus, so `dotnet test` stays green without Docker.

## Moving to Azure

Nothing in the code changes. Create a namespace (Standard tier or higher, topics need it), topic `shop-events` with duplicate detection on and subscription `shop-api`, give the API's managed identity the **Azure Service Bus Data Sender** and **Data Receiver** roles, and set `Messaging:AzureServiceBus:FullyQualifiedNamespace` (see `appsettings.Production.json`).

## Next steps

* **Outbox for Warehouse and Reporting** once they get a database. Ordering already has one: [7. Transactional outbox](07-outbox.md).
* **One subscription per module** with SQL filters on `Subject`, when modules become separate services. The Catalog and Cart services already have their own topic `catalog-events`: [8. Catalog → Cart integration](08-catalog-cart-integration.md).
* **Dead-letter monitoring**: an alert on the DLQ message count and a tool to resubmit messages.
* **Tracing**: the SDK already emits OpenTelemetry activities (`Azure.Messaging.ServiceBus`); add the exporter.

---

Previous: [5. Migration plan and improvements](05-migration-and-improvements.md) · Next: [7. Transactional outbox](07-outbox.md)
