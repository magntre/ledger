using System.Buffers;
using System.Buffers.Text;
using System.Security.Cryptography;

namespace Magntre.Sdk.Tokens;

internal static class CanonicalBase64Url
{
    public static byte[]? Decode(ReadOnlySpan<char> text)
    {
        var buffer = new byte[Base64Url.GetMaxDecodedLength(text.Length)];
        if (Base64Url.DecodeFromChars(text, buffer, out _, out var written) != OperationStatus.Done)
        {
            return null;
        }

        var bytes = buffer[..written];
        return text.SequenceEqual(Base64Url.EncodeToString(bytes)) ? bytes : null;
    }

    public static string Sha384(ReadOnlySpan<byte> data) => Base64Url.EncodeToString(SHA384.HashData(data));
}
