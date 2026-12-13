"""Create a portable multi-file ZIP from the same verified installer payload."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile

from package_support import WORKSPACE, checked_relative, release_metadata, sha256_file


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--payload', type=Path, default=WORKSPACE / 'release' / 'ScriptureCompare-Installer-Payload')
    parser.add_argument('--build-record', type=Path,
                        help='build-result.json for an independently prepared installer')
    parser.add_argument('--output-directory', type=Path, default=WORKSPACE / 'release',
                        help='generated output folder below release')
    args = parser.parse_args()
    metadata = release_metadata()
    release = (WORKSPACE / 'release').resolve()
    work = (WORKSPACE / 'obj').resolve()
    output = args.output_directory.resolve()
    payload = args.payload.resolve()
    if not output.is_relative_to(release):
        raise ValueError('Portable output must stay inside this workspace release directory.')
    if not payload.is_relative_to(release) or payload == release or not payload.is_dir():
        raise ValueError('Portable payload must be an existing generated folder below release.')
    build_path = (args.build_record or release / f"ScriptureCompare-{metadata['version']}-BUILD-RESULTS.json").resolve()
    if not any(build_path.is_relative_to(root) for root in (release, work)):
        raise ValueError('Build records must remain below workspace release or obj.')
    build = json.loads(build_path.read_text('utf-8'))
    if build.get('version') != metadata['version'] or build.get('product') != metadata['product']:
        raise ValueError('The build record does not match this release product and version.')
    if Path(build['payload']).resolve() != payload:
        raise ValueError('The requested payload differs from the installer build record.')
    manifest_path = Path(build['manifest']).resolve()
    if not any(manifest_path.is_relative_to(root) for root in (release, work)):
        raise ValueError('Payload manifests must remain below workspace release or obj.')
    manifest = json.loads(manifest_path.read_text('utf-8'))
    if manifest.get('version') != metadata['version'] or manifest.get('product') != metadata['product']:
        raise ValueError('The payload manifest has a different release product or version.')
    setup = Path(build['setup']).resolve()
    if not setup.is_relative_to(release) or setup.name != metadata['setup_filename']:
        raise ValueError('Expected this release installer inside the workspace release directory.')
    if setup.parent != output:
        raise ValueError('Portable output must share the checked installer directory so checksum names resolve correctly.')
    if sha256_file(setup) != build['setup_sha256']:
        raise ValueError('The installer changed after its checked build.')
    records = {item['path']: item for item in manifest['payload_files']}
    if len(records) != len(manifest['payload_files']) or 'install-manifest.json' in records:
        raise ValueError('The payload manifest contains duplicate or reserved paths.')
    if len(records) != build['payload_files']:
        raise ValueError('The payload file count differs from its installer build record.')
    for name in records:
        if not checked_relative(payload, name).is_file():
            raise FileNotFoundError('Missing portable payload file: ' + name)
    records['install-manifest.json'] = {'bytes': manifest_path.stat().st_size, 'sha256': sha256_file(manifest_path)}
    output.mkdir(parents=True, exist_ok=True)
    portable = output / f"ScriptureCompare-{metadata['version']}-Windows-x64.zip"
    temporary = portable.with_suffix('.zip.tmp')
    with zipfile.ZipFile(temporary, 'w', zipfile.ZIP_DEFLATED, compresslevel=6, allowZip64=True) as zipped:
        for name in sorted(records):
            source = manifest_path if name == 'install-manifest.json' else checked_relative(payload, name)
            zipped.write(source, name)
    with zipfile.ZipFile(temporary) as zipped:
        if set(zipped.namelist()) != set(records) or len(zipped.namelist()) != len(records):
            raise ValueError('The portable ZIP file set differs from the checked manifest.')
        for name, expected in records.items():
            checksum = hashlib.sha256()
            size = 0
            # Reading every member to EOF also makes ZipFile check its CRC.
            with zipped.open(name) as source:
                for block in iter(lambda: source.read(1024 * 1024), b''):
                    checksum.update(block)
                    size += len(block)
            if size != expected['bytes'] or checksum.hexdigest() != expected['sha256']:
                raise ValueError('Portable ZIP content changed: ' + name)
    temporary.replace(portable)
    if sha256_file(setup) != build['setup_sha256']:
        raise ValueError('The installer changed after its checked build.')
    portable_hash = sha256_file(portable)
    sums = f"{build['setup_sha256']}  {setup.name}\n{portable_hash}  {portable.name}\n"
    (output / 'SHA256SUMS.txt').write_text(sums, 'utf-8')
    record = {'product': metadata['product'], 'version': metadata['version'],
              'zip': str(portable), 'zip_bytes': portable.stat().st_size, 'zip_sha256': portable_hash,
              'files_verified': len(records), 'all_crc_checks_passed': True, 'all_file_hashes_match': True,
              'installer_executed': False, 'application_executed': False,
              'build_record': str(build_path), 'manifest': str(manifest_path), 'payload': str(payload),
              'checksum_file': str(output / 'SHA256SUMS.txt')}
    (output / f"ScriptureCompare-{metadata['version']}-PORTABLE-VERIFICATION.json").write_text(json.dumps(record, ensure_ascii=False, indent=2) + '\n', 'utf-8')
    print(json.dumps(record, ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
