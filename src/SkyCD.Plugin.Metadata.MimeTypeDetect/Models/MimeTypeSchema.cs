using SkyCD.SDK.Capabilities.Properties;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Models;

/// <summary>
/// Host-visible detection schema. A metadata provider that declares a text field keyed
/// <see cref="KnownPropertyKeys.MimeType"/> is treated as a content-type detector: the host runs it before the other
/// collectors and hands them the refined type.
/// </summary>
internal static class MimeTypeSchema
{

    public static MediaMetadataSchema Instance { get; } = new(
        "skycd.file.mime-type",
        2,
        [new MediaMetadataField(KnownPropertyKeys.MimeType)]);
}
