<#
.SYNOPSIS
  Checks the role-based access of the running Catalog and Cart services with real Keycloak tokens:
  the same token of each user goes to both services.

.DESCRIPTION
  Start first: Keycloak (see docs/en/09-identity.md), the Catalog Service (http://localhost:5090) and the Cart Service
  (http://localhost:5100) with Catalog__BaseUrl=http://localhost:5090/ (see docs/en/10-authorization.md).

  Expected:
    Catalog  GET                     anonymous 401, customer 200, manager 200, admin 200
    Catalog  POST / PUT / DELETE     anonymous 401, customer 403, manager 403, admin 2xx
    Cart     every endpoint          anonymous 401, customer 2xx, manager 2xx
  The Cart Service log shows one "Access token for ..." line per request with the claims of the token.

.EXAMPLE
  ./deploy/keycloak/demo-authorization.ps1

  Requires PowerShell 7+. The users are local test values from restapiplus-realm.json.
#>
param(
    [string]$KeycloakUrl = 'http://localhost:8180',
    [string]$Realm = 'restapiplus',
    [string]$CatalogUrl = 'http://localhost:5090',
    [string]$CartUrl = 'http://localhost:5100'
)

$ErrorActionPreference = 'Stop'
$oidc = "$KeycloakUrl/realms/$Realm/protocol/openid-connect"
$script:failures = 0

function Get-AccessToken([string]$user, [string]$password) {
    (Invoke-RestMethod -Method Post "$oidc/token" -Body @{
        grant_type = 'password'; client_id = 'shop-client'; username = $user; password = $password; scope = 'openid'
    }).access_token
}

function Get-JwtPayload([string]$jwt) {
    $part = $jwt.Split('.')[1].Replace('-', '+').Replace('_', '/')
    switch ($part.Length % 4) { 2 { $part += '==' } 3 { $part += '=' } }
    [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($part)) | ConvertFrom-Json
}

# Sends one request and compares the status code with the expected one.
function Test-Call([string]$who, [string]$token, [string]$method, [string]$url, [int[]]$expected, $body = $null) {
    $headers = @{}
    if ($token) { $headers.Authorization = "Bearer $token" }
    $params = @{ Method = $method; Uri = $url; Headers = $headers; SkipHttpErrorCheck = $true; StatusCodeVariable = 'status' }
    if ($null -ne $body) { $params.Body = ($body | ConvertTo-Json -Compress); $params.ContentType = 'application/json' }
    $response = Invoke-RestMethod @params
    $ok = $expected -contains [int]$status
    if (-not $ok) { $script:failures++ }
    Write-Host ('{0,-4} {1,-9} {2,-6} {3,-55} {4}' -f ($(if ($ok) { 'ok' } else { 'FAIL' })), $who, $method, $url.Replace($CatalogUrl, 'catalog').Replace($CartUrl, 'cart'), $status) -ForegroundColor $(if ($ok) { 'Gray' } else { 'Red' })
    $response
}

$tokens = [ordered]@{
    anonymous = $null
    customer  = Get-AccessToken 'customer' 'Customer123!'
    manager   = Get-AccessToken 'manager' 'Manager123!'
    admin     = Get-AccessToken 'admin' 'Admin123!'
}

Write-Host "`nOne token per user, accepted by both services:" -ForegroundColor Cyan
foreach ($who in 'customer', 'manager', 'admin') {
    $claims = Get-JwtPayload $tokens[$who]
    "{0,-9} aud: {1}; roles: {2}; permissions: {3}" -f $who, (@($claims.aud) -join ', '), ($claims.roles -join ', '), ($claims.permissions -join ', ')
}

Write-Host "`nCatalog: the admin creates a category and a product" -ForegroundColor Cyan
$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 6)
$category = Test-Call admin $tokens.admin POST "$CatalogUrl/api/v1/categories" 201 @{ name = "Demo $suffix" }
$product = Test-Call admin $tokens.admin POST "$CatalogUrl/api/v1/products" 201 @{
    name = "Demo phone $suffix"; categoryId = $category.id; price = 499.99; amount = 10
}

Write-Host "`nCatalog: reading is open to every role, a token is required" -ForegroundColor Cyan
foreach ($who in $tokens.Keys) {
    $expected = if ($who -eq 'anonymous') { 401 } else { 200 }
    Test-Call $who $tokens[$who] GET "$CatalogUrl/api/v1/categories" $expected | Out-Null
    Test-Call $who $tokens[$who] GET "$CatalogUrl/api/v1/products/$($product.id)" $expected | Out-Null
}

Write-Host "`nCatalog: create, update and delete are for the admin only" -ForegroundColor Cyan
foreach ($who in 'anonymous', 'customer', 'manager') {
    $expected = if ($who -eq 'anonymous') { 401 } else { 403 }
    Test-Call $who $tokens[$who] POST "$CatalogUrl/api/v1/categories" $expected @{ name = "Not allowed $suffix" } | Out-Null
    Test-Call $who $tokens[$who] PUT "$CatalogUrl/api/v1/products/$($product.id)" $expected @{
        name = 'cheap'; categoryId = $category.id; price = 0.01; amount = 10 } | Out-Null
    Test-Call $who $tokens[$who] DELETE "$CatalogUrl/api/v1/products/$($product.id)" $expected | Out-Null
}
Test-Call admin $tokens.admin PUT "$CatalogUrl/api/v1/products/$($product.id)" 200 @{
    name = "Demo phone $suffix"; categoryId = $category.id; price = 449.99; amount = 10 } | Out-Null

Write-Host "`nCart: every endpoint is open to both roles (the cart asks the catalog with the caller's token)" -ForegroundColor Cyan
Test-Call anonymous $null GET "$CartUrl/api/v1/carts/demo-$suffix" 401 | Out-Null
foreach ($who in 'customer', 'manager') {
    $key = "$who-$suffix"
    $line = Test-Call $who $tokens[$who] POST "$CartUrl/api/v1/carts/$key/items" 200 @{ id = $product.id; name = 'x'; price = 0.01; quantity = 1 }
    Write-Host "     the catalog decided: $($line.name), $($line.price)"
    Test-Call $who $tokens[$who] GET "$CartUrl/api/v1/carts/$key" 200 | Out-Null
    Test-Call $who $tokens[$who] GET "$CartUrl/api/v2/carts/$key" 200 | Out-Null
    Test-Call $who $tokens[$who] DELETE "$CartUrl/api/v1/carts/$key/items/$($product.id)" 200 | Out-Null
}

Write-Host "`nClean up" -ForegroundColor Cyan
Test-Call admin $tokens.admin DELETE "$CatalogUrl/api/v1/categories/$($category.id)" 204 | Out-Null

if ($script:failures -gt 0) { Write-Host "`n$($script:failures) check(s) failed" -ForegroundColor Red; exit 1 }
Write-Host "`nAll checks passed" -ForegroundColor Green
