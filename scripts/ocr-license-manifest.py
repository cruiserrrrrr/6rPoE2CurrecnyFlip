"""Preserve dependency notices and record exact bundled OCR model hashes."""
import hashlib
import importlib.metadata
import json
from pathlib import Path
import shutil
import sys

target = Path(sys.argv[1])
licenses = target / 'licenses'
licenses.mkdir(exist_ok=True)
packages = []
for dist in importlib.metadata.distributions():
    name = dist.metadata['Name']
    packages.append(dict(name=name, version=dist.version,
                         license=dist.metadata.get('License-Expression') or dist.metadata.get('License')))
    for file in dist.files or []:
        if not any(token in file.name.lower() for token in ('license', 'licence', 'copying', 'notice')):
            continue
        source = Path(dist.locate_file(file))
        if not source.is_file() or source.suffix in ('.py', '.pyc', '.pyd'):
            continue
        dest = licenses / name / str(file).replace('..', '_')
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, dest)
python_license = Path(sys.base_prefix) / 'LICENSE.txt'
if python_license.exists():
    shutil.copyfile(python_license, licenses / 'Python-LICENSE.txt')
models = {str(p.relative_to(target)): hashlib.sha256(p.read_bytes()).hexdigest()
          for p in target.rglob('*.onnx')}
if len(models) < 3:
    raise RuntimeError('RapidOCR detector, recognizer and classifier models were not bundled')
(target / 'build-manifest.json').write_text(json.dumps(dict(python=sys.version, packages=packages,
    models=models), indent=2), encoding='utf-8')
