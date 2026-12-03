<#
.SYNOPSIS
  Walks through the identity flows against the local Keycloak realm "restapiplus":
  issue a token, validate it (locally by signature and remotely by introspection), refresh it, revoke it.

.EXAMPLE
  ./deploy/keycloak/demo.ps1                       # as the Manager
  ./deploy/keycloak/demo.ps1 -User customer -Password 'Customer123!'

  Requires PowerShell 7+. The users and secrets are local test values from restapiplus-realm.json.
#>
param(
    [string]$KeycloakUrl = 'http://localhost:8180',
    [string]$Realm = 'restapiplus',
    [string]$User = 'manager',
    [string]$Password = 'Manager123!',
    [string]$ClientId = 'shop-client',
    [string]$ApiClientId = 'catalog-api',
    [string]$ApiClientSecret = 'catalog-api-dev-secret'
)

$ErrorActionPreference = 'Stop'
$oidc = "$KeycloakUrl/realms/$Realm/protocol/openid-connect"

function ConvertFrom-Base64Url([string]$s) {
    $s = $s.Replace('-', '+').Replace('_', '/')
    switch ($s.Length % 4) { 2 { $s += '==' } 3 { $s += '=' } }
    [Convert]::FromBase64String($s)
}

function Get-JwtPayload([string]$jwt) {
    $part = $jwt.Split('.')[1]
    [Text.Encoding]::UTF8.GetString((ConvertFrom-Base64Url $part)) | ConvertFrom-Json
}

# Checks what an API checks without calling Keycloak: RS256 signature against the realm's JWKS,
# issuer, audience and expiry.
function Test-JwtLocally([string]$jwt, [string]$expectedAudience) {
    $header, $payload, $signature = $jwt.Split('.')
    $kid = ([Text.Encoding]::UTF8.GetString((ConvertFrom-Base64Url $header)) | ConvertFrom-Json).kid
    $jwks = Invoke-RestMethod "$oidc/certs"
    $key = $jwks.keys | Where-Object { $_.kid -eq $kid } | Select-Object -First 1
    if (-not $key) { return "no signing key with kid $kid" }

    $rsa = [Security.Cryptography.RSA]::Create()
    $rsa.ImportParameters([Security.Cryptography.RSAParameters]@{
        Modulus  = ConvertFrom-Base64Url $key.n
        Exponent = ConvertFrom-Base64Url $key.e
    })
    $signedData = [Text.Encoding]::ASCII.GetBytes("$header.$payload")
    $validSignature = $rsa.VerifyData($signedData, (ConvertFrom-Base64Url $signature),
        [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)

    $claims = Get-JwtPayload $jwt
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    [pscustomobject]@{
        Signature = $validSignature
        Issuer    = $claims.iss -eq "$KeycloakUrl/realms/$Realm"
        Audience  = @($claims.aud) -contains $expectedAudience
        NotExpired = $claims.exp -gt $now
    }
}

function Invoke-Introspection([string]$token) {
    Invoke-RestMethod -Method Post "$oidc/token/introspect" -Body @{
        token = $token; client_id = $ApiClientId; client_secret = $ApiClientSecret
    }
}

Write-Host "`n1. Issue a token for '$User' (password grant, client $ClientId)" -ForegroundColor Cyan
$tokens = Invoke-RestMethod -Method Post "$oidc/token" -Body @{
    grant_type = 'password'; client_id = $ClientId; username = $User; password = $Password; scope = 'openid'
}
"access_token expires in $($tokens.expires_in) s, refresh_token in $($tokens.refresh_expires_in) s"
$claims = Get-JwtPayload $tokens.access_token
$claims | Select-Object iss, aud, sub, preferred_username, azp,
    @{ n = 'roles'; e = { $_.roles -join ', ' } },
    @{ n = 'permissions'; e = { $_.permissions -join ', ' } } | Format-List

Write-Host "2a. Validate locally (JWKS signature, iss, aud, exp)" -ForegroundColor Cyan
Test-JwtLocally $tokens.access_token $ApiClientId | Format-List

Write-Host "2b. Validate at Keycloak (introspection by $ApiClientId)" -ForegroundColor Cyan
Invoke-Introspection $tokens.access_token |
    Select-Object active, username, client_id, @{ n = 'permissions'; e = { $_.permissions -join ', ' } } | Format-List

Write-Host "2c. A tampered token is rejected" -ForegroundColor Cyan
$parts = $tokens.access_token.Split('.')
$forged = $claims.PSObject.Copy()
$forged.permissions = @('Read', 'Create', 'Update', 'Delete')
$forgedPayload = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($forged | ConvertTo-Json -Compress -Depth 10))).TrimEnd('=').Replace('+', '-').Replace('/', '_')
$tampered = "$($parts[0]).$forgedPayload.$($parts[2])"
"local signature valid: $((Test-JwtLocally $tampered $ApiClientId).Signature)"
"introspection active:  $((Invoke-Introspection $tampered).active)"

Write-Host "`n3. Refresh (the refresh token rotates: the old one stops working)" -ForegroundColor Cyan
$refreshed = Invoke-RestMethod -Method Post "$oidc/token" -Body @{
    grant_type = 'refresh_token'; client_id = $ClientId; refresh_token = $tokens.refresh_token
}
"new access_token differs from the old one: $($refreshed.access_token -ne $tokens.access_token)"
"new refresh_token differs from the old one: $($refreshed.refresh_token -ne $tokens.refresh_token)"
try {
    Invoke-RestMethod -Method Post "$oidc/token" -Body @{
        grant_type = 'refresh_token'; client_id = $ClientId; refresh_token = $tokens.refresh_token
    } | Out-Null
    'reusing the old refresh token: accepted (unexpected)'
} catch {
    "reusing the old refresh token: rejected ($($_.ErrorDetails.Message))"
}

Write-Host "`n4. Revoke (log out): the session ends, the tokens become inactive" -ForegroundColor Cyan
Invoke-RestMethod -Method Post "$oidc/revoke" -Body @{
    client_id = $ClientId; token = $refreshed.refresh_token; token_type_hint = 'refresh_token'
} | Out-Null
"introspection of the refreshed access token after revoke, active: $((Invoke-Introspection $refreshed.access_token).active)"
