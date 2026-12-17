using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MimeDetective;
using MimeDetective.Engine;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing;

/// <summary>
/// Refines a generic source type from its leading bytes using Mime-Detective's default signature pack. The
/// default pack is unrestricted; the TrID-derived Condensed and Exhaustive packs are deliberately not used.
/// Detection is conservative: a type is reported only when every highest-ranked match agrees on one specific
/// value, so ambiguous signatures and archive containers keep the existing type.
/// </summary>
internal sealed class ContentSignatureInspector
{
    /// <summary>Bounded prefix handed to the inspector; every signature in the default pack fits it.</summary>
    internal const int MaxHeaderBytes = 64 * 1024;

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

    private static readonly Lazy<IContentInspector> Shared =
        new(CreateInspector, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly IContentInspector inspector;

    public ContentSignatureInspector() : this(Shared.Value)
    {
    }

    internal ContentSignatureInspector(IContentInspector inspector) =>
        this.inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));

    /// <summary>Returns the detected type, or null when the bytes are empty, unknown or ambiguous.</summary>
    public async Task<string?> DetectAsync(MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var range = input.OpenFileStream(0, MaxHeaderBytes);
        var header = new byte[range.Length];
        var read = await range.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        var span = header.AsSpan(0, read);
        var detected = Detect(span);
        if (detected is not null)
        {
            return detected;
        }

        return ZipContainerInspector.IsZipHeader(span)
            ? await ZipContainerInspector.DetectAsync(input, cancellationToken).ConfigureAwait(false)
            : null;
    }

    internal string? Detect(ReadOnlySpan<byte> header)
    {
        if (header.IsEmpty)
        {
            return null;
        }

        ImmutableArray<DefinitionMatch> matches;
        try
        {
            matches = inspector.Inspect(header);
        }
        catch (Exception)
        {
            // Signature parsing is best effort: malformed input must never fail the metadata pass.
            return null;
        }

        var best = matches
            .Where(match => match is { Type: DefinitionMatchType.Complete, Points: > 0 })
            .GroupBy(match => match.Points)
            .OrderByDescending(group => group.Key)
            .FirstOrDefault();
        if (best is null)
        {
            return null;
        }

        var candidates = best
            .Select(match => Normalize(match.Definition.File.MimeType))
            .Where(candidate => candidate is not null && !GenericTypes.Contains(candidate))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    internal static bool CanRefine(string? mimeType)
    {
        var normalized = Normalize(mimeType);
        return normalized is null || normalized.IndexOf('/') < 1 || GenericTypes.Contains(normalized);
    }

    private static string? Normalize(string? mimeType)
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

    private static IContentInspector CreateInspector() =>
        new ContentInspectorBuilder { Definitions = MimeDetective.Definitions.DefaultDefinitions.All() }.Build();
}
