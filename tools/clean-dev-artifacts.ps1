# Safely removes generated .NET build/test/preview intermediate outputs without touching source files, Git history, user settings, or final dist packages.
param(
    [switch]$PreservePublish
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot

$targets = @(
    "ServerPickerX\bin\Debug",
    "ServerPickerX\obj",
    "ServerPickerX.Tests\bin",
    "ServerPickerX.Tests\obj",
    "ServerPickerPlus.Preview\bin",
    "ServerPickerPlus.Preview\obj"
)

if (-not $PreservePublish) {
    $targets += "ServerPickerX\bin\Release"
}

foreach ($rel in $targets) {
    $full = Join-Path $repoRoot $rel
    if (Test-Path -LiteralPath $full) {
        Write-Output "Cleaning: $rel"
        Remove-Item -LiteralPath $full -Recurse -Force
    }
}

Write-Output "Development artifact cleanup complete. Source code, .git, docs, and dist/ remain intact."
