# MIME Type Detection for SkyCD

Refines a generic media type — `application/octet-stream`, `*/*` or an unknown value — from the
file's leading bytes before other metadata plugins collect data, so later providers see the
specific type. A type that is already specific is never second-guessed.

## Install and use

In SkyCD 3, open **Options → Plugins → Browse**, search for **MIME Type Detection**, and install
the plugin. Restart SkyCD, then scan or rescan the media. The detector claims every source and is
run ahead of the other collectors; a single accepted detection reaches every later provider for the
same file.

## Detection policy

- Only the first 64 KiB are read, through the bounded media source; no file path is used.
- A type is reported only when every highest-ranked signature match agrees on one specific value.
  Ambiguous signatures, truncated files and archive containers such as ZIP keep the existing type.
- Generic values (`application/octet-stream`, `*/*`, download placeholders and archive aliases) are
  never published.
- Detection is best effort: unreadable, remote, short or malformed files produce no value and do
  not fail the metadata pass.

The plugin uses the built-in default signature pack of
[Mime-Detective](https://github.com/MediatedCommunications/Mime-Detective). The TrID-derived
Condensed and Exhaustive packs are deliberately not referenced.

## Build and test

Install the .NET 10 SDK and configure the SkyCD GitHub Packages source with a credential that has
`read:packages` access.

```sh
dotnet restore src/SkyCD.Plugin.Metadata.MimeTypeDetect/SkyCD.Plugin.Metadata.MimeTypeDetect.csproj --locked-mode
dotnet test tests/SkyCD.Plugin.Metadata.MimeTypeDetect.Tests/SkyCD.Plugin.Metadata.MimeTypeDetect.Tests.csproj --configuration Release
dotnet pack src/SkyCD.Plugin.Metadata.MimeTypeDetect/SkyCD.Plugin.Metadata.MimeTypeDetect.csproj -c Release --no-restore
```

## Host integration tests

The **SkyCD host integration** workflow runs on pull requests and can also be started from the
Actions tab. It builds this checkout and runs the corresponding SkyCD host tests. To run locally,
check out SkyCD beside this repository and run:

```sh
pwsh -File ../SkyCD/tools/scripts/ci/test-standalone-plugin.ps1 -PluginProject src/SkyCD.Plugin.Metadata.MimeTypeDetect/SkyCD.Plugin.Metadata.MimeTypeDetect.csproj
```

## Releases

After a version bump merges, tag the commit with the package version prefixed by `v`. GitHub Actions
builds the package, publishes it to GitHub Packages, and attaches it to the GitHub Release. The
Pages workflow regenerates the marketplace manifest and the NuGet registration feed from published
releases.

[Marketplace manifest](https://skycd.github.io/SkyCD.Plugin.Metadata.MimeTypeDetect/plugins.json) · [NuGet service index](https://skycd.github.io/SkyCD.Plugin.Metadata.MimeTypeDetect/index.json)

## License

[Zlib](LICENSE). Bundled dependencies retain their own licenses; see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
