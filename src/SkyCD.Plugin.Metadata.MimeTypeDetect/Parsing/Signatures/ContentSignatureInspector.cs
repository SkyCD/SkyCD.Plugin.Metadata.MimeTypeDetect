using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Detectors;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Signatures;

/// <summary>
/// Runs the registered content signature detectors in order and returns the first specific type one of them
/// reports.
/// </summary>
internal sealed class ContentSignatureInspector
{
    /// <summary>Bounded prefix handed to the detectors; every signature in the default pack fits it.</summary>
    internal const int MaxHeaderBytes = 64 * 1024;

    private static readonly Lazy<IContentSignatureDetector[]> Shared =
        new(CreateDetectors, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly IReadOnlyList<IContentSignatureDetector> detectors;

    public ContentSignatureInspector() : this(Shared.Value)
    {
    }

    internal ContentSignatureInspector(params IContentSignatureDetector[] detectors)
        : this((IReadOnlyList<IContentSignatureDetector>)detectors)
    {
    }

    private ContentSignatureInspector(IReadOnlyList<IContentSignatureDetector> detectors)
    {
        ArgumentNullException.ThrowIfNull(detectors);
        this.detectors = detectors;
    }

    /// <summary>Returns the detected type, or null when no detector recognizes the bytes.</summary>
    public async Task<string?> DetectAsync(MetadataGatheringInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        using var range = input.OpenFileStream(0, MaxHeaderBytes);
        var header = new byte[range.Length];
        var read = await range.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        var memory = header.AsMemory(0, read);

        foreach (var detector in detectors)
        {
            if (!detector.AppliesTo(header.AsSpan(0, read)))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            string? detected;
            try
            {
                detected = await detector.DetectAsync(input, memory, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // Detection is best effort: a failing detector must not fail the metadata pass.
                continue;
            }

            if (detected is not null)
            {
                return detected;
            }
        }

        return null;
    }

    private static IContentSignatureDetector[] CreateDetectors() =>
    [
        new MimeDetectiveSignatureDetector(),
        new ZipContainerInspector(),
        new LibMagicSignatureDetector()
    ];
}
