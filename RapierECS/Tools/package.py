"""Pack only the portable UPM tree. Preserve native build sources and executable mode."""
import json,tarfile,hashlib,gzip
from pathlib import Path
root=Path(__file__).resolve().parents[1]
src=root/'Packages/com.dimaswift.rapier2d'
metadata=json.loads((src/'package.json').read_text())
dest=root/'Builds'/(metadata['name']+'-'+metadata['version']+'.tgz')
dest.parent.mkdir(exist_ok=True)
def normalize(info):
    info.mtime=0
    info.uid=info.gid=0
    info.uname=info.gname=""
    info.mode=0o755 if info.mode&0o111 else 0o644
    return info
with dest.open('wb') as raw, gzip.GzipFile(filename='',fileobj=raw,mode='wb',mtime=0) as zipped, tarfile.open(fileobj=zipped,mode='w',format=tarfile.PAX_FORMAT) as tar:
    for folder,dirs,files in __import__('os').walk(src):
        dirs[:]=sorted(d for d in dirs if d not in ('target','.git','__pycache__'))
        for name in sorted(files):
            f=Path(folder)/name
            if name=='.DS_Store': continue
            assert not f.is_symlink()
            tar.add(f,arcname='package/'+f.relative_to(src).as_posix(),recursive=False,filter=normalize)
with tarfile.open(dest) as tar:
    names=tar.getnames()
    assert all(n.startswith('package/') and '/target/' not in n for n in names)
    assert 'package/Native~/Cargo.lock' in names and 'package/Plugins/macOS/librapier_unity.dylib' in names
    for name in names:
        assert tar.extractfile(name).read()==(src/name[8:]).read_bytes()
print(dest, len(names),'files',hashlib.sha256(dest.read_bytes()).hexdigest())
