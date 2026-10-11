# 2. Target architecture

## The idea in one paragraph

Business logic and data access move out of the four client applications into **one back end**, split into **modules** that each own their data. Every client (web, mobile, desktop) becomes a thin UI that calls this back end over HTTPS. Users sign in once, at **one identity provider**. Modules talk to each other through **integration events**, never through each other's tables. Reporting gets its own data, built from those events, so nobody runs reports on the production database.

![Target architecture](images/target-architecture.svg)

*Figure 3. Target architecture.*

## Building blocks

### Identity Provider (single sign-on)

One OpenID Connect / OAuth 2.0 server, for example **Keycloak**, **Microsoft Entra ID** or **Duende IdentityServer**.

* Every client signs users in through it and receives a JWT access token.
* The back end does not store passwords. It only validates the token signature and reads the user's **roles**: `customer`, `courier`, `backoffice`, `warehouse`, `reporting`.
* MFA, lockout, password policy and audit are configured once, for everybody.

This replaces the four Authentication layers (problem 2).

### Shop back end with four modules

| Module | Owns | Used by |
|--------|------|---------|
| **Catalog** | products, prices | Online Shop, Customers App, BackOffice |
| **Ordering** | orders and their status | Online Shop, Customers App, BackOffice |
| **Warehouse** | stock, reservations, shipments | Warehouse App, Couriers App |
| **Reporting** | sales read model | 3rd-party reporting |

Rules for modules:

* A module has its **own database or schema**. No module reads another module's tables.
* Modules communicate through **integration events** (`OrderPlaced`, `StockReserved`, `OrderConfirmed`, ...) or through a small **query contract** (Ordering asks Catalog for a price).
* Each business rule lives in exactly one place. For example, all order status rules are inside the `Order` class of the Ordering module.

This removes the duplicated BLL/DAL (problem 3) and the shared database (problems 1, 6, 7).

### Thin clients

* **Online Shop** and **BackOffice** keep their UI (MVC/Razor pages or an SPA) but delete their BLL and DAL.
* **Warehouse App** (WinForms) keeps its screens and calls the HTTP API. There is no database connection string on workstations any more (problem 4).
* **Couriers App** and **Customers App** call the same API through the gateway.

### API Gateway / BFF

One entry point in the DMZ for everything that comes from the public network, for example **YARP** or **Azure API Management**. It handles TLS, WAF rules, rate limiting, routing and API versions in one place (problem 8). A BFF (backend-for-frontend) can shape responses for mobile clients.

### Separate reporting data

The Reporting module listens to events and builds a reporting database. The 3rd-party service reads only that database (or a reporting API): no load on the production database and no access to personal data (problem 5). A data warehouse fed by the same events or by change data capture is the next step when reports grow.

### Observability

All modules export logs, metrics and traces with **OpenTelemetry**, so one order can be followed from the mobile app to delivery (problem 9).

## Why a modular monolith first, and not microservices straight away

The team today has one database and four copies of the logic. Jumping straight to ten microservices would add network calls, distributed transactions, a broker, service discovery and many deployments at once.

A **modular monolith** gets most of the benefit with a fraction of the risk:

* one deployable unit and one CI pipeline;
* hard boundaries between modules (separate assemblies, `internal` types, own data);
* communication through an event bus interface that can later be backed by a real broker.

When a module needs to scale independently (for example Ordering during a sale), it can be extracted into its own service without rewriting its logic. Figure 4 shows what changes.

![Module communication today and after extraction](images/module-communication.svg)

*Figure 4. Today modules exchange events in-process. After extraction the same events go through a message broker; a transactional outbox stores the order and the event in one database transaction, so an event is never lost.*

## How the target addresses each problem

| # | Problem | Solution |
|---|---------|----------|
| 1 | Shared database as integration | each module owns its data; integration through events |
| 2 | Four authentication implementations | one identity provider, JWT + roles |
| 3 | Duplicated BLL/DAL | business logic only in back-end modules |
| 4 | Desktop app talks to the database | WinForms calls the HTTP API |
| 5 | Reporting on production | reporting database built from events |
| 6 | Polling tables | integration events (`OrderPlaced`, ...) |
| 7 | Single database, single point of failure | separate databases per module, scaled independently |
| 8 | No common entry point | API gateway with TLS, WAF and rate limiting |
| 9 | No end-to-end monitoring | OpenTelemetry traces across modules |

---

Previous: [1. Current architecture](01-current-architecture.md) · Next: [3. Order flow](03-order-flow.md)
