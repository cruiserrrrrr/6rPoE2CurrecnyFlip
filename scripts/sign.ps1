param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string]$CertificateThumbprint,
    [string]$Folder = 'artifacts/win-x64',
    [string]$SignTool = 'signtool.exe',
    [uri]$TimestampUrl = 'http://timestamp.digicert.com'
)
$ErrorActionPreference = 'Stop'
if ($TimestampUrl.Scheme -notin @('http', 'https')) { throw 'An HTTP RFC3161 timestamp service is required' }
$certificate = Get-Item "Cert:\CurrentUser\My\$CertificateThumbprint"
if (!$certificate.HasPrivateKey) { throw 'The signing certificate has no accessible private key' }
if ($certificate.NotAfter -le (Get-Date)) { throw 'The signing certificate has expired' }
$files = @((Join-Path $Folder '6rFlip.exe'), (Join-Path $Folder 'ocr-worker/6rFlip.Ocr.exe'))
foreach ($file in $files) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing release executable: $file" }
}
foreach ($file in $files) {
    & $SignTool sign /sha1 $CertificateThumbprint /s My /fd SHA256 /tr $TimestampUrl.AbsoluteUri /td SHA256 /d '6rFlip' $file
    if ($LASTEXITCODE -ne 0) { throw "Signing failed: $file" }
    & $SignTool verify /pa /all $file
    if ($LASTEXITCODE -ne 0) { throw "Signature verification failed: $file" }
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or
        $signature.SignerCertificate.Thumbprint -ne $CertificateThumbprint) {
        throw "The trusted timestamped publisher signature was not verified: $file"
    }
}
Write-Host 'Both executables have verified, timestamped signatures. Rebuild the ZIP and SHA256SUMS after signing.'
