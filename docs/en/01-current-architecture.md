# 1. Current architecture and its problems

## What the system looks like today

The task diagram shows four applications that serve different users:

| Application | Technology | Users | Purpose |
|-------------|------------|-------|---------|
| Warehouse App | WinForms desktop | warehouse staff | storage and delivery |
| BackOffice | ASP.NET MVC | office staff | order processing |
| Online Shop | ASP.NET MVC | customers | order placement |
| Mobile App Service | Web API | Couriers App, Customers App | mobile back end |

Each application contains its own **Authentication**, **Business Logic Layer (BLL)** and **Data Access Layer (DAL)**. All four talk to **one shared SQL database**, and a **3rd-party reporting service** reads the same database directly. Only the web UIs and the mobile API are reachable from the public network.

![Original task diagram](images/original-architecture.jpg)

*Figure 1. The original diagram from the task.*

## Where the problems are

The same system redrawn with the problem areas highlighted. Red rows are code that exists four times; numbered markers match the list below.

![Current architecture with problems marked](images/current-architecture-problems.svg)

*Figure 2. Current architecture with problem areas.*

### 1. The shared database is the integration layer

The applications do not call each other: they communicate by reading and writing the same tables. The database schema has silently become a public contract between five systems.

* A column rename for the Online Shop can break the Warehouse App, the BackOffice and the reporting vendor at the same time.
* Nobody owns the data, so nobody guarantees the business rules. Any application can set an order status or a stock quantity to any value.
* No application can be released independently; every schema change needs a coordinated release.

### 2. Authentication is implemented four times

Every application has its own login, so there are up to four user stores and four password policies.

* No single sign-on: a manager who works in both BackOffice and the Warehouse App has two accounts.
* Account lockout, MFA, password rules and audit logging differ between apps. The whole system is only as secure as the weakest of the four.
* Revoking access for a person who leaves the company means remembering to do it in four places.

### 3. Business logic and data access are duplicated

Rules such as "how is an order priced", "when can an order be cancelled" or "how much stock is available" are coded separately in each BLL.

* The copies drift apart. The shop may accept an order that the warehouse logic considers impossible.
* A bug fixed in one application stays alive in the other three.
* Every change costs four times as much to implement and test.

### 4. The desktop client connects to the database directly

The WinForms Warehouse App has a DAL, which means a connection string with write access lives on every warehouse workstation.

* Anyone with access to a workstation can extract the credentials and modify any table.
* The database port must be open to the whole warehouse network.
* Changing business logic means redeploying the desktop app to every machine.

### 5. 3rd-party reporting queries the production database

* Heavy analytical queries compete with customer orders for the same CPU, memory and locks.
* An external vendor sees every table, including customer personal data.
* The vendor depends on the internal schema, which makes the schema even harder to change.

### 6. Integration by polling tables, no events

When a customer places an order, the BackOffice and the warehouse find out by querying tables on a timer. This adds delays, creates race conditions (two orders reserving the last item) and makes it hard to add a new consumer of "order placed".

### 7. The database is a single point of failure

If the database is down or under maintenance, everything stops: the shop, the warehouse, couriers and reporting. It can only be scaled vertically, by buying a bigger server.

### 8. Public endpoints without a common gateway

The Online Shop, BackOffice web UI and the mobile API are each exposed on their own. TLS, WAF rules, rate limiting, CORS and API versioning are configured separately (or not at all) in every application.

### 9. No end-to-end monitoring

An order passes through the shop, the database, the BackOffice, the warehouse and a courier. Without correlation ids and distributed tracing there is no way to follow one order across these steps when something goes wrong.

---

Next: [2. Target architecture](02-target-architecture.md)
