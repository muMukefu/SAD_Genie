# Run in a fresh PowerShell process. Uses the local development model and a disposable PostgreSQL instance.
$ErrorActionPreference = 'Stop'
$backend = Split-Path $PSScriptRoot -Parent
$project = Join-Path $backend 'Genie.Api'
$frontend = Join-Path (Split-Path $backend -Parent) 'frontend'
$temp = Join-Path ([IO.Path]::GetTempPath()) ('genie-search-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
$env:POSTGRES_PASSWORD = [Guid]::NewGuid().ToString('N')
$id = docker run --rm --detach --publish 127.0.0.1::5432 --tmpfs /var/lib/postgresql/data:rw,size=512m --env POSTGRES_PASSWORD --env POSTGRES_DB=genie_search_test pgvector/pgvector:pg16
if ($LASTEXITCODE -ne 0) { throw 'Cannot start test database' }
$server = $null
Push-Location $backend
try {
    $port = (docker port $id 5432/tcp).Split(':')[-1]
    $env:GENIE_TEST_POSTGRES = "Host=127.0.0.1;Port=$port;Database=genie_search_test;Username=postgres;Password=$env:POSTGRES_PASSWORD"
    for ($i = 0; $i -lt 40; $i++) {
        docker exec $id pg_isready -h 127.0.0.1 -U postgres -d genie_search_test | Out-Null
        if ($LASTEXITCODE -eq 0) { break }
        Start-Sleep -Milliseconds 500
    }
    dotnet test Genie.Api.Tests -c Release --no-restore --filter FullyQualifiedName~PostgresTests --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw 'Test database migration failed' }
    $env:ConnectionStrings__GeniePostgres = $env:GENIE_TEST_POSTGRES
    $env:UseTeamDatabase = 'false'
    $env:DOTNET_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:RunJobs = 'false'
    $env:DataProtection__KeysPath = Join-Path $temp 'keys'
    $env:Jwt__Key = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
    $env:Genie__Model__EnableChat = 'true'
    $env:Genie__Vector__Enabled = 'false'
    $env:Logging__LogLevel__Default = 'Warning'
    $probe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $probe.Start()
    $base = "http://127.0.0.1:$($probe.LocalEndpoint.Port)"
    $probe.Stop()
    $log = Join-Path $temp 'api.log'
    $server = Start-Process dotnet -ArgumentList "bin/Release/net8.0/Genie.Api.dll --urls $base" -WorkingDirectory $project -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError (Join-Path $temp 'errors.log')
    $ready = $false
    for ($i = 0; $i -lt 80; $i++) {
        if ($server.HasExited) { throw "API failed to start. See $temp" }
        try {
            $ready = (Invoke-WebRequest -UseBasicParsing -TimeoutSec 2 -Uri "$base/health").StatusCode -eq 200
            if ($ready) { break }
        } catch {}
        Start-Sleep -Milliseconds 250
    }
    if (!$ready -or $server.HasExited) { throw "API not ready. See $temp" }
    $env:VITE_API_BASE_URL = "$base/api"
    $env:VITE_SEARCH_LIVE = '1'
    Set-Location $frontend
    npm.cmd test -- interactions.test.tsx -t search-live --maxWorkers=1 --minWorkers=1
    if ($LASTEXITCODE -ne 0) { throw "Search integration failed. See $temp" }
} finally {
    if ($server -and !$server.HasExited) { Stop-Process -Id $server.Id }
    docker stop $id | Out-Null
    Pop-Location
}
