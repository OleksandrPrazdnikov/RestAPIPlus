# 10. Authorization in the Catalog and Cart services

> **Changed in [13. API Gateway](13-api-gateway.md):** creating, changing and deleting in the catalog now need the realm role `admin` (policy `AdminOnly`, user `admin` / `Admin123!`); the `Manager` role alone gets 403. The rest of this page describes task 5 as it was.

Part 1 ([9. Identity management](09-identity.md)) set up Keycloak: the realm `restapiplus`, the roles `Manager` and `StoreCustomer`, and the tokens. This part makes the two services use them.

| Service | Endpoints | Manager | StoreCustomer | No token |
|---------|-----------|---------|---------------|----------|
| Catalog | every `GET` (root, categories, products) | ✔ | ✔ | 401 |
| Catalog | `POST`, `PUT`, `DELETE` of categories and products | ✔ | 403 | 401 |
| Cart | every endpoint (`GET` cart, add item, remove item) | ✔ | ✔ | 401 |

The OpenAPI documents (`/openapi/v1.json`, `/openapi/v2.json`) and the `/scalar` page stay open, so a developer can read the API before signing in.

```
user ── password ──► Keycloak (realm restapiplus, client shop-client)
                          │ one access token: iss = http://localhost:8180/realms/restapiplus
                          │                   aud = [catalog-api, cart-api], roles = [Manager | StoreCustomer]
            ┌─────────────┴──────────────┐
            ▼                            ▼
   Catalog Service (5090)         Cart Service (5100) ── AccessTokenLoggingMiddleware: logs the claims
   aud must contain catalog-api   aud must contain cart-api
   GET: any valid token           every endpoint: Manager or StoreCustomer
   POST/PUT/DELETE: Manager       │
            ▲                     │ asks the catalog for name and price
            └──── same token ─────┘ (Authorization header passed on)
```

## One token for both services

Both services validate the token the same way: signature with the realm keys, issuer, expiry, and audience. The audience is the only difference: each service checks that its own name is in `aud`. So the client `shop-client` has two audience mappers, and every token it issues carries both names:

```json
{
  "iss": "http://localhost:8180/realms/restapiplus",
  "aud": ["catalog-api", "cart-api"],
  "azp": "shop-client",
  "preferred_username": "customer",
  "roles": ["StoreCustomer"],
  "permissions": ["Read"]
}
```

The realm file has a client for each API, `catalog-api` and `cart-api`. They are resource servers: no user signs in through them, their secrets are only for the introspection endpoint. A token issued for some other API (an `aud` without the service's name) is rejected with 401, even when its signature is valid.

Because the user's token is valid at the catalog too, the Cart Service passes it on when it asks the catalog for a product's name and price (`ForwardAccessTokenHandler` in ApiCommon). The catalog sees the same user and applies the same rules; no service account is needed.

## Configuration

Both services read the section `Authentication` of `appsettings.json`:

```json
"Authentication": {
  "Authority": "http://localhost:8180/realms/restapiplus",
  "Audience": "catalog-api",
  "RequireHttpsMetadata": false
}
```

`Audience` is `cart-api` in the Cart Service. `RequireHttpsMetadata: false` is only for the local Keycloak on HTTP; in production the authority is HTTPS and the setting is removed. Like every setting, it can be overridden with an environment variable, for example `Authentication__Authority`.

## The code

The shared part is in `src/ApiCommon`:

* `ServiceAuthenticationExtensions.AddServiceAuthentication` registers `JwtBearer` with `Authority` and `Audience` from the configuration. The keys and the issuer come from the realm's `.well-known/openid-configuration` and are cached, so there is no call to Keycloak per request. `MapInboundClaims = false` keeps the claim names of the token, and `RoleClaimType = "roles"` makes `User.IsInRole("Manager")` and `RequireRole` read the flat `roles` claim of the realm.
* Two policies: `ShopUser` (role `Manager` or `StoreCustomer`) and `ManagerOnly` (role `Manager`). The **fallback policy** requires an authenticated user, so an endpoint without an attribute is never open by accident.
* `UseServiceApi` runs `UseAuthentication`, then optional middleware that needs the user, then `UseAuthorization`. The OpenAPI documents and `/scalar` are mapped with `AllowAnonymous`, and the documents declare the `Bearer` security scheme, so the Scalar page has a field for the token.

Catalog Service: the `POST`, `PUT` and `DELETE` actions of `CategoriesController` and `ProductsController` have `[Authorize(Policy = Policies.ManagerOnly)]`. The `GET` actions have no attribute: the fallback policy lets any valid token through, whatever its role.

Cart Service: `CartsController` has `[Authorize(Policy = Policies.ShopUser)]`, so both roles reach every endpoint, and a valid token without either role gets 403.

## Token logging middleware

`src/CartService/CartService.Api/Middleware/AccessTokenLoggingMiddleware.cs` runs after authentication, so it only reports a token whose signature, issuer, audience and lifetime were checked. For each request it writes one line with the details of the identity:

```
info: CartService.Api.Middleware.AccessTokenLoggingMiddleware[1]
      Access token for POST /api/v1/carts/customer-8b1f8f/items: sub=5b7035c9-2068-4bda-9877-7f706384f80f, user=customer,
      email=customer@restapiplus.local, client=shop-client, issuer=http://localhost:8180/realms/restapiplus,
      audience=[catalog-api, cart-api], roles=[StoreCustomer], permissions=[Read], scope=openid email profile,
      session=5a6c4245-2b31-696b-a7f6-c8d587d4fa46, token id=onrtro:5962b75c-..., issued=2026-12-03T14:56:59+00:00,
      expires=2026-12-03T15:01:59+00:00 (in 297 s)
```

A request whose `Authorization` header holds a token that failed validation is logged as a warning; a request without a token is logged at `Debug`. The token itself (and its signature) is **never** written: a log line with the token could be replayed by anyone who reads the log until the token expires. The fields are structured (`{UserName}`, `{Roles}`, ...), so a log store can filter by them.

## Trying it

1. Keycloak and the other containers (see [11. Containerized dependencies](11-containerized-dependencies.md)). The import skips an existing realm, so after a change of the realm file recreate the container with `docker compose up -d --force-recreate keycloak`:

   ```powershell
   ./scripts/start-dependencies.ps1
   ```

2. The services, each in its own terminal (the catalog creates its database on start):

   ```powershell
   dotnet run --project src/CatalogService/CatalogService.Api --launch-profile http
   $env:Catalog__BaseUrl = 'http://localhost:5090/'; dotnet run --project src/CartService/CartService.Api --launch-profile http
   ```

3. The check script, with real tokens of both users:

   ```powershell
   ./deploy/keycloak/demo-authorization.ps1
   ```

   ```
   customer  aud: catalog-api, cart-api; roles: StoreCustomer; permissions: Read
   manager   aud: catalog-api, cart-api; roles: Manager; permissions: Delete, Read, Create, Update

   Catalog: reading is open to every role, a token is required
   ok   anonymous GET    catalog/api/v1/categories        401
   ok   customer  GET    catalog/api/v1/categories        200
   ok   manager   GET    catalog/api/v1/categories        200
   Catalog: create, update and delete are for the Manager only
   ok   customer  POST   catalog/api/v1/categories        403
   ok   customer  PUT    catalog/api/v1/products/53       403
   ok   customer  DELETE catalog/api/v1/products/53       403
   ok   manager   PUT    catalog/api/v1/products/53       200
   Cart: every endpoint is open to both roles
   ok   anonymous GET    cart/api/v1/carts/demo-ffe728    401
   ok   customer  POST   cart/api/v1/carts/customer-.../items  200
   ok   manager   POST   cart/api/v1/carts/manager-.../items   200
   ...
   All checks passed
   ```

The `.http` files of both services start with a sign-in request and send its token with every call.

## Tests

The integration tests keep the real `JwtBearer` validation and swap only the key and the issuer for test ones (`tests/Shared/TestJwt.cs`), so the claim mapping and the policies are tested as they run in production:

* `CatalogAuthorizationTests`: 401 without a token, with a forged signature and with a token for another API; reading for both roles; 403 for every change by a StoreCustomer (and nothing changes); changes by a Manager; open documentation.
* `CartAuthorizationTests`: every endpoint for both roles, 401 without a token, 403 without a shop role, and the middleware's log line has the claims and not the token.
* `CartApiCatalogTests.AddItem_PassesTheCallersAccessTokenOnToTheCatalog`: the catalog receives the caller's token.

---

Previous: [9. Identity management: Keycloak](09-identity.md) · Next: [11. Containerized dependencies](11-containerized-dependencies.md)
