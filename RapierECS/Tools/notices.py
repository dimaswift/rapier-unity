"""Extract the pinned macOS Cargo dependency notices alongside the plugin."""
import json,subprocess
from pathlib import Path
package=Path(__file__).resolve().parents[1]/'Packages/com.dimaswift.rapier2d'
metadata=json.loads(subprocess.check_output(['cargo','metadata','--locked','--format-version','1','--filter-platform','aarch64-apple-darwin'],cwd=package/'Native~'))
records=['Native dependencies for the Apple silicon build. Cargo.lock records exact source checksums.']
texts={}
for item in metadata['packages']:
    if item['name']=='rapier_unity':continue
    root=Path(item['manifest_path']).parent
    name=item['name']+' '+item['version']
    records.append(name+' | '+item['license']+' | '+str(item['repository'] or item['homepage']))
    for path in sorted([*root.glob('LICENSE*'),*root.glob('NOTICE*'),*root.glob('COPYRIGHT*')]):
        if path.is_file():
            txt=path.read_text().strip()
            texts.setdefault(txt,[]).append(name)
for txt,names in texts.items():
    records.extend(['','='*64,', '.join(names),'',txt])
(package/'Third Party Notices.md').write_text('\n'.join(records)+'\n')
