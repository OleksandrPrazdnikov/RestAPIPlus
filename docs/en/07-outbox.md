# 7. Transactional outbox

With a message broker a new problem appears: a module saves its data and then sends an event, and these are two separate operations. If the process crashes, or the broker is unreachable, between them, the order exists but nobody ever hears about it: Warehouse never reserves the stock. The **transactional outbox** removes that gap.

## The idea

1. The module saves its data **and** the events it wants to publish in **one local transaction**, into its own database. Either both are stored or neither is.
2. A dispatcher reads the stored events (the "outbox"), publishes them through the transport and marks them processed.
3. If publishing fails, or the process dies before step 2, the events are still in the outbox. The background relay publishes them later, also right after the next start.

![Outbox](images/outbox.svg)

*Figure 7. The order and its event are committed together; publishing happens afterwards and is retried until it succeeds.*

## Where it is used

The **Ordering** module now keeps its orders in its own LiteDB database (`App_Data/ordering.db`, setting `Ordering:Database`). The same file holds the `outbox` collection.

| Use case | Order change | Event written to the outbox in the same transaction |
|----------|--------------|------------------------------------------------------|
| `POST /api/orders` | new order, `Placed` | `OrderPlaced` |
| `POST /api/backoffice/orders/{id}/confirm` | `Reserved` → `Confirmed` | `OrderConfirmed` |
| `POST /api/backoffice/orders/{id}/reject` | → `Cancelled` | `OrderCancelled` |
| `StockReservationFailed` received | `Placed` → `Cancelled` | `OrderCancelled` |
| `StockReserved`, `ShipmentDelivered` received | status only | none |

Warehouse and Reporting still keep their state in memory and publish directly: an outbox only makes sense next to durable data. They get the same treatment when they get a database.

## How it works in the code

```
Shop.BuildingBlocks/Outbox
  OutboxMessage           stored event: id, type name, JSON payload, status, attempts, next attempt, last error
  IOutboxStore            what the dispatcher needs from a module's outbox
  LiteDbOutboxStore       outbox as a LiteDB collection; Add() is called inside the module's transaction
  OutboxDispatcher        publishes pending messages through IEventBus (in-process or Service Bus) and records the result
  OutboxRelayService      hosted service: on start and every PollingInterval runs the dispatcher, cleans old messages
Shop.Ordering
  OrderStore              Add/Update: order + events in one LiteDB transaction (BeginTrans/Commit/Rollback)
  OrderingService         saves, then asks the dispatcher to publish right away
```

`OrderStore.Update(id, change)` loads the order, applies the change (the domain rules may throw), and saves the order with the events the change returns. A broken rule (for example confirming an order twice) throws before anything is written, so neither the order nor an event changes.

After the commit `OrderingService` calls `OutboxDispatcher.TryDispatchAsync`, so in the normal case the event is published within the same request. With the in-process transport this keeps the old behaviour: the answer to `POST /api/orders` is already `Reserved` or `Cancelled`.

### Delivery rules

| Situation | What happens |
|-----------|--------------|
| Published | message marked `Processed`; deleted after `RetainProcessedFor` (1 day) |
| Transport or handler failed | `Pending`, `Attempts + 1`, next attempt after 1 s, 2 s, 4 s … up to 5 min |
| `MaxAttempts` (10) reached | `Poisoned`: not retried any more, logged as an error, kept for a person to look at |
| Unknown event type or broken payload | `Poisoned` at once, a retry cannot help |
| Process crashed after commit | the relay publishes the message on the next start |
| Process crashed after publishing, before `Processed` was saved | the message is published again. Service Bus drops the duplicate by `MessageId` (= event id) within its duplicate detection window, and the handlers are idempotent anyway |

**Order is kept.** Messages of one outbox are published oldest first. When one fails, the dispatcher stops and later messages wait behind it, so `OrderCancelled` can never overtake the `OrderPlaced` of the same order. Only one dispatch per outbox runs at a time; a dispatch started from inside a handler of the same outbox (in-process transport) is left to the running loop.

## Configuration

```json
"Messaging": {
  "Outbox": {
    "PollingInterval": "00:00:01",
    "BatchSize": 50,
    "MaxAttempts": 10,
    "RetryDelay": "00:00:01",
    "MaxRetryDelay": "00:05:00",
    "RetainProcessedFor": "1.00:00:00"
  }
},
"Ordering": {
  "Database": "Filename=App_Data/ordering.db"
}
```

All values have defaults, nothing has to be set. `Ordering:Database` is a LiteDB connection string; without it the file is `App_Data/ordering.db` under the API's content root (ignored by git). Tests use `:memory:`.

## Tests

`tests/Shop.Tests/OutboxTests.cs`:

| Test | Proves |
|------|--------|
| `Order_and_its_event_are_stored_together` | the event lands in the outbox with the order, nothing is published yet |
| `Neither_order_nor_event_is_stored_when_the_outbox_write_fails` | a failing outbox write rolls the order back |
| `Nothing_is_stored_when_the_change_breaks_a_business_rule` | no half-written state on a domain error |
| `Dispatcher_publishes_in_order_and_marks_messages_processed` | order of events, `Processed` status, nothing published twice |
| `Failed_publish_is_retried_later_without_letting_newer_events_overtake_it` | back-off and ordering |
| `Message_is_poisoned_after_max_attempts_and_the_rest_moves_on` | poison handling |
| `Unknown_event_type_is_poisoned_at_once` | unpublishable messages do not block the outbox |
| `Event_survives_a_crash_between_commit_and_publish` | a LiteDB file is closed after commit and reopened; the event is still published |
| `OutboxRelayTests.Relay_publishes_an_event_left_in_the_outbox` | in the running API the background relay publishes an event nobody dispatched, and Warehouse reserves the stock |

The order flow tests (`OrderFlowTests`, and `ServiceBusOrderFlowTests` against the emulator) run unchanged on top of the outbox.

## Limits

* LiteDB is an embedded, single-process database: one API instance owns the file. With several instances the module moves to SQL Server, and the outbox becomes a table in the same database (the dispatcher and the rules stay the same; claiming messages then needs a row lock or a lease).
* The **inbox** side (remembering processed event ids on the consumer) is not added: handlers are idempotent by checking the current status, which is enough for these events.

---

Previous: [6. Message broker](06-messaging.md) · Next: [8. Catalog → Cart integration](08-catalog-cart-integration.md)
