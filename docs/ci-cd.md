# CI/CD: GitHub Actions and Terraform

Home Task 1 (CI with a branching strategy and branch protection) and Home Task 2 (CD with infrastructure as code).

| File | What it does |
|---|---|
| [.github/workflows/ci.yml](../.github/workflows/ci.yml) | CI: builds the services with code changes and runs their tests |
| [.github/workflows/cd.yml](../.github/workflows/cd.yml) | CD: images to GHCR, Terraform deploy to `dev`, smoke + end-to-end test |
| [infra/terraform](../infra/terraform) | IaC: network, volumes and containers of the whole stack (kreuzwerker/docker provider) |
| [infra/deploy-local.ps1](../infra/deploy-local.ps1) | The same deployment on this computer (Docker or podman) |

## Branching strategy: GitHub Flow

* `master` is always deployable; nobody pushes to it directly.
* Every change gets a short-lived branch from `master` (`feature/...`, or named after the task, e.g. `ci-cd-pipelines`).
* The branch goes back through a pull request. CI must be green (build + 100 % of the tests) before the PR can be merged.
* A merge to `master` runs CI on `master` once more and then CD deploys that commit.

Why GitHub Flow and not GitFlow: one deployable line, a single environment and small changes. Release and hotfix
branches of GitFlow would only add merges; trunk-based development without PRs would lose the review and the gate.

```mermaid
flowchart LR
    B[feature branch] -->|pull request| CI1[CI on the PR]
    CI1 -->|ci-success green| M[merge to master]
    M --> CI2[CI on master]
    CI2 -->|success| CD[CD: images -> GHCR -> Terraform deploy to dev -> tests]
```

## CI ([ci.yml](../.github/workflows/ci.yml))

### Triggers

| Event | Runs on | Purpose |
|---|---|---|
| `pull_request` to `master` (opened, synchronize, reopened) | the PR source branch (merged with `master` by GitHub) | gate before merge |
| `push` to `master` | `master`, i.e. after the PR is merged | verify the merged result, start CD |
| `workflow_dispatch` | any branch | manual run, by default of every service |

A newer run of the same PR cancels the older one (`concurrency`).

### Jobs

1. **changes** - [dorny/paths-filter](https://github.com/dorny/paths-filter) decides which services have code changes:

   | Matrix entry | Paths | Tests |
   |---|---|---|
   | `catalog` | `src/CatalogService/**`, `tests/CatalogService.*/**` | CatalogService.UnitTests, CatalogService.IntegrationTests |
   | `cart` | `src/CartService/**`, `src/CatalogService/CatalogService.Contracts/**`, `tests/CartService.*/**`, `samples/Cart.GrpcClient/**` | CartService.UnitTests, CartService.IntegrationTests |
   | `catalog-cart-e2e` | Catalog or Cart, `tests/CatalogCart.EndToEndTests/**` | CatalogCart.EndToEndTests |
   | `gateway` | `src/ApiGateway/**`, `tests/ApiGateway.Tests/**` | ApiGateway.Tests |
   | `shop` | `src/Shop.Api/**`, `src/Modules/**`, `tests/Shop.Tests/**` | Shop.Tests |
   | `messaging` | `src/Shop.Messaging.AzureServiceBus/**`, `tests/Shop.Messaging.Tests/**` | Shop.Messaging.Tests |

   Shared code marks several or all entries as changed: `Directory.Build.props`, `Directory.Packages.props`,
   `.editorconfig`, `*.slnx`, `src/Shop.Observability/**`, `tests/Shared/**` and `ci.yml` itself mark **all**;
   `src/ApiCommon`, `src/Shop.BuildingBlocks`, `src/Shop.Contracts`, `src/Shop.Messaging.AzureServiceBus` mark the
   services that use them.
2. **build-and-test** - a matrix job, one entry per changed service: `dotnet restore`, `dotnet build -c Release`
   (warnings and code-style violations are errors via `Directory.Build.props`), `dotnet test`. Any failed test fails
   the job; the TRX files are uploaded as the artifact `test-results-<service>`. .NET 10 SDK (`net10.0`).
   The integration tests need real databases, so the job starts throw-away containers on the runner's Docker engine
   first: SQL Server for `catalog` and `catalog-cart-e2e` (`CATALOG_TEST_SERVER`, random SA password per run) and a
   one-node MongoDB replica set for `cart` and `catalog-cart-e2e` (`CART_TEST_SERVER`). Tests that need Azure Service
   Bus run only when `SHOP_SERVICEBUS_CONNECTION_STRING` is set; otherwise xUnit reports them as skipped, not failed.
3. **ci-success** - runs always and sums up: green when every matrix entry passed, or when no service changed
   (only docs, for example); red when anything failed or was cancelled. **This is the one required status check**, so
   the rule does not have to change when services are added to the matrix.

## Branch protection of `master`

Rule: a pull request is required, the status check `ci-success` must pass on a branch that is up to date with `master`,
no direct pushes, no force pushes, no deletion.

### In the GitHub UI

*Settings -> Branches -> Add branch protection rule* (classic rules):

1. Branch name pattern: `master`.
2. **Require a pull request before merging** (required approvals: 0 for a one-person repository, 1+ for a team).
3. **Require status checks to pass before merging** -> **Require branches to be up to date before merging** ->
   search and add `ci-success`. (A check shows up in the search only after it has run once, e.g. on the first PR.)
4. **Do not allow bypassing the above settings** (optional: then admins cannot merge red PRs either).
5. Leave *Allow force pushes* and *Allow deletions* off. Save.

Or with rulesets: *Settings -> Rules -> Rulesets -> New branch ruleset*, target `master` (Default branch), rules
*Restrict deletions*, *Require a pull request before merging*, *Require status checks to pass* (`ci-success`,
*Require branches to be up to date*), *Block force pushes*; enforcement **Active**.

### With the REST API

```bash
gh api -X PUT repos/OleksandrPrazdnikov/RestAPIPlus/branches/master/protection \
  -H "Accept: application/vnd.github+json" --input - <<'EOF'
{
  "required_status_checks": { "strict": true, "contexts": ["ci-success"] },
  "enforce_admins": false,
  "required_pull_request_reviews": { "required_approving_review_count": 0 },
  "restrictions": null,
  "allow_force_pushes": false,
  "allow_deletions": false
}
EOF
```

Without `gh`: the same JSON with
`curl -X PUT -H "Authorization: Bearer <token with repo admin rights>" https://api.github.com/repos/OleksandrPrazdnikov/RestAPIPlus/branches/master/protection -d @protection.json`.

## CD ([cd.yml](../.github/workflows/cd.yml))

Starts when the **CI** workflow completed **successfully for a push to `master`** (`workflow_run`), so only merged,
green code is deployed; or by hand (`workflow_dispatch`).

1. **images** - builds the images of `api-gateway`, `catalog-service` and `cart-service` from their Dockerfiles
   (Buildx with the GitHub Actions cache) and pushes them to GHCR:
   `ghcr.io/<owner>/<service>:<commit sha>` and `:latest`. Uses the job's `GITHUB_TOKEN` (`packages: write`).
2. **deploy** (GitHub environment `dev`) - on the runner's Docker engine:
   `terraform fmt -check`, `init`, `validate`, `plan -out`, `apply` with `image_tag = <commit sha>`; every container
   with a health check must become healthy (`wait = true`). Then a smoke test (health endpoints of the gateway and
   both services, the Keycloak realm, Swagger, a gateway route) and the end-to-end check
   [scripts/test-compose.ps1](../scripts/test-compose.ps1) (Keycloak tokens and roles, catalog CRUD, carts, a product
   change that reaches the cart through Service Bus). Container logs are printed when a step fails.
   At the end `terraform destroy`: a GitHub-hosted runner is discarded after the job anyway.

Secrets of the `dev` environment (*Settings -> Environments -> dev*), all optional: `MSSQL_SA_PASSWORD`,
`KEYCLOAK_ADMIN_PASSWORD`, `APPLICATIONINSIGHTS_CONNECTION_STRING`. Without them Terraform generates random passwords
(`random_password`), so no secret is in the repository. The environment can also require a reviewer before deployment.

### A deployment that stays up

Register a [self-hosted runner](https://docs.github.com/actions/hosting-your-own-runners) on the machine that should
run the stack (with Docker), change `runs-on` of the `deploy` job to `self-hosted`, keep the Terraform state there
(or configure a remote backend), and run CD by hand with **keep = true**, or remove the `terraform destroy` step.
Every next deployment then only replaces the containers whose image tag changed.

## Terraform ([infra/terraform](../infra/terraform))

Provider [kreuzwerker/docker](https://registry.terraform.io/providers/kreuzwerker/docker/latest/docs): the stack of
`docker-compose.yml` as Terraform resources.

| Resource | What |
|---|---|
| `docker_network.shop` | network `restapiplus-<env>-network`; containers find each other by alias (`catalog-sql`, `keycloak`, ...) |
| `docker_volume.*` | data of the Catalog SQL Server and of MongoDB |
| `docker_image.*` | dependency images and the service images (`<image_registry>/<service>:<image_tag>`) |
| `docker_container.*` | `catalog-sql`, `servicebus-sql`, `servicebus-emulator`, `cart-mongo`, `keycloak`, `catalog-service`, `cart-service`, `api-gateway` with health checks and `depends_on` |
| `random_password.*` | SA and Keycloak admin passwords when none is given |

Configuration files (Keycloak realm, Service Bus emulator topics) are uploaded into the containers (`upload`), so the
engine may also be remote.

Variables: `docker_host`, `environment` (`dev`), `image_registry`, `image_tag`, `ports`, `mssql_sa_password`,
`keycloak_admin_password`, `applicationinsights_connection_string`, `aspnetcore_environment`.
Outputs: `gateway_url`, `catalog_url`, `cart_url`, `cart_grpc_endpoint`, `keycloak_url`, `servicebus_health_url`,
`health_urls`, `service_images`, and the sensitive `mssql_sa_password` / `keycloak_admin_password`.

### Locally

```powershell
podman compose down                    # the Terraform stack uses the same ports
./infra/deploy-local.ps1               # builds restapiplus/*:local, terraform apply, prints the URLs
./scripts/test-compose.ps1             # the end-to-end check
./infra/deploy-local.ps1 -Destroy      # removes containers, network and volumes
```

Requires Terraform 1.6+ and Docker or podman. With podman on Windows the script points the provider at the podman
machine pipe (`DOCKER_HOST=npipe:////./pipe/podman-machine-default`). Passwords come from `.env` when it exists.
State is local (`infra/terraform/terraform.tfstate`, ignored by git).

By hand:

```powershell
cd infra/terraform
terraform init
terraform apply -var image_registry=ghcr.io/oleksandrprazdnikov -var image_tag=<sha>
terraform output
terraform destroy
```
