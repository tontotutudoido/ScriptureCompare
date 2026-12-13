"""Populate and verify release-only resources after the multi-file publish."""
from pathlib import Path
import argparse
import json
import shutil

from package_support import (WORKSPACE, application_directory, checked_relative, release_metadata, sample_bible_relative,
                             sha256_file, verify_managed_materials, verify_record)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--payload', type=Path, default=WORKSPACE / 'release' / 'ScriptureCompare-Installer-Payload')
    parser.add_argument('--work-directory', type=Path, default=WORKSPACE / 'obj' / 'installer-build',
                        help='independent resource-validation records under obj')
    args = parser.parse_args()
    metadata = release_metadata()
    payload = args.payload.resolve()
    release = (WORKSPACE / 'release').resolve()
    if not payload.is_relative_to(release) or payload == release:
        raise ValueError('The generated payload must be below this project release directory.')
    work = args.work_directory.resolve()
    if not work.is_relative_to((WORKSPACE / 'obj').resolve()) or work == (WORKSPACE / 'obj').resolve():
        raise ValueError('Resource-validation records must remain below workspace obj.')
    app = application_directory(payload)
    if (app / 'ScriptureCompare.exe').stat().st_size >= 2 * 1024 * 1024:
        raise ValueError('The main application must use a separate apphost, not a single EXE.')
    runtime = json.loads((app / 'ScriptureCompare.runtimeconfig.json').read_text('utf-8'))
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
    bundled = checked_relative(payload, sample_bible_relative(metadata))
    bundled.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(sample, bundled)
    if sha256_file(sample) != sha256_file(bundled):
        raise ValueError('The sample Bible copy changed.')

    materials = WORKSPACE / 'third-party' / 'managed'
    managed = verify_managed_materials(materials, app)
    copied_materials = app / 'third-party' / 'managed'
    copied_materials.mkdir(parents=True, exist_ok=True)
    shutil.copy2(materials / 'manifest.json', copied_materials / 'manifest.json')
    for item in managed['artifacts']:
        destination = checked_relative(copied_materials, item['file'])
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(checked_relative(materials, item['file']), destination)
    verify_managed_materials(copied_materials, app, require_exact=True)

    native_lock = json.loads((WORKSPACE / 'tools' / 'sword' / 'native-lock.json').read_text('utf-8-sig'))
    for name, expected in native_lock['dll_sha256'].items():
        native = app / 'tools' / 'sword' / 'runtime' / 'native' / name
        if sha256_file(native) != expected:
            raise ValueError('A published SWORD native dependency changed: ' + name)
    sword_materials = app / 'tools' / 'sword' / 'dependency-notices'
    manifest = json.loads((sword_materials / 'manifest.json').read_text('utf-8-sig'))
    for item in manifest['sources'] + manifest['artifacts']:
        verify_record(checked_relative(sword_materials, item['file']), item)
    for path in payload.rglob('*'):
        if path.is_file() and (path.suffix.lower() in ('.spb', '.scsermon', '.download') or 'settings' in path.name.lower()):
            raise ValueError('User or intermediate data must not enter the installer: ' + str(path))
    record = {'version': metadata['version'], 'payload': str(payload),
              'application_directory': str(app), 'layout': 'app-resources-docs-v1',
              'sample_bible': sample_bible_relative(metadata), 'sample_bible_sha256': sha256_file(sample),
              'native_libraries_verified': len(native_lock['dll_sha256']),
              'sword_source_archives_verified': len(manifest['sources']),
              'managed_packages_verified': len(managed['packages']),
              'managed_distribution_materials_verified': len(managed['artifacts']),
              'publish_single_file': False}
    work.mkdir(parents=True, exist_ok=True)
    (work / 'payload-result.json').write_text(json.dumps(record, ensure_ascii=False, indent=2) + '\n', 'utf-8')
    print(json.dumps(record, ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
