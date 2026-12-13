"""Statically inspect and extract NSIS; never execute the generated setup."""
from pathlib import Path, PureWindowsPath
import argparse
import hashlib
import json
import shutil
import stat
import subprocess

from package_support import application_directory, release_metadata, verify_managed_materials

workspace = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('--sevenzip', type=Path)
parser.add_argument('--build-record', type=Path,
                    help='build-result.json from an independent installer work directory')
args = parser.parse_args()
candidates = [args.sevenzip, Path(r'C:\Program Files\7-Zip\7z.exe'),
              Path(r'C:\Program Files\NVIDIA Corporation\NVIDIA App\7z.exe')]
if shutil.which('7z'):
    candidates.append(Path(shutil.which('7z')))
sevenzip = next((path for path in candidates if path is not None and path.is_file()), None)
if sevenzip is None:
    raise SystemExit('A local 7-Zip executable is required; pass --sevenzip <path>.')
build_path = args.build_record.resolve() if args.build_record else workspace / 'obj' / 'installer-build' / 'build-result.json'
if not build_path.is_file():
    if args.build_record:
        raise FileNotFoundError('Explicit build record was not found: ' + str(build_path))
    build_path = workspace / 'release' / f"ScriptureCompare-{release_metadata()['version']}-BUILD-RESULTS.json"
build = json.loads(build_path.read_text('utf-8'))
work = build_path.parent if args.build_record else workspace / 'obj' / 'installer-build'
assert work.resolve().is_relative_to((workspace / 'obj').resolve()), 'Verification work must remain below workspace obj.'
setup = Path(build['setup']).resolve()
manifest_path = Path(build['manifest']).resolve()
manifest = json.loads(manifest_path.read_text('utf-8'))

def sha(path):
    result = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            result.update(block)
    return result.hexdigest()

assert setup.is_relative_to((workspace / 'release').resolve())
assert sha(setup) == build['setup_sha256'], 'Setup changed after compilation.'
listing = subprocess.run([str(sevenzip), 'l', '-slt', '-sccUTF-8', str(setup)],
                         capture_output=True, check=True).stdout.decode('utf-8-sig')
assert 'Type = Nsis' in listing, 'The output is not a readable NSIS archive.'
entries = listing.split('----------', 1)[1]
paths = [line[7:] for line in entries.splitlines() if line.startswith('Path = ')]
assert paths, 'NSIS archive has no file entries.'
for name in paths:
    path = PureWindowsPath(name)
    assert not path.is_absolute() and not path.drive and '..' not in path.parts and ':' not in name, name

# Rechecking the same exact installer reuses one generated extraction directory.
target = workspace / 'obj' / 'installer-verification' / build['setup_sha256'][:24]
target = target.resolve()
assert target.is_relative_to((workspace / 'obj' / 'installer-verification').resolve())
target.mkdir(parents=True, exist_ok=True)
for existing in [target, *target.rglob('*')]:
    assert not existing.is_symlink() and not (getattr(existing.lstat(), 'st_file_attributes', 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT), existing
log = target / '7z-extract.log'
with log.open('wb') as stream:
    result = subprocess.run([str(sevenzip), 'x', '-y', '-bd', '-sccUTF-8', '-o' + str(target), str(setup)],
                            stdout=stream, stderr=subprocess.STDOUT)
if result.returncode:
    print(log.read_text('utf-8-sig', errors='replace'))
    raise SystemExit(result.returncode)

roots = [path.parent for path in target.rglob('install-manifest.json') if path.read_bytes() == manifest_path.read_bytes()]
assert len(roots) == 1, f'Expected one installation root containing the checked manifest, found {len(roots)}.'
payload = roots[0]
app = application_directory(payload, allow_legacy_flat='layout' not in manifest)
checked = 0
for item in manifest['payload_files']:
    relative = PureWindowsPath(item['path'])
    assert not relative.is_absolute() and '..' not in relative.parts
    path = payload.joinpath(*relative.parts)
    assert path.resolve().is_relative_to(target)
    assert path.is_file(), 'Missing extracted payload: ' + item['path']
    assert path.stat().st_size == item['bytes'] and sha(path) == item['sha256'], 'Payload mismatch: ' + item['path']
    checked += 1
assert (payload / 'install-manifest.json').read_bytes() == manifest_path.read_bytes()
assert (app / 'ScriptureCompare.exe').stat().st_size < 2 * 1024 * 1024
assert not list(payload.rglob('*.spb')) and not list(payload.rglob('*.scsermon'))
managed = verify_managed_materials(app / 'third-party' / 'managed', app, require_exact=True)
result = {
    'product': manifest['product'], 'version': manifest['version'],
    'channel': build.get('channel', 'stable'),
    'setup': str(setup), 'setup_sha256': build['setup_sha256'], 'setup_bytes': setup.stat().st_size,
    'extract_directory': str(target), 'extracted_payload': str(payload),
    'extracted_application': str(app), 'layout': manifest.get('layout', 'legacy-flat'),
    'payload_files_verified': checked, 'payload_bytes': build['payload_bytes'],
    'archive_type': 'Nsis', 'archive_paths_checked': len(paths),
    'all_payload_hashes_match': True, 'manifest_bytes_match': True,
    'managed_packages_verified': len(managed['packages']),
    'managed_distribution_materials_verified': len(managed['artifacts']),
    'installer_executed': False, 'uninstaller_executed': False,
    'installation_and_uninstallation_tested': False,
    'sevenzip': str(sevenzip)
}
(work / 'verification-result.json').write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n', 'utf-8')
(target / 'verification-result.json').write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n', 'utf-8')
log_directory = setup.parent / f"ScriptureCompare-{manifest['version']}-build-logs"
log_directory.mkdir(exist_ok=True)
(log_directory / '7z-extract.log').write_bytes(log.read_bytes())
(setup.parent / f"ScriptureCompare-{manifest['version']}-PACKAGE-VERIFICATION.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n', 'utf-8')
print(json.dumps(result, ensure_ascii=False, indent=2))
