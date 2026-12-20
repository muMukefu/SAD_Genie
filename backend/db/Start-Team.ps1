param([Parameter(Mandatory)][string]$TeamIP,
      [Parameter(Mandatory)][string]$BackendIP,
      [string[]]$FrontendIP = @())
$ErrorActionPreference = 'Stop'
if ($TeamIP -notin @(tailscale ip -4)) { throw 'Check the local Tailscale IP.' }
foreach ($ip in (@($BackendIP) + $FrontendIP)) {
    if ($ip -notmatch '^100\.(6[4-9]|[7-9][0-9]|1[01][0-9]|12[0-7])\.\d{1,3}\.\d{1,3}$' -or
        ([ipaddress]$ip).ToString() -ne $ip) { throw 'Invalid peer' }
}
& "$PSScriptRoot/Start-Database.ps1"
$dir = "$PSScriptRoot/bin/team"
if (!(Test-Path "$dir/Genie.Api.dll")) {
    dotnet publish "$PSScriptRoot/../Genie.Api" -c Release -o $dir
    if ($LASTEXITCODE) { throw 'Publish failed' }
}
$keyPath = "$PSScriptRoot/team-jwt.local"
if (!(Test-Path $keyPath)) {
    $bytes = New-Object byte[] 48
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    [IO.File]::WriteAllText($keyPath,[Convert]::ToBase64String($bytes))
}
$start = New-Object System.Diagnostics.ProcessStartInfo
$start.FileName = "$dir/Genie.Api.exe"
$start.WorkingDirectory = $dir
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$vars = $start.EnvironmentVariables
$vars['DOTNET_ENVIRONMENT'] = 'Production'
$vars['ASPNETCORE_ENVIRONMENT'] = 'Production'
$vars['Jwt__Key'] = [IO.File]::ReadAllText($keyPath)
$vars['ConnectionStrings__GeniePostgres'] = 'Host=127.0.0.1;Database=genie_shared;Username=genie_shared;Password=' + [IO.File]::ReadAllText("$PSScriptRoot/shared.local").Trim()
$vars['DataProtection__KeysPath'] = (Resolve-Path "$PSScriptRoot/../Genie.Api").Path + '/.keys'
$vars['Team__Host'] = $TeamIP
$vars['Team__DbPeer'] = $BackendIP
$vars['Team__ApiPeers'] = (@($BackendIP) + $FrontendIP) -join ','
$vars['RunJobs'] = 'true'
$process = [Diagnostics.Process]::Start($start)
for ($i=0; $i -lt 30; $i++) {
    if ($process.HasExited) { throw "Team API exited: $($process.ExitCode)" }
    Start-Sleep -Milliseconds 500
    $status = curl.exe --noproxy '*' -s -m 2 -o NUL -w '%{http_code}' "http://${TeamIP}:5080/health"
    if ($status -eq '200' -and !$process.HasExited) {
        Write-Output "Team API PID $($process.Id) online at http://${TeamIP}:5080"
        return
    }
}
if (!$process.HasExited) { $process.Kill() }
throw 'Team API health check failed'
