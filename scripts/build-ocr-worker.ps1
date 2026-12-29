param([string]$Destination = 'artifacts/win-x64/ocr-worker')
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
python -m venv artifacts/ocr-build-env
if ($LASTEXITCODE -ne 0) { throw 'Python 3.12 is required to build the OCR worker' }
$python = Join-Path $PWD 'artifacts/ocr-build-env/Scripts/python.exe'
& $python -m pip install -r src/Exchange.OcrWorker/requirements.txt pyinstaller==6.22.3
if ($LASTEXITCODE -ne 0) { throw 'OCR dependencies failed to install' }
$versionResource = Join-Path $PWD 'artifacts/ocr-version.txt'
& $python scripts/write-worker-version.py $versionResource
if ($LASTEXITCODE -ne 0) { throw 'OCR version resource failed' }
& $python -m PyInstaller --noconfirm --clean --onedir --name 6rFlip.Ocr `
    --version-file $versionResource `
    --collect-all rapidocr_onnxruntime --distpath artifacts/ocr-dist `
    --workpath artifacts/ocr-work --specpath artifacts src/Exchange.OcrWorker/worker.py
if ($LASTEXITCODE -ne 0) { throw 'OCR worker build failed' }
New-Item $Destination -ItemType Directory -Force | Out-Null
Copy-Item artifacts/ocr-dist/6rFlip.Ocr/* $Destination -Recurse -Force
& $python scripts/ocr-license-manifest.py $Destination
if ($LASTEXITCODE -ne 0) { throw 'OCR dependency manifest failed' }
