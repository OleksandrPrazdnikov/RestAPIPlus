<#
.SYNOPSIS
  Deploys the whole stack to the local Docker or podman engine with Terraform (infra/terraform).

.DESCRIPTION
  1. Builds the service images with docker compose / podman compose (tags restapiplus/*:local), unless -SkipBuild.
  2. terraform init + apply against the local engine (podman on Windows: its named pipe).
  3. Prints the URLs. With -Destroy it removes everything Terraform created instead.

  The Terraform stack publishes the same ports as docker-compose.yml: stop the compose stack first
  (docker compose down / podman compose down). Requires Terraform >= 1.6 on PATH and PowerShell 7+.

.EXAMPLE
  ./infra/deploy-local.ps1
  ./infra/deploy-local.ps1 -SkipBuild -ImageTag local
  ./infra/deploy-local.ps1 -Destroy
#>
param(
    [switch]$Destroy,
    [switch]$SkipBuild,
    [string]$ImageRegistry = 'restapiplus',
    [string]$ImageTag = 'local'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$tfDir = Join-Path $PSScriptRoot 'terraform'

if (-not (Get-Command terraform -ErrorAction SilentlyContinue)) {
    throw 'Terraform is not on PATH: https://developer.hashicorp.com/terraform/install'
}

# The engine: Docker when it is installed, else podman with its Docker-compatible API.
if (Get-Command docker -ErrorAction SilentlyContinue) {
    $compose = @('docker', 'compose')
}
elseif (Get-Command podman -ErrorAction SilentlyContinue) {
    $compose = @('podman', 'compose')
    if (-not $env:DOCKER_HOST -and $IsWindows) {
        # e.g. \\.\pipe\podman-machine-default -> npipe:////./pipe/podman-machine-default
        $pipe = podman machine inspect --format '{{.ConnectionInfo.PodmanPipe.Path}}'
        $env:DOCKER_HOST = 'npipe:' + ($pipe.Trim() -replace '\\', '/')
    }
}
else {
    throw 'Neither docker nor podman is installed.'
}
if ($env:DOCKER_HOST) { Write-Host "Engine: $env:DOCKER_HOST" }

$env:TF_VAR_image_registry = $ImageRegistry
$env:TF_VAR_image_tag = $ImageTag
# Passwords from .env when it is there (the same as for docker compose), else Terraform generates them.
$dotenv = Join-Path $root '.env'
if (Test-Path $dotenv) {
    foreach ($line in Get-Content $dotenv) {
        if ($line -match '^\s*MSSQL_SA_PASSWORD=(.+)$') { $env:TF_VAR_mssql_sa_password = $Matches[1].Trim() }
        if ($line -match '^\s*KEYCLOAK_ADMIN_PASSWORD=(.+)$') { $env:TF_VAR_keycloak_admin_password = $Matches[1].Trim() }
        if ($line -match '^\s*APPLICATIONINSIGHTS_CONNECTION_STRING=(.+)$') { $env:TF_VAR_applicationinsights_connection_string = $Matches[1].Trim() }
    }
}

Push-Location $tfDir
try {
    terraform init -input=false
    if ($LASTEXITCODE) { throw 'terraform init failed' }

    if ($Destroy) {
        terraform destroy -auto-approve -input=false
        if ($LASTEXITCODE) { throw 'terraform destroy failed' }
        return
    }

    if (-not $SkipBuild) {
        Write-Host 'Building the service images...' -ForegroundColor Cyan
        & $compose[0] $compose[1] -f (Join-Path $root 'docker-compose.yml') build api-gateway catalog-service cart-service
        if ($LASTEXITCODE) { throw 'Image build failed' }
    }

    terraform apply -auto-approve -input=false
    if ($LASTEXITCODE) { throw 'terraform apply failed' }
    terraform output
    Write-Host "`nCheck it: ./scripts/test-compose.ps1   Remove it: ./infra/deploy-local.ps1 -Destroy" -ForegroundColor Green
}
finally {
    Pop-Location
}
