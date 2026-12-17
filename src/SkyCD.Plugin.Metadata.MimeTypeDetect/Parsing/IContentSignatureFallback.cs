using System;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing;

/// <summary>Secondary content inspector consulted when the primary signature pack finds no match.</summary>
internal interface IContentSignatureFallback
{
    /// <summary>Returns the detected MIME type, or null when the content is empty or not recognized.</summary>
    string? Detect(ReadOnlySpan<byte> header);
}
