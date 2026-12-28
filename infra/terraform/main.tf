# The Catalog and Cart services, the API gateway and their dependencies as Docker containers: the same stack as
# docker-compose.yml, provisioned with Terraform (Home Task 2). See docs/ci-cd.md.

locals {
  prefix = "restapiplus-${var.environment}"

  mssql_sa_password       = var.mssql_sa_password != "" ? var.mssql_sa_password : random_password.mssql_sa.result
  keycloak_admin_password = var.keycloak_admin_password != "" ? var.keycloak_admin_password : random_password.keycloak_admin.result

  service_image = {
    gateway = "${var.image_registry}/api-gateway:${var.image_tag}"
    catalog = "${var.image_registry}/catalog-service:${var.image_tag}"
    cart    = "${var.image_registry}/cart-service:${var.image_tag}"
  }

  telemetry_env = [
    "APPLICATIONINSIGHTS_CONNECTION_STRING=${var.applicationinsights_connection_string}",
  ]

  # Settings both services share. Containers reach each other by network alias and container port.
  service_env = concat(local.telemetry_env, [
    "ASPNETCORE_ENVIRONMENT=${var.aspnetcore_environment}",
    "Messaging__Transport=AzureServiceBus",
    # The key of the emulator is a fixed public placeholder.
    "Messaging__AzureServiceBus__ConnectionString=Endpoint=sb://servicebus-emulator;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;",
    "Authentication__Authority=http://keycloak:8080/realms/restapiplus",
  ])

  # The .NET runtime image has bash but no curl.
  http_health_test = [
    "CMD", "bash", "-c",
    "exec 3<>/dev/tcp/127.0.0.1/8080; printf 'GET /health HTTP/1.0\\r\\n\\r\\n' >&3; read -r _ status _ <&3; [ \"$status\" = 200 ]",
  ]

  sql_health_test = [
    "CMD-SHELL",
    "/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P \"$MSSQL_SA_PASSWORD\" -b -Q \"SELECT 1\"",
  ]

  sql_env = [
    "ACCEPT_EULA=Y",
    "MSSQL_SA_PASSWORD=${local.mssql_sa_password}",
    "MSSQL_PID=Developer",
    "MSSQL_MEMORY_LIMIT_MB=2048",
  ]
}

# Secrets are generated when none is given, so nothing secret lives in the repository.
resource "random_password" "mssql_sa" {
  length           = 20
  min_upper        = 2
  min_lower        = 2
  min_numeric      = 2
  min_special      = 2
  override_special = "!#%*-_"
}

resource "random_password" "keycloak_admin" {
  length  = 20
  special = false
}

# ---------------------------------------------------------------------------------------------------------------------
# Network and volumes
# ---------------------------------------------------------------------------------------------------------------------

resource "docker_network" "shop" {
  name = "${local.prefix}-network"
}

resource "docker_volume" "catalog_sql" {
  name = "${local.prefix}-catalog-sql-data"
}

resource "docker_volume" "cart_mongo" {
  name = "${local.prefix}-cart-mongo-data"
}

resource "docker_volume" "cart_mongo_config" {
  name = "${local.prefix}-cart-mongo-config"
}

# ---------------------------------------------------------------------------------------------------------------------
# Images. Dependencies come from public registries; the service images are built by the CD pipeline (GHCR, tagged with
# the commit SHA) or locally by docker compose (restapiplus/*:local). An image already present is not pulled again.
# ---------------------------------------------------------------------------------------------------------------------

resource "docker_image" "mssql" {
  name         = "mcr.microsoft.com/mssql/server:2022-latest"
  keep_locally = true
}

resource "docker_image" "mongo" {
  name         = "docker.io/library/mongo:8.0"
  keep_locally = true
}

resource "docker_image" "servicebus_emulator" {
  name         = "mcr.microsoft.com/azure-messaging/servicebus-emulator:latest"
  keep_locally = true
}

resource "docker_image" "keycloak" {
  name         = "quay.io/keycloak/keycloak:26.4"
  keep_locally = true
}

resource "docker_image" "service" {
  for_each     = local.service_image
  name         = each.value
  keep_locally = true
}

# ---------------------------------------------------------------------------------------------------------------------
# Dependencies
# ---------------------------------------------------------------------------------------------------------------------

resource "docker_container" "catalog_sql" {
  name    = "${local.prefix}-catalog-sql"
  image   = docker_image.mssql.image_id
  restart = "unless-stopped"
  env     = local.sql_env

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["catalog-sql"]
  }

  volumes {
    volume_name    = docker_volume.catalog_sql.name
    container_path = "/var/opt/mssql"
  }

  healthcheck {
    test         = local.sql_health_test
    interval     = "10s"
    timeout      = "5s"
    retries      = 20
    start_period = "20s"
  }

  wait         = true
  wait_timeout = 300
}

# Storage of the Service Bus emulator, not published.
resource "docker_container" "servicebus_sql" {
  name    = "${local.prefix}-servicebus-sql"
  image   = docker_image.mssql.image_id
  restart = "unless-stopped"
  env     = local.sql_env

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["servicebus-sql"]
  }

  healthcheck {
    test         = local.sql_health_test
    interval     = "10s"
    timeout      = "5s"
    retries      = 20
    start_period = "20s"
  }

  wait         = true
  wait_timeout = 300
}

resource "docker_container" "servicebus_emulator" {
  name    = "${local.prefix}-servicebus-emulator"
  image   = docker_image.servicebus_emulator.image_id
  restart = "unless-stopped"

  env = [
    "SQL_SERVER=servicebus-sql",
    "MSSQL_SA_PASSWORD=${local.mssql_sa_password}",
    "ACCEPT_EULA=Y",
    "SQL_WAIT_INTERVAL=15",
  ]

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["servicebus-emulator"]
  }

  ports {
    internal = 5672
    external = var.ports.servicebus
  }

  ports {
    internal = 5300
    external = var.ports.servicebus_h
  }

  # Topics and subscriptions of the services; copied into the container, so a remote engine works as well.
  upload {
    file    = "/ServiceBus_Emulator/ConfigFiles/Config.json"
    content = file("${path.module}/../../deploy/servicebus-emulator/Config.json")
  }

  # The image has no shell and no health check: the services retry until the broker answers.
  depends_on = [docker_container.servicebus_sql]
}

# A replica set of one node (transactions need one). The health check initiates it and passes once the node is primary.
resource "docker_container" "cart_mongo" {
  name    = "${local.prefix}-cart-mongo"
  image   = docker_image.mongo.image_id
  restart = "unless-stopped"
  command = ["mongod", "--replSet", "rs0", "--bind_ip_all", "--wiredTigerCacheSizeGB", "0.25"]

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["cart-mongo"]
  }

  volumes {
    volume_name    = docker_volume.cart_mongo.name
    container_path = "/data/db"
  }

  volumes {
    volume_name    = docker_volume.cart_mongo_config.name
    container_path = "/data/configdb"
  }

  healthcheck {
    test = [
      "CMD", "mongosh", "--quiet", "--eval",
      "try { rs.status() } catch { rs.initiate({ _id: 'rs0', members: [{ _id: 0, host: 'localhost:27017' }] }) }; if (!db.hello().isWritablePrimary) { quit(1) }",
    ]
    interval     = "10s"
    timeout      = "10s"
    retries      = 12
    start_period = "10s"
  }

  wait         = true
  wait_timeout = 180
}

# Realm "restapiplus" (roles, clients, test users) is imported on start.
resource "docker_container" "keycloak" {
  name    = "${local.prefix}-keycloak"
  image   = docker_image.keycloak.image_id
  restart = "unless-stopped"
  command = ["start-dev", "--import-realm"]

  env = [
    "KC_BOOTSTRAP_ADMIN_USERNAME=admin",
    "KC_BOOTSTRAP_ADMIN_PASSWORD=${local.keycloak_admin_password}",
    "KC_HEALTH_ENABLED=true",
    # One issuer for host and containers, see docker-compose.yml.
    "KC_HOSTNAME=http://localhost:${var.ports.keycloak}",
    "KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true",
  ]

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["keycloak"]
  }

  ports {
    internal = 8080
    external = var.ports.keycloak
  }

  upload {
    file    = "/opt/keycloak/data/import/restapiplus-realm.json"
    content = file("${path.module}/../../deploy/keycloak/restapiplus-realm.json")
  }

  healthcheck {
    test = [
      "CMD", "bash", "-c",
      "exec 3<>/dev/tcp/127.0.0.1/9000; printf 'GET /health/ready HTTP/1.0\\r\\n\\r\\n' >&3; read -r _ status _ <&3; [ \"$status\" = 200 ]",
    ]
    interval     = "10s"
    timeout      = "5s"
    retries      = 30
    start_period = "20s"
  }

  wait         = true
  wait_timeout = 400
}

# ---------------------------------------------------------------------------------------------------------------------
# Services
# ---------------------------------------------------------------------------------------------------------------------

# Creates its database and applies the migrations before it listens, so healthy means the schema is there.
resource "docker_container" "catalog" {
  name    = "${local.prefix}-catalog-service"
  image   = docker_image.service["catalog"].image_id
  restart = "unless-stopped"

  env = concat(local.service_env, [
    "ConnectionStrings__Catalog=Data Source=catalog-sql,1433;Initial Catalog=CatalogService;User ID=sa;Password=\"${local.mssql_sa_password}\";Encrypt=True;TrustServerCertificate=True;",
    "Database__MigrateOnStartup=true",
  ])

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["catalog-service"]
  }

  ports {
    internal = 8080
    external = var.ports.catalog
  }

  healthcheck {
    test         = local.http_health_test
    interval     = "10s"
    timeout      = "5s"
    retries      = 12
    start_period = "20s"
  }

  wait         = true
  wait_timeout = 300

  depends_on = [
    docker_container.catalog_sql,
    docker_container.keycloak,
    docker_container.servicebus_emulator,
  ]
}

resource "docker_container" "cart" {
  name    = "${local.prefix}-cart-service"
  image   = docker_image.service["cart"].image_id
  restart = "unless-stopped"

  env = concat(local.service_env, [
    "ConnectionStrings__Cart=mongodb://cart-mongo:27017/CartService?directConnection=true&serverSelectionTimeoutMS=5000",
    "Catalog__BaseUrl=http://catalog-service:8080/",
  ])

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["cart-service"]
  }

  ports {
    internal = 8080
    external = var.ports.cart
  }

  # gRPC (h2c), not behind the gateway.
  ports {
    internal = 8081
    external = var.ports.cart_grpc
  }

  healthcheck {
    test         = local.http_health_test
    interval     = "10s"
    timeout      = "5s"
    retries      = 12
    start_period = "20s"
  }

  wait         = true
  wait_timeout = 300

  depends_on = [
    docker_container.cart_mongo,
    docker_container.catalog,
    docker_container.keycloak,
    docker_container.servicebus_emulator,
  ]
}

# Ocelot in front of both services. ocelot.json names them as "dotnet run" starts them; DownstreamHosts maps them here.
resource "docker_container" "gateway" {
  name    = "${local.prefix}-api-gateway"
  image   = docker_image.service["gateway"].image_id
  restart = "unless-stopped"

  env = concat(local.telemetry_env, [
    "ASPNETCORE_ENVIRONMENT=${var.aspnetcore_environment}",
    "DownstreamHosts__0__From=localhost:5090",
    "DownstreamHosts__0__To=catalog-service:8080",
    "DownstreamHosts__1__From=localhost:5100",
    "DownstreamHosts__1__To=cart-service:8080",
  ])

  networks_advanced {
    name    = docker_network.shop.id
    aliases = ["api-gateway"]
  }

  ports {
    internal = 8080
    external = var.ports.gateway
  }

  healthcheck {
    test         = local.http_health_test
    interval     = "10s"
    timeout      = "5s"
    retries      = 12
    start_period = "20s"
  }

  wait         = true
  wait_timeout = 180

  depends_on = [docker_container.catalog, docker_container.cart]
}
