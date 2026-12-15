$ErrorActionPreference = 'Stop'
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

$PortableDir = Join-Path $RepoRoot 'publish\portable'
$SetupDir = Join-Path $RepoRoot 'publish\setup'

Write-Host '=== 1/2 Publishing Single-File Portable JexAi.exe ==='
if (Test-Path $PortableDir) { Remove-Item $PortableDir -Recurse -Force }
dotnet publish (Join-Path $RepoRoot 'src\JexAi.App\JexAi.App.csproj') `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o $PortableDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host '=== 2/2 Publishing Single-File JexAi-Setup.exe ==='
if (Test-Path $SetupDir) { Remove-Item $SetupDir -Recurse -Force }
dotnet publish (Join-Path $RepoRoot 'installer\JexAi.Setup\JexAi.Setup.csproj') `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o $SetupDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host ''
Write-Host '=== Release Artifacts Ready ==='
Get-ChildItem $PortableDir, $SetupDir -File | Select-Object FullName, @{N='SizeMB';E={[math]::Round($_.Length/1MB,2)}}
