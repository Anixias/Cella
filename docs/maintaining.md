# Maintaining Celvi

The scripts in `tools/` need PowerShell 7 (`pwsh`).

## Versions and releases

[versioning.md](versioning.md) is all you need to make a release. The rest of this section is how it works.

`bubbleversion.json` lists each piece with its changelog and the files that hold its version, in [Bubble Version](https://github.com/Anixias/BubbleVersion)'s format. The release scripts read it too, so Bubble Version is optional. Each version file holds the last release, `0.0.0` until the first one. Builds from the repository add `+dev`, so they sort after that release and before the next one; only release builds leave it out.

A note is everything after a piece's marker in a commit message, up to the next marker or the end, written in Markdown.

The workflows:

- **CI** (`ci.yml`) runs on pushes and pull requests to `main` and `release/*`. Besides the suites, it fails on a marker that names no piece and on an LLVM or toolchain part changed under a name that was already published, and it warns when code the launcher compiles in changed without a `[~launcher]` note. On `main` it also reports the oldest Celvi version whose projects the compiler still builds.
- **Prepare release** (`prepare-release.yml`) runs `tools/prepare-release.ps1` on the chosen branch and opens a pull request. The last release is the newest tag that branch contains.
- **Release** (`release.yml`) runs on every push to `main` and `release/*`. A Celvi release includes its documentation, built with its own compiler, as `celvi-docs-<version>.zip`. `tools/release.ps1 plan` finds each piece whose version file names a version with no tag yet, and only those are built. A Celvi release first measures which older minor versions it still reads (`tools/measure-reads.ps1`) by running their test programs and building their standard library; a patch that breaks the previous patch is never published. GitHub creates the tag when the release is published, so a failed run leaves nothing to clean up. Releasing `0.3.0` creates `release/0.3`, and a later release from `main` moves that branch along while it has no commits of its own.
- **Site** (`site.yml`) builds `celvi-lang.org` from `site/` and the published releases: the landing page, the documentation of each minor version (from the `celvi-docs` file of its newest release, or rebuilt from its `release/` branch when its documentation changed since), `index.json` and the install scripts. It checks that every launcher ever released can still read the new `index.json`, and drops the documentation of the oldest unsupported versions when the site grows past 800 MB. A release starts it, and so does any push that changes `site/`. Running it by hand with "Newest version's documentation" set to "from main" puts `main`'s documentation online without a release. `docs/versions.json` remembers that, so later runs keep it until the next release, or until a run set to "from its release".
- **Backport** (`backport.yml`) copies a commit to a `release/` branch and opens a pull request.

The repository needs Pages set to deploy from GitHub Actions, release immutability turned on, and "Allow GitHub Actions to create and approve pull requests" ticked under Settings > Actions > General.

## Installing a development build

`tools/install-dev.cmd` (or `pwsh tools/install-dev.ps1`) builds the working tree the way a release does and installs it into `CELVI_HOME` as the `+dev` version of `version.txt`, replacing the one there. It also replaces the launcher, fetches any missing components, and stops processes running from that version's folder, such as an editor's language server. Projects without a `CelviVersion` pin use it as long as no newer release is installed.

## Components

A component is a folder of files the compiler needs that doesn't come from this repository:

| Component | Holds | Installed to |
| --- | --- | --- |
| LLVM for each host (`win-x64`, `linux-x64`) | `lld`, `llvm-ar`, `llvm-lib` and the LLVM library the compiler loads | `llvm/<version>` |
| `windows-x64-gnu` | MinGW-w64 UCRT libraries, compiler-rt | `toolchains/windows-x64-gnu/<version>` |
| `windows-x64-msvc` | compiler-rt (the compiler finds Visual Studio and the Windows SDK itself) | `toolchains/windows-x64-msvc/<version>` |
| `linux-x64-gnu` | glibc 2.34 sysroot, compiler-rt | `toolchains/linux-x64-gnu/<version>` |

Each component has a recipe: `tools/components/llvm-<host>.ps1` for a host's LLVM and `tools/components/<target>.ps1` for a toolchain. Recipes download upstream files pinned by URL and SHA-256 in `tools/components/Upstream.ps1`. `components.json` names each component after what it contains plus a revision for our own packaging, such as `22.1.8-1` for LLVM 22.1.8, with each host's LLVM under `llvm` and each target's toolchain under `toolchains`. A release builds the components whose names aren't published yet and reuses the published archives of the rest.

Each version's bundle carries its own `components.json`, which names only its host's LLVM version and the toolchains. The release index lists the same `llvm` and `toolchains` entries for every version, with their URLs and checksums.

When a component's upstream version changes, rename it and start the revision at 1. When anything else in its recipe or pins changes, raise the revision. Each published component records a fingerprint of its recipe, so CI fails when a published name would stand for different files.

To build a component on its own, run:

```
./tools/build-component.ps1 -Kind toolchains -Name windows-x64-gnu -Output dist
```

The `linux-x64` LLVM (`-Kind llvm -Name linux-x64`) only builds on Linux.

Pass `-IncludeSource` to add the upstream source packages listed in `$PublishedSources`, as the release workflow does. The LGPL requires glibc's source to be available wherever its binaries are, so when you change the glibc pins, change `GlibcSource` to the same version.

To fill a folder with the components for development builds, run this and set `CELVI_HOME` to the folder:

```
./tools/fetch-components.ps1 -Output <folder>
```

It uses published archives where they exist and runs the recipes for the rest.

## Licenses

When you add a library, or code based on someone else's, check that its license allows it. Add it to `THIRD-PARTY-NOTICES.md` only if the license asks for a notice; public domain code doesn't need one. Avoid anything in the standard library whose license asks for a notice in compiled programs, since every program that uses it would have to include one.

## Adding a target

1. Pin the upstream files in `tools/components/Upstream.ps1`.
2. Write `tools/components/<target>.ps1`. It takes `-Output` (the folder to fill) and `-Work` (a cache for downloads), and copies the libraries and their licenses into `-Output`.
3. Add `"<target>": "<upstream version>-1"` under `toolchains` in `components.json`.
4. In `Celvi.Compiler`:
   - accept the name in `TargetTriple.Parse`;
   - add a `Toolchain` subclass in `Linking`, mapped in `Toolchain.FromTargetTriple`;
   - list the target in the `--target` usage text.
5. Add the target to `GoldenTests` and record expected outputs for it.

Toolchain archives are `.zip`. A host's bundle and its LLVM use the archive format listed for that host in `$Hosts`.

The launcher installs every target component a release lists, so it needs no change. CI rebuilds its cached toolchain whenever `components.json` or a recipe changes.

## Adding a host

A host is a system the compiler runs on, named by its .NET runtime identifier such as `linux-x64`.

1. Write a `tools/components/llvm-<host>.ps1` recipe and add `"<host>": "<upstream version>-1"` under `llvm` in `components.json`.
2. Add the host to `$Hosts` in `tools/Release.Common.ps1` with its archive format and executable extension.
3. Add a runner for it to the matrices in `release.yml` and `test.yml`.
4. Add an install script to `tools/install`, with `{{url}}` and `{{sha256}}` where the launcher's address and checksum go, and list it in `tools/write-index.ps1`.
