using System;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Signatures;

/// <summary>
/// One step in the signature detection chain. Detectors are consulted in order until one returns a specific
/// type; a detector that does not apply to the content is skipped.
/// </summary>
internal interface IContentSignatureDetector
{
    /// <summary>Whether this detector should inspect the content.</summary>
    bool AppliesTo(ReadOnlySpan<byte> header);

    /// <summary>Returns the detected type, or null when the content is unknown or ambiguous.</summary>
    ValueTask<string?> DetectAsync(MetadataGatheringInput input, ReadOnlyMemory<byte> header,
        CancellationToken cancellationToken);
}
