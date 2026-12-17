using System;
using System.Collections.Generic;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.MimeTypes;

/// <summary>Shared MIME type normalization and the generic placeholders that are never treated as detected types.</summary>
internal static class MimeTypeNormalizer
{
    private static readonly HashSet<string> GenericTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "*/*",
        "application/octet-stream",
        "binary/octet-stream",
        "application/x-octet-stream",
        "application/unknown",
        "application/x-unknown",
        "application/binary",
        "application/x-binary",
        "application/x-empty",
        "application/x-download",
        "application/force-download",
        // An archive signature identifies the container, not the format inside it (a DOCX is also a ZIP),
        // so it never refines a type on its own.
        "application/zip",
        "application/x-zip",
        "application/x-compressed",
        "application/x-zip-compressed"
    };

    internal static string? Normalize(string? mimeType)
    {
        if (string.IsNullOrWhiteSpace(mimeType))
        {
            return null;
        }

        var value = mimeType.Trim();
        var separator = value.IndexOf(';');
        if (separator >= 0)
        {
            value = value[..separator].Trim();
        }

        return value.Length == 0 ? null : value.ToLowerInvariant();
    }

    internal static bool IsGeneric(string normalized) => GenericTypes.Contains(normalized);

    internal static bool CanRefine(string? mimeType)
    {
        var normalized = Normalize(mimeType);
        return normalized is null || normalized.IndexOf('/') < 1 || GenericTypes.Contains(normalized);
    }
}
