"""Fetch a pinned, official portable compiler into obj. Never install it."""
from pathlib import Path, PurePosixPath
from urllib.request import Request, urlopen
import hashlib
import json
import shutil
import stat
import subprocess
import zipfile

workspace = Path(__file__).resolve().parents[1]
lock = json.loads(Path(__file__).with_name('nsis-tool-lock.json').read_text('utf-8'))
cache = workspace / 'obj' / 'installer-tools'
archive = cache / f"nsis-{lock['version']}.zip"
target = cache / f"nsis-{lock['version']}"
saved_archive = workspace / 'local-data' / 'build-cache' / f"nsis-{lock['version']}.zip"
cache.mkdir(parents=True, exist_ok=True)
assert archive.resolve().parent == cache.resolve() and target.resolve().parent == cache.resolve()
assert saved_archive.resolve().is_relative_to(workspace.resolve())

def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

if not archive.exists() and saved_archive.exists():
    if sha(saved_archive) != lock['zip_sha256']:
        raise RuntimeError('Saved NSIS download does not match the pinned hash.')
    shutil.copy2(saved_archive, archive)
if not archive.exists():
    request = Request(lock['download_url'], headers={'User-Agent': 'ScriptureCompare-build/1.0'})
    with urlopen(request, timeout=45) as response:
        data = response.read(10 * 1024 * 1024 + 1)
    if len(data) > 10 * 1024 * 1024 or hashlib.sha256(data).hexdigest() != lock['zip_sha256']:
        raise RuntimeError('Official NSIS archive does not match the pinned hash.')
    archive.write_bytes(data)
if sha(archive) != lock['zip_sha256']:
    raise RuntimeError('Cached NSIS archive does not match the pinned hash.')
if not saved_archive.exists():
    saved_archive.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(archive, saved_archive)
if sha(saved_archive) != lock['zip_sha256']:
    raise RuntimeError('Saved NSIS download does not match the pinned hash.')

with zipfile.ZipFile(archive) as zipped:
    assert len(zipped.infolist()) < 10000 and sum(item.file_size for item in zipped.infolist()) < 100 * 1024 * 1024
    for entry in zipped.infolist():
        name = PurePosixPath(entry.filename.replace('\\', '/'))
        assert not name.is_absolute() and not any(part == '..' or ':' in part for part in name.parts)
        assert not stat.S_ISLNK(entry.external_attr >> 16)
        parts = name.parts[1:] if name.parts and name.parts[0] == target.name else name.parts
        destination = target.joinpath(*parts).resolve()
        assert destination == target.resolve() or destination.is_relative_to(target.resolve())
        if entry.is_dir():
            destination.mkdir(parents=True, exist_ok=True)
        else:
            destination.parent.mkdir(parents=True, exist_ok=True)
            with zipped.open(entry) as source, destination.open('wb') as output:
                shutil.copyfileobj(source, output)
    assert zipped.testzip() is None

compiler = target / 'makensis.exe'
assert sha(compiler) == lock['compiler_sha256']
version = subprocess.run([str(compiler), '/VERSION'], capture_output=True, check=True).stdout.decode('utf-8-sig').strip()
assert version == 'v' + lock['version']
assert (target / 'COPYING').is_file()
print(json.dumps({'compiler': str(compiler), 'version': version, 'archive_sha256': sha(archive), 'installed': False}))
