"""Exercise the real NSIS directory guard in a read-only, non-installing harness.

The harness contains only the two production validation functions, test cases,
and a workspace log writer. It never includes installation/uninstallation
sections, payload extraction, shortcuts or registry writes.
"""
from pathlib import Path
import argparse
import hashlib
import json
import os
import re
import subprocess
import uuid


ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "installer/ScriptureCompare.nsi"
WORK = ROOT / "obj/installer-directory-tests"


def digest(path):
    with Path(path).open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def bounded(path):
    path = Path(path).resolve()
    if not path.is_relative_to(WORK.resolve()) or path == WORK.resolve():
        raise ValueError("Diagnostic output must remain inside " + str(WORK))
    return path


def nsis_literal(value):
    return str(value).replace("$", "$$").replace('"', '$\\"')


def extract_function(source, name):
    pattern = rf"^Function {re.escape(name)}\s*\n.*?^FunctionEnd\s*$"
    found = re.search(pattern, source, re.MULTILINE | re.DOTALL)
    if not found:
        raise ValueError("Production validation function was not found: " + name)
    return found.group(0).strip()


def guard_functions(source, original=False):
    registry = extract_function(source, "ReadRegisteredDirectory")
    read = 'ReadRegStr $RegisteredCandidate HKCU "${PRODUCT_KEY}" "InstallDirectory"'
    if registry.count(read) != 1:
        raise ValueError("Unexpected registered-directory input; inspect this test adapter")
    registry = registry.replace(read, "StrCpy $RegisteredCandidate $TestRegisteredDirectory")
    guard = extract_function(source, "ValidateInstallDirectory")
    lines = guard.splitlines()
    starts = [i for i, line in enumerate(lines) if line.strip() == 'GetFullPathName $INSTDIR "$INSTDIR\\"']
    calls = [i for i, line in enumerate(lines) if line.strip() == 'Call ReadRegisteredDirectory']
    if len(starts) != 1 or len(calls) != 1 or not starts[0] < calls[0] <= starts[0] + 12:
        raise ValueError("The production missing-directory fix is absent or changed; inspect this test adapter")
    if original:
        # Project only the normalization block back to the old instruction.
        # All remaining production validation and read-only marker logic is identical.
        lines[starts[0]:calls[0]] = ['  GetFullPathName $INSTDIR "$INSTDIR"']
        guard = "\n".join(lines)

    def message_result(match):
        key = re.search(r"\$\(([^)]+)\)", match.group(0))
        if not key:
            raise ValueError("Unexpected production validation message")
        return '  StrCpy $TestResult "rejected:' + key.group(1) + '"'

    guard, replaced = re.subn(r"^[ \t]*MessageBox[^\n]*$", message_result, guard, flags=re.MULTILINE)
    if replaced != 4:
        raise ValueError("Unexpected production validation rejection count")
    guard, returns = re.subn(r"^[ \t]*Abort[ \t]*$", "  Return", guard, flags=re.MULTILINE)
    if returns != 4:
        raise ValueError("Unexpected production validation abort count")
    functions = registry + "\n\n" + guard
    forbidden = r"^\s*(?:WriteReg\w*|DeleteReg\w*|ReadReg\w*|SetOutPath|CreateDirectory|RMDir|Delete|FileWrite\w*|WriteUninstaller|Exec\w*|File)\b"
    if re.search(forbidden, functions, re.MULTILINE):
        raise ValueError("The validation extraction contains a forbidden side-effect instruction")
    if any(line.strip().startswith("FileOpen ") and not line.rstrip().endswith(" r")
           for line in functions.splitlines()):
        raise ValueError("The production validation functions must open files read-only")
    return functions


def snapshot(directory):
    files = {}
    folders = []
    for current, dirs, names in os.walk(directory, followlinks=False):
        for name in dirs + names:
            path = Path(current) / name
            if getattr(path.lstat(), "st_file_attributes", 0) & 1024:
                raise ValueError("A diagnostic fixture must not contain a reparse point")
        folders.extend((Path(current) / name).relative_to(directory).as_posix() for name in dirs)
        for name in names:
            path = Path(current) / name
            files[path.relative_to(directory).as_posix()] = digest(path)
    return {"files": files, "directories": sorted(folders)}


def create_cases(fixtures, product_id, marker_name):
    for name in ("empty", "nonempty", "owned", "foreign", "registered"):
        (fixtures / name).mkdir(parents=True, exist_ok=False)
    (fixtures / "nonempty/user-file.txt").write_text("Preserve this fixture.\n", "utf-8")
    for directory in ("owned", "registered"):
        (fixtures / directory / marker_name).write_bytes((product_id + "\r\n").encode("ascii"))
    (fixtures / "foreign" / marker_name).write_bytes(b"AnotherProduct\r\n")
    registered = str(fixtures / "registered")
    cases = [
        ("missing_leaf", fixtures / "new-app", "", True),
        ("missing_parents", fixtures / "missing-a/missing-b/app", "", True),
        ("missing_chinese", fixtures / "未创建父目录/圣经投影", "", True),
        ("existing_empty", fixtures / "empty", "", True),
        ("empty_trailing_separator", str(fixtures / "empty") + "\\", "", True),
        ("existing_nonempty", fixtures / "nonempty", "", False),
        ("valid_ownership_marker", fixtures / "owned", "", True),
        ("foreign_ownership_marker", fixtures / "foreign", "", False),
        ("drive_root", ROOT.anchor, "", False),
        ("registered_update", fixtures / "registered", registered, True),
        ("registered_update_trailing_separator", str(fixtures / "registered") + "\\", registered, True),
        ("registered_elsewhere", fixtures / "new-app", registered, False),
        ("stale_registration_missing_directory", fixtures / "new-app", str(fixtures / "removed-install"), True),
        ("stale_registration_foreign_marker", fixtures / "new-app", str(fixtures / "foreign"), True),
    ]
    return [{"id": name, "candidate": str(candidate), "registered_input": registration, "expected_accept": expected}
            for name, candidate, registration, expected in cases]


def build_harness(run, source, mode, functions, cases, compiler):
    script = bounded(run / (mode + ".nsi"))
    executable = bounded(run / (mode + ".exe"))
    ledger = bounded(run / (mode + ".utf16.tsv"))
    constants = []
    for name in ("PRODUCT_ID", "PRODUCT_KEY", "MARKER_FILE"):
        found = re.search(rf'^!define {name} "([^"\n]+)"$', source, re.MULTILINE)
        if not found:
            raise ValueError("Production constant not found: " + name)
        constants.append(f'!define {name} "{found.group(1)}"')
    rows = []
    for case in cases:
        rows.extend((
            f'  StrCpy $TestCaseId "{nsis_literal(case["id"])}"',
            f'  StrCpy $INSTDIR "{nsis_literal(case["candidate"])}"',
            f'  StrCpy $TestRegisteredDirectory "{nsis_literal(case["registered_input"])}"',
            '  StrCpy $TestResult "accepted"',
            '  Call ValidateInstallDirectory',
            '  FileWriteUTF16LE $TestLogHandle "$TestCaseId$\\t$TestResult$\\t$INSTDIR$\\t$RegisteredDirectory$\\r$\\n"',
        ))
    text = "\n".join((
        'Unicode true', 'RequestExecutionLevel user', 'SilentInstall silent', 'AutoCloseWindow true',
        'SetCompressor /SOLID zlib', 'Name "Directory guard diagnostic - no installation"',
        f'OutFile "{nsis_literal(executable)}"', '!include "LogicLib.nsh"', *constants,
        *("Var " + name for name in ("MarkerHandle", "MarkerText", "EnumHandle", "EnumEntry", "InstallPathLength",
                                     "RegisteredDirectory", "RegisteredCandidate", "TestCaseId", "TestResult",
                                     "TestRegisteredDirectory", "TestLogHandle")),
        functions, 'Function .onInit',
        f'  FileOpen $TestLogHandle "{nsis_literal(ledger)}" w',
        '  IfErrors log_failed', *rows, '  FileClose $TestLogHandle', '  SetErrorLevel 0', '  Quit',
        'log_failed:', '  SetErrorLevel 2', '  Quit', 'FunctionEnd',
        '; NSIS requires a section; this is empty and unreachable after .onInit Quit.',
        'Section "DiagnosticOnly"', 'SectionEnd', '',
    ))
    script.write_text(text, "utf-8-sig")
    compile_log = bounded(run / (mode + "-compiler.log"))
    with compile_log.open("wb") as stream:
        result = subprocess.run([str(compiler), "/V2", "/NOCD", str(script)], cwd=run,
                                stdout=stream, stderr=subprocess.STDOUT, timeout=60)
    if result.returncode:
        raise RuntimeError(compile_log.read_text("utf-8-sig", errors="replace"))
    process = subprocess.run([str(executable)], cwd=run, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                             timeout=30, creationflags=subprocess.CREATE_NO_WINDOW)
    if process.returncode or not ledger.is_file():
        raise RuntimeError(f"Diagnostic executable failed: {mode}, exit={process.returncode}")
    actual = {}
    for line in ledger.read_text("utf-16-le").splitlines():
        key, outcome, normalized, registration = line.split("\t")
        if key in actual:
            raise ValueError("Duplicate diagnostic case output: " + key)
        actual[key] = {"outcome": outcome, "normalized": normalized, "registered_directory": registration}
    if set(actual) != {case["id"] for case in cases}:
        raise ValueError("The diagnostic executable did not run every requested case")
    results = []
    for case in cases:
        value = actual[case["id"]]
        accepted = value["outcome"] == "accepted"
        expected_path = str(Path(case["candidate"])).rstrip("\\").casefold()
        correct_path = not accepted or value["normalized"].rstrip("\\").casefold() == expected_path
        results.append({**case, **value, "accepted_path_preserved": correct_path,
                        "passed": accepted == case["expected_accept"] and correct_path})
    return {"mode": mode, "functions_sha256": hashlib.sha256(functions.encode("utf-8")).hexdigest(),
            "executable_sha256": digest(executable), "script": str(script.relative_to(ROOT)),
            "ledger": str(ledger.relative_to(ROOT)), "results": results}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--compare-original", action="store_true", help="Also reproduce the old missing-directory rejection")
    parser.add_argument("--compiler", type=Path, default=ROOT / "obj/installer-tools/nsis-3.13/makensis.exe")
    args = parser.parse_args()
    if os.name != "nt" or not (ROOT / "ScriptureCompare.sln").is_file():
        raise ValueError("Run this diagnostic from the Windows project workspace")
    compiler = args.compiler.resolve()
    if not compiler.is_relative_to(ROOT) or not compiler.is_file():
        raise ValueError("Use the pinned compiler inside this project")
    lock = json.loads((ROOT / "installer/nsis-tool-lock.json").read_text("utf-8"))
    if digest(compiler) != lock["compiler_sha256"]:
        raise ValueError("NSIS compiler hash differs from its pinned lock")
    source_bytes = SOURCE.read_bytes()
    source = source_bytes.decode("utf-8-sig").replace("\r\n", "\n")
    fixed = guard_functions(source)
    run = bounded(WORK / uuid.uuid4().hex)
    fixtures = bounded(run / "fixtures")
    fixtures.mkdir(parents=True, exist_ok=False)
    product = re.search(r'^!define PRODUCT_ID "([^"\n]+)"$', source, re.MULTILINE).group(1)
    marker = re.search(r'^!define MARKER_FILE "([^"\n]+)"$', source, re.MULTILINE).group(1)
    cases = create_cases(fixtures, product, marker)
    before = snapshot(fixtures)
    modes = [build_harness(run, source, "fixed", fixed, cases, compiler)]
    if args.compare_original:
        modes.append(build_harness(run, source, "original", guard_functions(source, original=True), cases, compiler))
    after = snapshot(fixtures)
    unchanged = before == after
    passed = unchanged and all(case["passed"] for case in modes[0]["results"])
    reproduced = None
    if args.compare_original:
        first = {case["id"]: case for case in modes[1]["results"]}
        reproduced = all(first[name]["outcome"].startswith("rejected:") and not first[name]["normalized"]
                         for name in ("missing_leaf", "missing_parents", "missing_chinese"))
        passed = passed and reproduced
    report = {"production_source": SOURCE.relative_to(ROOT).as_posix(),
              "production_source_sha256": hashlib.sha256(source_bytes).hexdigest(),
              "production_source_unchanged": SOURCE.read_bytes() == source_bytes,
              "compiler_sha256": digest(compiler), "fixtures_before": before, "fixtures_after": after,
              "fixture_files_and_directories_unchanged": unchanged,
              "fixed_cases_passed": sum(case["passed"] for case in modes[0]["results"]),
              "fixed_cases_total": len(cases), "old_missing_directory_bug_reproduced": reproduced,
              "real_setup_executed": False, "uninstaller_executed": False, "registry_written": False,
              "installation_target_written": False, "modes": modes,
              "all_checks_passed": passed and SOURCE.read_bytes() == source_bytes}
    destination = bounded(run / "results.json")
    destination.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", "utf-8")
    print(json.dumps({key: report[key] for key in ("fixed_cases_passed", "fixed_cases_total",
          "old_missing_directory_bug_reproduced", "fixture_files_and_directories_unchanged",
          "production_source_unchanged", "all_checks_passed")}, ensure_ascii=False))
    print("Results: " + str(destination))
    if not report["all_checks_passed"]:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
