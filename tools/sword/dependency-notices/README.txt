SWORD native runtime dependency notices and corresponding sources
================================================================

This folder accompanies the Windows x64 UCRT SWORD runtime. The 23 DLLs
are the unmodified files from the CrossWire maintainer's pinned build;
22 are dependencies covered here. SWORD's own source and GPL license are
provided separately in the sibling source/ and licenses/ folders.

Version provenance
------------------
The maintainer build's flake.lock pins NixOS/nixpkgs commit:
  bc8e9ffe4761ebbf49687016413b92dce94b732f
The complete build source and lock file are in ../source/build-source.tar.gz.
The complete pinned Nixpkgs snapshot is in sources/nixpkgs-bc8e9ffe.tar.gz.
It includes dependency recipes, local patches, compiler build recipes and
license metadata. The separately fetched GCC Windows patch email is preserved
in build-metadata/libstdc-fix-compilation-in-freestanding-win32.patch.mail.
Selected recipes are also copied to build-metadata/ for easier inspection.
DLL version strings were checked where available; exact component versions
and their DLL mapping are recorded in manifest.json.

Included components
-------------------
ICU 78.3                  Unicode-3.0 and bundled third-party terms
Brotli 1.2.0              MIT
bzip2 1.0.8               bzip2 license
curl 8.22.0               curl license
GCC runtime 16.2.0        GPL-3.0-or-later with GCC Runtime Library Exception 3.1
GNU libiconv 1.19         LGPL-2.1-or-later (library)
GNU libidn2 2.3.8         LGPL-3.0-or-later OR GPL-2.0-or-later (library)
XZ liblzma 5.8.4          0BSD (liblzma; not the XZ command-line tools)
MCF Gthread 2.5.1         LGPL-3.0-or-later with GCC Runtime Library Exception 3.1
nghttp2 1.70.0            MIT
nghttp3 1.18.0            MIT
ngtcp2 1.23.0             MIT
libssh2 1.11.1            BSD-3-Clause
OpenSSL 3.5.9             Apache-2.0
GNU libunistring 1.4.2    LGPL-3.0-or-later
Zstandard 1.5.7           BSD-3-Clause option
zlib 1.3.2                zlib license; statically included in native libraries
MinGW-w64 14.0.0          ZPL-2.1 / MIT and LGPL-2.1-or-later header subsets;
                          refer to the individual upstream files.

Original copyright notices and license texts are preserved in licenses/.
ICU's complete license includes the notices for its bundled data and code.
The MCF Gthread upstream LICENSE.md is authoritative: its license and
additional permissions are more specific than Nixpkgs' summary metadata.

Source archives and integrity
-----------------------------
Eight corresponding-source/build archives are supplied in sources/:
GCC, libiconv, libidn2, libunistring, MCF Gthread, MinGW-w64, bzip2 and
the pinned Nixpkgs build snapshot. Total archive size: 187,155,134 bytes.
The archives are supplied as archives; no downloaded source code is executed.
Every archive has its exact upstream URL, byte count and SHA-256 recorded in
manifest.json. GCC, MinGW and the GNU library source checksums were also
compared to the pinned Nixpkgs source hashes. GitHub source-archive checksums
are recorded for the exact archive bytes obtained from the pinned upstream
tag/commit, distinct from Nix's unpacked-source (NAR) hashes.

From the project root, run:
  python tools/sword/dependency-notices/fetch_sources.py

The script verifies every cached archive. Correct cached archives do not
contact the network or download again. Missing archives are downloaded from
the recorded HTTPS URL and verified before use; a corrupt existing archive
is rejected. For a strictly offline check, append --check-only.

GCC exception and replaceable libraries
--------------------------------------
The GCC Runtime Library Exception grants additional permission for eligible
Target Code combinations with Independent Modules. This distribution also
carries the runtime DLLs themselves; it does not assume that the exception
generally removes all obligations for redistributing those DLLs. The GCC
16.2.0 source archive, build recipes/patches, GPL text and exception text are
therefore included. MCF Gthread's source and its own exception are included
as well. No written promise to provide source later is substituted for the
source archives shipped here.

The LGPL dependencies remain separate DLLs. A user may replace those DLLs
with modified ABI-compatible builds while retaining the required file names
and exports. The application's native worker does not enforce original hashes
for these LGPL dependency DLLs. Its fixed libsword ABI check applies to SWORD,
which is covered by its separate GPL source package, not to these LGPL DLLs.

prepare_runtime.py is a BUILD-TIME restoration and verification tool: it
restores the pinned binary distribution. After replacing an LGPL dependency
for local use, run the application directly; do not run prepare_runtime.py,
because that build tool deliberately restores the original pinned files.

This inventory describes the supplied native dependency files. It does not
change any upstream license or grant rights in separately downloaded Bible
translations. All included upstream license terms remain applicable.
