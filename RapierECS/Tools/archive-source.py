"""Portable Unity source project, including editable CAD. Omit caches and local logs."""
import hashlib
from pathlib import Path
import zipfile

root = Path(__file__).resolve().parents[1]
output = root / 'Builds' / 'RapierECS-source.zip'
output.parent.mkdir(exist_ok=True)
files = [root / 'README.md', root / '.gitignore']
for directory in ('Assets', 'Packages', 'ProjectSettings', 'Craft', 'Tools', 'Documentation'):
    for path in (root / directory).rglob('*'):
        if any(part in ('target', '.git', '__pycache__', '.DS_Store') for part in path.relative_to(root).parts):
            continue
        if path.is_file():
            if path.is_symlink():
                raise ValueError(f'Unexpected symlink {path}')
            files.append(path)
with zipfile.ZipFile(output, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=8) as archive:
    for path in sorted(files):
        archive.write(path, 'RapierECS/' + path.relative_to(root).as_posix())
with zipfile.ZipFile(output) as archive:
    for path in files:
        name = 'RapierECS/' + path.relative_to(root).as_posix()
        if archive.read(name) != path.read_bytes():
            raise ValueError(f'Archive verification failed for {path}')
        if path.suffix == '.sh' and not (archive.getinfo(name).external_attr >> 16 & 0o111):
            raise ValueError(f'Missing executable bit on {path}')
    if sum(name.endswith('.sc') for name in archive.namelist()) < 5:
        raise ValueError('Missing SolidCraft models')
print(output, len(files), 'files', hashlib.sha256(output.read_bytes()).hexdigest())
