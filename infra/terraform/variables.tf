variable "docker_host" {
  description = "Address of the Docker (or podman) API. Empty: DOCKER_HOST or the default socket."
  type        = string
  default     = ""
}

variable "environment" {
  description = "Name of the environment; prefixes the names of the containers, the network and the volumes."
  type        = string
  default     = "dev"
}

variable "image_registry" {
  description = "Registry and namespace of the service images, e.g. ghcr.io/<owner>. The local default matches docker-compose.yml."
  type        = string
  default     = "restapiplus"
}

variable "image_tag" {
  description = "Tag of the service images: the commit SHA in the CD pipeline, \"local\" for images built by docker compose."
  type        = string
  default     = "local"
}

variable "ports" {
  description = "Host ports of the published endpoints."
  type = object({
    gateway      = number
    catalog      = number
    cart         = number
    cart_grpc    = number
    keycloak     = number
    servicebus   = number
    servicebus_h = number
  })
  default = {
    gateway      = 5000
    catalog      = 5090
    cart         = 5100
    cart_grpc    = 5101
    keycloak     = 8180
    servicebus   = 5672
    servicebus_h = 5300
  }
}

variable "mssql_sa_password" {
  description = "SA password of both SQL Server containers. Empty: a random one is generated (see output). Never commit it: pass TF_VAR_mssql_sa_password or a GitHub secret."
  type        = string
  default     = ""
  sensitive   = true
}

variable "keycloak_admin_password" {
  description = "Password of the Keycloak admin console user \"admin\". Empty: a random one is generated."
  type        = string
  default     = ""
  sensitive   = true
}

variable "applicationinsights_connection_string" {
  description = "Optional Application Insights connection string for traces, metrics and logs. Empty: no telemetry leaves the containers."
  type        = string
  default     = ""
  sensitive   = true
}

variable "aspnetcore_environment" {
  description = "ASPNETCORE_ENVIRONMENT of the services. Development applies the Catalog migrations on start, like docker-compose.yml."
  type        = string
  default     = "Development"
}
