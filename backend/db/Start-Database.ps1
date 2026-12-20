$ErrorActionPreference = 'Stop'
$files = @('admin','shared','dev01','dev02') | ForEach-Object { Join-Path $PSScriptRoot "$_.local" }
$missing = @($files | Where-Object { !(Test-Path -LiteralPath $_) })
if ($missing.Count) {
    $volumes = docker volume ls --format '{{.Name}}'
    if ($LASTEXITCODE -ne 0 -or $volumes -contains 'genie-team_data' -or $missing.Count -ne $files.Count) {
        throw 'Check Docker and restore the original .local credentials before starting.'
    }
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        foreach ($file in $files) {
            $bytes = New-Object byte[] 32
            $rng.GetBytes($bytes)
            [IO.File]::WriteAllText($file, [Convert]::ToBase64String($bytes))
        }
    } finally { $rng.Dispose() }
}
docker compose -f "$PSScriptRoot/compose.yaml" up -d --wait
if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL startup failed.' }
