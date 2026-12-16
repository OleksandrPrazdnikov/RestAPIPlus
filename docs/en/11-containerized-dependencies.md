# 11. Containerized dependencies of the Catalog and Cart services

Everything the two services need from outside runs in containers made from **pre-built images**, described in one file, [`docker-compose.yml`](../../docker-compose.yml). Nothing has to be installed on the machine except Docker or Podman, the .NET SDK and PowerShell 7. Here the services themselves run with `dotnet run` or from the IDE; the same file can also run them in containers, see [12. The services in containers](12-containerized-services.md).

## The dependencies

| Dependency | Used by | Container | Image | Address on the host |
|------------|---------|-----------|-------|---------------------|
| SQL database: categories, products, outbox | Catalog | `catalog-sql` | `mcr.microsoft.com/mssql/server:2022-latest` | `127.0.0.1:1433` |
| NoSQL database: carts, applied product versions | Cart | `cart-mongo` | `mongo:8.0` | `127.0.0.1:27017` |
| Message broker: `ProductUpdated`, topic `catalog-events` | Catalog publishes, Cart listens | `servicebus-emulator` | `mcr.microsoft.com/azure-messaging/servicebus-emulator:latest` | `localhost:5672`, health `http://localhost:5300/health` |
| Storage of the emulator | the emulator only | `servicebus-sql` | `mcr.microsoft.com/mssql/server:2022-latest` | not published |
| Identity provider: access tokens, signing keys | both | `keycloak` | `quay.io/keycloak/keycloak:26.4` | `http://localhost:8180` |

The Cart Service also calls the Catalog Service over HTTP when `Catalog:BaseUrl` is set. That is our own service, not an external dependency.

## Decisions

* **Broker: the Service Bus emulator, not RabbitMQ.** The services already use Azure Service Bus with an outbox, retries and a dead-letter queue ([8. Catalog → Cart integration](08-catalog-cart-integration.md)). Its official emulator is a pre-built image that speaks the same protocol, so the code is the same locally and in Azure. RabbitMQ would mean a second transport to write and maintain.
* **MongoDB replaces LiteDB in the Cart Service.** LiteDB is a library that opens a file inside the process; there is no server to put in a container. MongoDB is a document database too, so a cart is still one document. Only `CartService.Infrastructure` changed.
* **MongoDB runs as a replica set of one node**, because it supports transactions only on a replica set, and a product change updates all carts and the remembered version in one transaction. The health check initiates the replica set on the first start.
* **One database server per service.** `catalog-sql` is separate from the SQL Server of the emulator, so either can be recreated without touching the other.
* **The databases listen on `127.0.0.1` only.** MongoDB has no authentication in this setup. Use `127.0.0.1` and not `localhost` in the SQL Server connection string: `localhost` can resolve to `::1` first, and the connection then fails.

## Running

```powershell
./scripts/start-dependencies.ps1

dotnet run --project src/CatalogService/CatalogService.Api   # http://localhost:5090/scalar
dotnet run --project src/CartService/CartService.Api         # http://localhost:5100/scalar
```

The script creates `.env` with a random SQL Server password when there is none, starts the containers of the dependencies (not of the services), waits until they are ready and puts the connection strings that contain a secret into the user-secrets of the services. It can be run again at any time. The first run also downloads the images.

By hand, the same is `docker compose up -d --wait catalog-sql cart-mongo servicebus-emulator keycloak` (or `podman compose ...`) and these settings:

| Setting | Service | Where it comes from |
|---------|---------|---------------------|
| `ConnectionStrings:Catalog` | Catalog | `appsettings.json` has the address without a password; the full string is in user-secrets |
| `ConnectionStrings:Cart` | Cart | `appsettings.json` (no secret in it) |
| `Messaging:Transport` = `AzureServiceBus` | both | `appsettings.Development.json` |
| `Messaging:AzureServiceBus:ConnectionString` | both | user-secrets |
| `Authentication:Authority` | both | `appsettings.json` |
| `Database:MigrateOnStartup` = `true` | Catalog | `appsettings.Development.json`: a new container has no database, so the service creates it and applies the migrations |

Every setting can be overridden by an environment variable with `__` instead of `:`, for example `ConnectionStrings__Cart`. To run without the broker set `Messaging__Transport=InProcess`; product changes then do not reach the carts.

Stop and clean up:

```powershell
docker compose down        # the data of both databases stays in the volumes
docker compose down -v     # deletes the data too
```

Delete the data of both services together. With a new catalog database and an old cart database, product ids start again at 1 while the cart remembers the versions of the old products, and it skips the new changes as late ones.

If a container cannot start because a port is taken, look for containers started earlier with `docker run` or `podman run` (`servicebus-emulator`, `restapiplus-keycloak`) and stop them. The password in `.env` is applied only when the volume of `catalog-sql` is created; after changing it run `docker compose down -v`.

## Concurrency in the cart repository

LiteDB was protected by a lock inside the process. MongoDB can be shared by several instances of the Cart Service, so the protection moved to the database:

* **One cart** (`UpdateAsync`): every document has a `Revision`. The new version is stored only if the revision is still the one that was read; otherwise the change is applied again to the newer cart.
* **All carts with a product** (`UpdateCartsWithItemAsync`): a transaction with snapshot isolation covers the carts and the product version. It is repeated when it conflicts with another write, and rolled back on any other error.

Carts from an existing `cart.db` file are not migrated.

## Tests

```powershell
docker compose up -d --wait cart-mongo
dotnet test
```

| Tests | Need | Use another server |
|-------|------|--------------------|
| `CartService.IntegrationTests` | `cart-mongo` | `CART_TEST_SERVER` |
| `CatalogService.IntegrationTests` | SQL Server LocalDB by default | `CATALOG_TEST_SERVER`, for example `catalog-sql`: `Data Source=127.0.0.1,1433;User ID=sa;Password=<MSSQL_SA_PASSWORD>;TrustServerCertificate=True;` |
| `CatalogCart.EndToEndTests` | all of the above and the emulator | skipped unless `SHOP_SERVICEBUS_CONNECTION_STRING` is set |

Each test creates a database of its own and drops it afterwards. The end-to-end tests use a separate topic, `catalog-events-tests`, so their events never reach a running Cart Service.

---

Previous: [10. Authorization](10-authorization.md) · Next: [12. The services in containers](12-containerized-services.md)
