using SkyCD.SDK.Capabilities.Properties;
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
    public string SourceId => OutputSchemaId;
    public string DisplayName => "Mime Type Metadata";
    public MetadataGatheringScope Scopes => MetadataGatheringScope.File;
    public bool IsSupported(MetadataTarget target, MetadataGatheringInput input,
        IDictionary<string, object> properties) => input.FileName is not null;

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

    public string OutputSchemaId => "skycd.file.mime-type";
    public int OutputSchemaVersion => 2;
    public IReadOnlyList<string> OutputPropertyKeys => MimeTypeSchema.InstancePropertyKeys;
    public IReadOnlyDictionary<string, string>? OutputUnits => null;
    public IReadOnlyList<string> SupportedExtensions => ["*"];
    public IReadOnlyList<string> SupportedContentTypes => ["*"];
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
