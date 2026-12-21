using SkyCD.SDK.Database.Catalog.Properties;
using System.Collections.Generic;
using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.MimeTypes;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Signatures;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect;

/// <summary>
/// Detects a specific MIME type from file signatures when the catalogued type is generic. The host runs
/// providers in priority order, so a detected
/// type is available to later gatherers for the same file.
/// </summary>
public sealed class MimeTypeMetadataPlugin : IMetadataGathererCapability
{
    public string SourceId => "skycd.file.mime-type";
    public string DisplayName => "Mime Type Metadata";
    public bool IsSupported(MetadataGatheringInput input) =>
        input.FileName is not null &&
        MimeTypeNormalizer.CanRefine(input.MimeType);

    public const string PluginIdValue = "skycd.metadata-mime-type";

    private readonly ContentSignatureInspector inspector;

    public MimeTypeMetadataPlugin() : this(new ContentSignatureInspector())
    {
    }

    internal MimeTypeMetadataPlugin(ContentSignatureInspector inspector) =>
        this.inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));

    public int GatheringPriority => 1000;
    public bool IsOptIn => false;

    public async Task<MetadataGatheringResult> GatherAsync(MetadataGatheringInput input, IDictionary<string, object> properties,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var detected = await inspector.DetectAsync(input, cancellationToken).ConfigureAwait(false);
        if (detected is null)
            return MetadataGatheringResult.Skip(SourceId);

        properties[KnownPropertyKeys.MimeType] = detected;
        return MetadataGatheringResult.Success(SourceId);
    }
}
