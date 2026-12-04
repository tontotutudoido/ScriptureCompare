"""Verify cached corresponding-source archives; fetch only missing archives.

Downloads bytes from the fixed upstream URLs in manifest.json. Never unpacks,
imports, compiles, or executes any downloaded file. Python 3 standard library only.
"""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import sys
import urllib.request


BASE = Path(__file__).resolve().parent


def digest(path: Path) -> str:
    checksum = hashlib.sha256()
    with path.open("rb") as source:
        while block := source.read(1024 * 1024):
            checksum.update(block)
    return checksum.hexdigest()


def archive_path(relative: str) -> Path:
    target = (BASE / relative).resolve()
    source_root = (BASE / "sources").resolve()
    if target.parent != source_root:
        raise ValueError(f"Source archive path is outside sources/: {relative}")
    return target


def verify(path: Path, item: dict) -> None:
    if path.stat().st_size != item["bytes"] or digest(path) != item["sha256"]:
        raise ValueError(f"Cached archive failed verification: {path.name}. Restore the exact archive listed in manifest.json.")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check-only", action="store_true", help="verify cached archives without using the network")
    options = parser.parse_args()
    manifest = json.loads((BASE / "manifest.json").read_text(encoding="utf-8"))
    total = 0
    for item in manifest["sources"]:
        target = archive_path(item["file"])
        if target.is_file():
            verify(target, item)
            print(f"Verified cached: {target.name}", flush=True)
        else:
            if options.check_only:
                raise FileNotFoundError(f"Missing source archive: {target.name}")
            url = item["url"]
            if not url.startswith("https://"):
                raise ValueError(f"Expected a fixed HTTPS upstream URL: {url}")
            target.parent.mkdir(parents=True, exist_ok=True)
            temporary = target.with_name(target.name + ".download")
            print(f"Fetching corresponding source: {target.name}", flush=True)
            request = urllib.request.Request(url, headers={"User-Agent": "ScriptureCompare-Source-Archive/1"})
            try:
                with urllib.request.urlopen(request, timeout=120) as response, temporary.open("wb") as output:
                    shutil.copyfileobj(response, output)
                verify(temporary, item)
                temporary.replace(target)
            finally:
                if temporary.exists():
                    temporary.unlink()
            print(f"Verified download: {target.name}", flush=True)
        total += item["bytes"]
    print(f"Verified {len(manifest['sources'])} source archives ({total:,} bytes).", flush=True)
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (OSError, ValueError, KeyError) as error:
        print(f"Source preparation failed: {error}", file=sys.stderr)
        raise SystemExit(1)
