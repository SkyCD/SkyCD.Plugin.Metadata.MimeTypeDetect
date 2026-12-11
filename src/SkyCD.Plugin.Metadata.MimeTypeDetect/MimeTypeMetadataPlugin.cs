using SkyCD.SDK.Capabilities.Properties;
using System.Collections.Generic;
using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect;

/// <summary>
/// Detects a specific MIME type from file signatures when the catalogued type is generic. The host runs
/// providers in priority order, so a detected
/// type is available to later gatherers for the same file.
/// </summary>
public sealed class MimeTypeMetadataPlugin : IMetadataGatherer
{
    public string SourceId => "skycd.file.mime-type";
    public string DisplayName => "Mime Type Metadata";
    public bool IsSupported(MetadataGatheringInput input) =>
        input.FileName is not null && input.OnlineLookup is null &&
        ContentSignatureInspector.CanRefine(input.Properties.TryGetValue(KnownPropertyKeys.MimeType, out var type)
            ? type as string : null);

    Task<MetadataGatheringResult> IMetadataGatherer.GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, CancellationToken cancellationToken) =>
        Task.FromResult(MetadataGatheringResult.Skip(SourceId));

    public const string PluginIdValue = "skycd.metadata-mime-type";

    private readonly ContentSignatureInspector inspector;

    public MimeTypeMetadataPlugin() : this(new ContentSignatureInspector())
    {
    }

    internal MimeTypeMetadataPlugin(ContentSignatureInspector inspector) =>
        this.inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));

    public int GatheringPriority => 1000;
    public bool IsOptIn => false;

    public async Task<MetadataGatheringResult> GatherAsync(MetadataTarget target,
        IDictionary<string, object> properties, MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var detected = await inspector.DetectAsync(input, cancellationToken).ConfigureAwait(false);
        if (detected is null)
            return MetadataGatheringResult.Skip(SourceId);

        properties[KnownPropertyKeys.MimeType] = detected;
        return MetadataGatheringResult.Success(SourceId);
    }
}
