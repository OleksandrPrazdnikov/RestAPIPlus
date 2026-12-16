# 12. The Catalog and Cart services in containers

[`docker-compose.yml`](../../docker-compose.yml) starts the whole system with one command: the Catalog and Cart services, built from this repository, and the dependencies from [11. Containerized dependencies](11-containerized-dependencies.md). Only Docker or Podman is needed; the .NET SDK is inside the build image.

## Running

```powershell
Copy-Item .env.example .env              # once, then set MSSQL_SA_PASSWORD; skip it when .env exists
docker compose up -d --build --wait      # or: podman compose up -d --build --wait
./scripts/test-compose.ps1               # checks the running system (PowerShell 7)
```

| Container | Address on the host | Address inside the compose network |
|-----------|---------------------|------------------------------------|
| `catalog-service` | `http://localhost:5090/scalar` | `http://catalog-service:8080` |
| `cart-service` | `http://localhost:5100/scalar` | `http://cart-service:8080` |
| `catalog-sql` | `127.0.0.1:1433` | `catalog-sql:1433` |
| `cart-mongo` | `127.0.0.1:27017` | `cart-mongo:27017` |
| `servicebus-emulator` | `localhost:5672` | `servicebus-emulator:5672` |
| `keycloak` | `http://localhost:8180` | `http://keycloak:8080` |

```powershell
docker compose logs -f catalog-service cart-service
docker compose up -d --build --wait cart-service    # rebuild one service after a code change
docker compose down                                 # add -v to delete the data of both databases
```

The host ports are the same as with `dotnet run`, so a service runs either in its container or on the host. To debug one of them from the IDE, start only the dependencies with `./scripts/start-dependencies.ps1`, or stop its container (`docker compose stop cart-service`).

## The images

Each service has a Dockerfile next to its API project: [Catalog](../../src/CatalogService/CatalogService.Api/Dockerfile), [Cart](../../src/CartService/CartService.Api/Dockerfile).

* **Two stages.** The SDK image restores and publishes, the final image has only the ASP.NET Core runtime and the published files.
* **The build context is the repository root**, because the services share projects (`ApiCommon`, `Shop.Messaging.AzureServiceBus`) and the build settings (`Directory.*.props`, `.editorconfig`). [`.dockerignore`](../../.dockerignore) lets in only these files and `src`, so `.env` never reaches an image.
* **Project files are copied before the code**, so packages are restored again only when a reference changes. A new project reference has to be added to the Dockerfile too.
* **The process runs as the non-root user** of the base image.

## How the containers find each other

Inside a container `localhost` is the container itself, so compose overrides the addresses from `appsettings.json` with environment variables that use the service names:

| Setting | Service | Value in compose |
|---------|---------|------------------|
| `ConnectionStrings__Catalog` | Catalog | server `catalog-sql,1433`, password from `.env` |
| `ConnectionStrings__Cart` | Cart | `mongodb://cart-mongo:27017/CartService?directConnection=true...` |
| `Catalog__BaseUrl` | Cart | `http://catalog-service:8080/`: name and price of an item come from the catalog |
| `Messaging__AzureServiceBus__ConnectionString` | both | `Endpoint=sb://servicebus-emulator;...` |
| `Authentication__Authority` | both | `http://keycloak:8080/realms/restapiplus` |

**One token issuer.** A client gets its token from `http://localhost:8180`, the services read the signing keys from `http://keycloak:8080`. By default Keycloak puts the address it was called by into the token and the metadata, and the services would reject every token because of the different issuer. `KC_HOSTNAME` fixes the issuer to `http://localhost:8180`, and `KC_HOSTNAME_BACKCHANNEL_DYNAMIC` still gives containers the key address they can reach.

## Start order

`depends_on` waits for the health checks: databases and Keycloak, then Catalog, then Cart. The Catalog Service applies its migrations before it starts to listen, so healthy also means that the schema is there. Both services answer `GET /health` without a token. It says that the process serves requests and does not check the dependencies, so an outage of the broker does not mark a service unhealthy.

The emulator has no health check in its image, so the services may start before it is ready. That is safe: the outbox of the catalog keeps the events, and the listener of the cart reconnects.

## What was tested

[`scripts/test-compose.ps1`](../../scripts/test-compose.ps1) checks the running system from the host and can be repeated at any time:

* both services and the emulator are healthy;
* [`demo-authorization.ps1`](../../deploy/keycloak/demo-authorization.ps1): tokens from Keycloak are accepted by both services, 401 and 403 where expected, create, read, update and delete in the catalog, carts that take name and price from the catalog;
* a product changed in the catalog gets its new name and price in the cart, through the outbox and Service Bus.

Checked by hand as well: the first start with empty volumes; a product changed while the emulator was stopped, followed by `down` and `up`: the data was still there and the change reached the cart after the restart. While the broker is down such a `PUT` succeeds but takes longer (about 17 seconds in this test), because the service tries to publish before it answers.

This setup is for local development: the Development environment, HTTP only, `sa` for the database and test users in Keycloak.

---

Previous: [11. Containerized dependencies](11-containerized-dependencies.md)
