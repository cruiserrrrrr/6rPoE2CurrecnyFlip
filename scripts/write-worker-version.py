"""Generate the OCR executable's Windows version resource from shared metadata."""
import sys
from pathlib import Path
from xml.etree import ElementTree

root = Path(__file__).resolve().parents[1]
props = ElementTree.parse(root / 'Directory.Build.props').find('PropertyGroup')
version = props.findtext('Version')
parts = tuple(int(p) for p in version.split('.'))
parts = (parts + (0, 0, 0, 0))[:4]
values = {
    'CompanyName': props.findtext('Company'),
    'FileDescription': '6rFlip OCR worker',
    'FileVersion': version,
    'InternalName': '6rFlip.Ocr',
    'LegalCopyright': props.findtext('Copyright'),
    'OriginalFilename': '6rFlip.Ocr.exe',
    'ProductName': props.findtext('Product'),
    'ProductVersion': version,
}
strings = ',\n'.join('StringStruct(%r, %r)' % item for item in values.items())
resource = """# UTF-8
VSVersionInfo(ffi=FixedFileInfo(filevers=%r, prodvers=%r, mask=0x3f,
flags=0, OS=0x40004, fileType=1, subtype=0, date=(0, 0)),
kids=[StringFileInfo([StringTable('040904b0', [%s])]),
VarFileInfo([VarStruct('Translation', [1033, 1200])])])
""" % (parts, parts, strings)
Path(sys.argv[1]).write_text(resource, encoding='utf-8')
