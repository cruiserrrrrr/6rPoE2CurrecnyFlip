param([string]$Runtime = 'win-x64')
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
dotnet test tests/Exchange.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
dotnet publish src/Exchange.Desktop -c Release -r $Runtime --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false `
    -o "artifacts/$Runtime"
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
& (Join-Path $PSScriptRoot 'build-ocr-worker.ps1') -Destination "artifacts/$Runtime/ocr-worker"
# Remove documentation left by earlier local builds.
foreach ($name in @('README.md', 'CHANGELOG.md', 'QUICKSTART.md', 'docs/QUICKSTART.md', 'docs/images/interface.png')) {
    Remove-Item (Join-Path "artifacts/$Runtime" $name) -Force -ErrorAction SilentlyContinue
}
[xml]$props = Get-Content Directory.Build.props
& (Join-Path $PSScriptRoot 'update-manifest.ps1') -Directory "artifacts/$Runtime" -Version $props.Project.PropertyGroup.Version
Write-Host "Ready: artifacts/$Runtime/6rFlip.exe"
