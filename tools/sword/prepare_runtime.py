"""Restore the fixed upstream SWORD DLLs; never load or execute downloaded code here."""
from pathlib import Path
import hashlib
import json
import os
import tarfile
import urllib.request

here = Path(__file__).resolve().parent
root = here.parent.parent
lock = json.loads((here / 'native-lock.json').read_text(encoding='utf-8'))
native = here / 'runtime' / 'native'
checks = lock['dll_sha256']

def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()

for name in checks:
    if Path(name).name != name or not name.lower().endswith('.dll'):
        raise ValueError('Invalid native dependency name in lock file')
if not all((native / name).is_file() and digest(native / name) == expected for name, expected in checks.items()):
    cache = root / 'obj' / 'sword-cache'
    cache.mkdir(parents=True, exist_ok=True)
    archive = cache / 'sword-ucrt.tar.xz'
    if not archive.is_file() or digest(archive) != lock['archive_sha256']:
        temporary = archive.with_suffix('.download')
        request = urllib.request.Request(lock['url'], headers={'User-Agent':'Mozilla/5.0 ScriptureCompare-build'})
        with urllib.request.urlopen(request, timeout=60) as source, temporary.open('wb') as target:
            size = 0
            while block := source.read(1024 * 1024):
                size += len(block)
                if size > 64 * 1024 * 1024:
                    raise ValueError('Upstream archive exceeds expected size')
                target.write(block)
        if digest(temporary) != lock['archive_sha256']:
            raise ValueError('Upstream SWORD archive does not match the fixed release hash')
        os.replace(temporary, archive)
    native.mkdir(parents=True, exist_ok=True)
    with tarfile.open(archive, 'r:xz') as package:
        members = {}
        for member in package.getmembers():
            name = Path(member.name).name
            if name not in checks:
                continue
            if not member.isfile() or name in members or member.size > 64 * 1024 * 1024:
                raise ValueError('Unexpected duplicate or invalid DLL in upstream archive')
            members[name] = member
        if set(members) != set(checks):
            raise ValueError('Upstream release is missing required DLLs')
        for name, member in members.items():
            stream = package.extractfile(member)
            if stream is None:
                raise ValueError('Could not read DLL from upstream archive')
            data = stream.read(64 * 1024 * 1024 + 1)
            if hashlib.sha256(data).hexdigest() != checks[name]:
                raise ValueError('Native dependency hash mismatch: ' + name)
            temporary = native / (name + '.tmp')
            temporary.write_bytes(data)
            os.replace(temporary, native / name)
(native / 'SHA256SUMS.json').write_text(json.dumps(checks, indent=2)+'\n', encoding='utf-8')
print('Verified SWORD native runtime:', lock['release'], len(checks), 'DLLs')
