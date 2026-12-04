SWORD import adapter

This directory is a separate command-line adapter using CrossWire SWORD.
The desktop application communicates with it through a temporary JSONL file;
the GUI does not load the SWORD library. The adapter source in SwordExport/
is distributed under GPL-2.0-only, matching the SWORD library. This notice does
not assign a license to the surrounding desktop application's source.

Pinned upstream binary: CrossWire maintainer Greg Hellings mingw-sword-build,
release 2026-11-03-17, ucrt build, SWORD 1.9.0.
https://github.com/greg-hellings/mingw-sword-build/releases/tag/2026-11-03-17
The exact libsword DLL hash is verified by the adapter before loading; the
runtime/native/SHA256SUMS.json file records the accompanying DLL hashes.

SWORD corresponding complete source is source/sword-source.tar.gz, commit
a711004e4987ee53707d094f31867de53e666bbf from
https://git.crosswire.org/main/sword
The original maintainer's Nix build inputs, flags, patches, and locked revisions
are in source/build-source.tar.gz (mingw-sword-build/flake.nix and flake.lock).
The SWORD GPL license is licenses/SWORD-GPL-2.0.txt.
Dependency notices and source material are in dependency-notices/ when bundled.

Build the adapter (requires .NET 8 SDK on Windows x64):
dotnet publish tools/sword/SwordExport/SwordExport.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o tools/sword/runtime
Copy the fixed upstream DLLs to runtime/native. Publish runtime/, source/,
licenses/, dependency-notices/, this file, and SwordExport/*.cs + *.csproj
alongside the application at tools/sword/.

The adapter uses the official flat C API for traversal and raw entries. A small
set of verified exported C++ methods obtains/duplicates VerseKey and asks the
selected driver whether consecutive records are linked. The fixed DLL hash
prevents assuming this C++ ABI is stable across arbitrary SWORD builds.
This avoids guessing a verse bridge merely because neighboring text is equal.

Supported import: one unencrypted UTF-8 Bible module per ZIP; zText, zText4,
RawText or RawText4; OSIS or Plaintext. OSIS fragments preserve canonical psalm
titles and body text while omitting notes. Unknown markup/implicit quotes,
nonstandard book codes and cross-chapter linked ranges are rejected explicitly.
The parent process enforces a 30-second timeout and a 512 MiB memory limit.
