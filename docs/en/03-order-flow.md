# 3. Order flow

This page follows one order through the system, from the customer's tap in the app to delivery. It is exactly the scenario covered by the end-to-end test `Order_goes_from_online_shop_through_back_office_and_warehouse_to_courier`.

![Order flow sequence](images/order-flow.svg)

*Figure 5. One order across the modules. Solid arrows are HTTP calls from clients, dashed purple arrows are integration events between modules.*

## Step by step

1. **The customer places an order.** The Online Shop or the Customers App sends `POST /api/orders` with product ids, quantities and a delivery address. The customer id is taken from the JWT, not from the request body. Prices are taken from the Catalog, not from the client, so a client cannot change the price.
2. **Ordering publishes `OrderPlaced`.** The order is saved with status `Placed`.
3. **Warehouse reserves stock.** It reserves all lines at once or none of them, under one lock, so two orders can never sell the same last item. It answers with `StockReserved`, or with `StockReservationFailed` if something is missing.
4. **The customer gets the answer.** `201 Created` with status `Reserved`, or `Cancelled` with the reason when stock was not available.
5. **Back office confirms.** A staff member calls `POST /api/backoffice/orders/{id}/confirm` (or `/reject`, which cancels the order and releases the reservation).
6. **Ordering publishes `OrderConfirmed`.** Warehouse takes the reserved items off the shelf and creates a shipment ready for pickup.
7. **Reporting** adds the order total to the day's revenue.
8. **A courier picks the shipment up** in the Couriers App: `POST /api/courier/shipments/{id}/pickup`.
9. **The courier delivers it**: `POST /api/courier/shipments/{id}/deliver`. Only the courier who picked it up can deliver it.
10. **Warehouse publishes `ShipmentDelivered`**, and Ordering marks the order `Delivered`. The customer now sees the final status.
11. **Reporting** counts the delivery.

## Order status rules

All status rules live in one class, the `Order` aggregate in the Ordering module. Before, every BLL had its own copy of these rules.

![Order state machine](images/order-states.svg)

*Figure 6. Allowed order status transitions. Anything else, for example confirming an order twice, returns `409 Conflict`.*

## What happens when something goes wrong

| Situation | Result |
|-----------|--------|
| Not enough stock | order is created as `Cancelled` with the reason "Not enough stock for product ..." |
| Empty order or missing address | `400 Bad Request` with a problem details body |
| Confirming an already confirmed order | `409 Conflict` |
| A customer opens another customer's order | `404 Not Found` (the order's existence is not revealed) |
| A customer calls a back-office endpoint | `403 Forbidden` |
| No token | `401 Unauthorized` |
| More than 100 requests in 10 seconds from one user or IP | `429 Too Many Requests` |

## Why events and not direct calls

Ordering does not call Warehouse directly. It announces "an order was placed" and whoever is interested reacts. This means:

* Ordering does not need to know that Warehouse and Reporting exist. A new consumer, for example a notification service that sends an email, is added without touching Ordering.
* Every handler is **idempotent**: if the same event arrives twice (normal for message brokers), nothing is reserved or counted twice.

By default the events are dispatched in-process; with `Messaging:Transport = AzureServiceBus` they travel through an Azure Service Bus topic and steps 3 and 4 become asynchronous (the order is answered as `Placed` and becomes `Reserved` a moment later). See [6. Message broker](06-messaging.md).

---

Previous: [2. Target architecture](02-target-architecture.md) · Next: [4. Code walkthrough](04-code-walkthrough.md)
