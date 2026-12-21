using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MimeDetective;
using MimeDetective.Engine;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.MimeTypes;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Signatures;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Detectors;

/// <summary>
/// Primary detector backed by Mime-Detective's default signature pack. The default pack is unrestricted; the
/// TrID-derived Condensed and Exhaustive packs are deliberately not used. Detection is conservative: a type is
/// reported only when every highest-ranked match agrees on one specific value, so ambiguous signatures and
/// archive containers keep the existing type.
/// </summary>
internal sealed class MimeDetectiveSignatureDetector : IContentSignatureDetector
{
    private static readonly Lazy<IContentInspector> Shared =
        new(CreateInspector, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly IContentInspector inspector;

    public MimeDetectiveSignatureDetector() : this(Shared.Value)
    {
    }

    internal MimeDetectiveSignatureDetector(IContentInspector inspector) =>
        this.inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));

    public bool AppliesTo(ReadOnlySpan<byte> header) => !header.IsEmpty;

    public ValueTask<string?> DetectAsync(MetadataGatheringInput input, ReadOnlyMemory<byte> header,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Detect(header.Span));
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
            .Select(match => MimeTypeNormalizer.Normalize(match.Definition.File.MimeType))
            .Where(candidate => candidate is not null && !MimeTypeNormalizer.IsGeneric(candidate))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static IContentInspector CreateInspector() =>
        new ContentInspectorBuilder { Definitions = MimeDetective.Definitions.DefaultDefinitions.All() }.Build();
}
