"""Statically check desktop choices and compile all three NSIS identities.

No generated EXE is executed. The source/control-flow checks cover a fresh
default selection, explicit cancellation and ownership-gated removal. These
checks are not a claim that a real shortcut or uninstall was exercised.
"""
from pathlib import Path
import argparse
import hashlib
import json
import re
import subprocess
import uuid

from package_support import release_metadata


ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'installer/ScriptureCompare.nsi'


def sha(path):
    with Path(path).open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def section(source, name):
    match = re.search(r'^Section([^\n]*)\s+' + re.escape(name) + r'\s*\n(.*?)^SectionEnd\s*$', source,
                      re.MULTILINE | re.DOTALL)
    if not match:
        raise ValueError('Production section was not found: ' + name)
    return match.group(1).strip(), match.group(2)


def check_desktop_control_flow(source):
    declaration, desktop = section(source, 'SEC_DESKTOP')
    selected = '/o' not in declaration.split()
    editable = not re.search(r'^\s*SectionIn\s+RO\b', desktop, re.MULTILINE)
    creates = 'CreateShortCut "$DESKTOP\\${SHORTCUT_NAME}.lnk" "$INSTDIR\\app\\ScriptureCompare.exe"' in desktop
    working_directory = 'SetOutPath "$INSTDIR\\app"' in desktop
    owns = 'WriteRegDWORD HKCU "${PRODUCT_KEY}" "InstalledDesktop" 1' in desktop
    uninstall = re.search(r'^Section "Uninstall"\s*\n(.*?)^SectionEnd', source, re.MULTILINE | re.DOTALL)
    if not uninstall:
        raise ValueError('The production uninstall section was not found')
    cleanup = re.search(r'ReadRegDWORD \$InstalledComponent HKCU "\$\{PRODUCT_KEY\}" "InstalledDesktop"\s*'
                        r'\$\{If\} \$InstalledComponent == 1\s*'
                        r'Delete "\$DESKTOP\\\$\{SHORTCUT_NAME\}\.lnk"\s*\$\{EndIf\}', uninstall.group(1))
    if not (editable and creates and working_directory and owns and cleanup):
        raise ValueError('Desktop choice or ownership cleanup changed; inspect the production control flow')
    # A choice section executes only when selected. Use extracted source facts
    # to describe each path; this does not create a .lnk or write registry data.
    paths = []
    for name, chosen in (('fresh_default', selected), ('user_unchecked', False)):
        recorded_ownership = chosen and owns
        paths.append({'case': name, 'selected': chosen,
                      'shortcut_instruction_reached': chosen and creates,
                      'ownership_flag_instruction_reached': recorded_ownership,
                      'uninstall_shortcut_delete_reached': recorded_ownership and bool(cleanup),
                      'passed': chosen == (name == 'fresh_default') and editable})
    return {'default_selected': selected, 'user_may_uncheck': editable, 'application_working_directory_checked': working_directory,
            'cleanup_requires_recorded_ownership': bool(cleanup), 'paths': paths}


def literal(value):
    return str(value).replace('$', '$$').replace('"', '$\\"')


def compile_and_preprocess(run, compiler, channel):
    # Compile the actual production source with harmless placeholder payload
    # macros. Setup/uninstall code exists in the output but is never run.
    placeholder = run / 'compile-only-placeholder.txt'
    placeholder.write_text('Compile-only fixture; never install or execute this diagnostic package.\n', 'utf-8')
    include = run / 'PayloadFiles.nsh'
    include.write_text('\n'.join(
        f'!macro INSTALL_{component}_FILES\n  File "/oname=compile-only-{component}.txt" "{literal(placeholder)}"\n!macroend\n'
        + (f'!macro UNINSTALL_{component}_FILES\n  Delete "$INSTDIR\\compile-only-{component}.txt"\n!macroend\n'
           if component != 'BIBLE' else '')
        for component in ('CORE', 'SWORD', 'BIBLE', 'GUIDES')), 'utf-8')
    executable = run / (channel + '-compile-only-never-run.exe')
    metadata = release_metadata()
    version = metadata['version']
    command = [str(compiler), '/NOCONFIG', '/INPUTCHARSET', 'UTF8', '/OUTPUTCHARSET', 'UTF8', '/V2', '/WX',
               '/DPAYLOAD_FILE_LIST=' + str(include), '/DOUTPUT_SETUP=' + str(executable),
               '/DPRODUCT_VERSION=' + version, '/DPRODUCT_FILE_VERSION=' + metadata['file_version']]
    if channel != 'stable':
        command.append('/DACCEPTANCE_BUILD')
    if channel == 'acceptance-layout':
        command.append('/DSTRUCTURED_ACCEPTANCE_BUILD')
    command.append(str(SOURCE))
    compile_log = run / (channel + '-compiler.log')
    with compile_log.open('wb') as stream:
        result = subprocess.run(command, cwd=ROOT, stdout=stream, stderr=subprocess.STDOUT, timeout=90)
    if result.returncode:
        raise RuntimeError(compile_log.read_text('utf-8-sig', errors='replace'))
    if not executable.is_file():
        raise ValueError('The compiler produced no package')
    preprocessor = subprocess.run(command[:-1] + ['/PPO', command[-1]], cwd=ROOT,
                                  stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=90)
    if preprocessor.returncode:
        raise RuntimeError(preprocessor.stderr.decode('utf-8-sig', errors='replace'))
    text = preprocessor.stdout.decode('utf-8-sig')
    (run / (channel + '-preprocessed.nsi')).write_text(text, 'utf-8')
    shortcut_name = {'stable': 'ScriptureCompare', 'acceptance': 'ScriptureCompare Acceptance',
                     'acceptance-layout': '圣经投影（测试版）'}[channel]
    suffix = {'stable': '', 'acceptance': '-Acceptance', 'acceptance-layout': '-Acceptance-Layout'}[channel]
    key = {'stable': 'Software\\ScriptureCompare\\Stable', 'acceptance': 'Software\\ScriptureCompare\\Acceptance',
           'acceptance-layout': 'Software\\ScriptureCompare\\Acceptance-Layout'}[channel]
    directory = '$LOCALAPPDATA\\Programs\\ScriptureCompare' + suffix
    if f'Name "{shortcut_name} {version}"' not in text or f'VIAddVersionKey /LANG=1033 "ProductName" "{shortcut_name}"' not in text:
        raise ValueError('Wrong user-facing installer name in ' + channel)
    if f'InstallDir "{directory}"' not in text:
        raise ValueError('Wrong default install directory in ' + channel)
    if f'InstallDirRegKey HKCU "{key}" "InstallDirectory"' not in text:
        raise ValueError('Wrong registration identity in ' + channel)
    desktop_lines = [line for line in text.splitlines() if line.lstrip().startswith('CreateShortCut "$DESKTOP')]
    start_lines = [line for line in text.splitlines() if line.lstrip().startswith('CreateShortCut "$SMPROGRAMS') and 'Uninstall' not in line]
    if len(desktop_lines) != 1 or len(start_lines) != 1:
        raise ValueError('Unexpected application shortcut count in ' + channel)
    profile_argument = '--profile-directory "$LOCALAPPDATA\\ScriptureCompare' + suffix + '"'
    if f'$DESKTOP\\{shortcut_name}.lnk' not in desktop_lines[0]:
        raise ValueError('Desktop shortcut identity mismatch in ' + channel)
    product_id = {'stable': 'ScriptureCompare.1F5B7F36-7C54-4E87-9EA4-2856FD428A62',
                  'acceptance': 'ScriptureCompare.Acceptance.7826AE1C-E433-4ED1-AE1E-C2DA799A144B',
                  'acceptance-layout': 'ScriptureCompare.Acceptance.Layout.9F5CC7C0-DC36-47A0-80E1-A58A609C04DF'}[channel]
    marker = {'stable': '.scripturecompare-install', 'acceptance': '.scripturecompare-acceptance-install',
              'acceptance-layout': '.scripturecompare-layout-acceptance-install'}[channel]
    if product_id not in text or f'FileOpen $MarkerHandle "$INSTDIR\\{marker}" w' not in text:
        raise ValueError('Wrong product ownership marker in ' + channel)
    if f'Delete "$DESKTOP\\{shortcut_name}.lnk"' not in text or f'$SMPROGRAMS\\{shortcut_name}\\{shortcut_name}.lnk' not in start_lines[0]:
        raise ValueError('Application shortcuts do not use matching install/uninstall identities in ' + channel)
    if any('"$INSTDIR\\app\\ScriptureCompare.exe"' not in line for line in desktop_lines + start_lines):
        raise ValueError('Application shortcuts do not target the structured app directory in ' + channel)
    preprocessed_lines = text.splitlines()
    for shortcut in desktop_lines + start_lines:
        index = preprocessed_lines.index(shortcut)
        working_directory = next((line.strip() for line in reversed(preprocessed_lines[:index]) if line.lstrip().startswith('SetOutPath ')), None)
        if working_directory != 'SetOutPath "$INSTDIR\\app"':
            raise ValueError('An application shortcut has the wrong working directory in ' + channel)
    if 'WriteRegStr HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\' + product_id + '" "DisplayIcon" "$INSTDIR\\app\\ScriptureCompare.exe"' not in text:
        raise ValueError('The uninstall display icon does not target app/ in ' + channel)
    if 'WriteRegStr HKCU "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\' + product_id + f'" "DisplayName" "{shortcut_name} {version}"' not in text:
        raise ValueError('Wrong installed application display name in ' + channel)
    if channel != 'stable':
        if any(profile_argument not in line for line in desktop_lines + start_lines):
            raise ValueError('An acceptance shortcut can use regular user data')
        if 'ReadRegStr $StableDirectory HKCU "Software\\ScriptureCompare\\Stable" "InstallDirectory"' not in text:
            raise ValueError('Acceptance compilation lacks the Stable directory rejection')
        if 'IfFileExists "$INSTDIR\\.scripturecompare-install"' not in text:
            raise ValueError('Acceptance compilation lacks the Stable marker rejection')
        if re.search(r'^\s*(?:WriteReg\w*|DeleteReg\w*)\s+HKCU\s+"Software\\ScriptureCompare\\Stable"', text, re.MULTILINE):
            raise ValueError('Acceptance package can write Stable registration')
    elif any('--profile-directory' in line for line in desktop_lines + start_lines):
        raise ValueError('Stable shortcuts changed their default data behavior')
    return {'channel': channel, 'compiled': True, 'preprocessed_identity_checked': True,
            'default_install_directory': directory, 'product_key': key, 'shortcut_name': shortcut_name,
            'user_facing_installer_and_registered_names_checked': True,
            'profile_arguments_checked': channel != 'stable', 'structured_executable_paths_checked': True,
            'compile_only_package': str(executable.relative_to(ROOT)), 'sha256': sha(executable),
            'executable_run': False}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--compiler', type=Path, default=ROOT / 'obj/installer-tools/nsis-3.13/makensis.exe')
    args = parser.parse_args()
    compiler = args.compiler.resolve()
    lock = json.loads((ROOT / 'installer/nsis-tool-lock.json').read_text('utf-8'))
    if not compiler.is_relative_to(ROOT) or sha(compiler) != lock['compiler_sha256']:
        raise ValueError('Use the pinned compiler under this workspace')
    source_bytes = SOURCE.read_bytes()
    source = source_bytes.decode('utf-8-sig').replace('\r\n', '\n')
    policy = check_desktop_control_flow(source)
    if not policy['default_selected'] or not all(item['passed'] for item in policy['paths']):
        raise ValueError('Fresh installation must select an editable desktop option by default')
    old = source.replace('Section "$(DesktopSection)" SEC_DESKTOP', 'Section /o "$(DesktopSection)" SEC_DESKTOP')
    if check_desktop_control_flow(old)['default_selected']:
        raise ValueError('The control-flow check failed to detect the original opt-in behavior')
    run = ROOT / 'obj/installer-desktop-tests' / uuid.uuid4().hex
    run.mkdir(parents=True, exist_ok=False)
    channels = [compile_and_preprocess(run, compiler, channel) for channel in ('stable', 'acceptance', 'acceptance-layout')]
    report = {'production_source': SOURCE.relative_to(ROOT).as_posix(),
              'production_source_sha256': hashlib.sha256(source_bytes).hexdigest(),
              'production_source_unchanged_during_check': SOURCE.read_bytes() == source_bytes,
              'desktop_control_flow': policy, 'old_optional_default_detected': True,
              'channels': channels, 'compiler_sha256': sha(compiler),
              'installer_executed': False, 'uninstaller_executed': False,
              'shortcut_or_registry_writes_executed': False,
              'real_installer_checkbox_clicks_tested': False,
              'all_static_and_compilation_checks_passed': SOURCE.read_bytes() == source_bytes}
    destination = run / 'results.json'
    destination.write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n', 'utf-8')
    print(json.dumps({'desktop_default_selected': policy['default_selected'],
                      'user_may_uncheck': policy['user_may_uncheck'],
                      'choice_paths_checked': len(policy['paths']), 'identities_compiled': len(channels),
                      'no_setup_or_uninstaller_run': True,
                      'all_static_and_compilation_checks_passed': report['all_static_and_compilation_checks_passed']}, ensure_ascii=False))
    print('Results: ' + str(destination))


if __name__ == '__main__':
    main()
