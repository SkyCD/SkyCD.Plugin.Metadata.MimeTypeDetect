[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect/plugin-tests.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect/actions/workflows/plugin-tests.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# MIME Type Detection

A MIME type is the standardized label for a kind of file, like `image/png` or `application/pdf`.
SkyCD records a type for each catalog entry, and entries often carry a generic label such as
`application/octet-stream` because the file extension is missing or wrong. This plugin looks at
the file's own leading bytes and replaces that generic label with the specific one, so SkyCD
knows what kind of file each entry really is. It only changes the recorded type; your files and
the rest of your catalog data stay untouched.

## What this plugin supports

- Detection reads the first 64 KiB of each file and matches them against the built-in default
  signature pack of [Mime-Detective](https://github.com/MediatedCommunications/Mime-Detective),
  which covers hundreds of common formats. The file extension plays no part; a PNG is found by
  its signature even if it is named `photo.txt`.
- When that pack has no match for non-ZIP content, the plugin consults libmagic's compiled magic
  database through [MimeMagic](https://github.com/si618/Mime). The fallback adds formats such as
  AVI, FLV and SVG, and is never used for ZIP containers because the dedicated ZIP inspection
  below is more precise.
- The plugin only acts when the recorded type is missing or generic: placeholders such as
  `*/*`, `application/octet-stream`, download placeholders, and archive aliases like
  `application/x-zip-compressed`. A type that is already specific is never replaced.
- The result is stored in the entry's `mimetype` property as a lowercase `type/subtype` value,
  such as `image/png`. It appears in the entry's Properties (Alt+Enter) after the file is
  scanned or rescanned.
- Detection is conservative. A type is written only when every highest-ranked signature match
  agrees on one specific value. Truncated files, empty files and content that matches no
  signature keep the existing type.
- The plugin also runs ahead of the other metadata plugins, so a refined type is available to
  them for the same file.
- ZIP containers are refined when their bounded central directory identifies a common format:
  OOXML documents (`word/document.xml`, `xl/workbook.xml`, `ppt/presentation.xml` with
  `[Content_Types].xml`), OpenDocument and EPUB (a small stored `mimetype` entry),
  JAR (`META-INF/MANIFEST.MF`) and APK (`AndroidManifest.xml` with `classes.dex` or
  `resources.arsc`). Plain or ambiguous ZIPs keep their existing type.

### Not supported

- ZIP refinement never extracts or inflates members. A ZIP64 archive, an encrypted archive, a
  central directory larger than 256 KiB, more than 4096 entries, or an unsafe member name keeps
  the generic ZIP type. On a forward-only source only the leading signature is inspected.
- Only the first 64 KiB are read for signatures. A signature that falls beyond that window is not
  found.
- The libmagic fallback ships native libraries for Windows, Linux and macOS. If the native
  library or its database cannot load, the plugin records no type. libmagic's plain-text guess
  is ignored so ASCII content without a signature keeps its existing type.
- Detection is best effort: unreadable or malformed files produce no value and never fail the
  metadata pass.
- This plugin does not change how SkyCD opens files. It only records the detected type on the
  catalog entry.

## Installation

### From the SkyCD marketplace (recommended)

1. Open SkyCD and go to **Options → Plugins**.
2. Search for "MIME Type Detection" in the marketplace and choose **Install**.
3. SkyCD activates the plugin; restart is not required.

### Manual installation

1. Download the latest `SkyCD.Plugin.Metadata.MimeTypeDetect.<version>.nupkg` from the
   [releases page](https://github.com/SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect/releases).
2. Extract it and copy the plugin files into a new folder under your SkyCD plugin folder
   (set under **Options → Plugins → Plugin folder**). The package carries the plugin, its
   bundled detection libraries and the native detection files for each platform in
   `lib/net10.0`.
3. In **Options → Plugins**, rescan the plugin folder if SkyCD does not pick the plugin up.

## License

[Zlib](LICENSE). Bundled dependencies retain their own licenses:

- [Mime-Detective](third-party-licenses/Mime-Detective) (MIT-based)
- [MimeMagic](third-party-licenses/MimeMagic) (MIT)
- [MimeTypesMap](third-party-licenses/MimeTypesMap) (MIT)
- [libmagic](third-party-licenses/libmagic) (BSD-2-Clause)
- [libiconv](third-party-licenses/libiconv) (LGPL-2.1)
- [libintl](third-party-licenses/libintl) (LGPL-2.1)
- [libtre](third-party-licenses/libtre) (BSD-2-Clause)
- [libsystre](third-party-licenses/libsystre) (BSD-2-Clause)

## Contributing

- Report bugs and request features through [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.Metadata.MimeTypeDetect/issues).
- To contribute, fork the repository and open a pull request against `main`.
- Development setup: the current .NET SDK; check out [SkyCD](https://github.com/SkyCD/SkyCD) at
  `main` under `.host/SkyCD` (or point the MSBuild property `SkyCDHostRoot` at that checkout);
  restore requires access to the SkyCD GitHub Packages feed.
- The repository has no solution file; build and test each project:

  ```sh
  dotnet build src/SkyCD.Plugin.Metadata.MimeTypeDetect/SkyCD.Plugin.Metadata.MimeTypeDetect.csproj -c Release
  dotnet test tests/SkyCD.Plugin.Metadata.MimeTypeDetect.Tests/SkyCD.Plugin.Metadata.MimeTypeDetect.Tests.csproj -c Release --no-build
  ```

- The tests build their sample files inline: a minimal PNG and PDF byte sequence, synthetic ZIP
  containers for OOXML, OpenDocument, EPUB, JAR and APK, plus damaged archives. Scoring behavior
  and the libmagic fallback ordering are covered with fake inspectors that return fixed results,
  and one test loads the bundled libmagic library to detect a PNG.