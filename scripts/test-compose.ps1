<#
.SYNOPSIS
  Checks the running compose stack (docker-compose.yml) from the outside, the way a client uses it.

.DESCRIPTION
  1. Both services and the Service Bus emulator report healthy.
  2. deploy/keycloak/demo-authorization.ps1: Keycloak tokens, roles, CRUD in the catalog, carts that ask the catalog.
  3. A product changed in the catalog reaches a cart through the outbox and Service Bus.
  The script deletes the products, categories and cart lines it creates. Exit code 1 when a check fails.

.EXAMPLE
  docker compose up -d --build --wait
  ./scripts/test-compose.ps1

  Requires PowerShell 7+. See docs/en/12-containerized-services.md.
#>
param(
    [string]$KeycloakUrl = 'http://localhost:8180',
    [string]$CatalogUrl = 'http://localhost:5090',
    [string]$CartUrl = 'http://localhost:5100',
    [string]$EmulatorUrl = 'http://localhost:5300',
    [int]$TimeoutSeconds = 90
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

# Repeats the check until it returns a value or the time is up.
function Wait-For([string]$what, [scriptblock]$check) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ($true) {
        try { $result = & $check } catch { $result = $null; Write-Verbose "$what`: $_" }
        if ($result) { Write-Host "ok   $what"; return $result }
        if ((Get-Date) -gt $deadline) { throw "FAIL $what (waited $TimeoutSeconds s)" }
        Start-Sleep -Milliseconds 500
    }
}

Write-Host "`nHealth" -ForegroundColor Cyan
Wait-For 'catalog-service' { (Invoke-RestMethod "$CatalogUrl/health" -TimeoutSec 5) -eq 'Healthy' } | Out-Null
Wait-For 'cart-service' { (Invoke-RestMethod "$CartUrl/health" -TimeoutSec 5) -eq 'Healthy' } | Out-Null
Wait-For 'servicebus-emulator' { (Invoke-RestMethod "$EmulatorUrl/health" -TimeoutSec 5).status -eq 'healthy' } | Out-Null

& (Join-Path $root 'deploy/keycloak/demo-authorization.ps1') -KeycloakUrl $KeycloakUrl -CatalogUrl $CatalogUrl -CartUrl $CartUrl
if ($LASTEXITCODE) { exit 1 }

Write-Host "`nCatalog -> Service Bus -> Cart" -ForegroundColor Cyan
$token = (Invoke-RestMethod -Method Post "$KeycloakUrl/realms/restapiplus/protocol/openid-connect/token" -Body @{
        grant_type = 'password'; client_id = 'shop-client'; username = 'manager'; password = 'Manager123!'; scope = 'openid'
    }).access_token
function Invoke-Api([string]$method, [string]$url, $body = $null) {
    $params = @{ Method = $method; Uri = $url; Headers = @{ Authorization = "Bearer $token" } }
    if ($null -ne $body) { $params.Body = ($body | ConvertTo-Json -Compress); $params.ContentType = 'application/json' }
    Invoke-RestMethod @params
}

$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 6)
$cart = "$CartUrl/api/v1/carts/compose-$suffix"
$category = Invoke-Api POST "$CatalogUrl/api/v1/categories" @{ name = "Compose $suffix" }
try {
    $product = Invoke-Api POST "$CatalogUrl/api/v1/products" @{ name = "Phone $suffix"; categoryId = $category.id; price = 100; amount = 5 }
    Invoke-Api POST "$cart/items" @{ id = $product.id; name = 'x'; price = 1; quantity = 2 } | Out-Null
    Invoke-Api PUT "$CatalogUrl/api/v1/products/$($product.id)" @{ name = "Phone $suffix v2"; categoryId = $category.id; price = 80; amount = 5 } | Out-Null
    $line = Wait-For 'the cart has the new name and price' {
        (Invoke-Api GET $cart).items | Where-Object { $_.name -eq "Phone $suffix v2" -and $_.price -eq 80 -and $_.quantity -eq 2 }
    }
    Write-Host "     $($line.name), $($line.price) x $($line.quantity)"
    Invoke-Api DELETE "$cart/items/$($product.id)" | Out-Null
}
finally {
    Invoke-Api DELETE "$CatalogUrl/api/v1/categories/$($category.id)" | Out-Null
}

Write-Host "`nThe compose stack works" -ForegroundColor Green
