# 9. Identity management: Keycloak

The services need one place that knows the users, their roles and what each role may do, and that issues tokens the APIs can trust without a shared database. For that the repository uses **Keycloak**, an open-source identity and access management server (OpenID Connect and OAuth 2.0). It runs locally in a container, and its whole configuration (roles, permissions, clients, test users, token lifetimes) is one file in the repository that Keycloak imports on start: [deploy/keycloak/restapiplus-realm.json](../../deploy/keycloak/restapiplus-realm.json).

```
user ── username + password ──► Keycloak, realm restapiplus ── access token (JWT, 5 min) ──► Catalog API
                                  roles:        Manager, StoreCustomer        + refresh token (30 min)     checks the signature with the
                                  permissions:  Read, Create, Update, Delete                                 realm keys (JWKS), iss, aud, exp,
                                  clients:      shop-client, catalog-api                                    or asks Keycloak (introspection)
```

## Why Keycloak

| Option | Why not chosen |
|--------|----------------|
| Duende IdentityServer | Needs its own ASP.NET Core host and code for users, roles and clients; free only under a revenue limit (community licence). |
| IdentityServer4 | Out of support since 2022, no security fixes. |
| Cloud IMS (Microsoft Entra ID, Auth0) | Needs an account and a tenant, can't be started from the repository. |
| **Keycloak** | One container, configuration as a file in the repository, standard OIDC endpoints that ASP.NET Core `JwtBearer` works with as is. |

## Roles and permissions

The permissions belong to the API that enforces them, so they are **client roles of `catalog-api`**: `Read`, `Create`, `Update`, `Delete`. The roles are **realm roles** that are composites of those permissions. A user gets a role, never a permission directly.

| Role (realm role) | Permissions (client roles of `catalog-api`) | Test user |
|-------------------|---------------------------------------------|-----------|
| `Manager` | `Read`, `Create`, `Update`, `Delete` | `manager` / `Manager123!` |
| `StoreCustomer` | `Read` | `customer` / `Customer123!` |

Two flat claims are added to every token, so an API doesn't need Keycloak-specific parsing:

```json
{
  "iss": "http://localhost:8180/realms/restapiplus",
  "aud": "catalog-api",
  "azp": "shop-client",
  "preferred_username": "customer",
  "roles": ["StoreCustomer"],
  "permissions": ["Read"]
}
```

The standard Keycloak claims `realm_access.roles` and `resource_access.catalog-api.roles` carry the same values.

## Clients

| Client | Type | Purpose |
|--------|------|---------|
| `shop-client` | public (no secret) | The front ends (Online Shop, BackOffice) sign users in through it. Authorization code flow with PKCE (S256) for real front ends; the password grant is enabled for local testing only. Its mappers add the `aud: catalog-api`, `roles` and `permissions` claims. |
| `catalog-api` | confidential (secret `catalog-api-dev-secret`) | The resource server. Owns the permissions; signs in to the introspection endpoint with its secret. No user flows. |
| `cart-api` | confidential (secret `cart-api-dev-secret`) | The second resource server, added in part 2: the Cart Service accepts the same tokens, so `shop-client` adds `cart-api` to `aud` as well. |

## Tokens

| Setting | Value | Effect |
|---------|-------|--------|
| Access token lifetime | 5 min | A stolen token is useful only briefly; the client refreshes it. |
| Refresh token / session idle | 30 min | Without activity the user signs in again. |
| Session max | 10 h | Refreshing can't extend a session forever. |
| Refresh token rotation | on, reuse 0 | Every refresh returns a new refresh token, and the old one is rejected (`invalid_grant`). A leaked refresh token that is used after the owner's refresh is detected. |

## Running it

```powershell
docker compose up -d keycloak        # or: podman compose up -d keycloak
```

Without compose (for example Podman on Windows, where `podman compose` can't reach the engine), from the repository root:

```powershell
podman run -d --name restapiplus-keycloak -p 8180:8080 `
  -e KC_BOOTSTRAP_ADMIN_USERNAME=admin -e KC_BOOTSTRAP_ADMIN_PASSWORD=admin `
  -v "${PWD}/deploy/keycloak/restapiplus-realm.json:/opt/keycloak/data/import/restapiplus-realm.json:ro" `
  quay.io/keycloak/keycloak:26.4 start-dev --import-realm
```

Keycloak is ready after about 20 seconds when `http://localhost:8180/realms/restapiplus/.well-known/openid-configuration` answers. The admin console is `http://localhost:8180/admin` (`admin` / `admin`, realm **restapiplus**). The import skips a realm that already exists, so after editing the realm file remove the container (`podman rm -f restapiplus-keycloak`) and start it again. Port 8180 is used because 8080 is often taken.

`start-dev` keeps data in the container and allows HTTP. In production Keycloak runs with `start`, HTTPS, a real database and a hostname; the realm file then stays the source for roles and clients, and the test users and secrets are not imported.

## The flows

Endpoints, all under `http://localhost:8180/realms/restapiplus/protocol/openid-connect`:

| Step | Endpoint | Who calls it |
|------|----------|--------------|
| Issue a token | `POST /token`, `grant_type=password` (or `authorization_code`) | the client |
| Validate locally | `GET /certs` (JWKS), then check signature, `iss`, `aud`, `exp` | the API, keys cached |
| Validate at Keycloak | `POST /token/introspect` with `catalog-api` credentials | the API, when it must know about revocation at once |
| Refresh | `POST /token`, `grant_type=refresh_token` | the client, before the access token expires |
| Revoke (log out) | `POST /revoke` with the refresh token | the client |

All of them, ready to send, are in [deploy/keycloak/keycloak.http](../../deploy/keycloak/keycloak.http). The script [deploy/keycloak/demo.ps1](../../deploy/keycloak/demo.ps1) (PowerShell 7) runs them end to end and checks the results:

```powershell
./deploy/keycloak/demo.ps1                                         # Manager
./deploy/keycloak/demo.ps1 -User customer -Password 'Customer123!' # Store customer
```

Output for the store customer, shortened:

```
1. Issue a token for 'customer'          roles: StoreCustomer, permissions: Read, aud: catalog-api
2a. Validate locally                     Signature: True, Issuer: True, Audience: True, NotExpired: True
2b. Validate at Keycloak                 active: True, username: customer, permissions: Read
2c. A tampered token is rejected         local signature valid: False, introspection active: False
3. Refresh                               new access and refresh tokens; the old refresh token: invalid_grant
4. Revoke                                introspection of the access token after revoke, active: False
```

Step 2c changes the token's `permissions` to all four and keeps the original signature: both checks reject it, which is why an API may trust the claims only after checking the signature.

### Local or remote validation

* **Local (JWKS)** is what an API does by default (ASP.NET Core `AddJwtBearer` with `Authority` set to the realm URL downloads and caches the keys). No call to Keycloak per request, but a revoked token stays valid until it expires, at most 5 minutes.
* **Introspection** asks Keycloak about every token, so revocation takes effect at once, at the cost of a network call. It fits rare, sensitive operations.

## Next

[10. Authorization in the Catalog and Cart services](10-authorization.md) connects both services to this realm: `JwtBearer` with the realm as authority, one token for both services (`aud` = `catalog-api`, `cart-api`), the Manager role for changes in the catalog, both roles in the cart, and a middleware that logs the token's claims.

---

Previous: [8. Catalog → Cart integration](08-catalog-cart-integration.md) · Next: [10. Authorization](10-authorization.md) · Back to [contents](README.md)
