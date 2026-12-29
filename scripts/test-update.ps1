$ErrorActionPreference = 'Stop'
$root = Join-Path $PWD 'artifacts/update-check'
New-Item $root -ItemType Directory -Force | Out-Null
try {
    $target = Join-Path $root 'installed app'
    $stage = Join-Path $root 'prepared app'
    Copy-Item artifacts/win-x64 $target -Recurse
    Copy-Item artifacts/win-x64 $stage -Recurse
    # Include unrelated local files and data in the old install directory too.
    'my saved pairs' | Set-Content (Join-Path $target 'workspace.json')
    New-Item (Join-Path $target 'captures') -ItemType Directory | Out-Null
    'screenshot' | Set-Content (Join-Path $target 'captures/keep.png')
    'unrelated download' | Set-Content (Join-Path $target 'personal.txt')
    'old license notice' | Set-Content (Join-Path $target 'licenses/README.md')
    $dataPaths = @('workspace.json', 'captures/keep.png', 'personal.txt')
    $hashes = @{}
    foreach ($path in $dataPaths) { $hashes[$path] = (Get-FileHash (Join-Path $target $path)).Hash }
    # The test parent has already exited; a real update waits for the UI parent.
    $plan = Join-Path $root 'plan.json'
    @{ target = $target; parentId = 2147483647; parentStarted = 0; probe = $true } | ConvertTo-Json | Set-Content $plan -Encoding utf8
    $runner = Start-Process (Join-Path $stage '6rFlip.exe') -ArgumentList "--apply-update `"$plan`"" -WorkingDirectory $stage -PassThru -Wait
    $receipt = Get-Content (Join-Path $root 'result.json') -Raw | ConvertFrom-Json
    if ($runner.ExitCode -ne 0 -or $receipt.status -ne 'installed') { throw "Updater failed: $($receipt | ConvertTo-Json -Compress)" }
    if (!(Test-Path (Join-Path $root 'started'))) { throw 'Installed executable did not start' }
    foreach ($path in $dataPaths) {
        if ((Get-FileHash (Join-Path $target $path)).Hash -ne $hashes[$path]) { throw "Data changed: $path" }
    }
    if ((Get-FileHash (Join-Path $target 'licenses/README.md')).Hash -ne (Get-FileHash (Join-Path $stage 'licenses/README.md')).Hash) { throw 'Application file was not updated' }
    if ((Get-Content (Join-Path $root 'previous-app/licenses/README.md') -Raw).Trim() -ne 'old license notice') { throw 'Old app was not backed up' }
    @{ status = 'passed'; version = $receipt.version; checks = @('staged-process-start', 'manifest-verification', 'installed-process-start', 'data-preserved', 'unrelated-files-preserved', 'previous-app-backup', 'paths-with-spaces') } | ConvertTo-Json | Set-Content (Join-Path $root 'result.json') -Encoding utf8
} catch {
    @{ status = 'failed'; error = $_.ToString() } | ConvertTo-Json | Set-Content (Join-Path $root 'result.json') -Encoding utf8
    throw
}
