"""Populate and verify release-only resources after the multi-file publish."""
from pathlib import Path
import argparse
import json
import shutil

from package_support import (WORKSPACE, checked_relative, release_metadata,
                             sha256_file, verify_managed_materials, verify_record)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--payload', type=Path, default=WORKSPACE / 'release' / 'ScriptureCompare-Installer-Payload')
    args = parser.parse_args()
    metadata = release_metadata()
    payload = args.payload.resolve()
    if payload.parent != (WORKSPACE / 'release').resolve():
        raise ValueError('The generated payload must be directly inside this project release directory.')
    required = ('ScriptureCompare.exe', 'ScriptureCompare.dll', 'ScriptureCompare.runtimeconfig.json',
                'ScriptureCompare.deps.json', 'hostfxr.dll')
    for name in required:
        if not (payload / name).is_file():
            raise FileNotFoundError('Multi-file publish is incomplete: ' + name)
    if (payload / 'ScriptureCompare.exe').stat().st_size >= 2 * 1024 * 1024:
        raise ValueError('The main application must use a separate apphost, not a single EXE.')
    runtime = json.loads((payload / 'ScriptureCompare.runtimeconfig.json').read_text('utf-8'))
    if not runtime.get('runtimeOptions', {}).get('includedFrameworks'):
        raise ValueError('The release must include its own .NET runtime.')

    docs = payload / 'docs'
    docs.mkdir(exist_ok=True)
    for source, destination in ((WORKSPACE / '首次使用.txt', 'First-Use.txt'),
                                (WORKSPACE / 'docs' / '译本导入检查.md', 'Bible-Import-Guide.txt'),
                                (Path(__file__).with_name('Installation-Notes.txt'), 'Installation-Notes.txt')):
        shutil.copy2(source, docs / destination)
    sample = WORKSPACE / metadata['sample_bible']
    if not sample.is_file():
        raise FileNotFoundError('The original Chinese sample Bible is required: ' + str(sample))
    shutil.copy2(sample, payload / sample.name)
    if sha256_file(sample) != sha256_file(payload / sample.name):
        raise ValueError('The sample Bible copy changed.')

    materials = WORKSPACE / 'third-party' / 'managed'
    managed = verify_managed_materials(materials, payload)
    copied_materials = payload / 'third-party' / 'managed'
    copied_materials.mkdir(parents=True, exist_ok=True)
    shutil.copy2(materials / 'manifest.json', copied_materials / 'manifest.json')
    for item in managed['artifacts']:
        destination = checked_relative(copied_materials, item['file'])
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(checked_relative(materials, item['file']), destination)
    verify_managed_materials(copied_materials, payload, require_exact=True)

    native_lock = json.loads((WORKSPACE / 'tools' / 'sword' / 'native-lock.json').read_text('utf-8-sig'))
    for name, expected in native_lock['dll_sha256'].items():
        native = payload / 'tools' / 'sword' / 'runtime' / 'native' / name
        if sha256_file(native) != expected:
            raise ValueError('A published SWORD native dependency changed: ' + name)
    sword_materials = payload / 'tools' / 'sword' / 'dependency-notices'
    manifest = json.loads((sword_materials / 'manifest.json').read_text('utf-8-sig'))
    for item in manifest['sources'] + manifest['artifacts']:
        verify_record(checked_relative(sword_materials, item['file']), item)
    for path in payload.rglob('*'):
        if path.is_file() and (path.suffix.lower() in ('.spb', '.scsermon', '.download') or 'settings' in path.name.lower()):
            raise ValueError('User or intermediate data must not enter the installer: ' + str(path))
    record = {'version': metadata['version'], 'payload': str(payload),
              'sample_bible': sample.name, 'sample_bible_sha256': sha256_file(sample),
              'native_libraries_verified': len(native_lock['dll_sha256']),
              'sword_source_archives_verified': len(manifest['sources']),
              'managed_packages_verified': len(managed['packages']),
              'managed_distribution_materials_verified': len(managed['artifacts']),
              'publish_single_file': False}
    work = WORKSPACE / 'obj' / 'installer-build'
    work.mkdir(parents=True, exist_ok=True)
    (work / 'payload-result.json').write_text(json.dumps(record, ensure_ascii=False, indent=2) + '\n', 'utf-8')
    print(json.dumps(record, ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
