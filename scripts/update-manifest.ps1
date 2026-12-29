param([Parameter(Mandatory)][string]$Directory, [Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path $Directory).Path
$files = @(Get-ChildItem $root -File -Recurse | Where-Object { $_.Name -ne 'update-manifest.json' } | ForEach-Object {
    @{ path = [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/'); sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
})
@{ schema = 1; version = $Version; files = $files } | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $root 'update-manifest.json') -Encoding utf8
