using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Praxis.Application.Integration;

/// <summary>
/// The keyed digest of a grant's effective view, in the canonical form of ADR 0021 amendment 1:
/// version tag, source count, then each source in ascending order of its identifier bytes. Integers
/// are big-endian and strings are length-prefixed UTF-8, so no two views share a message.
/// </summary>
public static class AuthorizationRevision
{
    public static string Compute(ReadOnlySpan<byte> key, IEnumerable<EffectiveSource> view)
    {
        ArgumentNullException.ThrowIfNull(view);
        // The lowercase "D" form sorts in the same order as the RFC 4122 bytes.
        EffectiveSource[] sources = [.. view.OrderBy(source => source.SourceId.ToString("D"), StringComparer.Ordinal)];
        ArrayBufferWriter<byte> message = new();
        message.Write("logos.authorization-view\0\u0001"u8);
        WriteNumber(message, sources.Length);
        foreach (EffectiveSource source in sources)
        {
            message.Write(source.SourceId.ToByteArray(bigEndian: true));
            message.Write(source.ItemId.ToByteArray(bigEndian: true));
            WriteNumber(message, source.Revision);
            message.Write(Convert.FromHexString(source.SourceDigest));
            WriteText(message, source.ProcessorKey);
            message.Write(Convert.FromHexString(source.TextDigest));
            WriteText(message, source.Title);
        }

        return Base64Url.EncodeToString(HMACSHA256.HashData(key, message.WrittenSpan));
    }

    private static void WriteNumber(ArrayBufferWriter<byte> message, int value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(message.GetSpan(4), checked((uint)value));
        message.Advance(4);
    }

    private static void WriteText(ArrayBufferWriter<byte> message, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        WriteNumber(message, bytes.Length);
        message.Write(bytes);
    }
}
