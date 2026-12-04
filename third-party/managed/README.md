# Managed and runtime dependency notices

This directory supplies the original notices for third-party runtime components
actually included in the Windows x64 application. It does not choose a license
for ScriptureCompare or replace any component's original terms.

- `NOTICES.txt` lists the distributed packages, versions, authors and notices.
- `manifest.json` records published DLL/EXE hashes and every notice/source file
  that must accompany the application. Copy the manifest and its `artifacts`,
  preserving paths, into `third-party/managed` in the release payload.
- `package-metadata/` preserves the corresponding NuGet metadata. Metadata-only
  build dependencies and packages without published runtime assets are omitted.
- `licenses/` contains verbatim local-package or official-upstream licenses and
  notices, including the Windows SDK terms linked by its package metadata.
- `sources/` supplies TagLibSharp 2.3.0 library source, its fixed upstream commit,
  official archive checksum, retained-file hashes and omitted test-media list.

Native SWORD dependencies retain their separate materials under `tools/sword`.
The .NET runtime packs' own original third-party notices are included here as
well; the Windows SDK projection and C#/WinRT materials keep their original terms.

## TagLibSharp source and replacement

The application ships the unmodified NuGet `TagLibSharp.dll` as a separate file.
It is not embedded into the application's EXE. The supplied source is from the
official `TaglibSharp-2.3.0.0` tag at commit
`b5ae84f2e84087bf160bb0471420200dd2b5d809`.

The source archive retains the complete library code, project, root build inputs,
upstream signing input, license, authors, documentation and test code unchanged.
Only test-media fixtures and their sample README were omitted. The exact exclusions and hashes
are recorded in `sources/TagLibSharp-source.json`; those fixtures are not needed
to compile the library. To obtain the original full test-media tree, use the
official commit URL and archive checksum in that record.

Extract the library-source archive into a separate working folder and, with an
appropriate .NET SDK and restored NuGet dependencies, run:

```text
dotnet build src/TaglibSharp/TaglibSharp.csproj -c Release -p:LibTargetFrameworks=netstandard2.0
```

A compatible rebuilt library can be supplied as `TagLibSharp.dll` alongside the
application. Preserve a copy of the original before testing a replacement. See
the original LGPL 2.1 text in `licenses/TagLibSharp/COPYING` for its terms. A
rebuild is not claimed to reproduce the NuGet DLL byte for byte.

The supplied source archive was extracted and its 411 retained files were
individually hash-checked. The library was independently built for
`netstandard2.0` with .NET SDK tooling: 0 warnings, 0 errors. The original NuGet
DLL remains the distributed binary; the verification build does not replace it.

## Updating this inventory

`collect_notices.py --fetch` retrieves official licenses and fixed source once;
large upstream archives use ignored `local-data/third-party-cache`. For a new
publish folder, run `collect_notices.py --payload <folder>` to regenerate the
inventory from its actual `.deps.json` and runtime file hashes. Upstream notices
are pinned in `upstream-metadata/`. CaseExtensions and QuickGraph packages do not
identify a source commit in their NuGet metadata; their official linked license
files were pinned separately, and that limitation is recorded in the manifest.

The collector and `.validation/` are development inputs, not release artifacts.
The checked-in manifest lists the exact files intended for distribution.
