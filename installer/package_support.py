"""Small, shared checks for the local Windows release pipeline."""
from pathlib import Path, PurePosixPath
import hashlib
import json
import re
import xml.etree.ElementTree as ET


WORKSPACE = Path(__file__).resolve().parents[1]
BUILD_MARKER = '.scripturecompare-build-output'


def application_directory(payload, allow_legacy_flat=False):
    """Keep the native apphost, managed app and runtime together under app/."""
    payload = Path(payload)
    runtime = payload / 'app'
    if not runtime.is_dir():
        if allow_legacy_flat and (payload / 'ScriptureCompare.exe').is_file():
            runtime = payload
        else:
            raise FileNotFoundError('Publish the complete Windows application to payload/app before packaging.')
    if runtime.is_symlink() or not runtime.resolve().is_relative_to(payload.resolve()):
        raise ValueError('The application directory cannot link outside its payload.')
    for name in ('ScriptureCompare.exe', 'ScriptureCompare.dll', 'ScriptureCompare.runtimeconfig.json',
                 'ScriptureCompare.deps.json', 'hostfxr.dll'):
        if not (runtime / name).is_file():
            raise FileNotFoundError('Incomplete app/ runtime: ' + name)
        if runtime != payload and (payload / name).exists():
            raise ValueError('Mixed flat and structured application payload: ' + name)
    return runtime


def sample_bible_relative(metadata):
    sample = PurePosixPath(metadata['sample_bible'])
    if len(sample.parts) != 1 or sample.name != metadata['sample_bible'] or ':' in sample.name or '\\' in sample.name:
        raise ValueError('The bundled Bible must have one safe source filename.')
    return 'resources/bibles/' + sample.name


def payload_component(name, metadata):
    """Installer ownership follows the package tree, never a user's library."""
    if name.startswith('app/tools/sword/'):
        return 'SWORD'
    if name == sample_bible_relative(metadata):
        return 'BIBLE'
    if name.startswith('docs/'):
        return 'GUIDES'
    if name.startswith('app/'):
        return 'CORE'
    raise ValueError('Unexpected file outside app/, resources/bibles/ or docs/: ' + name)


def sha256_file(path):
    checksum = hashlib.sha256()
    with Path(path).open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            checksum.update(block)
    return checksum.hexdigest()


def release_metadata():
    metadata = json.loads(Path(__file__).with_name('release.json').read_text('utf-8'))
    if not re.fullmatch(r'\d+\.\d+\.\d+', metadata['version']):
        raise ValueError('The stable release version must contain three numeric parts.')
    expected_file_version = metadata['version'] + '.0'
    if metadata['file_version'] != expected_file_version:
        raise ValueError('Release file_version must match version plus .0.')
    project = ET.parse(WORKSPACE / 'src' / 'ScriptureCompare.App' / 'ScriptureCompare.App.csproj').getroot()
    for name, expected in (('Version', metadata['version']),
                           ('FileVersion', metadata['file_version']),
                           ('AssemblyVersion', metadata['file_version']),
                           ('InformationalVersion', metadata['version'])):
        if project.findtext('.//' + name) != expected:
            raise ValueError('App.csproj and installer/release.json disagree on ' + name)
    identity = ET.parse(WORKSPACE / 'src' / 'ScriptureCompare.App' / 'app.manifest').find('{urn:schemas-microsoft-com:asm.v1}assemblyIdentity')
    if identity is None or identity.get('version') != metadata['file_version']:
        raise ValueError('App.manifest and installer/release.json disagree on the file version.')
    metadata['setup_filename'] = f"ScriptureCompare-{metadata['version']}-Setup.exe"
    return metadata


def checked_relative(root, name):
    relative = PurePosixPath(name)
    if relative.is_absolute() or '..' in relative.parts or ':' in name or '\\' in name:
        raise ValueError('Unsafe release-relative path: ' + name)
    path = Path(root).joinpath(*relative.parts)
    if not path.resolve().is_relative_to(Path(root).resolve()):
        raise ValueError('Release material points outside its directory: ' + name)
    return path


def verify_record(path, item):
    if not path.is_file() or path.stat().st_size != item['bytes'] or sha256_file(path) != item['sha256']:
        raise ValueError('Required release material is missing or changed: ' + str(path))


def verify_managed_materials(materials, payload=None, require_exact=False):
    """Verify checked-in notices/source material, and its actual published DLLs."""
    materials = Path(materials)
    manifest_path = materials / 'manifest.json'
    if not manifest_path.is_file():
        raise FileNotFoundError('Managed dependency notices/sources are required: ' + str(manifest_path))
    manifest = json.loads(manifest_path.read_text('utf-8'))
    if manifest.get('schema_version') != 1 or not manifest.get('packages') or not manifest.get('artifacts'):
        raise ValueError('The managed dependency distribution manifest is incomplete.')
    expected = {'manifest.json'}
    for item in manifest['artifacts']:
        path = checked_relative(materials, item['file'])
        verify_record(path, item)
        expected.add(item['file'])
    actual = {path.relative_to(materials).as_posix() for path in materials.rglob('*') if path.is_file()}
    if require_exact and actual != expected:
        raise ValueError('Managed dependency materials differ from their manifest: ' + str(sorted(actual ^ expected)))
    for package in manifest['packages']:
        if not package.get('id') or not package.get('version') or not package.get('notices'):
            raise ValueError('A managed dependency has no package/version/notice record.')
        for notice in package['notices']:
            if not checked_relative(materials, notice).is_file():
                raise FileNotFoundError('Missing managed dependency notice: ' + notice)
        if payload is not None:
            for item in package.get('assets', []):
                verify_record(checked_relative(payload, item['file']), item)
    return manifest
