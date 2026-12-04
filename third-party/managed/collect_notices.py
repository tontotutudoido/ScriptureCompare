"""Collect notices for the runtime assets actually published with the app.

Notices are written here. Large official downloads are cached under ignored
local-data/third-party-cache so they do not enter the source repository.
"""
from __future__ import annotations

import argparse
import base64
import concurrent.futures
import gzip
import hashlib
import io
import json
from pathlib import Path
import shutil
import subprocess
import tarfile
import xml.etree.ElementTree as ET
import urllib.error
import urllib.request

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
CACHE = ROOT / "local-data" / "third-party-cache"
USER_AGENT = "ScriptureCompare-managed-notice-audit/1.0"


def download(url: str, destination: Path) -> bytes:
    if destination.is_file():
        return destination.read_bytes()
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
    with urllib.request.urlopen(request, timeout=60) as response:
        data = response.read()
        final_url = response.url
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_bytes(data)
    print(f"Fetched {len(data)} bytes: {url} -> {final_url}", flush=True)
    return data


def api(path: str, filename: str):
    url = "https://api.github.com/repos/" + path
    return json.loads(download(url, HERE / "upstream-metadata" / filename))


def pin_ref(repo: str, ref: str = "HEAD") -> str:
    cache = HERE / "upstream-metadata" / (repo.replace("/", "-") + "-ref.json")
    if cache.is_file():
        return json.loads(cache.read_text("utf-8"))["commit"]
    process = subprocess.run(["git", "ls-remote", "https://github.com/" + repo + ".git", ref], check=True, text=True, capture_output=True)
    commit = process.stdout.split()[0]
    assert len(commit) == 40
    cache.parent.mkdir(parents=True, exist_ok=True)
    cache.write_text(json.dumps({"repository": "https://github.com/" + repo, "ref": ref, "commit": commit}, indent=2) + "\n", encoding="utf-8")
    return commit


def fetch_materials():
    taglib_commit = "b5ae84f2e84087bf160bb0471420200dd2b5d809"
    archive_name = "taglib-sharp-2.3.0-" + taglib_commit + ".tar.gz"
    archive = CACHE / archive_name
    previous = HERE / "sources" / archive_name
    if previous.is_file() and not archive.exists():
        archive.parent.mkdir(parents=True, exist_ok=True)
        previous.rename(archive)
    download("https://codeload.github.com/mono/taglib-sharp/tar.gz/" + taglib_commit, archive)
    with tarfile.open(archive) as source:
        roots = {x.name.split("/")[0] for x in source.getmembers()}
        assert len(roots) == 1
        prefix = next(iter(roots)) + "/"
        for name in ("COPYING", "AUTHORS", "README.md"):
            destination = HERE / "licenses" / "TagLibSharp" / name
            destination.parent.mkdir(parents=True, exist_ok=True)
            destination.write_bytes(source.extractfile(prefix + name).read())
        print("TAGLIB_SOURCE", archive.stat().st_size, "files", len(source.getmembers()), flush=True)
    compact_taglib_source(archive, taglib_commit)
    specifications = [
        ("CaseExtensions", "vad3x/case-extensions", None, ["LICENSE"]),
        ("Sandwych.QuickGraph.Core", "oldrev/Sandwych.QuickGraph", None, ["LICENSE.md"]),
        ("Markdig.Signed", "xoofx/markdig", "1a1bbecc467a800dd6b39e68825df50309f6065c", ["license.txt", "LICENSE", "LICENSE.md"]),
        ("Mono.Unix", "mono/mono.posix", "58686c26e7f5b6234a87ccd05ca0448015933564", ["LICENSE", "LICENSE.txt"]),
        ("Nito.AsyncEx", "StephenCleary/AsyncEx", "0361015459938f2eb8f3c1ad1021d19ee01c93a4", ["LICENSE", "LICENSE.txt"]),
        ("Nito.Cancellation", "StephenCleary/Cancellation", "3f41c18da9f9bd71a17de6329aaea2bf7388d0d7", ["LICENSE", "LICENSE.txt"]),
        ("Nito.Collections.Deque", "StephenCleary/Deque", "fb12d9918339a9affd11f6d5f82a29bb7e26c4a0", ["LICENSE", "LICENSE.txt"]),
        ("Nito.Disposables", "StephenCleary/Disposables", "421e8c3af9e9baf1c885671887671971aa2d7a29", ["LICENSE", "LICENSE.txt"]),
        ("PCRE.NET", "ltrzesniewski/pcre-net", "09639d45d4c03a8269fa2cde6edc7a7383bbc18c", ["LICENCE.md"]),
        ("SIL.Core-and-SIL.Scripture", "sillsdev/libpalaso", "a76d787283281d7806ed06c0ca6a048b77ad22cb", ["LICENSE", "LICENSE.txt", "License.txt", "license.txt", "LICENSE.md"]),
        ("SIL.Machine", "sillsdev/machine", "74ee09bf8521a6e0765949ea8ba7c4ec74236602", ["LICENSE", "LICENSE.txt", "LICENSE.md"]),
        ("CSharp-WinRT", "microsoft/CsWinRT", None, ["LICENSE"]),
        ("Microsoft-System-10", "dotnet/dotnet", "c2435c3e0f46de784341ac3ed62863ce77e117b4", ["src/runtime/LICENSE.TXT", "LICENSE.txt", "LICENSE.TXT"]),
    ]
    records = []
    def fetch_one(specification):
        name, repo, commit, candidates = specification
        commit = commit or pin_ref(repo)
        for candidate in candidates:
            url = f"https://raw.githubusercontent.com/{repo}/{commit}/{candidate}"
            target = HERE / "licenses" / name / "LICENSE.txt"
            try:
                data = download(url, target)
                return {"component": name, "repository": "https://github.com/" + repo, "commit": commit, "source_url": url, "file": str(target.relative_to(HERE)).replace("\\", "/"), "sha256": hashlib.sha256(data).hexdigest()}
            except urllib.error.HTTPError as error:
                if error.code != 404:
                    raise
        raise FileNotFoundError("No upstream license found: " + name)
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as executor:
        for future in concurrent.futures.as_completed([executor.submit(fetch_one, spec) for spec in specifications]):
            try:
                record = future.result()
                records.append(record)
                print("LICENSE_READY", record["component"], record["file"], flush=True)
            except Exception as error:
                print("LICENSE_FAILED", str(error), flush=True)
    (HERE / "upstream-metadata" / "licenses.json").write_text(json.dumps(sorted(records, key=lambda item: item["component"]), indent=2) + "\n", encoding="utf-8")
    sdk_destination = HERE / "licenses" / "Windows-SDK-LICENSE.rtf"
    previous_sdk = HERE / "licenses" / "Windows-SDK-LICENSE.html"
    if previous_sdk.is_file() and not sdk_destination.exists():
        previous_sdk.rename(sdk_destination)
    sdk = download("https://aka.ms/WinSDKLicenseURL", sdk_destination)
    print("SDK_LICENSE", len(sdk), sdk[:120].decode("utf-8", errors="replace"), flush=True)
    pcre_archive = CACHE / "pcre-net-09639d45d4c03a8269fa2cde6edc7a7383bbc18c.tar.gz"
    download("https://codeload.github.com/ltrzesniewski/pcre-net/tar.gz/09639d45d4c03a8269fa2cde6edc7a7383bbc18c", pcre_archive)
    with tarfile.open(pcre_archive) as source:
        print("PCRE_ARCHIVE_NOTICES", [x.name for x in source.getmembers() if any(term in x.name.lower() for term in ("license", "licence", ".gitmodules"))], flush=True)
        for member in source.getmembers():
            if member.isfile() and "sljit" in member.name.lower() and Path(member.name).name.lower() in ("license", "license.txt", "licence", "licence.txt"):
                target = HERE / "licenses" / "PCRE.NET" / "SLJIT-LICENSE.txt"
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(source.extractfile(member).read())


def fingerprint(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def verify_source():
    record = json.loads((HERE / "sources" / "TagLibSharp-source.json").read_text("utf-8"))
    archive = HERE / record["file"]
    assert fingerprint(archive) == record["sha256"]
    expected = {entry["file"]: entry for entry in record["retained_files"]}
    seen = set()
    extraction = HERE / ".validation" / "source-build"
    extraction.mkdir(parents=True, exist_ok=True)
    with tarfile.open(archive) as source:
        members = source.getmembers()
        prefix = members[0].name.split("/")[0]
        for member in members:
            if not member.isfile():
                continue
            relative = member.name.split("/", 1)[1]
            data = source.extractfile(member).read()
            entry = expected[relative]
            assert len(data) == entry["bytes"] and hashlib.sha256(data).hexdigest() == entry["sha256"], relative
            seen.add(relative)
        assert seen == expected.keys()
        required = ["COPYING", "AUTHORS", "Directory.Build.props", "Directory.Build.targets", "taglib-sharp.snk", "src/TaglibSharp/TaglibSharp.csproj"]
        assert all(name in seen for name in required)
        source.extractall(extraction, filter="data")
    print("SOURCE_HASHES_VERIFIED", len(seen), "unchanged files; build project:", extraction / prefix / "src" / "TaglibSharp" / "TaglibSharp.csproj", flush=True)


def collect(payload: Path):
    payload = payload.resolve()
    dependencies = json.loads((payload / "ScriptureCompare.deps.json").read_text("utf-8-sig"))
    target = dependencies["targets"][dependencies["runtimeTarget"]["name"]]
    cache_roots = [ROOT / "obj" / "nuget-cache", Path.home() / ".nuget" / "packages"]
    hash_cache = {}
    def digest(path):
        key = str(path.resolve())
        if key not in hash_cache:
            hash_cache[key] = fingerprint(path)
        return hash_cache[key]
    packages = []
    caches = []
    for name, library in target.items():
        metadata = dependencies["libraries"][name]
        if metadata["type"] not in ("package", "runtimepack"):
            continue
        declared_assets = [asset for section in ("runtime", "native", "runtimeTargets", "resources") for asset in library.get(section, {})]
        if not declared_assets:
            continue
        package_path = metadata.get("path", name.lower().removeprefix("runtimepack."))
        cache = next((base / package_path for base in cache_roots if (base / package_path).is_dir()), None)
        if cache is None:
            raise FileNotFoundError("Missing local package cache: " + package_path)
        spec = next(cache.glob("*.nuspec"))
        tree = ET.parse(spec).getroot()
        values = {element.tag.split("}")[-1]: element.text for element in tree.iter()}
        repository = next((element.attrib for element in tree.iter() if element.tag.split("}")[-1] == "repository"), {})
        filenames = {}
        for file in cache.rglob("*"):
            if file.is_file():
                filenames.setdefault(file.name.lower(), []).append(file)
        package = {"id": values["id"], "version": values["version"], "license_expression": values.get("license"),
                   "project_url": values.get("projectUrl"), "copyright": values.get("copyright"),
                   "authors": values.get("authors"), "repository": repository,
                   "nuget_package_url": "https://www.nuget.org/packages/" + values["id"] + "/" + values["version"],
                   "nuget_sha512": metadata.get("sha512") or (cache / (package_path.split("/")[0] + "." + values["version"].lower() + ".nupkg.sha512")).read_text("utf-8").strip(),
                   "assets": [], "notices": []}
        metadata_target = HERE / "package-metadata" / values["id"] / (values["version"] + ".nuspec")
        metadata_target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(spec, metadata_target)
        package["metadata_file"] = metadata_target.relative_to(HERE).as_posix()
        packages.append(package)
        caches.append((package, cache, filenames))
    published_files = [p for p in payload.rglob("*") if p.is_file() and p.suffix.lower() in (".dll", ".exe") and "tools" not in p.relative_to(payload).parts
                       and p.name not in ("ScriptureCompare.exe", "ScriptureCompare.dll", "ScriptureCompare.Core.dll")]
    unmatched = []
    for published in published_files:
        expected = digest(published)
        match = None
        for package, cache, files in caches:
            for candidate in files.get(published.name.lower(), []):
                if candidate.stat().st_size == published.stat().st_size and digest(candidate) == expected:
                    match = (package, cache, candidate)
                    break
            if match:
                break
        if not match:
            unmatched.append(published.relative_to(payload).as_posix())
            continue
        package, cache, source = match
        package["assets"].append({"file": published.relative_to(payload).as_posix(), "package_file": source.relative_to(cache).as_posix(),
                                  "bytes": published.stat().st_size, "sha256": expected})
    if unmatched:
        raise ValueError("Published runtime files not matched to package bytes: " + repr(unmatched))
    packages = [package for package in packages if package["assets"]]
    upstream = {entry["component"]: entry for entry in json.loads((HERE / "upstream-metadata" / "licenses.json").read_text("utf-8"))}
    for package, cache, files in caches:
        if package not in packages:
            continue
        component = package["id"]
        for file in cache.iterdir():
            if file.is_file() and any(term in file.name.lower() for term in ("license", "notice", "copying")):
                destination = HERE / "licenses" / component / file.name
                destination.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(file, destination)
                package["notices"].append(destination.relative_to(HERE).as_posix())
        group = component
        if component.startswith("Nito.AsyncEx."):
            group = "Nito.AsyncEx"
        elif component in ("SIL.Core", "SIL.Scripture"):
            group = "SIL.Core-and-SIL.Scripture"
        elif component in ("System.Text.Encoding.CodePages", "System.Threading.Tasks.Dataflow"):
            group = "Microsoft-System-10"
        if group in upstream:
            package["notices"].append(upstream[group]["file"])
            package["license_source"] = upstream[group]
        if component == "CaseExtensions":
            package["license_expression"] = "MIT"
            package["license_basis"] = "Official upstream license; nuspec has no license declaration or source commit."
        elif component == "Sandwych.QuickGraph.Core":
            package["license_expression"] = "MS-PL"
            package["license_basis"] = "Official upstream LICENSE.md linked by nuspec; nuspec has no source commit."
        elif component == "Microsoft.Windows.SDK.NET.Ref":
            package["notices"] += ["licenses/Windows-SDK-LICENSE.rtf", upstream["CSharp-WinRT"]["file"]]
            package["license_reference"] = "Microsoft Windows SDK terms linked by nuspec; accompanying C#/WinRT upstream MIT notice."
        elif component == "TagLibSharp":
            package["notices"] += ["licenses/TagLibSharp/COPYING", "licenses/TagLibSharp/AUTHORS", "licenses/TagLibSharp/README.md", "sources/TagLibSharp-source.json"]
        elif component == "PCRE.NET" and (HERE / "licenses/PCRE.NET/SLJIT-LICENSE.txt").is_file():
            package["notices"].append("licenses/PCRE.NET/SLJIT-LICENSE.txt")
        if not package["notices"]:
            raise ValueError("No notices for " + component)
        package["notices"] = sorted(set(package["notices"]))
        for name in package["notices"]:
            if not (HERE / name).is_file():
                raise FileNotFoundError(name)
        package["assets"].sort(key=lambda asset: asset["file"])
    manifest = {"schema_version": 1, "scope": "Runtime DLL/EXE assets actually distributed by the Windows x64 app, including its .NET runtime packs. Native SWORD notices are separately supplied under tools/sword.",
                "packages": sorted(packages, key=lambda package: package["id"].lower()),
                "sources": [json.loads((HERE / "sources" / "TagLibSharp-source.json").read_text("utf-8"))], "artifacts": []}
    lines = ["Third-party managed/runtime component notices", "=============================================", "", "Versions below are the packages whose bytes were matched to the published Windows x64 files.",
             "This inventory records upstream notices and does not select or interpret the main application's license.", "Native SWORD components have their own notices in tools/sword.", ""]
    for package in manifest["packages"]:
        lines += [package["id"] + " " + package["version"], "  License: " + (package["license_expression"] or package.get("license_reference", "See supplied upstream terms")),
                  "  Authors: " + (package["authors"] or "See original notices"), "  Copyright: " + (package["copyright"] or "See original notices"),
                  "  Package: " + package["nuget_package_url"], "  Notices: " + ", ".join(package["notices"]), ""]
    lines += ["TagLibSharp: the original NuGet DLL is supplied without modification as a separate DLL.",
              "The included library source archive preserves the upstream library and build inputs byte for byte.",
              "Only non-source test media and their sample README were omitted; detailed retained hashes and omissions are in sources/TagLibSharp-source.json.",
              "See the original LGPL-2.1 terms in licenses/TagLibSharp/COPYING and the source build instructions in README.md.", ""]
    (HERE / "NOTICES.txt").write_text("\n".join(lines), encoding="utf-8")
    (HERE / "inventory.json").write_text(json.dumps({"packages": manifest["packages"]}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    distribution = [HERE / "README.md", HERE / "NOTICES.txt", HERE / "inventory.json"]
    for directory in ("licenses", "package-metadata", "sources"):
        distribution.extend(path for path in (HERE / directory).rglob("*") if path.is_file())
    for path in sorted(distribution):
        if not path.is_file():
            raise FileNotFoundError(path)
        manifest["artifacts"].append({"file": path.relative_to(HERE).as_posix(), "bytes": path.stat().st_size, "sha256": fingerprint(path)})
    (HERE / "manifest.json").write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("MANIFEST_READY", len(packages), "packages", len(published_files), "matched runtime assets", len(manifest["artifacts"]), "notice/source artifacts", flush=True)


def compact_taglib_source(archive: Path, commit: str):
    target = HERE / "sources" / ("taglib-sharp-2.3.0-library-source-" + commit + ".tar.gz")
    target.parent.mkdir(parents=True, exist_ok=True)
    kept, omitted = [], []
    with tarfile.open(archive) as upstream, target.open("wb") as raw:
        with gzip.GzipFile(filename="", mode="wb", fileobj=raw, mtime=0) as compressed:
            with tarfile.open(mode="w", fileobj=compressed) as output:
                for member in upstream.getmembers():
                    relative = member.name.split("/", 1)[1] if "/" in member.name else ""
                    excluded = any(relative == prefix or relative.startswith(prefix + "/") for prefix in (
                        "src/TaglibSharp.Tests/raw-samples", "src/TaglibSharp.Tests/samples"))
                    # Keep all test code while omitting binary image fixtures.
                    if relative.startswith("src/TaglibSharp.Tests/Images/") and member.isfile() and Path(relative).suffix.lower() not in (".cs", ".csproj", ".txt", ".md"):
                        excluded = True
                    if excluded:
                        if member.isfile():
                            omitted.append({"file": relative, "bytes": member.size})
                        continue
                    data = upstream.extractfile(member).read() if member.isfile() else None
                    if data is not None:
                        kept.append({"file": relative, "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()})
                    output.addfile(member, io.BytesIO(data) if data is not None else None)
    source_record = {
        "component": "TagLibSharp", "version": "2.3.0", "repository": "https://github.com/mono/taglib-sharp",
        "tag": "TaglibSharp-2.3.0.0", "commit": commit,
        "source_url": "https://codeload.github.com/mono/taglib-sharp/tar.gz/" + commit,
        "official_archive_bytes": archive.stat().st_size, "official_archive_sha256": hashlib.sha256(archive.read_bytes()).hexdigest(),
        "file": target.relative_to(HERE).as_posix(), "bytes": target.stat().st_size,
        "sha256": hashlib.sha256(target.read_bytes()).hexdigest(),
        "retained_files": kept, "omitted_test_media": omitted,
        "modifications": "Library source and build inputs are byte-for-byte unchanged. Test media fixtures and their sample README were omitted; all library code, root build inputs, license, authors and signing input are retained.",
        "build_command": "dotnet build src/TaglibSharp/TaglibSharp.csproj -c Release -p:LibTargetFrameworks=netstandard2.0",
        "verification": "Archive source hashes checked against official commit archive. Rebuilding does not promise a byte-identical NuGet binary."
    }
    (HERE / "sources" / "TagLibSharp-source.json").write_text(json.dumps(source_record, indent=2) + "\n", encoding="utf-8")
    print("COMPACT_TAGLIB_SOURCE", target.stat().st_size, "retained", len(kept), "omitted_test_media", len(omitted), flush=True)


def inspect():
    requests = [
        ("mono/taglib-sharp/git/ref/tags/TaglibSharp-2.3.0.0", "taglibsharp-tag.json"),
        ("vad3x/case-extensions/license", "caseextensions-license.json"),
        ("oldrev/Sandwych.QuickGraph/license", "quickgraph-license.json"),
        ("ltrzesniewski/pcre-net/git/trees/09639d45d4c03a8269fa2cde6edc7a7383bbc18c?recursive=1", "pcre-tree.json"),
    ]
    def one(pair):
        path, filename = pair
        obj = api(path, filename)
        if "tree" in obj:
            return {"url": path, "notices": [x for x in obj["tree"] if any(t in x["path"].lower() for t in ("license", "copying", "notice", ".gitmodules"))]}
        return {"url": path, "data": {k: v for k, v in obj.items() if k in ("object", "download_url", "name", "sha", "license", "path")}}
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as executor:
        print(json.dumps(list(executor.map(one, requests)), ensure_ascii=False, indent=2))
    data = download("https://aka.ms/WinSDKLicenseURL", HERE / "licenses" / "Windows-SDK-LICENSE.html")
    print("WINDOWS_SDK_LICENSE", len(data), data[:180].decode("utf-8", errors="replace"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--inspect", action="store_true")
    parser.add_argument("--fetch", action="store_true")
    parser.add_argument("--payload", type=Path)
    parser.add_argument("--verify-source", action="store_true")
    args = parser.parse_args()
    if args.inspect:
        inspect()
    elif args.fetch:
        fetch_materials()
    elif args.payload:
        collect(args.payload)
    elif args.verify_source:
        verify_source()
    else:
        parser.error("Use --inspect while collecting pinned upstream metadata.")
