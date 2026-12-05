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
public sealed class MimeTypeMetadataPlugin : IMediaMetadataCapability
{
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
