using System.Buffers.Text;
using System.Security.Cryptography;

namespace Praxis.Application.Integration;

/// <summary>256-bit secrets in canonical unpadded base64url; only their digests are ever stored.</summary>
public static class ComponentSecret
{
    private const int Bytes = 32;
    private const int Characters = 43;

    public static string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(Bytes));

    /// <summary>The digest to store or look up, or null when the text is not a canonical secret.</summary>
    public static byte[]? Verifier(string? secret)
    {
        if (secret is not { Length: Characters } || !Base64Url.IsValid(secret))
        {
            return null;
        }

        byte[] decoded = Base64Url.DecodeFromChars(secret);
        return decoded.Length == Bytes && Base64Url.EncodeToString(decoded) == secret ? SHA256.HashData(decoded) : null;
    }
}
