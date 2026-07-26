$ErrorActionPreference = "Stop"

$workspace = Split-Path -Parent $PSScriptRoot
$converter = Join-Path $workspace "vendor\Source2Roblox\publish\win-x64\Source2Roblox.exe"

if (-not (Test-Path -LiteralPath $converter)) {
  throw "Published converter was not found at $converter. Run converter:build first."
}

$output = & $converter -noPrompt 2>&1 | Out-String

if ($LASTEXITCODE -ne 0) {
  throw "Published converter exited with code $LASTEXITCODE.`n$output"
}

if ($output -notmatch '"type":"done"') {
  throw "Published converter did not emit its completion event.`n$output"
}

Write-Host "Self-contained converter smoke test passed."
