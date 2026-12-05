using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Models;

/// <summary>
/// Host-visible detection schema. A metadata provider that declares a text field keyed
/// <c>MimeType</c> is treated as a content-type detector: the host runs it before the other
/// collectors and hands them the refined type.
/// </summary>
internal static class MimeTypeSchema
{
    public const string MimeTypeFieldKey = "MimeType";

    public static MediaMetadataSchema Instance { get; } = new(
        "skycd.file.mime-type",
        1,
        [new MediaMetadataField(MimeTypeFieldKey, MediaMetadataType.Text, null, MediaMetadataFieldRole.None)]);
}
