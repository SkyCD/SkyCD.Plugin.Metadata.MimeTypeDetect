using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HeyRed.Mime;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.MimeTypes;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Signatures;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Detectors;

/// <summary>
/// Last-resort detector backed by libmagic's compiled magic database through MimeMagic. It runs only for
/// non-ZIP content after the earlier detectors find nothing, so the bundled native library and database are
/// loaded once on first use. A libmagic cookie is not thread-safe, so all calls share one instance under a lock.
/// </summary>
internal sealed class LibMagicSignatureDetector : IContentSignatureDetector
{
    private static readonly MagicOpenFlags Flags =
        MagicOpenFlags.MAGIC_ERROR |
        MagicOpenFlags.MAGIC_MIME_TYPE |
        MagicOpenFlags.MAGIC_NO_CHECK_COMPRESS |
        MagicOpenFlags.MAGIC_NO_CHECK_ELF |
        MagicOpenFlags.MAGIC_NO_CHECK_APPTYPE;

    private static readonly Lazy<Magic?> Shared =
        new(CreateMagic, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly object Gate = new();

    // libmagic labels any ASCII-looking content as text/plain; that heuristic is not a signature, so the
    // detector keeps the existing type for plain text.
    private static readonly HashSet<string> IgnoredTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "text/plain"
    };

    private readonly Func<byte[], string?> read;

    public LibMagicSignatureDetector() : this(ReadShared)
    {
    }

    internal LibMagicSignatureDetector(Func<byte[], string?> read) =>
        this.read = read ?? throw new ArgumentNullException(nameof(read));

    public bool AppliesTo(ReadOnlySpan<byte> header) =>
        !header.IsEmpty && !ZipContainerInspector.IsZipHeader(header);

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

        string? detected;
        try
        {
            detected = read(header.ToArray());
        }
        catch (Exception)
        {
            // Native loading or database errors are best effort: they must never fail the metadata pass.
            return null;
        }

        var candidate = MimeTypeNormalizer.Normalize(detected);
        return candidate is null || MimeTypeNormalizer.IsGeneric(candidate) || IgnoredTypes.Contains(candidate)
            ? null
            : candidate;
    }

    private static string? ReadShared(byte[] header)
    {
        lock (Gate)
        {
            var magic = Shared.Value;
            return magic?.Read(header, header.Length);
        }
    }

    private static Magic? CreateMagic()
    {
        try
        {
            return new Magic(Flags);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
