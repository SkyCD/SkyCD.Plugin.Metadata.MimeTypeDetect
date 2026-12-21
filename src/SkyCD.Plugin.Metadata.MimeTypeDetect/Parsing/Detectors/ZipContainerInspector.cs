using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Signatures;
using SkyCD.SDK.Scanning.Metadata.Gathering;

namespace SkyCD.Plugin.Metadata.MimeTypeDetect.Parsing.Detectors;

/// <summary>
/// Identifies common ZIP-based formats from the bounded central directory and, for ODF and EPUB, the small
/// stored <c>mimetype</c> header. Nothing is extracted or inflated, and archives that exceed the read,
/// entry or name limits fall back to the generic ZIP type.
/// </summary>
internal sealed class ZipContainerInspector : IContentSignatureDetector
{
    internal const int MaxTailBytes = 66_560;
    internal const int MaxCentralDirectoryBytes = 256 * 1024;
    internal const int MaxEntries = 4096;

    private const int LocalHeaderSize = 30;
    private const int CentralHeaderSize = 46;
    private const int EndOfCentralDirectorySize = 22;
    private const int MaxNameBytes = 1024;
    private const int MaxMimetypeBytes = 128;

    private const uint LocalHeaderSignature = 0x04034b50;
    private const uint CentralHeaderSignature = 0x02014b50;
    private const uint EndOfCentralDirectorySignature = 0x06054b50;
    private const ushort Zip64EntryMarker = 0xffff;
    private const uint Zip64ValueMarker = 0xffffffff;

    internal static bool IsZipHeader(ReadOnlySpan<byte> header) =>
        header.Length >= sizeof(uint) &&
        BinaryPrimitives.ReadUInt32LittleEndian(header) is LocalHeaderSignature or EndOfCentralDirectorySignature;

    public bool AppliesTo(ReadOnlySpan<byte> header) => IsZipHeader(header);

    public async ValueTask<string?> DetectAsync(MetadataGatheringInput input, ReadOnlyMemory<byte> header,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!input.Stream.CanSeek)
            {
                return null;
            }

            var length = input.Stream.Length;
            if (length < EndOfCentralDirectorySize)
            {
                return null;
            }

            var tailLength = (int)Math.Min(MaxTailBytes, length);
            var tail = await ReadExactAsync(input, length - tailLength, tailLength, cancellationToken)
                .ConfigureAwait(false);
            if (tail is null || !TryReadEndOfCentralDirectory(tail, out var directory))
            {
                return null;
            }

            if (directory.TotalEntries == 0 ||
                directory.TotalEntries > MaxEntries ||
                directory.CentralDirectorySize > MaxCentralDirectoryBytes ||
                directory.CentralDirectoryOffset > length ||
                directory.CentralDirectorySize > length - directory.CentralDirectoryOffset)
            {
                return null;
            }

            var central = await ReadExactAsync(input,
                checked((long)directory.CentralDirectoryOffset),
                (int)directory.CentralDirectorySize,
                cancellationToken).ConfigureAwait(false);
            if (central is null || !TryReadEntries(central, directory.TotalEntries, out var entries))
            {
                return null;
            }

            return await IdentifyAsync(input, entries, length, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async Task<string?> IdentifyAsync(MetadataGatheringInput input,
        IReadOnlyList<ZipEntry> entries, long length, CancellationToken cancellationToken)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ZipEntry? mimetype = null;
        foreach (var entry in entries)
        {
            names.Add(entry.Name);
            if (mimetype is null && entry.Name.Equals("mimetype", StringComparison.OrdinalIgnoreCase))
            {
                mimetype = entry;
            }
        }

        var officeTypes = new List<string>();
        if (names.Contains("word/document.xml"))
        {
            officeTypes.Add("application/vnd.openxmlformats-officedocument.wordprocessingml.document");
        }

        if (names.Contains("xl/workbook.xml"))
        {
            officeTypes.Add("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        }

        if (names.Contains("ppt/presentation.xml"))
        {
            officeTypes.Add("application/vnd.openxmlformats-officedocument.presentationml.presentation");
        }

        if (officeTypes.Count > 1)
        {
            return null;
        }

        if (names.Contains("[Content_Types].xml"))
        {
            return officeTypes.Count == 1 ? officeTypes[0] : null;
        }

        if (names.Contains("AndroidManifest.xml") &&
            (names.Contains("classes.dex") || names.Contains("resources.arsc")))
        {
            return "application/vnd.android.package-archive";
        }

        if (names.Contains("META-INF/MANIFEST.MF"))
        {
            return "application/java-archive";
        }

        return mimetype is null
            ? null
            : await ReadMimetypeAsync(input, mimetype, length, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string?> ReadMimetypeAsync(MetadataGatheringInput input, ZipEntry entry, long length,
        CancellationToken cancellationToken)
    {
        if (entry.Method != 0 ||
            entry.CompressedSize != entry.UncompressedSize ||
            entry.UncompressedSize is 0 or > MaxMimetypeBytes ||
            entry.LocalHeaderOffset > length ||
            LocalHeaderSize > length - entry.LocalHeaderOffset)
        {
            return null;
        }

        var header = await ReadExactAsync(input, checked((long)entry.LocalHeaderOffset), LocalHeaderSize, cancellationToken)
            .ConfigureAwait(false);
        if (header is null ||
            BinaryPrimitives.ReadUInt32LittleEndian(header) != LocalHeaderSignature)
        {
            return null;
        }

        var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(26));
        var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(28));
        if (nameLength != entry.NameBytes.Length ||
            BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(8)) != entry.Method)
        {
            return null;
        }

        var name = await ReadExactAsync(input, entry.LocalHeaderOffset + LocalHeaderSize, nameLength, cancellationToken)
            .ConfigureAwait(false);
        if (name is null || !name.AsSpan().SequenceEqual(entry.NameBytes))
        {
            return null;
        }

        var dataOffset = checked(entry.LocalHeaderOffset + LocalHeaderSize + nameLength + extraLength);
        if (dataOffset > length || entry.UncompressedSize > length - dataOffset)
        {
            return null;
        }

        var data = await ReadExactAsync(input, dataOffset, (int)entry.UncompressedSize, cancellationToken)
            .ConfigureAwait(false);
        if (data is null)
        {
            return null;
        }

        return Encoding.ASCII.GetString(data) switch
        {
            "application/vnd.oasis.opendocument.text" => "application/vnd.oasis.opendocument.text",
            "application/vnd.oasis.opendocument.spreadsheet" => "application/vnd.oasis.opendocument.spreadsheet",
            "application/vnd.oasis.opendocument.presentation" => "application/vnd.oasis.opendocument.presentation",
            "application/vnd.oasis.opendocument.graphics" => "application/vnd.oasis.opendocument.graphics",
            "application/epub+zip" => "application/epub+zip",
            _ => null
        };
    }

    private static bool TryReadEndOfCentralDirectory(ReadOnlySpan<byte> tail, out DirectoryLocation directory)
    {
        directory = default;
        var minimum = Math.Max(0, tail.Length - MaxTailBytes);
        for (var offset = tail.Length - EndOfCentralDirectorySize; offset >= minimum; offset--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail[offset..]) != EndOfCentralDirectorySignature)
            {
                continue;
            }

            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(tail[(offset + 20)..]);
            if (commentLength != tail.Length - offset - EndOfCentralDirectorySize)
            {
                continue;
            }

            var diskNumber = BinaryPrimitives.ReadUInt16LittleEndian(tail[(offset + 4)..]);
            var directoryDisk = BinaryPrimitives.ReadUInt16LittleEndian(tail[(offset + 6)..]);
            var entriesOnDisk = BinaryPrimitives.ReadUInt16LittleEndian(tail[(offset + 8)..]);
            var totalEntries = BinaryPrimitives.ReadUInt16LittleEndian(tail[(offset + 10)..]);
            var directorySize = BinaryPrimitives.ReadUInt32LittleEndian(tail[(offset + 12)..]);
            var directoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(tail[(offset + 16)..]);
            if (diskNumber != 0 ||
                directoryDisk != 0 ||
                entriesOnDisk != totalEntries ||
                totalEntries == Zip64EntryMarker ||
                directorySize == Zip64ValueMarker ||
                directoryOffset == Zip64ValueMarker)
            {
                continue;
            }

            directory = new DirectoryLocation(totalEntries, directorySize, directoryOffset);
            return true;
        }

        return false;
    }

    private static bool TryReadEntries(ReadOnlySpan<byte> central, int count, out List<ZipEntry> entries)
    {
        entries = new List<ZipEntry>(count);
        var offset = 0;
        for (var index = 0; index < count; index++)
        {
            if (offset > central.Length - CentralHeaderSize ||
                BinaryPrimitives.ReadUInt32LittleEndian(central[offset..]) != CentralHeaderSignature)
            {
                return false;
            }

            var flags = BinaryPrimitives.ReadUInt16LittleEndian(central[(offset + 8)..]);
            var method = BinaryPrimitives.ReadUInt16LittleEndian(central[(offset + 10)..]);
            var compressedSize = BinaryPrimitives.ReadUInt32LittleEndian(central[(offset + 20)..]);
            var uncompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(central[(offset + 24)..]);
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(central[(offset + 28)..]);
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(central[(offset + 30)..]);
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(central[(offset + 32)..]);
            var localHeaderOffset = BinaryPrimitives.ReadUInt32LittleEndian(central[(offset + 42)..]);
            var entryLength = CentralHeaderSize + nameLength + extraLength + commentLength;
            if ((flags & 0x0001) != 0 ||
                nameLength is 0 or > MaxNameBytes ||
                compressedSize == Zip64ValueMarker ||
                uncompressedSize == Zip64ValueMarker ||
                localHeaderOffset == Zip64ValueMarker ||
                entryLength > central.Length - offset)
            {
                return false;
            }

            var nameBytes = central.Slice(offset + CentralHeaderSize, nameLength).ToArray();
            var name = Encoding.UTF8.GetString(nameBytes);
            if (!IsSafeName(name))
            {
                return false;
            }

            entries.Add(new ZipEntry(name, nameBytes, method, compressedSize, uncompressedSize, localHeaderOffset));
            offset += entryLength;
        }

        return offset == central.Length;
    }

    private static bool IsSafeName(string name)
    {
        if (name.Length == 0 || name[0] is '/' or '\\' || (name.Length >= 2 && name[1] == ':'))
        {
            return false;
        }

        foreach (var character in name)
        {
            if (character is '\0' || char.IsControl(character))
            {
                return false;
            }
        }

        var segments = name.Split(['/', '\\']);
        for (var index = 0; index < segments.Length; index++)
        {
            if (segments[index] == ".." ||
                (segments[index].Length == 0 && index != segments.Length - 1))
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<byte[]?> ReadExactAsync(MetadataGatheringInput input, long offset, int length,
        CancellationToken cancellationToken)
    {
        if (length == 0)
        {
            return [];
        }

        using var range = input.OpenFileStream(offset, length);
        var buffer = new byte[length];
        var read = await range.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        return read == buffer.Length ? buffer : null;
    }

    private readonly record struct DirectoryLocation(int TotalEntries, uint CentralDirectorySize,
        uint CentralDirectoryOffset);

    private sealed record ZipEntry(string Name, byte[] NameBytes, ushort Method, uint CompressedSize,
        uint UncompressedSize, uint LocalHeaderOffset);
}
