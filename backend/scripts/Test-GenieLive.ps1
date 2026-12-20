[CmdletBinding()]
param(
    [ValidateRange(1024, 65535)][int]$Port = 5248,
    [ValidateRange(10, 120)][int]$TimeoutSeconds = 45,
    [switch]$CheckConfiguration,
    [switch]$CheckScheduled
)

$ErrorActionPreference = 'Stop'
$backend = Split-Path $PSScriptRoot -Parent
$project = Join-Path $backend 'Genie.Api'
$localSettings = Join-Path $project 'appsettings.Development.local.json'
$settings = if (Test-Path -LiteralPath $localSettings) {
    Get-Content -LiteralPath $localSettings -Raw | ConvertFrom-Json
}

$defaults = Get-Content -LiteralPath (Join-Path $project 'appsettings.Development.json') -Raw | ConvertFrom-Json
$required = [ordered]@{
    Genie__Model__BaseUrl = $settings.Genie.Model.BaseUrl
    Genie__Model__ApiKey = $settings.Genie.Model.ApiKey
    Genie__Model__ChatDeployment = $settings.Genie.Model.ChatDeployment
    Genie__Model__EmbeddingDeployment = $settings.Genie.Model.EmbeddingDeployment
    ConnectionStrings__GenieVector = $settings.ConnectionStrings.GenieVector
}
foreach ($name in @($required.Keys)) {
    if ($null -eq $required[$name] -and $name.StartsWith('Genie__Model__')) {
        $field = $name.Split('_')[-1]
        $required[$name] = $defaults.Genie.Model.$field
    }
    $liveValue = [Environment]::GetEnvironmentVariable($name, 'Process')
    if ($null -ne $liveValue) { $required[$name] = $liveValue }
}
$missing = @($required.Keys | Where-Object { [string]::IsNullOrWhiteSpace($required[$_]) })
if ($missing.Count -gt 0) {
    throw ("Missing configuration: " + ($missing -join ', '))
}
if ($CheckConfiguration) {
    Write-Output 'Required settings are present. No provider requests were sent.'
    return
}
if ($CheckScheduled) {
    $sqlite = Get-Command sqlite3 -CommandType Application -ErrorAction SilentlyContinue
    if (-not $sqlite) { throw 'The scheduled check requires the sqlite3 CLI on PATH.' }
}

$portCheck = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $Port)
try {
    $portCheck.Start()
} catch {
    throw "Cannot bind localhost port $Port. Select an unused port with -Port."
} finally {
    $portCheck.Stop()
}

$temp = Join-Path ([System.IO.Path]::GetTempPath()) ("genie-live-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
$logs = Join-Path $temp 'api.stdout.log'
$errors = Join-Path $temp 'api.stderr.log'
$base = "http://127.0.0.1:$Port"
$database = Join-Path $temp 'genie.db'
$overrides = @{
    ASPNETCORE_ENVIRONMENT = 'Development'
    DOTNET_ENVIRONMENT = 'Development'
    ConnectionStrings__DefaultConnection = "Data Source=$database"
    DataProtection__KeysPath = (Join-Path $temp 'keys')
    Jwt__Key = [guid]::NewGuid().ToString('N') + [guid]::NewGuid().ToString('N')
    Genie__Model__EnableChat = 'true'
    Genie__Vector__Enabled = 'true'
    Logging__LogLevel__Default = 'Warning'
    'Logging__LogLevel__Genie.Api.Services.Genie.PgvectorConceptRetriever' = 'Warning'
}
$previous = @{}
$api = $null

function Send-Post($route, $body, $headers = @{}) {
    Invoke-RestMethod -Method Post -Uri "$base$route" -Headers $headers -ContentType 'application/json' -TimeoutSec 10 -Body ($body | ConvertTo-Json)
}

Push-Location $project
try {
    foreach ($name in $overrides.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $overrides[$name], 'Process')
    }
    dotnet build --nologo --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw 'Backend build failed.' }
    dotnet tool run dotnet-ef database update --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Temporary SQLite migration failed.' }

    $dll = Join-Path $project 'bin/Debug/net8.0/Genie.Api.dll'
    $api = Start-Process -FilePath 'dotnet' -ArgumentList @('"' + $dll + '"', '--urls', $base) -WorkingDirectory $project -WindowStyle Hidden -RedirectStandardOutput $logs -RedirectStandardError $errors -PassThru
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        if ($api.HasExited) { throw "Backend startup failed. Logs: $temp" }
        try {
            $health = Invoke-WebRequest -Uri "$base/health" -UseBasicParsing -TimeoutSec 2
            if ($health.StatusCode -eq 200) { break }
        } catch {
            Start-Sleep -Milliseconds 250
        }
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($null -eq $health -or $health.StatusCode -ne 200 -or $api.HasExited) { throw "Backend did not become ready. Logs: $temp" }

    $auth = Send-Post '/api/auth/register' @{
        email = 'genie-live-fixture@example.com'
        password = [guid]::NewGuid().ToString('N')
        nickname = 'Live fixture'
    }
    $headers = @{ Authorization = "Bearer $($auth.token)" }
    $course = Send-Post '/api/courses' @{ name = 'Synthetic Software Design'; academicYear = '2026-2027'; semester = '1' } $headers
    $course = Send-Post "/api/courses/$($course.id)/confirm" @{} $headers
    $boardPosts = "/api/boards/$($course.boardId)/posts"

    $question = 'What is the dependency inversion principle in software design, and why should modules depend on abstractions?'
    $target = Send-Post $boardPosts @{ title = 'Understanding the dependency inversion principle'; content = $question; zone = 'QnA' } $headers
    $evidenceIds = @()
    foreach ($suffix in @(' Interfaces describe the contract.', ' A database adapter is one example.', ' Tests can substitute a fake adapter.')) {
        $source = Send-Post $boardPosts @{
            title = 'Dependency inversion principle in software design'
            content = 'The dependency inversion principle in software design says high-level and low-level modules depend on abstractions. This reduces coupling because implementations can change while interfaces remain stable.' + $suffix
            zone = 'QnA'
        } $headers
        $evidenceIds += $source.id
    }

    $before = Invoke-RestMethod -Uri "$base/api/genie/stats?days=1" -Headers $headers -TimeoutSec 10
    $job = Send-Post "/api/genie/trigger/$($target.id)" @{} $headers
    if ([string]::IsNullOrWhiteSpace($job.jobId)) { throw 'Manual trigger did not return a job ID.' }
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $answer = $null
    do {
        $detail = Invoke-RestMethod -Uri "$base/api/posts/$($target.id)" -Headers $headers -TimeoutSec 10
        $answer = $detail.comments | Where-Object isAIAnswer | Select-Object -First 1
        if ($answer -or @($detail.comments | Where-Object isGenieGuidance).Count -gt 0) { break }
        Start-Sleep -Milliseconds 350
    } while ([DateTime]::UtcNow -lt $deadline)

    $after = Invoke-RestMethod -Uri "$base/api/genie/stats?days=1" -Headers $headers -TimeoutSec 10
    # The vector fallback is logged at Warning. Match the logger, so output encoding does not affect the check.
    if (Select-String -LiteralPath @($logs, $errors) -SimpleMatch 'Genie.Api.Services.Genie.PgvectorConceptRetriever' -Quiet) {
        throw "pgvector or embeddings failed and keyword fallback was used. Logs: $temp"
    }
    if (-not $answer) {
        throw "No cited L2 answer. Guidance=$($after.guidanceRuns); insufficient=$($after.insufficientEvidenceRuns); timedOut=$($after.generationTimedOutRuns); unavailable=$($after.generationUnavailableRuns); empty=$($after.emptyAnswerRuns); failed=$($after.failedRuns). Logs: $temp"
    }

    $citations = @($answer.aiSources)
    if (@($citations.postId | Sort-Object -Unique).Count -lt 2) { throw 'Expected at least two distinct citations.' }
    foreach ($citation in $citations) {
        if ($citation.postId -notin $evidenceIds -or $citation.sourceUrl -ne "/api/posts/$($citation.postId)") {
            throw 'The answer cited a post outside the synthetic evidence set.'
        }
        $sourcePost = Invoke-RestMethod -Uri "$base$($citation.sourceUrl)" -Headers $headers -TimeoutSec 10
        if ($sourcePost.post.id -ne $citation.postId) { throw 'A citation did not resolve to the expected post.' }
    }
    $modelDelta = $after.modelAttempts - $before.modelAttempts
    $answerDelta = $after.answeredRuns - $before.answeredRuns
    if ($modelDelta -ne 1 -or $answerDelta -ne 1) { throw 'Expected one new model attempt and one new written answer.' }

    $feedbackRoute = "/api/genie/comments/$($answer.id)/feedback"
    $threshold = if ($answer.confidence -ge 0.85) { 3 } else { 2 }
    $voters = @($headers)
    foreach ($number in (2..$threshold)) {
        $voter = Send-Post '/api/auth/register' @{
            email = "genie-live-voter$number@example.com"
            password = [guid]::NewGuid().ToString('N')
            nickname = "Live voter $number"
        }
        $voterHeaders = @{ Authorization = "Bearer $($voter.token)" }
        Send-Post "/api/courses/$($course.id)/enroll" @{} $voterHeaders | Out-Null
        $voters += $voterHeaders
    }

    for ($vote = 1; $vote -le $threshold; $vote++) {
        Send-Post $feedbackRoute @{ kind = 'Dislike' } $voters[$vote - 1] | Out-Null
        if ($vote -eq 1) {
            Send-Post $feedbackRoute @{ kind = 'Report' } $voters[0] | Out-Null
        }
        $detail = Invoke-RestMethod -Uri "$base/api/posts/$($target.id)" -Headers $headers -TimeoutSec 10
        $visible = $detail.comments | Where-Object id -eq $answer.id | Select-Object -First 1
        if ($vote -lt $threshold -and (-not $visible -or $visible.reviewStatus -ne 'Pending')) {
            throw "Expected a visible answer pending review after $vote unique vote(s) and a duplicate report."
        }
        if ($vote -eq $threshold -and $visible) { throw "The answer was still visible after $threshold unique votes." }
    }

    if ($CheckScheduled) {
        $scheduledCourse = Send-Post '/api/courses' @{ name = 'Synthetic Scheduled Check'; academicYear = '2026-2027'; semester = '1' } $headers
        $scheduledCourse = Send-Post "/api/courses/$($scheduledCourse.id)/confirm" @{} $headers
        $scheduledPosts = "/api/boards/$($scheduledCourse.boardId)/posts"
        $oldPost = Send-Post $scheduledPosts @{ title = 'An overdue question'; content = 'How does a bloom filter work?'; zone = 'QnA' } $headers
        $newPost = Send-Post $scheduledPosts @{ title = 'A newly posted question'; content = 'What is an AVL tree?'; zone = 'QnA' } $headers
        $oldId = [guid]$oldPost.id
        $rows = & $sqlite.Source -cmd '.timeout 5000' $database "UPDATE Posts SET CreatedAt = datetime('now', 'localtime', '-31 minutes') WHERE Id = '$oldId' COLLATE NOCASE; SELECT changes();"
        if ($LASTEXITCODE -ne 0 -or $rows -ne '1') { throw 'Could not age the scheduled test post in the temporary SQLite database.' }

        Write-Output 'Waiting for the next five-minute Hangfire scan without manually triggering the scheduled post.'
        $scanDeadline = [DateTime]::UtcNow.AddMinutes(6)
        do {
            $scheduledDetail = Invoke-RestMethod -Uri "$base/api/posts/$oldId" -Headers $headers -TimeoutSec 10
            $guidance = $scheduledDetail.comments | Where-Object isGenieGuidance | Select-Object -First 1
            if ($guidance) { break }
            Start-Sleep -Seconds 2
        } while ([DateTime]::UtcNow -lt $scanDeadline)
        if (-not $guidance) { throw "The Hangfire scan did not write guidance for the overdue post. Logs: $temp" }

        $newDetail = Invoke-RestMethod -Uri "$base/api/posts/$($newPost.id)" -Headers $headers -TimeoutSec 10
        $afterScan = Invoke-RestMethod -Uri "$base/api/genie/stats?days=1" -Headers $headers -TimeoutSec 10
        if (@($newDetail.comments).Count -ne 0 -or $afterScan.insufficientEvidenceRuns -ne ($after.insufficientEvidenceRuns + 1) -or $afterScan.modelAttempts -ne $after.modelAttempts) {
            throw "Unexpected scan outcome. Expected the recent post untouched and one insufficient-evidence run without a model attempt. Logs: $temp"
        }
    }

    [pscustomobject]@{
        Passed = $true; Citations = $citations.Count; Confidence = $answer.confidence
        ModelAttemptDelta = $modelDelta; AnsweredDelta = $answerDelta
        HiddenAfterUniqueVotes = $threshold; ScheduledScanChecked = [bool]$CheckScheduled
    }
}
finally {
    if ($api -and -not $api.HasExited) {
        Stop-Process -InputObject $api -ErrorAction SilentlyContinue
    }
    foreach ($name in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
    }
    Pop-Location
}
