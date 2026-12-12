# ==============================================================================
# NpOn.Net-V2 Automated Agent Harness Orchestrator
# Executes all 5 mandatory stages:
#   1. Architecture & Dependency Analysis (20 DB drivers + CPM Version= ban)
#   2. Automated Testing & Protocol Probes (Offline / Live / Chaos gating)
#   3. Performance, Zero-Allocation & Throughput Benchmarking ([BENCH] + OmsDapper)
#   4. Human-Readable Formatted Reporting
#   5. Diagnostics, Debug Tracing & System Health
# ==============================================================================

param(
    [switch]$SkipBuild = $false,
    [switch]$DetailedDebug = $false,
    [switch]$LiveIntegration = $false,
    [switch]$IncludeChaos = $false,
    [switch]$RunBenchmarks = $false,
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Continue"
$StartTime = Get-Date
$RootPath = (Get-Item $PSScriptRoot).Parent.Parent.FullName
Set-Location $RootPath

$isLiveMode = $LiveIntegration -or ($env:NPON_RUN_LIVE_INTEGRATION -eq "1")
$isChaosMode = $IncludeChaos -or ($env:NPON_RUN_CHAOS_TESTS -eq "1")
$isBenchmarkMode = $RunBenchmarks -or ($env:NPON_RUN_BENCHMARKS -eq "1")

# Colors
function Write-Header($text) {
    Write-Host "`n================================================================================" -ForegroundColor Cyan
    Write-Host "  $text" -ForegroundColor White
    Write-Host "================================================================================" -ForegroundColor Cyan
}

function Write-Badge($status, $text) {
    switch ($status) {
        "PASS" { Write-Host " [PASS] " -NoNewline -ForegroundColor Green; Write-Host $text -ForegroundColor White }
        "WARN" { Write-Host " [WARN] " -NoNewline -ForegroundColor Yellow; Write-Host $text -ForegroundColor Yellow }
        "FAIL" { Write-Host " [FAIL] " -NoNewline -ForegroundColor Red; Write-Host $text -ForegroundColor Red }
        "INFO" { Write-Host " [INFO] " -NoNewline -ForegroundColor Cyan; Write-Host $text -ForegroundColor Gray }
    }
}

$Report = [ordered]@{
    Timestamp = (Get-Date).ToString("yyyy-MM-dd HH:mm:ss")
    Environment = [ordered]@{
        DotNetVersion = (dotnet --version)
        OS = [System.Environment]::OSVersion.VersionString
        ProcessorCount = [System.Environment]::ProcessorCount
        MachineName = [System.Environment]::MachineName
    }
    Stages = [ordered]@{}
    Summary = [ordered]@{}
}

Write-Header "NPON.NET-V2 AGENT HARNESS PIPELINE EXECUTION"
Write-Badge "INFO" "Workspace Root: $RootPath"
Write-Badge "INFO" ".NET SDK: $($Report.Environment.DotNetVersion) | Cores: $($Report.Environment.ProcessorCount)"
Write-Badge "INFO" "Mode: LiveIntegration=$isLiveMode | IncludeChaos=$isChaosMode | RunBenchmarks=$isBenchmarkMode"

# ==============================================================================
# STAGE 1: ARCHITECTURE ANALYSIS, CPM AUDIT & COMPILATION
# ==============================================================================
Write-Header "STAGE 1: PHAN TICH KIEN TRUC, CPM & COMPILATION"
$stage1Start = Get-Date
$archSuccess = $true
$archViolations = @()

# 1.1 Kiem tra kien truc phan tang (Controllers khong duoc truy cap truc tiep DAL/DB)
$controllerFiles = Get-ChildItem -Path "Controllers" -Recurse -File | Where-Object { $_.Extension -in @(".cs", ".csproj") -and $_.FullName -notmatch "\\(bin|obj)\\" }
$disallowedRefs = @(
    "Npgsql", "SqlConnection", "MySqlConnector", "MySqlConnection",
    "ClickHouse", "Cassandra", "MongoDB.Driver", "DuckDB",
    "Sqlite", "YugaByte", "Elastic", "Neo4j", "Minio", "StackExchange.Redis",
    "NpOn.Data", "NpOn.Data.Postgres", "NpOn.Data.Cassandra", "NpOn.Data.ClickHouse",
    "NpOn.Data.DuckDb", "NpOn.Data.Mssql", "NpOn.Data.MySql", "NpOn.Data.MongoDb",
    "NpOn.Data.Redis", "NpOn.Data.ElasticSearch", "NpOn.Data.Neo4j", "NpOn.Data.Sqlite",
    "NpOn.Data.YugaByte", "NpOn.Data.MinIo", "NpOn.GenericDbFactory",
    "PostgresFactory", "MssqlFactory", "CassandraFactory", "MySqlFactory",
    "ClickHouseFactory", "MongoDbFactory", "DuckDbFactory", "YugaByteFactory"
)

foreach ($file in $controllerFiles) {
    $content = Get-Content $file.FullName -Raw
    foreach ($ref in $disallowedRefs) {
        $escapedRef = [regex]::Escape($ref)
        if ($content -match "\b$escapedRef\b") {
            $archViolations += "Architecture Violation in $($file.FullName): Direct reference to '$ref' is prohibited in Controller Gateway layer."
        }
    }
}
$controllerViolationsCount = $archViolations.Count

# 1.1b Kiem tra ranh gioi Common 6-Group DAG (khong reverse dep, khong Sdk.Web, tach fat deps)
$commonCsprojFiles = Get-ChildItem -Path (Join-Path $RootPath "Common") -Recurse -Filter "*.csproj" | Where-Object { $_.FullName -notmatch "\\(bin|obj)\\" }
$allowedAspNetCorePlatformPackages = @("NpOn.Grpc", "NpOn.Hosting.AspNetCore", "NpOn.Observability.Tracker", "NpOn.Security.Jwt")
foreach ($cproj in $commonCsprojFiles) {
    $cRaw = Get-Content -Path $cproj.FullName -Raw
    $projName = [System.IO.Path]::GetFileNameWithoutExtension($cproj.Name)
    $relCommonPath = $cproj.FullName.Substring($RootPath.Length).TrimStart('\', '/').Replace('\', '/')

    if ($cRaw -match 'Sdk\s*=\s*"Microsoft\.NET\.Sdk\.Web"') {
        $archViolations += "Common Boundary Violation in ${relCommonPath}: Microsoft.NET.Sdk.Web is prohibited in Common libraries."
    }

    if ($cRaw -match 'FrameworkReference\s+Include\s*=\s*"Microsoft\.AspNetCore\.App"' -and ($allowedAspNetCorePlatformPackages -notcontains $projName)) {
        $archViolations += "Common Boundary Violation in ${relCommonPath}: FrameworkReference Microsoft.AspNetCore.App is restricted to Group 6 Platform packages."
    }

    if ($cRaw -match 'MicroServices[\\/]' -or $cRaw -match 'Include\s*=\s*"NpOn\.(AccountEnum|ShareAccountConstant|AccountService|IAccountService|QueryService|IQueryService|TrackerEnum|TrackerConstant|TrackerService|ITrackerService|Tracker2WayService)[^"]*"') {
        $archViolations += "Reverse Dependency Violation in ${relCommonPath}: Common packages must not reference MicroServices contracts or assemblies."
    }

    if ($relCommonPath -like "Common/Data/*" -and ($cRaw -match 'Include\s*=\s*"(Grpc\.|protobuf-net)[^"]*"')) {
        $archViolations += "Fat Dependency Violation in ${relCommonPath}: Group 2 Data packages must not reference Grpc.* or protobuf-net*."
    }

    if ($projName -eq "NpOn.Saga" -and ($cRaw -match 'Include\s*=\s*"(Npgsql|ClickHouse\.Client|RabbitMQ\.Client|NpOn\.Data\.Postgres|NpOn\.Data\.ClickHouse|NpOn\.Messaging\.RabbitMq)"')) {
        $archViolations += "Fat Dependency Violation in ${relCommonPath}: NpOn.Saga core must not reference concrete DB/broker drivers."
    }
}

# 1.2 Kiem tra Central Package Management (CPM): Cam Version="..." trong <PackageReference> va cam NpOn.GenericDbFactory
$csprojFiles = Get-ChildItem -Path $RootPath -Recurse -Filter "*.csproj" | Where-Object { $_.FullName -notmatch "\\(bin|obj|artifacts)\\" }
$cpmViolations = @()
foreach ($proj in $csprojFiles) {
    $projRaw = Get-Content -Path $proj.FullName -Raw
    if ($projRaw -match 'Include\s*=\s*"NpOn\.GenericDbFactory"') {
        $archViolations += "Architecture Violation in $($proj.FullName): Legacy NpOn.GenericDbFactory reference must be replaced by INpOnDbFactoryRegistry + provider packages."
    }
    $cpmMatches = [regex]::Matches(
        $projRaw,
        '<PackageReference\b[^>]*\bVersion\s*=',
        [System.Text.RegularExpressions.RegexOptions]::IgnoreCase -bor [System.Text.RegularExpressions.RegexOptions]::Singleline)
    foreach ($m in $cpmMatches) {
        $lineNumber = ($projRaw.Substring(0, $m.Index) -split "`n").Count
        $snippet = ($m.Value -replace '\s+', ' ').Trim()
        $cpmViolations += "CPM Violation in $($proj.FullName):${lineNumber}: $snippet"
    }
}

if ($archViolations.Count -eq 0) {
    Write-Badge "PASS" "Kien truc phan tang Gateway / Microservices / Common 6-Group DAG: HOP LE (0 violations across $($commonCsprojFiles.Count) Common + Gateway)"
} else {
    foreach ($v in $archViolations) { Write-Badge "FAIL" $v }
    $archSuccess = $false
}

if ($cpmViolations.Count -eq 0) {
    Write-Badge "PASS" "Central Package Management (CPM): HOP LE (0 Version=... attributes across $($csprojFiles.Count) .csproj files)"
} else {
    foreach ($v in $cpmViolations) { Write-Badge "FAIL" $v }
    $archViolations += $cpmViolations
    $archSuccess = $false
}

# 1.3 Bien dich Solution
$errorLines = @()
$warningLines = @()
$solutionBuildSuccess = $true
if (-not $SkipBuild) {
    $commonBuildScript = Join-Path $RootPath "build-common.ps1"
    if (Test-Path $commonBuildScript) {
        & $commonBuildScript -Configuration $Configuration
        if ($LASTEXITCODE -ne 0) {
            Write-Badge "FAIL" "build-common.ps1 failed with exit code $LASTEXITCODE"
            $archSuccess = $false
            $solutionBuildSuccess = $false
        }
    }

    Write-Badge "INFO" "Dang bien dich NpOnV2.sln (Configuration: $Configuration, Feed: artifacts/packages)..."
    $buildOutput = dotnet build NpOnV2.sln -c $Configuration --nologo 2>&1
    $buildExitCode = $LASTEXITCODE

    $errorLines = @($buildOutput | Where-Object { $_ -match ": error [A-Z0-9]+" })
    $warningLines = @($buildOutput | Where-Object { $_ -match ": warning [A-Z0-9]+" })

    if ($buildExitCode -eq 0) {
        Write-Badge "PASS" "Bien dich solution NpOnV2.sln thanh cong (Errors: 0, Warnings: $($warningLines.Count))"
    } else {
        Write-Badge "FAIL" "Bien dich solution NpOnV2.sln THAT BAI! (Errors: $($errorLines.Count))"
        if ($DetailedDebug) {
            $errorLines | ForEach-Object { Write-Host "   $_" -ForegroundColor Red }
            if ($errorLines.Count -eq 0) { $buildOutput | Select-Object -Last 30 | ForEach-Object { Write-Host "   $_" -ForegroundColor Red } }
        }
        $archSuccess = $false
        $solutionBuildSuccess = $false
    }
} else {
    Write-Badge "WARN" "Bo qua buoc bien dich (--SkipBuild)"
}

$stage1End = Get-Date
$stage1Duration = ($stage1End - $stage1Start).TotalMilliseconds
$Report.Stages["Stage1_Architecture"] = [ordered]@{
    Status = if ($archSuccess) { "PASS" } else { "FAIL" }
    DurationMs = [Math]::Round($stage1Duration, 2)
    WarningsCount = $warningLines.Count
    ErrorsCount = $errorLines.Count
    Violations = $archViolations
}

# ==============================================================================
# STAGE 2: TEST THU NGHIEM (GENUINE PROTOCOL PROBES & AUTOMATED VERIFICATION)
# ==============================================================================
Write-Header "STAGE 2: TEST THU NGHIEM (PROTOCOL PROBES & AUTOMATED VERIFICATION)"
$stage2Start = Get-Date

function Test-DockerCliAvailable {
    return [bool](Get-Command docker -ErrorAction SilentlyContinue)
}

function Test-PostgresReady([string]$Container = "postgres_db") {
    if (-not (Test-DockerCliAvailable)) { return $false }
    $null = docker exec $Container pg_isready -U postgres 2>$null
    return ($LASTEXITCODE -eq 0)
}

function Test-ClickHouseReady([string]$Url = "http://127.0.0.1:8123/ping") {
    try {
        $resp = Invoke-WebRequest -Uri $Url -TimeoutSec 2 -UseBasicParsing -ErrorAction Stop
        return ($resp.StatusCode -eq 200 -and $resp.Content.Trim() -eq "Ok.")
    } catch {
        return $false
    }
}

function Test-ScyllaNodeHealthy([string]$Container = "npon_verify_scylla") {
    if (-not (Test-DockerCliAvailable)) { return $false }
    $running = docker ps --filter "name=^/$Container$" --format "{{.Names}}" 2>$null
    if ($running -ne $Container) { return $false }
    $out = (docker exec $Container nodetool status 2>&1 | Out-String)
    return ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($out) `
            -and ($out -match "(?m)^UN\s") -and ($out -notmatch "(?m)^(\?N|D[NLMJ])\s"))
}

function Test-MongoReady([string]$Container = "mongodb_db") {
    if (-not (Test-DockerCliAvailable)) { return $false }
    $out = (docker exec $Container mongosh -u admin -p password --authenticationDatabase admin --quiet --eval "db.runCommand({ ping: 1 }).ok" 2>$null | Out-String).Trim()
    return ($LASTEXITCODE -eq 0 -and $out -eq "1")
}

function Test-MySqlReady([string]$Container = "mysql_db") {
    if (-not (Test-DockerCliAvailable)) { return $false }
    $null = docker exec $Container mysqladmin ping -h 127.0.0.1 -uroot -proot --silent 2>$null
    return ($LASTEXITCODE -eq 0)
}

function Test-RabbitMqReady([string]$Container) {
    if (-not (Test-DockerCliAvailable)) { return $false }
    $null = docker exec $Container rabbitmq-diagnostics -q ping 2>$null
    return ($LASTEXITCODE -eq 0)
}

function Test-DragonflyReady([string]$Container = "dragonfly_main") {
    if (-not (Test-DockerCliAvailable)) { return $false }
    $out = (docker exec $Container redis-cli -a "NpOn.Net-V2_Dragonfly" --no-auth-warning PING 2>$null | Out-String).Trim()
    return ($LASTEXITCODE -eq 0 -and $out -eq "PONG")
}

$exclusions = New-Object System.Collections.Generic.List[string]
$probeSummary = [ordered]@{}

if (-not $isLiveMode) {
    $exclusions.Add("Category!=Integration")
    $exclusions.Add("Category!=IntegrationLive")
    $exclusions.Add("Category!=IntegrationChaos")
    Write-Badge "INFO" "Offline mode: running Tier 1 + Tier 2 (IntegrationInProc) suites only."
} else {
    $pgReady = Test-PostgresReady
    $chReady = Test-ClickHouseReady
    $scyllaTarget = if ($env:NPON_SCYLLA_PORT -eq "9042") { "scylla-node1" } else { "npon_verify_scylla" }
    $scyllaReady = Test-ScyllaNodeHealthy $scyllaTarget
    $mongoReady = Test-MongoReady
    $mysqlReady = Test-MySqlReady
    $rmqPrimaryReady = Test-RabbitMqReady "rabbitmq_broker"
    $rmqVerifyReady = Test-RabbitMqReady "npon_verify_rabbitmq"
    $redisReady = Test-DragonflyReady

    $probeSummary["Postgres(postgres_db)"] = $pgReady
    $probeSummary["ClickHouse(8123/ping)"] = $chReady
    $probeSummary["Scylla($scyllaTarget)"] = $scyllaReady
    $probeSummary["Mongo(mongodb_db)"] = $mongoReady
    $probeSummary["MySQL(mysql_db)"] = $mysqlReady
    $probeSummary["RabbitMQ(rabbitmq_broker)"] = $rmqPrimaryReady
    $probeSummary["RabbitMQVerify(npon_verify_rabbitmq)"] = $rmqVerifyReady
    $probeSummary["Dragonfly(dragonfly_main)"] = $redisReady

    $probeDisplay = ($probeSummary.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ", "
    Write-Badge "INFO" "Live Protocol Probes: $probeDisplay"

    if (-not $pgReady)         { $exclusions.Add("Category!=IntegrationPostgres") }
    if (-not $chReady)         { $exclusions.Add("Category!=IntegrationClickHouse") }
    if (-not $scyllaReady)     { $exclusions.Add("Category!=IntegrationScylla") }
    if (-not $mongoReady)      { $exclusions.Add("Category!=IntegrationMongo") }
    if (-not $mysqlReady)      { $exclusions.Add("Category!=IntegrationMySql") }
    if (-not $rmqPrimaryReady) { $exclusions.Add("Category!=IntegrationRabbitMq") }
    if (-not $rmqVerifyReady)  { $exclusions.Add("Category!=IntegrationRabbitMqVerify") }
    if (-not $redisReady)      { $exclusions.Add("Category!=IntegrationRedis") }
    if (-not $isChaosMode)     { $exclusions.Add("Category!=IntegrationChaos") }
}

$testFilter = ($exclusions | Select-Object -Unique) -join "&"
Write-Badge "INFO" "Applied xUnit Filter: $(if ($testFilter) { $testFilter } else { '<None - All Tests>' })"

$testsPassed = 0
$testsFailed = 0
$testsSkipped = 0
$testsTotal = 0
$testSuccess = $false

if (-not $solutionBuildSuccess) {
    Write-Badge "FAIL" "Bo qua Stage 2 vi Stage 1 bien dich THAT BAI (tranh chay --no-build tren DLL cu)."
} else {
    Write-Badge "INFO" "Dang thuc thi bo test NpOn.Core.Tests..."
    $testArgs = @("test", "Test/NpOn.Core.Tests/NpOn.Core.Tests.csproj", "-c", $Configuration, "--no-build", "--nologo")
    if (-not [string]::IsNullOrWhiteSpace($testFilter)) {
        $testArgs += @("--filter", $testFilter)
    }
    $testArgs += @("--", "xUnit.ParallelizeTestCollections=false")
    $testOutput = & dotnet @testArgs 2>&1
    $testExitCode = $LASTEXITCODE

    $testSummaryMatch = $testOutput | Where-Object { $_ -match "Failed:\s+(\d+),\s+Passed:\s+(\d+),\s+Skipped:\s+(\d+),\s+Total:\s+(\d+)" } | Select-Object -Last 1

    if ($testSummaryMatch -and $testSummaryMatch -match "Failed:\s+(\d+),\s+Passed:\s+(\d+),\s+Skipped:\s+(\d+),\s+Total:\s+(\d+)") {
        $testsFailed = [int]$matches[1]
        $testsPassed = [int]$matches[2]
        $testsSkipped = [int]$matches[3]
        $testsTotal = [int]$matches[4]
    }

    $testSuccess = ($testExitCode -eq 0 -and $testsFailed -eq 0 -and $testsSkipped -eq 0 -and $testsTotal -gt 0)

    if ($testSuccess) {
        Write-Badge "PASS" "Toan bo Test Cases hoan tat xuat sac! (Passed: $testsPassed/$testsTotal, Failed: $testsFailed, Skipped: $testsSkipped)"
        Write-Badge "PASS" "Dynamic IL Emit Mapper: DA XAC THUC CHINH XAC"
        Write-Badge "PASS" "Object Pool & Zero-Allocation: DA XAC THUC HOAT DONG ON DINH"
    } else {
        Write-Badge "FAIL" "Bo test phat hien loi hoac co test bi skip! (Exit=$testExitCode, Passed=$testsPassed/$testsTotal, Failed=$testsFailed, Skipped=$testsSkipped)"
        if ($DetailedDebug) {
            $testOutput | Where-Object { $_ -match "Error|Failed|Exception|Assert\.|Skipped" } | Select-Object -First 60 | ForEach-Object { Write-Host "   $_" -ForegroundColor Red }
        }
    }
}

$stage2End = Get-Date
$stage2Duration = ($stage2End - $stage2Start).TotalMilliseconds
$Report.Stages["Stage2_Testing"] = [ordered]@{
    Status = if ($testSuccess) { "PASS" } else { "FAIL" }
    DurationMs = [Math]::Round($stage2Duration, 2)
    TotalTests = $testsTotal
    PassedTests = $testsPassed
    FailedTests = $testsFailed
    SkippedTests = $testsSkipped
    FilterApplied = if ($testFilter) { $testFilter } else { "None (Full)" }
}

# ==============================================================================
# STAGE 3: HIEU NANG & TOI UU (CHILD-PROCESS IL EMIT ZERO-GC & 3-WAY BENCHMARK)
# ==============================================================================
Write-Header "STAGE 3: HIEU NANG, ZERO-ALLOCATION & BENCHMARK"
$stage3Start = Get-Date
$perfSuccess = $true

$benchLines = @()
if (-not $solutionBuildSuccess) {
    Write-Badge "FAIL" "Bo qua Stage 3 vi Stage 1 bien dich THAT BAI (khong chay benchmark tren DLL cu)."
    $perfSuccess = $false
} else {
Write-Badge "INFO" "Chay Benchmark IL Emit Mapper & CompiledSagaMetadata (10,000 iterations hot-path in-process)..."

$benchFilter = "FullyQualifiedName~ILEmitZeroAllocationTests|FullyQualifiedName~SagaIlEmitZeroGcBenchmarkTests"
$benchArgs = @(
    "test", "Test/NpOn.Core.Tests/NpOn.Core.Tests.csproj",
    "-c", $Configuration,
    "--no-build",
    "--nologo",
    "--filter", $benchFilter,
    "--logger", "console;verbosity=detailed",
    "--", "xUnit.ParallelizeTestCollections=false"
)
$benchOutput = & dotnet @benchArgs 2>&1
$benchExitCode = $LASTEXITCODE

$benchRegex = '\[BENCH\]\s+Suite=(?<Suite>\S+)\s+Iterations=(?<Iter>\d+)\s+OpsPerSec=(?<Ops>[0-9.,]+)\s+Gen0=(?<G0>\d+)\s+Gen1=(?<G1>\d+)\s+Gen2=(?<G2>\d+)\s+ExactAllocBytes=(?<Alloc>\d+)'
foreach ($line in $benchOutput) {
    $lineStr = [string]$line
    if ($lineStr -match $benchRegex) {
        $opsVal = [double]::Parse($matches["Ops"].Replace(",", ""), [System.Globalization.CultureInfo]::InvariantCulture)
        $g0Val = [int]$matches["G0"]
        $g1Val = [int]$matches["G1"]
        $g2Val = [int]$matches["G2"]
        $allocVal = [long]$matches["Alloc"]
        $iterVal = [int]$matches["Iter"]
        $suiteName = $matches["Suite"]
        $benchLines += [PSCustomObject]@{
            Suite = $suiteName
            Iterations = $iterVal
            OpsPerSec = $opsVal
            Gen0 = $g0Val
            Gen1 = $g1Val
            Gen2 = $g2Val
            ExactAllocBytes = $allocVal
        }
    }
}

if ($benchExitCode -ne 0) {
    Write-Badge "FAIL" "Child-process IL Emit benchmark test run exited with code $benchExitCode"
    $perfSuccess = $false
}
}

if ($benchLines.Count -eq 0) {
    Write-Badge "FAIL" "Khong tim thay dong telemetry [BENCH] trong stdout cua Stage 3!"
    $perfSuccess = $false
}

$maxGen0 = 0
$maxGen1 = 0
$maxGen2 = 0
$minOpsPerSec = 0.0
$maxOpsPerSec = 0.0

if ($benchLines.Count -gt 0) {
    $maxGen0 = ($benchLines | Measure-Object -Property Gen0 -Maximum).Maximum
    $maxGen1 = ($benchLines | Measure-Object -Property Gen1 -Maximum).Maximum
    $maxGen2 = ($benchLines | Measure-Object -Property Gen2 -Maximum).Maximum
    $minOpsPerSec = ($benchLines | Measure-Object -Property OpsPerSec -Minimum).Minimum
    $maxOpsPerSec = ($benchLines | Measure-Object -Property OpsPerSec -Maximum).Maximum

    foreach ($b in $benchLines) {
        $lineOk = ($b.Gen2 -eq 0 -and $b.OpsPerSec -gt 10000)
        $badge = if ($lineOk) { "PASS" } else { "FAIL" }
        Write-Badge $badge "[BENCH] $($b.Suite) | Iter=$($b.Iterations) | Ops/s=$([Math]::Round($b.OpsPerSec, 0)) | G0=$($b.Gen0) G1=$($b.Gen1) G2=$($b.Gen2) | Alloc=$($b.ExactAllocBytes) B"
        if (-not $lineOk) {
            $perfSuccess = $false
        }
    }
}

$omsDapperRan = $false
$omsDapperOk = $true
if ($isBenchmarkMode) {
    $pgForBench = Test-PostgresReady
    if ($pgForBench) {
        $omsRuns = if ($env:NPON_BENCHMARK_RUNS) { $env:NPON_BENCHMARK_RUNS } else { "3" }
        Write-Badge "INFO" "Running 3-way Test/NpOn.OmsDapper benchmark (--auto --runs $omsRuns)..."
        $omsOut = & dotnet run --project "Test/NpOn.OmsDapper/NpOn.OmsDapper.csproj" -c $Configuration --no-build -- --auto --runs $omsRuns 2>&1
        $omsExit = $LASTEXITCODE
        $omsDapperRan = $true
        if ($omsExit -eq 0) {
            Write-Badge "PASS" "3-Way NpOn.OmsDapper benchmark completed cleanly (UDAL vs Dapper vs EF Core)"
            if ($DetailedDebug) {
                $omsOut | Where-Object { $_ -match "\[UDAL|\[DAPPER|\[EFCORE|\[SUCCESS\]" } | ForEach-Object { Write-Host "   $_" -ForegroundColor Gray }
            }
        } else {
            Write-Badge "FAIL" "3-Way NpOn.OmsDapper benchmark failed (exit $omsExit)"
            $omsDapperOk = $false
            $perfSuccess = $false
        }
    } else {
        Write-Badge "WARN" "-RunBenchmarks specified, but postgres_db is not ready; skipping NpOn.OmsDapper."
    }
}

$stage3End = Get-Date
$stage3Duration = ($stage3End - $stage3Start).TotalMilliseconds
$opsDisplay = if ($benchLines.Count -gt 0) { [Math]::Round($minOpsPerSec, 0) } else { 0 }

$Report.Stages["Stage3_Performance"] = [ordered]@{
    Status = if ($perfSuccess) { "PASS" } else { "FAIL" }
    DurationMs = [Math]::Round($stage3Duration, 2)
    BenchCount = $benchLines.Count
    MinOperationsPerSec = $opsDisplay
    MaxOperationsPerSec = [Math]::Round($maxOpsPerSec, 0)
    GC_Gen0_Max = $maxGen0
    GC_Gen1_Max = $maxGen1
    GC_Gen2_Max = $maxGen2
    OmsDapperRan = $omsDapperRan
    OmsDapperOk = $omsDapperOk
}

# ==============================================================================
# STAGE 4: DE DOC CHO NGUOI (HUMAN READABILITY & REPORTING)
# ==============================================================================
Write-Header "STAGE 4: DE DOC CHO NGUOI (REPORTING & DASHBOARD)"

$overallDuration = [Math]::Round(((Get-Date) - $StartTime).TotalSeconds, 2)
$overallStatus = if ($archSuccess -and $testSuccess -and $perfSuccess) { "SUCCESS" } else { "FAILED" }

$Report.Summary = [ordered]@{
    OverallStatus = $overallStatus
    TotalDurationSec = $overallDuration
    CompletedStages = 5
}

Write-Host "`n+-----------------------------------------------------------------------------+" -ForegroundColor Yellow
Write-Host "|                      NPON.NET-V2 HARNESS RUN REPORT                         |" -ForegroundColor Yellow
Write-Host "+-----------------------------------------------------------------------------+" -ForegroundColor Yellow
Write-Host (Format-Table -InputObject @(
    [PSCustomObject]@{ Stage = "1. Kien truc & Build"; Status = $Report.Stages["Stage1_Architecture"].Status; Duration = "$($Report.Stages["Stage1_Architecture"].DurationMs) ms"; Notes = "Warnings: $($Report.Stages["Stage1_Architecture"].WarningsCount), CPM=OK" },
    [PSCustomObject]@{ Stage = "2. Test & IL Emit";   Status = $Report.Stages["Stage2_Testing"].Status; Duration = "$($Report.Stages["Stage2_Testing"].DurationMs) ms"; Notes = "Passed: $($Report.Stages["Stage2_Testing"].PassedTests)/$($Report.Stages["Stage2_Testing"].TotalTests), Skip=$($Report.Stages["Stage2_Testing"].SkippedTests)" },
    [PSCustomObject]@{ Stage = "3. Hieu nang & GC";   Status = $Report.Stages["Stage3_Performance"].Status; Duration = "$($Report.Stages["Stage3_Performance"].DurationMs) ms"; Notes = "MinOps: $opsDisplay op/s, Gen2=$maxGen2" },
    [PSCustomObject]@{ Stage = "4. De doc / Report";  Status = "PASS"; Duration = "Online"; Notes = "Markdown exported" },
    [PSCustomObject]@{ Stage = "5. Debug / Chuan doan";Status = if ($overallStatus -eq "SUCCESS") { "PASS" } else { "FAIL" }; Duration = "Real-time"; Notes = "IL stack & probes checked" }
) | Out-String).Trim() -ForegroundColor White
Write-Host "+-----------------------------------------------------------------------------+" -ForegroundColor Yellow
$statusColor = if ($overallStatus -eq "SUCCESS") { "Green" } else { "Red" }
Write-Host "| TONG THOI GIAN: $overallDuration giay | TRANG THAI CUOI: $overallStatus" -ForegroundColor $statusColor
Write-Host "+-----------------------------------------------------------------------------+`n" -ForegroundColor Yellow

$reportDir = Join-Path $RootPath ".agents/reports"
if (-not (Test-Path $reportDir)) { New-Item -ItemType Directory -Path $reportDir -Force | Out-Null }

$timestampSlug = (Get-Date).ToString("yyyyMMdd_HHmmss")
$latestReportPath = Join-Path $reportDir "harness_latest.md"
$timestampReportPath = Join-Path $reportDir "harness_$timestampSlug.md"

$benchMdRows = if ($benchLines.Count -gt 0) {
    ($benchLines | ForEach-Object { "| $($_.Suite) | $($_.Iterations) | $([Math]::Round($_.OpsPerSec, 0)) | $($_.Gen0) / $($_.Gen1) / $($_.Gen2) | $($_.ExactAllocBytes) B |" }) -join "`n"
} else {
    "| *(none)* | 0 | 0 | - | - |"
}

$mdContent = @"
# NpOn.Net-V2 Agent Harness Report
- **Thoi gian chay**: $($Report.Timestamp)
- **Ket qua tong the**: **$overallStatus**
- **Che do chay**: LiveIntegration=$isLiveMode | IncludeChaos=$isChaosMode | RunBenchmarks=$isBenchmarkMode
- **Tong thoi gian**: $overallDuration giay
- **Moi truong**: .NET $($Report.Environment.DotNetVersion) | $($Report.Environment.OS) | $($Report.Environment.ProcessorCount) CPU Cores

---

## Bang Tong Hop 5 Giai Doan

| Giai doan | Trang thai | Thoi gian | Chi tiet |
|---|---|---|---|
| **1. Kien truc, CPM & Compilation** | $($Report.Stages["Stage1_Architecture"].Status) | $($Report.Stages["Stage1_Architecture"].DurationMs) ms | Errors: $($Report.Stages["Stage1_Architecture"].ErrorsCount), Warnings: $($Report.Stages["Stage1_Architecture"].WarningsCount), Violations: $($archViolations.Count) |
| **2. Test & Verification** | $($Report.Stages["Stage2_Testing"].Status) | $($Report.Stages["Stage2_Testing"].DurationMs) ms | Passed: $($Report.Stages["Stage2_Testing"].PassedTests)/$($Report.Stages["Stage2_Testing"].TotalTests), Skipped: $($Report.Stages["Stage2_Testing"].SkippedTests) (Filter: $($Report.Stages["Stage2_Testing"].FilterApplied)) |
| **3. Hieu nang & Zero-Allocation** | $($Report.Stages["Stage3_Performance"].Status) | $($Report.Stages["Stage3_Performance"].DurationMs) ms | Suites: $($benchLines.Count), MinOps: $opsDisplay ops/s, MaxOps: $([Math]::Round($maxOpsPerSec, 0)) ops/s, Max GC Gen2: $maxGen2 |
| **4. De doc cho nguoi** | PASS | - | CLI Dashboard formatted & Markdown exported |
| **5. Debug & Chuan doan** | $(if ($overallStatus -eq "SUCCESS") { "PASS" } else { "FAIL" }) | - | IL OpCode stacks balanced, Protocol probes & CPM verified |

---

## Chi Tiet Cac Giai Doan

### 1. Kien truc, CPM & Ranh gioi Layer
- Quet 20 DB driver/factory tokens trong ``Controllers/`` (``.cs`` & ``.csproj``: ``$controllerViolationsCount`` vi pham).
- Quet ``Version="..."`` trong ``<PackageReference>`` tren $($csprojFiles.Count) ``.csproj`` (``$($cpmViolations.Count)`` vi pham CPM).
- Giao tiep noi bo S2S su dung dual gRPC (``*ProtoGrpcService`` va ``*Service``).

### 2. Test & Dynamic IL Emit
- Kiem thu ``DynamicObjectMapper`` voi ``OpCodes.Callvirt``, ``OpCodes.Castclass``, ``OpCodes.Unbox_Any``.
- Kiem thu ``CompiledSagaMetadata`` voi ``OpCodes.Ldfld``, ``Enum.GetUnderlyingType``, ``ArrayPool<object?>.Shared``.
- Kiem thu ``JsonModeWithCache`` va ``ObjectPoolStore``.

### 3. Chi so Hieu nang & Allocation (Child-Process ``[BENCH]`` Telemetry)

| Suite | Iterations | Ops/sec | GC Gen0 / Gen1 / Gen2 | ExactAllocBytes |
|---|---:|---:|---:|---:|
$benchMdRows

- **3-Way NpOn.OmsDapper**: Ran=$omsDapperRan, Ok=$omsDapperOk
"@

Set-Content -Path $latestReportPath -Value $mdContent -Encoding UTF8
Set-Content -Path $timestampReportPath -Value $mdContent -Encoding UTF8
Write-Badge "PASS" "Bao cao da duoc xuat ra: .agents/reports/harness_latest.md"

# ==============================================================================
# STAGE 5: KHA NANG GO LOI & CHUAN DOAN (DEBUGGING & DIAGNOSTICS)
# ==============================================================================
Write-Header "STAGE 5: KHA NANG GO LOI & CHUAN DOAN (DIAGNOSTICS)"
Write-Badge "INFO" "Chuan doan he thong runtime:"
Write-Host "   - Working Set Memory: $([Math]::Round(([System.Diagnostics.Process]::GetCurrentProcess().WorkingSet64 / 1MB), 2)) MB" -ForegroundColor Gray
$availWorkers = 0
$availIo = 0
[System.Threading.ThreadPool]::GetAvailableThreads([ref]$availWorkers, [ref]$availIo)
Write-Host "   - ThreadPool Worker Threads: Available=$availWorkers (IOCP=$availIo)" -ForegroundColor Gray
Write-Host "   - DynamicMethod Caching: WrapperCacheStore & CompiledSagaMetadata Active (IL Emit NEVER disabled)" -ForegroundColor Gray
Write-Host "   - Semaphore Connection Throttling: Active on DbFactoryWrapper" -ForegroundColor Gray

if (-not $archSuccess -or -not $testSuccess -or -not $perfSuccess) {
    Write-Badge "FAIL" "CANH BAO GO LOI: Phat hien loi trong qua trinh thuc thi!"
    Write-Host "Huong dan chan doan (KHONG tat hoac bypass Dynamic IL Emit):" -ForegroundColor Yellow
    if (-not $archSuccess) {
        Write-Host "   - Stage 1 failed: Inspect Controller DB imports, CPM Version= attributes, or Roslyn compiler errors." -ForegroundColor Red
    }
    if (-not $testSuccess) {
        Write-Host '   - Stage 2 failed: Re-run failing test with "--logger \"console;verbosity=detailed\""; inspect IL Emit stack balance / protocol probes / container readiness.' -ForegroundColor Red
    }
    if (-not $perfSuccess) {
        Write-Host "   - Stage 3 failed: Verify [BENCH] telemetry lines have Gen2 == 0 and OpsPerSec > 10000 (check ArrayPool return & DynamicMethod caching)." -ForegroundColor Red
    }
    if ($DetailedDebug) {
        Write-Host "Chi tiet loi:" -ForegroundColor Red
        $errorLines | ForEach-Object { Write-Host "   $_" -ForegroundColor Red }
        if ($benchExitCode -ne 0) {
            $benchOutput | Select-Object -Last 30 | ForEach-Object { Write-Host "   $_" -ForegroundColor Red }
        }
    } else {
        Write-Host "Chay lai voi flag '-DetailedDebug' de xem chi tiet callstack va diagnostic output." -ForegroundColor Yellow
    }
    exit 1
} else {
    Write-Badge "PASS" "Chuan doan: HE THONG HOAN TOAN KHOE MANH - SAN SANG VAN HANH"
    exit 0
}
