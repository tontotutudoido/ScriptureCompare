"""Create a portable multi-file ZIP from the same verified installer payload."""
import hashlib
import json
import zipfile

from package_support import WORKSPACE, checked_relative, release_metadata, sha256_file


def main():
    metadata = release_metadata()
    release = WORKSPACE / 'release'
    build = json.loads((release / f"ScriptureCompare-{metadata['version']}-BUILD-RESULTS.json").read_text('utf-8'))
    payload = WORKSPACE / 'release' / 'ScriptureCompare-Installer-Payload'
    manifest_path = release / f"ScriptureCompare-{metadata['version']}-INSTALL-MANIFEST.json"
    manifest = json.loads(manifest_path.read_text('utf-8'))
    if manifest['version'] != metadata['version']:
        raise ValueError('The payload manifest has a different release version.')
    records = {item['path']: item for item in manifest['payload_files']}
    if len(records) != len(manifest['payload_files']):
        raise ValueError('The payload manifest contains duplicate paths.')
    records['install-manifest.json'] = {'bytes': manifest_path.stat().st_size, 'sha256': sha256_file(manifest_path)}
    portable = release / f"ScriptureCompare-{metadata['version']}-Windows-x64.zip"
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
    setup = checked_relative(release, metadata['setup_filename'])
    if sha256_file(setup) != build['setup_sha256']:
        raise ValueError('The installer changed after its checked build.')
    portable_hash = sha256_file(portable)
    sums = f"{build['setup_sha256']}  {setup.name}\n{portable_hash}  {portable.name}\n"
    (release / 'SHA256SUMS.txt').write_text(sums, 'utf-8')
    record = {'product': metadata['product'], 'version': metadata['version'],
              'zip': str(portable), 'zip_bytes': portable.stat().st_size, 'zip_sha256': portable_hash,
              'files_verified': len(records), 'all_crc_checks_passed': True, 'all_file_hashes_match': True,
              'installer_executed': False, 'application_executed': False,
              'checksum_file': str(release / 'SHA256SUMS.txt')}
    (release / f"ScriptureCompare-{metadata['version']}-PORTABLE-VERIFICATION.json").write_text(json.dumps(record, ensure_ascii=False, indent=2) + '\n', 'utf-8')
    print(json.dumps(record, ensure_ascii=False, indent=2))


if __name__ == '__main__':
    main()
