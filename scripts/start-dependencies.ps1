<#
.SYNOPSIS
  Starts the containers the Catalog and Cart services depend on (docker-compose.yml) and tells the services how to reach them.

.DESCRIPTION
  1. Creates .env with a random SQL Server password when there is none.
  2. Runs "docker compose up -d --wait" (or podman) for the dependencies only, not for the services, and waits for the Service Bus emulator.
  3. Stores the connection strings that contain a secret in the user-secrets of both services.
     Everything else is in their appsettings files.
  After that "dotnet run" starts the services against the containers. Safe to run again.

.EXAMPLE
  ./scripts/start-dependencies.ps1

  Requires PowerShell 7+. See docs/en/11-containerized-dependencies.md.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$envFile = Join-Path $root '.env'

if (-not (Test-Path $envFile)) {
    $password = "Local_$([Guid]::NewGuid().ToString('N').Substring(0, 16))aA1!"
    (Get-Content "$envFile.example") -replace '^MSSQL_SA_PASSWORD=.*', "MSSQL_SA_PASSWORD=$password" | Set-Content $envFile
    Write-Host "Created .env with a random SQL Server password"
}

$engine = if (Get-Command docker -ErrorAction SilentlyContinue) { 'docker' } else { 'podman' }
& $engine compose --project-directory $root -f (Join-Path $root 'docker-compose.yml') up -d --wait --wait-timeout 300 `
    catalog-sql cart-mongo servicebus-emulator keycloak
if ($LASTEXITCODE -ne 0) { throw "$engine compose failed with exit code $LASTEXITCODE" }

Write-Host 'Waiting for the Service Bus emulator (http://localhost:5300/health)'
$deadline = (Get-Date).AddMinutes(3)
while ($true) {
    try {
        if ((Invoke-RestMethod http://localhost:5300/health -TimeoutSec 5).status -eq 'healthy') { break }
    }
    catch { Write-Verbose "Not ready yet: $_" }
    if ((Get-Date) -gt $deadline) { throw "The Service Bus emulator is not healthy, see: $engine compose logs servicebus-emulator" }
    Start-Sleep -Seconds 3
}

$saPassword = (Get-Content $envFile | Where-Object { $_ -like 'MSSQL_SA_PASSWORD=*' } | Select-Object -First 1).Split('=', 2)[1].Trim().Trim('"', "'")
$catalog = [System.Data.Common.DbConnectionStringBuilder]::new()
# Not localhost: the port is published on 127.0.0.1 only, and SqlClient does not fall back from ::1 to it.
$catalog['Data Source'] = '127.0.0.1,1433'
$catalog['Initial Catalog'] = 'CatalogService'
$catalog['User ID'] = 'sa'
$catalog['Password'] = $saPassword
$catalog['TrustServerCertificate'] = 'True'

# The key of the emulator is a fixed public placeholder.
$serviceBus = 'Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;'

$secrets = @(
    @{ Project = 'src/CatalogService/CatalogService.Api'; Key = 'ConnectionStrings:Catalog'; Value = $catalog.ConnectionString }
    @{ Project = 'src/CatalogService/CatalogService.Api'; Key = 'Messaging:AzureServiceBus:ConnectionString'; Value = $serviceBus }
    @{ Project = 'src/CartService/CartService.Api'; Key = 'Messaging:AzureServiceBus:ConnectionString'; Value = $serviceBus }
)
foreach ($secret in $secrets) {
    dotnet user-secrets set $secret.Key $secret.Value --project (Join-Path $root $secret.Project) | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not store $($secret.Key) in the user-secrets of $($secret.Project)" }
}

Write-Host "`nReady. Start the services with:" -ForegroundColor Green
Write-Host '  dotnet run --project src/CatalogService/CatalogService.Api   # http://localhost:5090/scalar'
Write-Host '  dotnet run --project src/CartService/CartService.Api         # http://localhost:5100/scalar'
