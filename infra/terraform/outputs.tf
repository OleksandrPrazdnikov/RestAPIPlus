output "gateway_url" {
  description = "API gateway (Swagger UI at /swagger)."
  value       = "http://localhost:${var.ports.gateway}"
}

output "catalog_url" {
  description = "Catalog Service (API reference at /scalar)."
  value       = "http://localhost:${var.ports.catalog}"
}

output "cart_url" {
  description = "Cart Service REST API (API reference at /scalar)."
  value       = "http://localhost:${var.ports.cart}"
}

output "cart_grpc_endpoint" {
  description = "Cart Service gRPC endpoint (HTTP/2 without TLS)."
  value       = "localhost:${var.ports.cart_grpc}"
}

output "keycloak_url" {
  description = "Keycloak (realm restapiplus)."
  value       = "http://localhost:${var.ports.keycloak}"
}

output "servicebus_health_url" {
  description = "Health endpoint of the Service Bus emulator."
  value       = "http://localhost:${var.ports.servicebus_h}/health"
}

output "health_urls" {
  description = "Health endpoints the smoke test calls."
  value = {
    gateway = "http://localhost:${var.ports.gateway}/health"
    catalog = "http://localhost:${var.ports.catalog}/health"
    cart    = "http://localhost:${var.ports.cart}/health"
  }
}

output "service_images" {
  description = "Images the services run."
  value       = local.service_image
}

output "mssql_sa_password" {
  description = "SA password of the SQL Server containers (terraform output -raw mssql_sa_password)."
  value       = local.mssql_sa_password
  sensitive   = true
}

output "keycloak_admin_password" {
  description = "Password of the Keycloak admin user (terraform output -raw keycloak_admin_password)."
  value       = local.keycloak_admin_password
  sensitive   = true
}
