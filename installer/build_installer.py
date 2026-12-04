"""Compile a stable setup from an already validated, separate-file payload.

This script only runs the NSIS compiler. It never starts setup or uninstallation.
"""
from pathlib import Path
import argparse
import hashlib
import json
import stat
import subprocess
import sys

from package_support import (BUILD_MARKER, release_metadata,
                             verify_managed_materials)

workspace = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser()
parser.add_argument('--payload', type=Path, default=workspace / 'release' / 'ScriptureCompare-Installer-Payload')
parser.add_argument('--prepare-tool', action='store_true')
args = parser.parse_args()
metadata = release_metadata()
payload = args.payload.resolve()
release = (workspace / 'release').resolve()
assert payload.is_relative_to(release), 'The payload must stay inside this workspace release directory.'
assert payload.is_dir()
lock = json.loads(Path(__file__).with_name('nsis-tool-lock.json').read_text('utf-8'))
compiler = workspace / 'obj' / 'installer-tools' / ('nsis-' + lock['version']) / 'makensis.exe'

def sha(path):
    result = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            result.update(block)
    return result.hexdigest()

if args.prepare_tool:
    subprocess.run([sys.executable, str(Path(__file__).with_name('prepare_nsis.py'))], check=True)
assert compiler.is_file() and sha(compiler) == lock['compiler_sha256'], 'Prepare the pinned portable NSIS compiler first.'
assert (payload / 'ScriptureCompare.exe').stat().st_size < 2 * 1024 * 1024, 'A single-file application is not an installer payload.'
assert (payload / 'ScriptureCompare.dll').stat().st_size > 10000
runtime = json.loads((payload / 'ScriptureCompare.runtimeconfig.json').read_text('utf-8'))
assert runtime.get('runtimeOptions', {}).get('includedFrameworks'), 'The folder payload must include its own .NET runtime.'
assert (payload / 'ScriptureCompare.deps.json').is_file()
dependencies = json.loads((payload / 'ScriptureCompare.deps.json').read_text('utf-8'))
assert ('ScriptureCompare/' + metadata['version']) in dependencies['libraries'], 'The published app version does not match this release.'
verify_managed_materials(payload / 'third-party' / 'managed', payload, require_exact=True)

work = workspace / 'obj' / 'installer-build'
work.mkdir(parents=True, exist_ok=True)
manifest_path = work / 'install-manifest.json'
include_path = work / 'PayloadFiles.nsh'
setup = release / metadata['setup_filename']
files = []
for path in sorted(payload.rglob('*')):
    if not path.is_file():
        continue
    assert path.resolve().is_relative_to(payload), path
    assert not path.is_symlink() and not (path.stat().st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT), path
    relative = path.relative_to(payload)
    name = relative.as_posix()
    if name == BUILD_MARKER:
        continue
    assert '..' not in relative.parts and ':' not in name and '\n' not in name
    assert path.suffix.lower() != '.spb' and 'settings' not in path.name.lower() and path.suffix.lower() != '.scsermon', name
    if name.startswith('tools/sword/'):
        component = 'SWORD'
    elif name == 'cmn-cu89s_usfm.zip':
        component = 'BIBLE'
    elif name.startswith('docs/') or name in ('First-Use.txt', 'Bible-Import-Guide.txt'):
        component = 'GUIDES'
    else:
        component = 'CORE'
    files.append({'path': name, 'bytes': path.stat().st_size, 'sha256': sha(path), 'component': component, 'keep_on_uninstall': component == 'BIBLE'})

assert files and sum(item['component'] == 'SWORD' for item in files) > 20
assert sum(item['component'] == 'BIBLE' for item in files) == 1
manifest = {'product': metadata['product'], 'version': metadata['version'], 'payload_files': files,
            'deployment': 'self-contained Windows x64, separate apphost / managed DLLs / runtime / tools / guides / sample Bible',
            'user_data_removed_on_uninstall': False, 'sample_bible_removed_on_uninstall': False}
manifest_path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + '\n', 'utf-8')

def nsis(value):
    return str(value).replace('$', '$$').replace('"', '$\\"')

lines = ['; Generated from the checked payload manifest. Do not edit.']
for component in ('CORE', 'SWORD', 'BIBLE', 'GUIDES'):
    selected = [item for item in files if item['component'] == component]
    lines.append(f'!macro INSTALL_{component}_FILES')
    last_parent = None
    for item in selected:
        path = Path(item['path'])
        parent = '' if path.parent == Path('.') else '\\' + str(path.parent)
        if parent != last_parent:
            lines.append(f'  SetOutPath "$INSTDIR{nsis(parent)}"')
            last_parent = parent
        lines.append(f'  File "/oname={nsis(path.name)}" "{nsis(payload / path)}"')
    if component == 'CORE':
        lines.extend(['  SetOutPath "$INSTDIR"', f'  File /oname=install-manifest.json "{nsis(manifest_path)}"'])
    lines.extend(['!macroend', ''])
    if component != 'BIBLE':
        lines.append(f'!macro UNINSTALL_{component}_FILES')
        directories = set()
        for item in selected:
            path = Path(item['path'])
            lines.append(f'  Delete "$INSTDIR\\{nsis(path)}"')
            for parent in path.parents:
                if parent != Path('.'):
                    directories.add(parent)
        for directory in sorted(directories, key=lambda path: (-len(path.parts), str(path))):
            lines.append(f'  RMDir "$INSTDIR\\{nsis(directory)}"')
        lines.extend(['!macroend', ''])
include_path.write_text('\n'.join(lines), 'utf-8')

command = [str(compiler), '/NOCONFIG', '/INPUTCHARSET', 'UTF8', '/V2', '/WX',
           '/DPAYLOAD_FILE_LIST=' + str(include_path), '/DOUTPUT_SETUP=' + str(setup),
           '/DPRODUCT_VERSION=' + metadata['version'], '/DPRODUCT_FILE_VERSION=' + metadata['file_version'],
           str(Path(__file__).with_name('ScriptureCompare.nsi'))]
assert '/LAUNCH' not in command
log_path = work / 'compiler.log'
with log_path.open('wb') as log:
    result = subprocess.run(command, cwd=workspace, stdout=log, stderr=subprocess.STDOUT)
if result.returncode:
    print(log_path.read_text('utf-8-sig', errors='replace'))
    raise SystemExit(result.returncode)
assert setup.is_file() and setup.stat().st_size > 1000000
public_manifest = release / f"ScriptureCompare-{metadata['version']}-INSTALL-MANIFEST.json"
public_manifest.write_bytes(manifest_path.read_bytes())
log_directory = release / f"ScriptureCompare-{metadata['version']}-build-logs"
log_directory.mkdir(exist_ok=True)
public_log = log_directory / 'nsis-compiler.log'
public_log.write_bytes(log_path.read_bytes())
record = {'product': metadata['product'], 'version': metadata['version'],
          'setup': str(setup), 'setup_bytes': setup.stat().st_size, 'setup_sha256': sha(setup),
          'payload': str(payload), 'payload_files': len(files), 'payload_bytes': sum(item['bytes'] for item in files),
          'components': {component: sum(item['component'] == component for item in files) for component in ('CORE', 'SWORD', 'BIBLE', 'GUIDES')},
          'manifest': str(public_manifest), 'compiler_version': lock['version'], 'compiler_sha256': sha(compiler),
          'installer_executed': False, 'uninstaller_executed': False, 'compiler_log': str(public_log)}
(work / 'build-result.json').write_text(json.dumps(record, ensure_ascii=False, indent=2) + '\n', 'utf-8')
(release / f"ScriptureCompare-{metadata['version']}-BUILD-RESULTS.json").write_text(json.dumps(record, ensure_ascii=False, indent=2) + '\n', 'utf-8')
print(json.dumps(record, ensure_ascii=False, indent=2))
