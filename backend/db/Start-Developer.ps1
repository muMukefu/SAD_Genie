param([string]$TeamIP = '127.0.0.1')
$ErrorActionPreference = 'Stop'
$local = $TeamIP -eq '127.0.0.1'
if (!$local -and ($TeamIP -notmatch '^100\.(6[4-9]|[7-9][0-9]|1[01][0-9]|12[0-7])\.\d{1,3}\.\d{1,3}$' -or
    ([ipaddress]$TeamIP).ToString() -ne $TeamIP)) { throw 'Expected a Tailscale address' }
$role = if ($local) { 'genie_dev_01' } else { 'genie_dev_02' }
$port = if ($local) { 5432 } else { 15432 }
$secret = if ($local) { 'dev01.local' } else { 'dev02.local' }
$password = [IO.File]::ReadAllText("$PSScriptRoot/$secret").Trim()
$settings = @{
    ConnectionStrings__GeniePostgres = "Host=$TeamIP;Port=$port;Database=$role;Username=$role;Password=$password"
    RunJobs = 'false'
}
$settings.ConnectionStrings__GenieVector = $settings.ConnectionStrings__GeniePostgres
$old = @{}
try {
    foreach ($name in $settings.Keys) {
        $old[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $settings[$name])
    }
    dotnet run --project "$PSScriptRoot/../Genie.Api"
} finally {
    foreach ($name in $old.Keys) { [Environment]::SetEnvironmentVariable($name, $old[$name]) }
}
