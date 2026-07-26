param(
  [switch]$RestoreOnly
)

$ErrorActionPreference = "Stop"

$workspace = Split-Path -Parent $PSScriptRoot
$project = Join-Path $workspace "vendor\Source2Roblox\Source2Roblox.csproj"
$publishDir = Join-Path $workspace "vendor\Source2Roblox\publish\win-x64"

if ($RestoreOnly) {
  & dotnet restore $project --runtime win-x64 --configfile (Join-Path $workspace "NuGet.config")
  exit $LASTEXITCODE
}

& dotnet publish $project `
  --configuration Release `
  --runtime win-x64 `
  --self-contained true `
  --output $publishDir `
  --configfile (Join-Path $workspace "NuGet.config")

exit $LASTEXITCODE
