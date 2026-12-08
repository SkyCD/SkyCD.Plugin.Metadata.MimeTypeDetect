using System.Collections.Generic;
using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Models;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect;

/// <summary>
/// Detects a specific MIME type from file signatures when the catalogued type is generic. The host runs
/// providers that publish the <c>MimeType</c> field before the other collectors, so a single accepted
/// detection reaches every later metadata plugin for the same file.
/// </summary>
public sealed class MimeTypeMetadataPlugin : IMetadataGatherer
{
    public string SourceId => Descriptor.Schema.Id;
    public string DisplayName => "Mime Type Metadata";
    public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
    public MediaDescriptor FileDescriptor => Descriptor;

    public bool IsSupported(MetadataTarget target, MetadataGatheringInput input) =>
        input.File is not null && input.FileSource is not null;

    Task<MetadataGatheringResult> IMetadataGatherer.GatherAsync(MetadataTarget target,
        IDictionary<string, string> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Success(SourceId, null, NoFacts));

    public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, string> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        var data = await ExtractAsync(input.File!, input.FileSource!, input.Progress, cancellationToken).ConfigureAwait(false);
        return new MetadataGatheringResult(SourceId, null, true, NoFacts, null) { Extraction = data };
    }

    private static readonly IReadOnlyDictionary<string, string> NoFacts = new Dictionary<string, string>();

    public const string PluginIdValue = "skycd.metadata-mime-type";

    private static readonly MediaDescriptor PluginDescriptor = new(
        ["*"],
        ["*"],
        MimeTypeSchema.Instance,
        Priority: 1000);

    private readonly ContentSignatureInspector inspector;

    public MimeTypeMetadataPlugin() : this(new ContentSignatureInspector())
    {
    }

    internal MimeTypeMetadataPlugin(ContentSignatureInspector inspector) =>
        this.inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));

    public MediaDescriptor Descriptor => PluginDescriptor;

    public async Task<MediaExtractionResult> ExtractAsync(MediaItem item, IMediaSource source,
        IProgress<MediaProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(source);

        var detected = await inspector.DetectAsync(source, cancellationToken).ConfigureAwait(false);
        return detected is null
            ? new MediaExtractionResult([])
            : new MediaExtractionResult(
            [
                new MediaMetadataValue(MimeTypeSchema.MimeTypeFieldKey, MediaMetadataType.Text, detected)
            ]);
    }
}
