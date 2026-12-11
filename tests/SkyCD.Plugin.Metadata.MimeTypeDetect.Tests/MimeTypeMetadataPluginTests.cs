using SkyCD.SDK.Capabilities.Properties;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using MimeDetective;
using MimeDetective.Engine;
using MimeDetective.Storage;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing;
using SkyCD.SDK.Capabilities.Media;
using Xunit;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Tests;

public sealed class MimeTypeMetadataPluginTests
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static readonly byte[] Pdf = System.Text.Encoding.ASCII.GetBytes(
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
    [InlineData("source.unknown", "image/png", false)]
    [InlineData(null, null, false)]
    public void IsSupportedDecidesWhetherToInspectTheFile(string? fileName, string? mimeType, bool supported)
    {
        using var input = new MetadataGatheringInput
        {
            FileName = fileName,
            Properties = mimeType is null ? new Dictionary<string, object>() :
                new Dictionary<string, object> { [KnownPropertyKeys.MimeType] = mimeType }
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
    public void Detect_ReportsTheSingleSpecificTypeOfTheBestMatches()
    {
        var inspector = new ContentSignatureInspector(new FakeInspector(
            Match(8000, "image/png"),
            Match(8000, "image/png"),
            Match(4000, "application/x-compressed")));

        Assert.Equal("image/png", inspector.Detect([0x00]));
    }

    [Fact]
    public void Detect_KeepsTheTypeWhenTheBestMatchesDisagree()
    {
        var inspector = new ContentSignatureInspector(new FakeInspector(
            Match(8000, "image/png"),
            Match(8000, "image/jpeg")));

        Assert.Null(inspector.Detect([0x00]));
    }

    [Fact]
    public void Detect_KeepsTheTypeWhenTheBestMatchIsGeneric()
    {
        var inspector = new ContentSignatureInspector(new FakeInspector(
            Match(8000, "application/x-compressed"),
            Match(4000, "image/png")));

        Assert.Null(inspector.Detect([0x00]));
    }

    private static async Task<string?> DetectAsync(MimeTypeMetadataPlugin plugin, byte[] content)
    {
        using var source = new ByteSource(content);
        return await GatherAsync(plugin, source);
    }

    private static async Task<string?> GatherAsync(MimeTypeMetadataPlugin plugin, Stream source)
    {
        var properties = new Dictionary<string, object> { [KnownPropertyKeys.MimeType] = "application/octet-stream" };
        var target = MetadataTarget.Text("source.bin");
        using var input = new MetadataGatheringInput("source.bin", source) { Properties = properties, Target = target };
        Assert.True(plugin.IsSupported(input));
        var result = await plugin.GatherAsync(target, properties, input, CancellationToken.None);
        if (result.Skipped)
        {
            Assert.Equal("application/octet-stream", properties[KnownPropertyKeys.MimeType]);
            return null;
        }
        Assert.False(result.Skipped);
        return Assert.IsType<string>(properties[KnownPropertyKeys.MimeType]);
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
