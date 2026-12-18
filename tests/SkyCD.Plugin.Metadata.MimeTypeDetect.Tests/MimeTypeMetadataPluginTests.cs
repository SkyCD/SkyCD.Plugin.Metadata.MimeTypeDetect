using SkyCD.SDK.Properties;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MimeDetective;
using MimeDetective.Engine;
using MimeDetective.Storage;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Detectors;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Signatures;
using SkyCD.SDK.Capabilities.Media;
using Xunit;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Tests;

public sealed class MimeTypeMetadataPluginTests
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes(
        "%PDF-1.7\n%\u00e2\u00e3\u00cf\u00d3\n1 0 obj\n<<>>\nendobj\ntrailer\n<<>>\n%%EOF\n");

    private static readonly byte[] ZipHeader =
    [
        0x50, 0x4b, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
    ];

    [Fact]
    public void AssemblyDeclaresItsPriorityAndHasNoProviderPrerequisite()
    {
        var metadata = typeof(MimeTypeMetadataPlugin).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>();
        Assert.Equal("1000", Assert.Single(metadata, item => item.Key == "SkyCD.Metadata.Priority").Value);
        Assert.DoesNotContain(metadata, item => item.Key == "SkyCD.OnlineMetadata.Requires");
    }

    [Theory]
    [InlineData("unknown", null, true)]
    [InlineData("source.unknown", "application/octet-stream", true)]
    [InlineData("source.unknown", "application/zip", true)]
    [InlineData("source.unknown", "image/png", false)]
    [InlineData(null, null, false)]
    public void IsSupportedDecidesWhetherToInspectTheFile(string? fileName, string? mimeType, bool supported)
    {
        using var input = new MetadataGatheringInput
        {
            FileName = fileName,
            MimeType = mimeType
        };

        Assert.Equal(supported, new MimeTypeMetadataPlugin().IsSupported(input));
    }

    [Fact]
    public async Task GatherAsync_DetectsPngAndPdfFromSignatures()
    {
        var plugin = new MimeTypeMetadataPlugin();

        Assert.Equal("image/png", await DetectAsync(plugin, Png));
        Assert.Equal("application/pdf", await DetectAsync(plugin, Pdf));
    }

    [Fact]
    public async Task GatherAsync_ReturnsNoValuesWhenContentIsUnknownOrEmpty()
    {
        var plugin = new MimeTypeMetadataPlugin();

        Assert.Null(await DetectAsync(plugin, []));
        Assert.Null(await DetectAsync(plugin, Enumerable.Range(0, 64).Select(i => (byte)(i * 37 + 11)).ToArray()));
        Assert.Null(await DetectAsync(plugin, System.Text.Encoding.ASCII.GetBytes("plain words, no signature")));
    }

    [Fact]
    public async Task GatherAsync_KeepsArchiveContainersUnrefined()
    {
        var plugin = new MimeTypeMetadataPlugin();

        Assert.Null(await DetectAsync(plugin, ZipHeader));
    }

    [Theory]
    [InlineData("docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [InlineData("xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [InlineData("pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation")]
    [InlineData("odt", "application/vnd.oasis.opendocument.text")]
    [InlineData("ods", "application/vnd.oasis.opendocument.spreadsheet")]
    [InlineData("odp", "application/vnd.oasis.opendocument.presentation")]
    [InlineData("epub", "application/epub+zip")]
    [InlineData("jar", "application/java-archive")]
    [InlineData("apk", "application/vnd.android.package-archive")]
    public async Task GatherAsync_RefinesKnownZipBasedFormats(string fixture, string expected)
    {
        Assert.Equal(expected, await DetectAsync(new MimeTypeMetadataPlugin(), ZipFixture(fixture)));
    }

    [Fact]
    public async Task GatherAsync_RefinesZipWhenCatalogTypeIsGenericZip()
    {
        var values = await ExtractAsync(new MimeTypeMetadataPlugin(),
            new ByteSource(ZipFixture("docx")), "application/zip");

        Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            Assert.IsType<string>(values[KnownPropertyKeys.MimeType]));
    }

    [Fact]
    public async Task GatherAsync_KeepsPlainAndAmbiguousZipUnrefined()
    {
        var plugin = new MimeTypeMetadataPlugin();

        Assert.Null(await DetectAsync(plugin, CreateZip(("readme.txt", "plain"))));
        Assert.Null(await DetectAsync(plugin, CreateZip(
            ("[Content_Types].xml", "<Types/>"),
            ("word/document.xml", "<document/>"),
            ("xl/workbook.xml", "<workbook/>"))));
        Assert.Null(await DetectAsync(plugin, CreateZip(("word/document.xml", "<document/>"))));
    }

    [Fact]
    public async Task GatherAsync_RejectsDamagedUnsafeAndCompressedMimetypeArchives()
    {
        var docx = ZipFixture("docx");
        var plugin = new MimeTypeMetadataPlugin();

        Assert.Null(await DetectAsync(plugin, docx.AsSpan(0, docx.Length / 2).ToArray()));
        Assert.Null(await DetectAsync(plugin, CreateZip(("../escape.txt", "bad"))));
        Assert.Null(await DetectAsync(plugin, CreateZip(
            ("mimetype", "application/epub+zip", CompressionLevel.Optimal),
            ("META-INF/container.xml", "<container/>", CompressionLevel.NoCompression))));
        Assert.Null(await DetectAsync(plugin, CreateZip(
            ("mimetype", "application/unknown"),
            ("META-INF/container.xml", "<container/>"))));
    }

    [Fact]
    public async Task GatherAsync_RejectsArchivesBeyondEntryLimit()
    {
        var entries = Enumerable.Range(0, ZipContainerInspector.MaxEntries + 1)
            .Select(index => ($"entry-{index}.txt", ""))
            .ToArray();

        Assert.Null(await DetectAsync(new MimeTypeMetadataPlugin(), CreateZip(entries)));
    }

    [Fact]
    public async Task GatherAsync_IgnoresTruncatedSignature()
    {
        var plugin = new MimeTypeMetadataPlugin();

        Assert.Null(await DetectAsync(plugin, Png.AsSpan(0, 4).ToArray()));
    }

    [Fact]
    public async Task GatherAsync_ReadsOnlyTheBoundedHeader()
    {
        using var source = new ByteSource(new byte[ContentSignatureInspector.MaxHeaderBytes * 2]);

        await GatherAsync(new MimeTypeMetadataPlugin(), source);

        Assert.Equal(ContentSignatureInspector.MaxHeaderBytes, source.RequestedCount);
        Assert.Equal(0, source.RequestedOffset);
    }

    [Fact]
    public void MimeDetectiveDetector_ReportsTheSingleSpecificTypeOfTheBestMatches()
    {
        var detector = new MimeDetectiveSignatureDetector(new FakeInspector(
            Match(8000, "image/png"),
            Match(8000, "image/png"),
            Match(4000, "application/x-compressed")));

        Assert.Equal("image/png", detector.Detect([0x00]));
    }

    [Fact]
    public void MimeDetectiveDetector_KeepsTheTypeWhenTheBestMatchesDisagree()
    {
        var detector = new MimeDetectiveSignatureDetector(new FakeInspector(
            Match(8000, "image/png"),
            Match(8000, "image/jpeg")));

        Assert.Null(detector.Detect([0x00]));
    }

    [Fact]
    public void MimeDetectiveDetector_KeepsTheTypeWhenTheBestMatchIsGeneric()
    {
        var detector = new MimeDetectiveSignatureDetector(new FakeInspector(
            Match(8000, "application/x-compressed"),
            Match(4000, "image/png")));

        Assert.Null(detector.Detect([0x00]));
    }

    [Fact]
    public void LibMagicDetector_ReportsTheNormalizedSpecificType()
    {
        var detector = new LibMagicSignatureDetector(_ => "Image/X-Custom; charset=binary");

        Assert.Equal("image/x-custom", detector.Detect([0x00]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("application/octet-stream")]
    [InlineData("application/zip")]
    [InlineData("text/plain; charset=us-ascii")]
    public void LibMagicDetector_IgnoresMissingGenericAndPlainTextResults(string? result)
    {
        var detector = new LibMagicSignatureDetector(_ => result);

        Assert.Null(detector.Detect([0x00]));
    }

    [Fact]
    public void LibMagicDetector_ReturnsNullWhenTheFallbackFails()
    {
        var detector = new LibMagicSignatureDetector(_ => throw new InvalidOperationException("unavailable"));

        Assert.Null(detector.Detect([0x00]));
    }

    [Fact]
    public async Task GatherAsync_UsesLibMagicDetectorWhenMimeDetectiveHasNoMatch()
    {
        var fallbackCalls = 0;
        var fallback = new LibMagicSignatureDetector(_ =>
        {
            fallbackCalls++;
            return "application/x-fallback";
        });
        var plugin = new MimeTypeMetadataPlugin(new ContentSignatureInspector(
            new MimeDetectiveSignatureDetector(new FakeInspector()), fallback));

        Assert.Equal("application/x-fallback",
            await DetectAsync(plugin, Encoding.ASCII.GetBytes("content without a known signature")));
        Assert.Equal(1, fallbackCalls);
    }

    [Fact]
    public async Task GatherAsync_SkipsLibMagicDetectorWhenMimeDetectiveMatches()
    {
        var fallbackCalls = 0;
        var fallback = new LibMagicSignatureDetector(_ =>
        {
            fallbackCalls++;
            return "application/x-fallback";
        });
        var plugin = new MimeTypeMetadataPlugin(new ContentSignatureInspector(
            new MimeDetectiveSignatureDetector(new FakeInspector(Match(8000, "image/png"))), fallback));

        Assert.Equal("image/png", await DetectAsync(plugin, [0x00]));
        Assert.Equal(0, fallbackCalls);
    }

    [Fact]
    public async Task GatherAsync_DoesNotUseLibMagicDetectorForZipContainers()
    {
        var fallbackCalls = 0;
        var fallback = new LibMagicSignatureDetector(_ =>
        {
            fallbackCalls++;
            return "application/x-fallback";
        });
        var plugin = new MimeTypeMetadataPlugin(new ContentSignatureInspector(
            new MimeDetectiveSignatureDetector(new FakeInspector()),
            new ZipContainerInspector(),
            fallback));

        Assert.Null(await DetectAsync(plugin, ZipHeader));
        Assert.Equal(0, fallbackCalls);
    }

    [Fact]
    public async Task DetectAsync_StopsAtTheFirstDetectorThatFindsAType()
    {
        var first = new FakeSignatureDetector("image/png");
        var second = new FakeSignatureDetector("image/jpeg");
        using var source = new ByteSource([0x00]);
        using var input = new MetadataGatheringInput("source.bin", source)
        {
            MimeType = "application/octet-stream"
        };

        Assert.Equal("image/png",
            await new ContentSignatureInspector(first, second).DetectAsync(input, CancellationToken.None));
        Assert.Equal(1, first.Calls);
        Assert.Equal(0, second.Calls);
    }

    [Fact]
    public void LibMagicDetector_DetectsPngThroughTheBundledNativeLibrary()
    {
        var detector = new LibMagicSignatureDetector();

        Assert.Equal("image/png", detector.Detect(Png));
        Assert.Null(detector.Detect([]));
    }

    [Fact]
    public async Task GatherAsync_RefinesSvgThroughLibMagicDetector()
    {
        var svg = Encoding.ASCII.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>");

        Assert.Equal("image/svg+xml", await DetectAsync(new MimeTypeMetadataPlugin(), svg));
    }

    private static async Task<string?> DetectAsync(MimeTypeMetadataPlugin plugin, byte[] content)
    {
        using var source = new ByteSource(content);
        return await GatherAsync(plugin, source);
    }

    private static async Task<string?> GatherAsync(MimeTypeMetadataPlugin plugin, Stream source)
    {
        var values = await ExtractAsync(plugin, source, "application/octet-stream");
        return values.TryGetValue(KnownPropertyKeys.MimeType, out var value) &&
               (string)value != "application/octet-stream"
            ? Assert.IsType<string>(value)
            : null;
    }

    private static async Task<Dictionary<string, object>> ExtractAsync(MimeTypeMetadataPlugin plugin,
        Stream source, string mimeType)
    {
        var properties = new Dictionary<string, object> { [KnownPropertyKeys.MimeType] = mimeType };
        var target = MetadataTarget.Text("source.bin");
        using var input = new MetadataGatheringInput("source.bin", source) { MimeType = mimeType };
        Assert.True(plugin.IsSupported(input));
        var result = await plugin.GatherAsync(target, properties, input, CancellationToken.None);
        if (result.Skipped)
        {
            Assert.Equal(mimeType, properties[KnownPropertyKeys.MimeType]);
        }
        else
        {
            Assert.False(result.Skipped);
        }

        return properties;
    }

    private static byte[] ZipFixture(string kind) => kind switch
    {
        "docx" => CreateZip(("[Content_Types].xml", "<Types/>"), ("word/document.xml", "<document/>")),
        "xlsx" => CreateZip(("[Content_Types].xml", "<Types/>"), ("xl/workbook.xml", "<workbook/>")),
        "pptx" => CreateZip(("[Content_Types].xml", "<Types/>"), ("ppt/presentation.xml", "<presentation/>")),
        "odt" => CreateZip(("mimetype", "application/vnd.oasis.opendocument.text"), ("content.xml", "<office/>")),
        "ods" => CreateZip(("mimetype", "application/vnd.oasis.opendocument.spreadsheet"), ("content.xml", "<office/>")),
        "odp" => CreateZip(("mimetype", "application/vnd.oasis.opendocument.presentation"), ("content.xml", "<office/>")),
        "epub" => CreateZip(("mimetype", "application/epub+zip"), ("META-INF/container.xml", "<container/>")),
        "jar" => CreateZip(("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\n"), ("Main.class", "class")),
        "apk" => CreateZip(("AndroidManifest.xml", "<manifest/>"), ("classes.dex", "dex")),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static byte[] CreateZip(params (string Name, string Content)[] entries) =>
        CreateZip(entries.Select(entry => (entry.Name, entry.Content, CompressionLevel.NoCompression)).ToArray());

    private static byte[] CreateZip(params (string Name, string Content, CompressionLevel Level)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content, level) in entries)
            {
                var entry = archive.CreateEntry(name, level);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    private static DefinitionMatch Match(long points, string mimeType) => new()
    {
        Type = DefinitionMatchType.Complete,
        Points = points,
        Definition = new Definition { File = new FileType { MimeType = mimeType } }
    };

    private sealed class FakeInspector(params DefinitionMatch[] matches) : IContentInspector
    {
        public ImmutableArray<DefinitionMatch> Inspect(ReadOnlySpan<byte> content) =>
            [.. matches];
    }

    private sealed class FakeSignatureDetector(string? result) : IContentSignatureDetector
    {
        public int Calls { get; private set; }

        public bool AppliesTo(ReadOnlySpan<byte> header) => true;

        public ValueTask<string?> DetectAsync(MetadataGatheringInput input, ReadOnlyMemory<byte> header,
            CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult(result);
        }
    }

    private sealed class ByteSource(byte[] content) : MemoryStream(content, writable: false)
    {
        public long RequestedOffset { get; private set; } = -1;
        public int RequestedCount { get; private set; } = -1;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            RequestedOffset = Position;
            RequestedCount = buffer.Length;
            return base.ReadAsync(buffer, cancellationToken);
        }
    }
}
