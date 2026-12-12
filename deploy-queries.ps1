<#
.SYNOPSIS
    1-Command Atomic Zero-Downtime Query Deployment CLI for NpOn.QueryService.
.DESCRIPTION
    Parses query definitions from PostgreSQL SQL files (COPY blocks or INSERT/ON CONFLICT/dollar-quoted statements
    for public.tblmaster + public.fld_query_master), directories, wildcards, or a custom JSON file,
    executes a transactional BulkSyncQueries gRPC call to QueryService,
    triggers atomic write-through L2 cache swap, and publishes 1 Redis batch event to sync consumer L1 caches.
.EXAMPLE
    .\deploy-queries.ps1
    .\deploy-queries.ps1 -SqlPath PgSQLTable\seeds
    .\deploy-queries.ps1 -Codes account_get_by_id -DbTypes 3,5,10
    .\deploy-queries.ps1 -Endpoint http://localhost:40000 -FullReload
#>
param(
    [string]$Endpoint = "http://localhost:40000",
    [string[]]$SqlPath = @((Join-Path $PSScriptRoot "PgSQLTable\general.sql")),
    [string]$JsonPath = "",
    [string[]]$Codes = @(),
    [int[]]$DbTypes = @(),
    [string]$DeployVersion = "",
    [string]$SecretKey = "NpOn-InterService-Secret-Key-2024-Change-In-Production",
    [switch]$FullReload = $false
)

$ErrorActionPreference = "Stop"

function Unescape-PgCopyValue([string]$raw) {
    if ($raw -eq "\N") { return $null }
    $sb = [System.Text.StringBuilder]::new($raw.Length)
    for ($i = 0; $i -lt $raw.Length; $i++) {
        $ch = $raw[$i]
        if ($ch -eq '\' -and ($i + 1) -lt $raw.Length) {
            $next = $raw[$i + 1]
            switch ($next) {
                'n' { [void]$sb.Append("`n"); $i++ }
                'r' { [void]$sb.Append("`r"); $i++ }
                't' { [void]$sb.Append("`t"); $i++ }
                '\' { [void]$sb.Append('\'); $i++ }
                default { [void]$sb.Append($next); $i++ }
            }
        } else {
            [void]$sb.Append($ch)
        }
    }
    return $sb.ToString()
}

function Split-SqlStatements([string]$sqlText) {
    $statements = [System.Collections.Generic.List[string]]::new()
    $sb = [System.Text.StringBuilder]::new()
    $len = $sqlText.Length
    $i = 0

    while ($i -lt $len) {
        $ch = $sqlText[$i]

        # Line comment --
        if ($ch -eq '-' -and ($i + 1) -lt $len -and $sqlText[$i + 1] -eq '-') {
            while ($i -lt $len -and $sqlText[$i] -ne "`n") { $i++ }
            continue
        }

        # Block comment /* ... */
        if ($ch -eq '/' -and ($i + 1) -lt $len -and $sqlText[$i + 1] -eq '*') {
            $i += 2
            while (($i + 1) -lt $len -and -not ($sqlText[$i] -eq '*' -and $sqlText[$i + 1] -eq '/')) { $i++ }
            $i += 2
            continue
        }

        # Single-quoted string '...'
        if ($ch -eq "'") {
            [void]$sb.Append($ch)
            $i++
            while ($i -lt $len) {
                $c = $sqlText[$i]
                [void]$sb.Append($c)
                if ($c -eq "'") {
                    if (($i + 1) -lt $len -and $sqlText[$i + 1] -eq "'") {
                        $i++
                        [void]$sb.Append("'")
                    } else {
                        $i++
                        break
                    }
                }
                $i++
            }
            continue
        }

        # Dollar-quoted string $tag$...$tag$
        if ($ch -eq '$') {
            $rest = $sqlText.Substring($i, [Math]::Min(64, $len - $i))
            $m = [regex]::Match($rest, '^\$([A-Za-z_][A-Za-z0-9_]*)?\$')
            if ($m.Success) {
                $tag = $m.Value
                [void]$sb.Append($tag)
                $i += $tag.Length
                $endIdx = $sqlText.IndexOf($tag, $i, [System.StringComparison]::Ordinal)
                if ($endIdx -lt 0) {
                    throw "Unterminated PostgreSQL dollar-quoted string starting with $tag"
                }
                [void]$sb.Append($sqlText.Substring($i, $endIdx - $i))
                [void]$sb.Append($tag)
                $i = $endIdx + $tag.Length
                continue
            }
        }

        if ($ch -eq ';') {
            $stmt = $sb.ToString().Trim()
            if (-not [string]::IsNullOrWhiteSpace($stmt)) {
                $statements.Add($stmt)
            }
            [void]$sb.Clear()
            $i++
            continue
        }

        [void]$sb.Append($ch)
        $i++
    }

    $tail = $sb.ToString().Trim()
    if (-not [string]::IsNullOrWhiteSpace($tail)) {
        $statements.Add($tail)
    }
    return ,$statements.ToArray()
}

function Read-BalancedParens([string]$text, [int]$openParenIdx) {
    $len = $text.Length
    $depth = 0
    $i = $openParenIdx
    while ($i -lt $len) {
        $ch = $text[$i]
        if ($ch -eq "'") {
            $i++
            while ($i -lt $len) {
                if ($text[$i] -eq "'") {
                    if (($i + 1) -lt $len -and $text[$i + 1] -eq "'") { $i += 2; continue }
                    $i++
                    break
                }
                $i++
            }
            continue
        }
        if ($ch -eq '$') {
            $rest = $text.Substring($i, [Math]::Min(64, $len - $i))
            $m = [regex]::Match($rest, '^\$([A-Za-z_][A-Za-z0-9_]*)?\$')
            if ($m.Success) {
                $tag = $m.Value
                $i += $tag.Length
                $endIdx = $text.IndexOf($tag, $i, [System.StringComparison]::Ordinal)
                if ($endIdx -lt 0) { throw "Unterminated dollar quote $tag inside parentheses." }
                $i = $endIdx + $tag.Length
                continue
            }
        }
        if ($ch -eq '(') { $depth++ }
        elseif ($ch -eq ')') {
            $depth--
            if ($depth -eq 0) {
                return @{
                    Inner = $text.Substring($openParenIdx + 1, $i - $openParenIdx - 1)
                    EndIndex = $i
                }
            }
        }
        $i++
    }
    throw "Unbalanced parentheses in SQL statement."
}

function Parse-SqlTupleValues([string]$tupleBody) {
    $values = [System.Collections.Generic.List[object]]::new()
    $len = $tupleBody.Length
    $i = 0

    while ($i -lt $len) {
        while ($i -lt $len -and [char]::IsWhiteSpace($tupleBody[$i])) { $i++ }
        if ($i -ge $len) { break }

        $val = $null
        $ch = $tupleBody[$i]

        if ($ch -eq "'") {
            $sb = [System.Text.StringBuilder]::new()
            $i++
            while ($i -lt $len) {
                $c = $tupleBody[$i]
                if ($c -eq "'") {
                    if (($i + 1) -lt $len -and $tupleBody[$i + 1] -eq "'") {
                        [void]$sb.Append("'")
                        $i += 2
                        continue
                    }
                    $i++
                    break
                }
                [void]$sb.Append($c)
                $i++
            }
            $val = $sb.ToString()
        }
        elseif ($ch -eq '$') {
            $rest = $tupleBody.Substring($i, [Math]::Min(64, $len - $i))
            $m = [regex]::Match($rest, '^\$([A-Za-z_][A-Za-z0-9_]*)?\$')
            if (-not $m.Success) { throw "Unexpected '$' token in SQL tuple: $rest" }
            $tag = $m.Value
            $i += $tag.Length
            $endIdx = $tupleBody.IndexOf($tag, $i, [System.StringComparison]::Ordinal)
            if ($endIdx -lt 0) { throw "Unterminated dollar quote $tag in SQL tuple." }
            $val = $tupleBody.Substring($i, $endIdx - $i)
            $i = $endIdx + $tag.Length
        }
        else {
            $start = $i
            $depth = 0
            while ($i -lt $len) {
                $c = $tupleBody[$i]
                if ($c -eq '(') { $depth++ }
                elseif ($c -eq ')') { $depth-- }
                elseif ($c -eq ',' -and $depth -eq 0) { break }
                $i++
            }
            $rawTok = $tupleBody.Substring($start, $i - $start).Trim()
            # Strip trailing ::type cast if present
            if ($rawTok -match '^(.+?)::[A-Za-z0-9_\[\]\s]+$') {
                $rawTok = $Matches[1].Trim()
            }
            if ($rawTok -match '(?i)^NULL$') {
                $val = $null
            }
            elseif ($rawTok -match '^-?\d+$') {
                $val = [int]$rawTok
            }
            else {
                $val = $rawTok
            }
        }

        # Skip trailing whitespace and optional ::type cast after quoted literal
        while ($i -lt $len -and [char]::IsWhiteSpace($tupleBody[$i])) { $i++ }
        if ($i -lt $len -and ($i + 1) -lt $len -and $tupleBody[$i] -eq ':' -and $tupleBody[$i + 1] -eq ':') {
            while ($i -lt $len -and $tupleBody[$i] -ne ',') { $i++ }
        }
        while ($i -lt $len -and [char]::IsWhiteSpace($tupleBody[$i])) { $i++ }
        if ($i -lt $len -and $tupleBody[$i] -eq ',') { $i++ }

        $values.Add($val)
    }

    return ,$values.ToArray()
}

function Parse-SqlValueTuplesBlock([string]$valuesSection) {
    $tuples = [System.Collections.Generic.List[object]]::new()
    $len = $valuesSection.Length
    $i = 0
    while ($i -lt $len) {
        while ($i -lt $len -and ([char]::IsWhiteSpace($valuesSection[$i]) -or $valuesSection[$i] -eq ',')) { $i++ }
        if ($i -ge $len) { break }
        if ($valuesSection[$i] -ne '(') { break }
        $paren = Read-BalancedParens $valuesSection $i
        $tuples.Add((Parse-SqlTupleValues $paren.Inner))
        $i = $paren.EndIndex + 1
    }
    return ,$tuples.ToArray()
}

function Resolve-SqlFiles([string[]]$paths) {
    $rootDir = if (-not [string]::IsNullOrEmpty($PSScriptRoot)) { $PSScriptRoot } else { (Get-Location).Path }
    $files = [System.Collections.Generic.List[string]]::new()
    foreach ($p in $paths) {
        if ([string]::IsNullOrWhiteSpace($p)) { continue }
        $candidate = if ([System.IO.Path]::IsPathRooted($p)) { $p } else { Join-Path $rootDir $p }
        if (Test-Path $candidate -PathType Container) {
            Get-ChildItem -Path $candidate -Filter "*.sql" -File | Sort-Object Name | ForEach-Object {
                $files.Add($_.FullName)
            }
        }
        elseif ($candidate -match '[\*\?]') {
            Get-ChildItem -Path $candidate -File | Sort-Object Name | ForEach-Object {
                $files.Add($_.FullName)
            }
        }
        elseif (Test-Path $candidate -PathType Leaf) {
            $files.Add((Resolve-Path $candidate).Path)
        }
        else {
            throw "SQL path not found: $p ($candidate)"
        }
    }
    return ,$files.ToArray()
}

function Parse-QueriesFromSql([string[]]$filePaths, [string[]]$filterCodes, [int[]]$filterDbTypes) {
    $resolvedFiles = Resolve-SqlFiles $filePaths
    $tblMap = [ordered]@{}
    $idToKey = @{}
    $fldByKey = @{}

    foreach ($filePath in $resolvedFiles) {
        $lines = Get-Content -Path $filePath -Encoding UTF8
        $hasCopy = $false
        $mode = ""

        foreach ($line in $lines) {
            if ($line -match '^COPY public\.tblmaster\s*\(') {
                $hasCopy = $true
                $mode = "tblmaster"
                continue
            }
            if ($line -match '^COPY public\.fld_query_master\s*\(') {
                $hasCopy = $true
                $mode = "fld_query_master"
                continue
            }
            if ($mode -ne "" -and $line -eq '\.') {
                $mode = ""
                continue
            }

            if ($mode -eq "tblmaster" -and -not [string]::IsNullOrEmpty($line)) {
                $cols = $line -split "`t"
                if ($cols.Count -ge 9) {
                    $id = Unescape-PgCopyValue $cols[0]
                    $code = Unescape-PgCopyValue $cols[1]
                    $desc = Unescape-PgCopyValue $cols[2]
                    $execFunc = Unescape-PgCopyValue $cols[3]
                    $query = Unescape-PgCopyValue $cols[4]
                    $execTypeStr = Unescape-PgCopyValue $cols[5]
                    $serviceName = Unescape-PgCopyValue $cols[7]
                    $dbTypeStr = Unescape-PgCopyValue $cols[8]
                    $accessModeStr = if ($cols.Count -ge 10) { Unescape-PgCopyValue $cols[9] } else { $null }
                    $dbTypeVal = if ($null -ne $dbTypeStr) { [int]$dbTypeStr } else { $null }
                    $key = "$code::$dbTypeVal"

                    if ($id) { $idToKey[$id] = $key }
                    $tblMap[$key] = @{
                        id = $id
                        code = $code
                        description = $desc
                        exec_func = $execFunc
                        query = $query
                        exec_type = [int]$execTypeStr
                        service_name = $serviceName
                        db_type = $dbTypeVal
                        access_mode = if ($null -ne $accessModeStr) { [int]$accessModeStr } else { $null }
                        fields = [System.Collections.Generic.List[object]]::new()
                    }
                }
            }
            elseif ($mode -eq "fld_query_master" -and -not [string]::IsNullOrEmpty($line)) {
                $cols = $line -split "`t"
                if ($cols.Count -ge 8) {
                    $id = Unescape-PgCopyValue $cols[0]
                    $desc = Unescape-PgCopyValue $cols[1]
                    $tblId = Unescape-PgCopyValue $cols[2]
                    $fieldName = Unescape-PgCopyValue $cols[3]
                    $fieldTypeStr = Unescape-PgCopyValue $cols[4]
                    $fieldTypeString = Unescape-PgCopyValue $cols[6]
                    $orderSortStr = Unescape-PgCopyValue $cols[7]

                    $key = if ($idToKey.ContainsKey($tblId)) { $idToKey[$tblId] } else { $tblId }
                    if (-not $fldByKey.ContainsKey($key)) {
                        $fldByKey[$key] = [System.Collections.Generic.List[object]]::new()
                    }
                    $fldByKey[$key].Add(@{
                        id = $id
                        description = $desc
                        field_name = $fieldName
                        field_type = if ($null -ne $fieldTypeStr) { [int]$fieldTypeStr } else { $null }
                        field_type_string = $fieldTypeString
                        order_sort = if ($null -ne $orderSortStr) { [int]$orderSortStr } else { 0 }
                    })
                }
            }
        }

        if ($hasCopy) { continue }

        # Parse SQL INSERT / DELETE statements (including dollar-quoted bodies and CROSS JOIN VALUES)
        $sqlText = Get-Content -Path $filePath -Raw -Encoding UTF8
        $statements = Split-SqlStatements $sqlText

        foreach ($stmt in $statements) {
            if ($stmt -match '^(?is)INSERT\s+INTO\s+public\.tblmaster\s*\(') {
                $openCols = $stmt.IndexOf('(')
                $colsParen = Read-BalancedParens $stmt $openCols
                $colNames = @($colsParen.Inner -split ',' | ForEach-Object { $_.Trim().ToLowerInvariant() })

                $afterCols = $stmt.Substring($colsParen.EndIndex + 1)
                $valMatch = [regex]::Match($afterCols, '(?is)\bVALUES\b')
                if (-not $valMatch.Success) { continue }

                $valuesOpen = $afterCols.IndexOf('(', $valMatch.Index + $valMatch.Length)
                if ($valuesOpen -lt 0) { continue }
                $tuples = Parse-SqlValueTuplesBlock ($afterCols.Substring($valuesOpen))

                foreach ($vals in $tuples) {
                    if ($vals.Count -ne $colNames.Count) {
                        throw "Column count mismatch in INSERT INTO public.tblmaster in $filePath"
                    }
                    $row = @{}
                    for ($c = 0; $c -lt $colNames.Count; $c++) {
                        $row[$colNames[$c]] = $vals[$c]
                    }
                    $code = [string]$row["code"]
                    $dbTypeVal = if ($null -ne $row["db_type"]) { [int]$row["db_type"] } else { $null }
                    $key = "$code::$dbTypeVal"
                    $idVal = if ($row.ContainsKey("id") -and $row["id"]) { [string]$row["id"] } else { $null }
                    if ($idVal) { $idToKey[$idVal] = $key }

                    $tblMap[$key] = @{
                        id = $idVal
                        code = $code
                        description = if ($row.ContainsKey("description")) { $row["description"] } else { $null }
                        exec_func = if ($row.ContainsKey("execfunc")) { $row["execfunc"] } else { $null }
                        query = if ($row.ContainsKey("query")) { $row["query"] } else { $null }
                        exec_type = if ($row.ContainsKey("exectype") -and $null -ne $row["exectype"]) { [int]$row["exectype"] } else { 1 }
                        service_name = if ($row.ContainsKey("service_name")) { $row["service_name"] } else { $null }
                        db_type = $dbTypeVal
                        access_mode = if ($row.ContainsKey("access_mode") -and $null -ne $row["access_mode"]) { [int]$row["access_mode"] } else { $null }
                        fields = [System.Collections.Generic.List[object]]::new()
                    }
                }
            }
            elseif ($stmt -match "(?is)^DELETE\s+FROM\s+public\.fld_query_master\b.*\bcode\s*=\s*'([^']+)'") {
                $delCode = $Matches[1]
                if ($stmt -match "(?is)\bdb_type\s*=\s*(\d+)") {
                    $delDb = [int]$Matches[1]
                    $fldByKey["$delCode::$delDb"] = [System.Collections.Generic.List[object]]::new()
                }
                else {
                    foreach ($k in @($tblMap.Keys)) {
                        if ($tblMap[$k].code -eq $delCode) {
                            $fldByKey[$k] = [System.Collections.Generic.List[object]]::new()
                        }
                    }
                }
            }
            elseif ($stmt -match '(?is)^INSERT\s+INTO\s+public\.fld_query_master\b') {
                if ($stmt -match "(?is)CROSS\s+JOIN\s*\(\s*VALUES\b") {
                    $valPos = [regex]::Match($stmt, "(?is)CROSS\s+JOIN\s*\(\s*VALUES\b")
                    $innerValuesStart = $stmt.IndexOf('(', $valPos.Index + $valPos.Length - 1)
                    # Find closing ')' of CROSS JOIN (VALUES ...) AS v(...)
                    $cjOpen = $stmt.IndexOf('(', $valPos.Index)
                    $cjBlock = Read-BalancedParens $stmt $cjOpen
                    $afterCj = $stmt.Substring($cjBlock.EndIndex + 1)

                    $aliasMatch = [regex]::Match($afterCj, '(?is)^\s*(?:AS\s+)?[A-Za-z_][A-Za-z0-9_]*\s*\(')
                    if (-not $aliasMatch.Success) { continue }
                    $aliasOpen = $afterCj.IndexOf('(')
                    $aliasParen = Read-BalancedParens $afterCj $aliasOpen
                    $vCols = @($aliasParen.Inner -split ',' | ForEach-Object { $_.Trim().ToLowerInvariant() })

                    $wherePart = $afterCj.Substring($aliasParen.EndIndex + 1)
                    if ($wherePart -notmatch "(?is)\bt\.code\s*=\s*'([^']+)'") { continue }
                    $targetCode = $Matches[1]
                    $targetDb = if ($wherePart -match "(?is)\bt\.db_type\s*=\s*(\d+)") { [int]$Matches[1] } else { $null }

                    $valuesBodyMatch = [regex]::Match($cjBlock.Inner, '(?is)^\s*VALUES\s*')
                    $tuples = Parse-SqlValueTuplesBlock ($cjBlock.Inner.Substring($valuesBodyMatch.Length))

                    $targetKeys = @()
                    if ($null -ne $targetDb) {
                        $targetKeys = @("$targetCode::$targetDb")
                    }
                    else {
                        $targetKeys = @($tblMap.Keys | Where-Object { $tblMap[$_].code -eq $targetCode })
                    }

                    foreach ($tk in $targetKeys) {
                        if (-not $fldByKey.ContainsKey($tk)) {
                            $fldByKey[$tk] = [System.Collections.Generic.List[object]]::new()
                        }
                        foreach ($vals in $tuples) {
                            if ($vals.Count -ne $vCols.Count) {
                                throw "Column count mismatch in fld_query_master CROSS JOIN VALUES for $targetCode in $filePath"
                            }
                            $frow = @{}
                            for ($c = 0; $c -lt $vCols.Count; $c++) {
                                $frow[$vCols[$c]] = $vals[$c]
                            }
                            $fldByKey[$tk].Add(@{
                                id = if ($frow.ContainsKey("id") -and $frow["id"]) { [string]$frow["id"] } else { $null }
                                description = if ($frow.ContainsKey("description")) { $frow["description"] } else { $null }
                                field_name = [string]$frow["field_name"]
                                field_type = if ($frow.ContainsKey("field_type") -and $null -ne $frow["field_type"]) { [int]$frow["field_type"] } else { $null }
                                field_type_string = if ($frow.ContainsKey("field_type_string")) { $frow["field_type_string"] } else { $null }
                                order_sort = if ($frow.ContainsKey("order_sort") -and $null -ne $frow["order_sort"]) { [int]$frow["order_sort"] } else { 0 }
                            })
                        }
                    }
                }
            }
        }
    }

    $queries = [System.Collections.Generic.List[object]]::new()
    foreach ($key in $tblMap.Keys) {
        $entry = $tblMap[$key]
        if ($filterCodes.Count -gt 0 -and ($filterCodes -notcontains $entry.code)) {
            continue
        }
        if ($filterDbTypes.Count -gt 0 -and ($null -eq $entry.db_type -or ($filterDbTypes -notcontains [int]$entry.db_type))) {
            continue
        }
        if ($fldByKey.ContainsKey($key)) {
            $entry.fields.AddRange($fldByKey[$key])
        }
        $queries.Add($entry)
    }

    return ,$queries.ToArray()
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()
if ([string]::IsNullOrWhiteSpace($DeployVersion)) {
    $DeployVersion = "v-" + (Get-Date -Format "yyyyMMddHHmmss") + "-" + ([guid]::NewGuid().ToString("N").Substring(0, 6))
}

$payloadObj = $null
if (-not [string]::IsNullOrWhiteSpace($JsonPath)) {
    if (-not (Test-Path $JsonPath)) { throw "JSON file not found: $JsonPath" }
    $raw = Get-Content -Path $JsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $qList = if ($raw.queries) { @($raw.queries) } else { @($raw) }
    if ($Codes.Count -gt 0) {
        $qList = @($qList | Where-Object { $Codes -contains $_.code })
    }
    if ($DbTypes.Count -gt 0) {
        $qList = @($qList | Where-Object { $null -ne $_.db_type -and ($DbTypes -contains [int]$_.db_type) })
    }
    $payloadObj = @{
        deploy_version = $DeployVersion
        is_full_reload = [bool]$FullReload
        queries = $qList
    }
}
else {
    $parsedQueries = Parse-QueriesFromSql -filePaths $SqlPath -filterCodes $Codes -filterDbTypes $DbTypes
    $payloadObj = @{
        deploy_version = $DeployVersion
        is_full_reload = [bool]$FullReload
        queries = $parsedQueries
    }
}

if (-not $payloadObj.queries -or $payloadObj.queries.Count -eq 0) {
    throw "No queries matched for deployment."
}

# Materialize lightweight cached .NET 10 gRPC deployer in ignored artifacts/query-deployer
$deployerDir = Join-Path $PSScriptRoot "artifacts\query-deployer"
$deployerCsproj = Join-Path $deployerDir "NpOn.QueryDeployer.csproj"
$deployerProgram = Join-Path $deployerDir "Program.cs"
$deployerBin = Join-Path $deployerDir "bin\Release\net10.0\NpOn.QueryDeployer.dll"

if (-not (Test-Path $deployerDir)) {
    New-Item -ItemType Directory -Path $deployerDir -Force | Out-Null
}

$csprojXml = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Grpc.Net.Client" />
    <PackageReference Include="protobuf-net.Grpc.ClientFactory" />
    <PackageReference Include="NpOn.Grpc" />
    <PackageReference Include="NpOn.IQueryService" />
    <PackageReference Include="NpOn.QueryServiceCommand" />
    <PackageReference Include="NpOn.QueryServiceReadModel" />
  </ItemGroup>
</Project>
'@

$programCs = @'
using System.Text.Json;
using System.Text.Json.Serialization;
using Common.Extensions.NpOn.HeaderConfig;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;
using MicroServices.Query.Contract.NpOn.QueryServiceCommand.Commands;
using MicroServices.Query.Service.NpOn.IQueryService;
using ProtoBuf.Grpc.Client;

if (args.Length < 3)
{
    Console.Error.WriteLine("Usage: NpOn.QueryDeployer <endpoint> <secretKey> <payloadJsonPath>");
    return 2;
}

string endpoint = args[0];
string secretKey = args[1];
string payloadPath = args[2];

var jsonText = await File.ReadAllTextAsync(payloadPath);
var dto = JsonSerializer.Deserialize<DeployPayloadDto>(jsonText)
          ?? throw new InvalidOperationException("Invalid query deploy JSON payload.");

var request = new BulkSyncQueriesCommand
{
    DeployVersion = dto.DeployVersion ?? string.Empty,
    IsFullReload = dto.IsFullReload
};

foreach (var q in dto.Queries)
{
    var item = new TblMasterSyncItemCommand
    {
        Id = string.IsNullOrWhiteSpace(q.Id) ? null : q.Id,
        Code = q.Code,
        Description = q.Description,
        ExecFunc = q.ExecFunc,
        Query = q.Query,
        ExecType = q.ExecType,
        ServiceName = q.ServiceName,
        DbType = q.DbType,
        AccessMode = q.AccessMode
    };

    if (q.Fields != null)
    {
        foreach (var f in q.Fields)
        {
            item.Fields.Add(new FldQueryMasterSyncCommand
            {
                Id = string.IsNullOrWhiteSpace(f.Id) ? null : f.Id,
                FieldName = f.FieldName,
                FieldType = f.FieldType,
                FieldTypeString = f.FieldTypeString,
                OrderSort = f.OrderSort,
                Description = f.Description
            });
        }
    }

    request.Queries.Add(item);
}

const string serviceName = "QueryDeployCli";
var tokenService = new InterServiceTokenService(secretKey, TimeSpan.FromMinutes(15));
string token = tokenService.GenerateToken(serviceName);

AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
GrpcClientFactory.AllowUnencryptedHttp2 = true;
using var channel = GrpcChannel.ForAddress(endpoint);
var invoker = channel.Intercept(metadata =>
{
    metadata.Add(DefaultHeaderConstant.GrpcInterServiceAuthToken, token);
    metadata.Add(DefaultHeaderConstant.GrpcInterServiceServiceName, serviceName);
    return metadata;
});
var client = invoker.CreateGrpcService<IFldMasterService>();
var reply = await client.BulkSyncQueries(request);

Console.WriteLine(JsonSerializer.Serialize(new
{
    reply.Status,
    SyncedCount = reply.Data?.SyncedCount ?? 0,
    DeployVersion = reply.Data?.DeployVersion ?? request.DeployVersion ?? string.Empty,
    BroadcastReceivers = reply.Data?.BroadcastReceivers ?? 0,
    reply.ErrorMessages
}));

return reply.Status ? 0 : 1;

file sealed class DeployPayloadDto
{
    [JsonPropertyName("deploy_version")] public string? DeployVersion { get; set; }
    [JsonPropertyName("is_full_reload")] public bool IsFullReload { get; set; }
    [JsonPropertyName("queries")] public List<QueryDto> Queries { get; set; } = [];
}

file sealed class QueryDto
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("code")] public required string Code { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("exec_func")] public string? ExecFunc { get; set; }
    [JsonPropertyName("query")] public string? Query { get; set; }
    [JsonPropertyName("exec_type")] public int ExecType { get; set; }
    [JsonPropertyName("service_name")] public string? ServiceName { get; set; }
    [JsonPropertyName("db_type")] public int? DbType { get; set; }
    [JsonPropertyName("access_mode")] public int? AccessMode { get; set; }
    [JsonPropertyName("fields")] public List<FieldDto>? Fields { get; set; }
}

file sealed class FieldDto
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("field_name")] public required string FieldName { get; set; }
    [JsonPropertyName("field_type")] public int? FieldType { get; set; }
    [JsonPropertyName("field_type_string")] public string? FieldTypeString { get; set; }
    [JsonPropertyName("order_sort")] public int OrderSort { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
}
'@

$needBuild = -not (Test-Path $deployerBin)
if (-not (Test-Path $deployerCsproj) -or ((Get-Content $deployerCsproj -Raw) -ne $csprojXml)) {
    Set-Content -Path $deployerCsproj -Value $csprojXml -Encoding UTF8
    $needBuild = $true
}
if (-not (Test-Path $deployerProgram) -or ((Get-Content $deployerProgram -Raw) -ne $programCs)) {
    Set-Content -Path $deployerProgram -Value $programCs -Encoding UTF8
    $needBuild = $true
}

if ($needBuild) {
    Write-Host "[QUERY DEPLOY] Building cached gRPC deployer CLI..." -ForegroundColor Cyan
    dotnet build $deployerCsproj -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Failed to build NpOn.QueryDeployer." }
}

$tmpPayload = Join-Path $deployerDir "last_payload.json"
$payloadObj | ConvertTo-Json -Depth 10 | Set-Content -Path $tmpPayload -Encoding UTF8

Write-Host "[QUERY DEPLOY] Pushing $($payloadObj.queries.Count) query definition(s) to $Endpoint (DeployVersion=$DeployVersion)..." -ForegroundColor Cyan
$resultJson = dotnet $deployerBin $Endpoint $SecretKey $tmpPayload
$exitCode = $LASTEXITCODE
$sw.Stop()

if ($exitCode -ne 0) {
    Write-Host "[QUERY DEPLOY] FAILED ($($sw.ElapsedMilliseconds) ms): $resultJson" -ForegroundColor Red
    exit $exitCode
}

Write-Host "[QUERY DEPLOY] SUCCESS ($($sw.ElapsedMilliseconds) ms): $resultJson" -ForegroundColor Green
