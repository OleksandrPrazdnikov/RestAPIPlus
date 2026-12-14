# Analyzes the solution with a local SonarQube (see README, section "SonarQube").
# Needs: dotnet-sonarscanner (dotnet tool install --global dotnet-sonarscanner), Java 17+,
# SonarQube on http://localhost:9000 and SONAR_TOKEN in the environment or in .env.
param(
    [string]$HostUrl = "http://localhost:9000",
    [string]$ProjectKey = "RestAPIPlus"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

$token = $env:SONAR_TOKEN
if (-not $token -and (Test-Path "$root/.env")) {
    $line = Get-Content "$root/.env" | Where-Object { $_ -match '^\s*SONAR_TOKEN=' } | Select-Object -First 1
    if ($line) { $token = ($line -split '=', 2)[1].Trim() }
}
if (-not $token) { throw "SONAR_TOKEN is not set (environment variable or .env)." }

Push-Location $root
try {
    dotnet sonarscanner begin `
        /k:"$ProjectKey" /n:"$ProjectKey" `
        /d:sonar.host.url="$HostUrl" `
        /d:sonar.token="$token" `
        /d:sonar.exclusions="**/Migrations/**,**/bin/**,**/obj/**"
    if ($LASTEXITCODE -ne 0) { throw "sonarscanner begin failed" }

    dotnet build RestAPIPlus.slnx --no-incremental
    if ($LASTEXITCODE -ne 0) { throw "build failed" }

    # Java on Windows opens an AF_UNIX socket in the temp folder; a long %TEMP% path exceeds the socket path limit
    # ("Unable to establish loopback connection"), so point it to a short folder.
    # Created after "begin", which cleans the .sonarqube folder.
    $socketDir = Join-Path $root ".sonarqube/tmp"
    New-Item -ItemType Directory -Force $socketDir | Out-Null
    $javaOptions = "-Djdk.net.unixdomain.tmpdir=$socketDir"
    # Podman on WSL may publish the port on ::1 only, while Java resolves localhost to 127.0.0.1 first.
    $uri = [Uri]$HostUrl
    if ($uri.Host -eq "localhost") {
        $ipv4 = New-Object System.Net.Sockets.TcpClient
        try { $ipv4.Connect("127.0.0.1", $uri.Port) } catch { $javaOptions += " -Djava.net.preferIPv6Addresses=true" } finally { $ipv4.Dispose() }
    }
    $env:JAVA_TOOL_OPTIONS = $javaOptions

    dotnet sonarscanner end /d:sonar.token="$token"
    if ($LASTEXITCODE -ne 0) { throw "sonarscanner end failed" }

    Write-Host "Report: $HostUrl/dashboard?id=$ProjectKey"
}
finally {
    Pop-Location
}
