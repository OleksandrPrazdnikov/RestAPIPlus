# API Gateway (Ocelot)

One entry point for the clients of the Catalog and Cart services: `src/ApiGateway`, an ASP.NET Core host with
[Ocelot](https://github.com/ThreeMammals/Ocelot) 25.0.3 and
[MMLib.SwaggerForOcelot](https://github.com/Burgyn/MMLib.SwaggerForOcelot) 11.0.0 (built for Ocelot 25 and .NET 10).

```
                      ┌──────────────────────── api-gateway :5000 ────────────────────────┐
 client ── Bearer ──► │ /catalog/api/...        ──────────────► catalog-service /api/...  │
                      │ /cart/api/...           ──────────────► cart-service    /api/...  │
                      │ /products/{id}/details  ─┬─ product ──► catalog /api/v1/products/{id}
                      │   (aggregate)            └─ properties► catalog /api/v1/products/{id}/properties
                      │ /swagger                 ◄── /openapi/v1.json, v2.json of both services
                      └───────────────────────────────────────────────────────────────────┘
```

The gateway does not check tokens. It passes the `Authorization` header on (also to both calls of the aggregate), and
each service validates the Keycloak token and decides (401, 403) as before. So there is one place where the rules live.

## Routes

| Gateway | Service | Methods |
|---------|---------|---------|
| `/catalog/api/{everything}` | Catalog `/api/{everything}` | GET, POST, PUT, PATCH, DELETE |
| `/cart/api/{everything}` | Cart `/api/{everything}` | GET, POST, PUT, PATCH, DELETE |
| `/catalog/api/v1/products/{id}` | Catalog, route key `product` | GET |
| `/catalog/api/v1/products/{id}/properties` | Catalog, route key `properties` | GET |
| `/products/{id}/details` | aggregate of `product` + `properties` | GET |
| `/swagger` | Swagger UI with the documents of both services | GET |
| `/health` | the gateway itself | GET |

The query string goes along unchanged (`/catalog/api/v1/products?categoryId=1&page=2`).

Configuration: [src/ApiGateway/ocelot.json](../../src/ApiGateway/ocelot.json). It names the services as `dotnet run` starts
them (`localhost:5090`, `localhost:5100`). In docker-compose the setting `DownstreamHosts` moves every route and Swagger
document to the containers (`localhost:5090` → `catalog-service:8080`), so the routes are written once
(see `DownstreamHosts.cs`).

## Aggregate: product details

`GET /products/{id}/details` calls both keyed routes in parallel and `ProductDetailsAggregator` (an Ocelot
`IDefinedAggregator`) joins them:

```json
{
  "product": { "id": 1, "name": "Galaxy", "price": 499.99, "categoryId": 1, "amount": 10, "links": [ ... ] },
  "properties": { "brand": "Samsung", "model": "S10", "color": "Prism Black", "storage": "128 GB", "sku": "SKU-000001" }
}
```

When the catalog refuses one of the calls, the gateway answers the same: 401 (with `WWW-Authenticate`) without a token,
404 for an unknown product. Ocelot's default aggregator would answer 200 with the error bodies inside.

The hypermedia links inside the product are the catalog's own (`/api/v1/...`), not the gateway's paths.

## Catalog changes for this task

* `GET /api/v{n}/products/{id}/properties`: the properties of a product as a dictionary of key/value pairs. The data is
  hardcoded (`ProductProperties` in the Application layer): one of a few sample sets picked by the id, plus `sku`.
  404 for an unknown product. The product links to it (`rel: properties`).
* Security: POST, PUT and DELETE of categories and products need the realm role `admin` (policy `AdminOnly`); 403 for
  any other role, 401 without a token. Reading still needs a valid token of any shop role, as in task 5.
  Keycloak has a new realm role `admin` (composite of `Manager`) and a test user `admin` / `Admin123!`.
  The `Manager` role alone can no longer change the catalog.
* Performance: the lists (`GET categories` v1 and v2, `GET products`) are kept in the ASP.NET Core output cache for one
  minute, one entry per path and query string (`CatalogListCachePolicy`). The built-in policy never caches requests with
  an `Authorization` header, and every catalog request has one; the lists are the same for every caller, so the custom
  policy caches them. The cache middleware runs after authorization, so a caller without a valid token still gets 401.
  Every successful change (POST, PUT, PATCH, DELETE) evicts the tag `catalog-lists` at once
  (`EvictCatalogListsFilter`), so nobody waits a minute for their own change. The lists also send
  `Cache-Control: private, max-age=60` for the client.

## Swagger

`http://localhost:5000/swagger` shows a drop-down with:

* Catalog Service API v1, v2 and Cart Service API v1, v2: the services' own OpenAPI documents (`/openapi/v{n}.json`),
  fetched and rewritten by SwaggerForOcelot to the gateway paths (`/catalog/api/v1/...`). Raw JSON:
  `/swagger/docs/v1/catalog`, `/swagger/docs/v2/catalog`, `/swagger/docs/v1/cart`, `/swagger/docs/v2/cart`.
* Gateway: the gateway's own document with the aggregate `/products/{id}/details` (response schema `ProductDetails`).
  JSON: `/swagger/docs/gateway/gateway`. SwaggerForOcelot can generate aggregate docs from the downstream documents
  (`GenerateDocsForAggregates`), but version 11 fails on the OpenAPI 3.1 documents of the services (Newtonsoft cannot
  create `IOpenApiSchema`), so `ProductDetailsDocumentFilter` describes the aggregate in the gateway's own document
  (`GenerateDocsDocsForGatewayItSelf`).

The service documents declare the Bearer scheme, so the UI has an *Authorize* button: paste an access token there.

## Run

Everything in containers:

```powershell
podman compose up -d --build --wait      # or docker compose
```

Or the services with `dotnet run` (dependencies from `./scripts/start-dependencies.ps1`):

```powershell
dotnet run --project src/CatalogService/CatalogService.Api   # :5090
$env:Catalog__BaseUrl = 'http://localhost:5090/'; dotnet run --project src/CartService/CartService.Api   # :5100
dotnet run --project src/ApiGateway                          # :5000
```

## Admin token

The tokens come from Keycloak (http://localhost:8180, realm `restapiplus`, public client `shop-client`):

```powershell
$token = (Invoke-RestMethod -Method Post http://localhost:8180/realms/restapiplus/protocol/openid-connect/token -Body @{
    grant_type = 'password'; client_id = 'shop-client'; username = 'admin'; password = 'Admin123!'; scope = 'openid' }).access_token
Invoke-RestMethod http://localhost:5000/products/1/details -Headers @{ Authorization = "Bearer $token" }
```

Users: `admin` / `Admin123!` (roles admin, Manager), `manager` / `Manager123!`, `customer` / `Customer123!`. The access
token lives 5 minutes. Local test values only.

## Tests

* `tests/ApiGateway.Tests`: the gateway with its real `ocelot.json` in front of fake services on free ports: routing,
  query string and `Authorization` passed on, 401 from the service, the aggregate (200, 404, 401) and the Swagger documents
  (paths rewritten, aggregate documented in the gateway document).
* `tests/CatalogService.IntegrationTests`: `CatalogAuthorizationTests` (401 without a token, 403 for `StoreCustomer` and
  `Manager`, 2xx for `admin`), `CatalogPropertiesAndCachingTests` (properties, 404, a product added behind the API's back
  is not seen until a change through the API evicts the cache, a separate entry per query string, `Cache-Control`).
