# ==============================================================================
# Root entrypoint to run the NpOn.Net-V2 Agent Harness
# Usage:
#   .\run-harness.ps1
#   .\run-harness.ps1 -SkipBuild
#   .\run-harness.ps1 -DetailedDebug
#   .\run-harness.ps1 -LiveIntegration -DetailedDebug
#   .\run-harness.ps1 -LiveIntegration -IncludeChaos -RunBenchmarks -DetailedDebug
# ==============================================================================
param(
    [switch]$SkipBuild = $false,
    [switch]$DetailedDebug = $false,
    [switch]$LiveIntegration = $false,
    [switch]$IncludeChaos = $false,
    [switch]$RunBenchmarks = $false,
    [string]$Configuration = "Release"
)

& "$PSScriptRoot\.agents\harness\harness.ps1" `
    -SkipBuild:$SkipBuild `
    -DetailedDebug:$DetailedDebug `
    -LiveIntegration:$LiveIntegration `
    -IncludeChaos:$IncludeChaos `
    -RunBenchmarks:$RunBenchmarks `
    -Configuration $Configuration

exit $LASTEXITCODE
