"""Remove reproducible development outputs; preview the exact plan by default."""
from pathlib import Path
import argparse
import hashlib
import json
import os
import re
import shutil
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]


def checked(path):
    absolute = Path(os.path.abspath(path))
    if not absolute.is_relative_to(ROOT) or absolute == ROOT:
        raise ValueError(f"Refusing target outside the project: {absolute}")
    if absolute.parts[len(ROOT.parts)] in {".git", "local-data", "data"}:
        raise ValueError(f"Protected directory: {absolute}")
    for parent in [absolute, *absolute.parents]:
        if parent == ROOT:
            break
        if parent.exists() and getattr(parent.lstat(), "st_file_attributes", 0) & 1024:
            raise ValueError(f"Refusing reparse-point target or ancestor: {parent}")
    if not absolute.resolve().is_relative_to(ROOT):
        raise ValueError(f"Target resolves outside the project: {absolute}")
    return absolute


def size_without_links(path):
    if path.is_file():
        return path.stat().st_size
    total = 0
    stack = [path]
    while stack:
        directory = stack.pop()
        for entry in os.scandir(directory):
            stat = entry.stat(follow_symlinks=False)
            if getattr(stat, "st_file_attributes", 0) & 1024:
                continue
            if entry.is_dir(follow_symlinks=False):
                stack.append(Path(entry.path))
            else:
                total += stat.st_size
    return total


def verify_migrated_inputs():
    path = ROOT / "local-data/migration-manifest.json"
    if not path.is_file():
        raise ValueError("Migrate local Bible samples and original source archives before removing legacy directories.")
    for record in json.loads(path.read_text("utf-8"))["files"]:
        target = ROOT / record["preserved"]
        if not target.resolve().is_relative_to(ROOT):
            raise ValueError("Invalid preserved-input path")
        with target.open("rb") as stream:
            actual = hashlib.file_digest(stream, "sha256").hexdigest()
        if actual != record["sha256"]:
            raise ValueError(f"Preserved input has changed or is incomplete: {target}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true", help="Delete the listed generated outputs")
    parser.add_argument("--legacy", action="store_true", help="Also remove audited old extracted versions")
    parser.add_argument("--old-releases", action="store_true", help="Keep only the current final release files")
    parser.add_argument("--keep-payload", action="store_true", help="Retain the current extracted publication folder")
    parser.add_argument("--version", help="Release version to retain; defaults to the application's project version")
    args = parser.parse_args()
    if not (ROOT / "ScriptureCompare.sln").is_file():
        raise ValueError("The cleanup tool must remain inside this project")

    targets = [ROOT / "obj", ROOT / "third-party/managed/.validation"]
    for base in (ROOT / "src", ROOT / "tests", ROOT / "tools", ROOT / "installer", ROOT / "third-party"):
        if not base.exists():
            continue
        for directory, dirs, _ in os.walk(base, followlinks=False):
            for name in list(dirs):
                if name in {"bin", "obj", "__pycache__"}:
                    targets.append(Path(directory) / name)
                    dirs.remove(name)
    if args.legacy:
        verify_migrated_inputs()
        targets.extend(ROOT / name for name in ("历史归档", "ScriptureCompare-Native-Source-v0.8", "v0.8-测试说明.txt"))
    if args.old_releases:
        version = args.version or ET.parse(ROOT / "src/ScriptureCompare.App/ScriptureCompare.App.csproj").findtext(".//Version")
        if not version or not re.fullmatch(r"\d+\.\d+\.\d+(?:-[A-Za-z0-9.-]+)?", version):
            raise ValueError("A valid current release version is required")
        required = {f"ScriptureCompare-{version}-Setup.exe", f"ScriptureCompare-{version}-Windows-x64.zip"}
        keep = required | {f"ScriptureCompare-{version}-TEST-RESULTS.json", f"ScriptureCompare-{version}-TEST-RESULTS.txt", "SHA256SUMS.txt"}
        if any(not (ROOT / "release" / name).is_file() for name in required):
            raise ValueError("Current setup and portable ZIP must exist before old releases can be removed")
        for path in (ROOT / "release").iterdir():
            if not path.name.startswith("ScriptureCompare-") or path.name in keep or (args.keep_payload and path.name == "ScriptureCompare-Installer-Payload"):
                continue
            targets.append(path)

    targets = sorted({checked(path) for path in targets if path.exists()}, key=lambda p: str(p).casefold())
    # Reject overlapping deletion targets so every reported byte is counted once.
    targets = [path for path in targets if not any(parent in targets for parent in path.parents)]
    rows = [{"path": str(path.relative_to(ROOT)), "bytes": size_without_links(path)} for path in targets]
    report = {"root": str(ROOT), "applied": args.apply, "bytes": sum(row["bytes"] for row in rows), "targets": rows}
    print(json.dumps(report, ensure_ascii=False, indent=2), flush=True)
    if args.apply:
        for path in targets:
            checked(path)
            if path.is_dir():
                # Python 3.8+ does not recurse into Windows directory junctions.
                shutil.rmtree(path)
            else:
                path.unlink()
        destination = ROOT / "local-data/cleanup-result.json"
        destination.parent.mkdir(exist_ok=True)
        destination.write_text(json.dumps(report, ensure_ascii=False, indent=2), "utf-8")


if __name__ == "__main__":
    main()
