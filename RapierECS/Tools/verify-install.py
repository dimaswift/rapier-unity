"""Confirm UPM extracted the intended tarball, including the native ABI and tests."""
from pathlib import Path
import json
import sys
import tarfile

root = Path(__file__).resolve().parents[1]
project = Path(sys.argv[1])
package = root / 'Packages/com.dimaswift.rapier2d'
metadata = json.loads((package / 'package.json').read_text())
name = metadata['name']
lock = json.loads((project / 'Packages/packages-lock.json').read_text())
entry = lock['dependencies'][name]
expected = sys.argv[2] if len(sys.argv)>2 else 'local-tarball'
if entry['source'] != expected:
    raise SystemExit(f'Consumer did not resolve {expected}')
directory, = (project / 'Library/PackageCache').glob(name + '@*')
archive = root / 'Builds' / (name + '-' + metadata['version'] + '.tgz')
with tarfile.open(archive) as tar:
    for member in tar.getmembers():
        file = Path(member.name).relative_to('package')
        data = tar.extractfile(member).read()
        if data != (package / file).read_bytes() or data != (directory / file).read_bytes():
            raise SystemExit(f'Source, archive or installed file differs for {file}')
    print(f'Verified {len(tar.getmembers())} package files in {project.name}')
