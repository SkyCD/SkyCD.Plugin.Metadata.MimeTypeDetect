using System;
using System.Threading;
using HeyRed.Mime;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing;

/// <summary>
/// Secondary content inspector backed by libmagic's compiled magic database through MimeMagic. It runs only
/// when Mime-Detective has no match, so the bundled native library and database are loaded once on first use.
/// A libmagic cookie is not thread-safe, so all calls share one instance under a lock.
/// </summary>
internal sealed class LibMagicSignatureInspector : IContentSignatureFallback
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

    public string? Detect(ReadOnlySpan<byte> header)
    {
        if (header.IsEmpty)
        {
            return null;
        }

        try
        {
            lock (Gate)
            {
                var magic = Shared.Value;
                return magic?.Read(header.ToArray(), header.Length);
            }
        }
        catch (Exception)
        {
            // Native loading or database errors are best effort: they must never fail the metadata pass.
            return null;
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
